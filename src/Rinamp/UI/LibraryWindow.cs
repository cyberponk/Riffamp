using Rinamp.Core.Library;

namespace Rinamp.UI;

/// <summary>
/// The library (it replaces the playlist editor): a sidebar with the views and music folders, a
/// search box and a sortable list. The frame comes from the skin's gen.bmp; the inside is drawn at
/// screen resolution in the skin's genex.bmp colours.
/// </summary>
public sealed class LibraryWindow : SkinForm
{
    const int FrameL = 11, FrameR = 8, FrameT = 20, FrameB = 14;
    public const int MinW = 400, MinH = 220;

    sealed record SideItem(string Text, int Indent, ViewKey? Key, bool Header = false, string? Action = null, FolderTree.Node? Node = null);
    sealed record Col(string Head, int Weight, int Fixed, SortBy Sort, bool Right = false);

    static readonly Col[] SongCols = { new("#", 0, 40, SortBy.Number, true), new("Title", 40, 0, SortBy.Title), new("Artist", 30, 0, SortBy.Artist), new("Album", 30, 0, SortBy.Album), new("Time", 0, 50, SortBy.Time, true) };
    static readonly Col[] AlbumCols = { new("Album", 50, 0, SortBy.Default), new("Artist", 40, 0, SortBy.Artist), new("Year", 0, 44, SortBy.Year, true), new("Songs", 0, 50, SortBy.Number, true), new("Time", 0, 72, SortBy.Time, true) };
    static readonly Col[] ArtistCols = { new("Artist", 60, 0, SortBy.Default), new("Albums", 30, 0, SortBy.Default), new("Songs", 0, 50, SortBy.Number, true), new("Time", 0, 72, SortBy.Time, true) };
    static readonly Col[] NameCols = { new("Name", 100, 0, SortBy.Default), new("Songs", 0, 50, SortBy.Number, true), new("Time", 0, 72, SortBy.Time, true) };

    readonly TextBox _search;
    readonly System.Windows.Forms.Timer _searchTimer;
    ViewKey _key = new(ViewKind.AllSongs);
    readonly Stack<ViewKey> _back = new();
    ViewResult? _view;
    SortBy _sort;
    bool _desc;
    int _top, _sideTop, _focus = -1, _anchor = -1;
    readonly HashSet<int> _sel = new();
    List<SideItem> _side = new();
    readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);
    FolderTree? _tree;

    string? _pressed;
    bool _resizing, _dragGridScroll, _dragSideScroll, _closePressed;
    Point _resStart;
    Size _resSize;
    Font? _font, _bold, _big, _titleFont;
    int _fontScale;

    // layout, in screen pixels
    Rectangle _content, _sidePane, _sideList, _sideScroll, _searchRect, _titleRect, _grid, _gridHeader, _gridRows, _gridScroll, _status;
    readonly List<(Rectangle r, string id, string text)> _buttons = new();

    public LibraryWindow(App app) : base(app)
    {
        Text = "Rinamp Library";
        _search = new TextBox { BorderStyle = BorderStyle.None, PlaceholderText = "Search songs, artists, albums..." };
        _searchTimer = new System.Windows.Forms.Timer { Interval = 300 };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); DoSearch(); };
        _search.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
        _search.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { _searchTimer.Stop(); DoSearch(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape) { _search.Text = ""; Focus(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Down) { Focus(); MoveFocus(0); e.SuppressKeyPress = true; }
        };
        Controls.Add(_search);

        if (Enum.TryParse<ViewKind>(app.S.LibView, out var k) && k != ViewKind.Search) _key = new ViewKey(k, app.S.LibViewArg ?? "");
        SetLogicalSize(Math.Max(MinW, app.S.LibW), Math.Max(MinH, app.S.LibH));

        app.Library.Changed += () => { _tree = null; Rebuild(keepScroll: true); };
        app.Library.Progress += _ => { if (Visible) Invalidate(_status); };
        app.Pl.Changed += () => { if (_key.Kind == ViewKind.Queue) Rebuild(keepScroll: true); else Invalidate(); };
        Rebuild();
    }

    public ViewKey CurrentView => _key;

    public void ShowView(ViewKey key) => Navigate(key);

    // ---------------------------------------------------------------- data

    public void Rebuild(bool keepScroll = false)
    {
        _tree ??= FolderTree.Build(App.S.LibraryFolders, App.Library.Tracks);
        _view = LibraryViews.Build(App.Library, _key, App.QueueTracks(), _sort, _desc);
        if (!keepScroll) { _top = 0; _sel.Clear(); _focus = _anchor = -1; }
        else _sel.RemoveWhere(i => i >= _view.Count);
        BuildSide();
        ClampScroll();
        Invalidate();
    }

    void BuildSide()
    {
        var lib = App.Library;
        var s = new List<SideItem>
        {
            new($"My music ({lib.Tracks.Count:N0})", 0, null, Header: true),
            new("All songs", 1, new ViewKey(ViewKind.AllSongs)),
            new("Albums", 1, new ViewKey(ViewKind.Albums)),
            new("Artists", 1, new ViewKey(ViewKind.Artists)),
            new("Genres", 1, new ViewKey(ViewKind.Genres)),
            new("Years", 1, new ViewKey(ViewKind.Years)),
            new("Recently added", 1, new ViewKey(ViewKind.RecentlyAdded)),
            new("Most played", 1, new ViewKey(ViewKind.MostPlayed)),
            new($"Now playing ({App.Pl.Count:N0})", 0, new ViewKey(ViewKind.Queue), Header: true),
            new($"Folders ({App.S.LibraryFolders.Count})", 0, null, Header: true),
        };
        if (_tree != null)
        {
            void Add(FolderTree.Node n, int indent)
            {
                s.Add(new SideItem($"{n.Name} ({n.Count:N0})", indent, new ViewKey(ViewKind.Folder, n.Path), Node: n));
                if (_expanded.Contains(n.Path)) foreach (var c in n.Children) Add(c, indent + 1);
            }
            foreach (var r in _tree.Roots) Add(r, 1);
        }
        s.Add(new SideItem("+ Add a music folder...", 1, null, Action: "addfolder"));
        _side = s;
    }

    void Navigate(ViewKey key, bool push = true)
    {
        if (key == _key && _view != null) return;
        if (push) _back.Push(_key);
        _key = key;
        _sort = SortBy.Default; _desc = false;
        if (key.Kind != ViewKind.Search && _search.Text.Length > 0) { _search.Text = ""; _searchTimer.Stop(); }
        if (key.Kind != ViewKind.Search) { App.S.LibView = key.Kind.ToString(); App.S.LibViewArg = key.Arg; }
        Rebuild();
    }

    void GoBack()
    {
        if (_back.Count == 0) return;
        var k = _back.Pop();
        Navigate(k, push: false);
    }

    void DoSearch()
    {
        var text = _search.Text.Trim();
        if (text.Length == 0)
        {
            if (_key.Kind == ViewKind.Search) GoBack();
            return;
        }
        if (_key.Kind == ViewKind.Search) { _key = new ViewKey(ViewKind.Search, text); Rebuild(); }
        else Navigate(new ViewKey(ViewKind.Search, text));
    }

    Col[] Columns => _view?.Groups == null ? SongCols : _key.Kind switch
    {
        ViewKind.Albums => AlbumCols,
        ViewKind.Artists => ArtistCols,
        _ => NameCols,
    };

    List<Track> TracksOf(IEnumerable<int> rows)
    {
        var v = _view!;
        var list = new List<Track>();
        foreach (var i in rows.OrderBy(i => i))
        {
            if (v.Songs != null) { if (i < v.Songs.Count) list.Add(v.Songs[i]); }
            else if (v.Groups != null && i < v.Groups.Count)
                list.AddRange(LibraryViews.Build(App.Library, v.Groups[i].Open, Array.Empty<Track>()).Songs!);
        }
        return list;
    }

    List<Track> SelectedOrAll() => TracksOf(_sel.Count > 0 ? _sel : Enumerable.Range(0, _view?.Count ?? 0));

    void OpenRow(int i)
    {
        if (_view == null || i < 0 || i >= _view.Count) return;
        if (_view.Groups != null) Navigate(_view.Groups[i].Open);
        else if (_key.Kind == ViewKind.Queue) App.PlayIndex(i);
        else App.PlayTracks(_view.Songs!, i);
    }

    void PlaySelection()
    {
        if (_view == null) return;
        if (_view.Songs != null && _sel.Count == 1) { OpenRow(_sel.First()); return; }
        var list = SelectedOrAll();
        if (list.Count > 0) App.PlayTracks(list, 0);
    }

    // ---------------------------------------------------------------- layout

    void EnsureFonts()
    {
        if (_font != null && _fontScale == S) return;
        _font?.Dispose(); _bold?.Dispose(); _big?.Dispose(); _titleFont?.Dispose();
        _font = new Font("Segoe UI", 12f * S, GraphicsUnit.Pixel);
        _bold = new Font("Segoe UI", 12f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _big = new Font("Segoe UI", 15f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _titleFont = new Font("Segoe UI", 8.5f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _search.Font = _font;
        _fontScale = S;
    }

    int RowH => 18 * S;
    int VisibleRows => Math.Max(1, _gridRows.Height / RowH);
    int SideVisible => Math.Max(1, _sideList.Height / RowH);

    void DoLayout()
    {
        EnsureFonts();
        int u = S, pad = 4 * u, btnH = 20 * u;
        _buttons.Clear();
        var c = _content = new Rectangle(FrameL * u, FrameT * u, ClientSize.Width - (FrameL + FrameR) * u, ClientSize.Height - (FrameT + FrameB) * u);
        int sw = Math.Clamp(c.Width / 3, 120 * u, 180 * u);
        _sidePane = new Rectangle(c.X + pad, c.Y + pad, sw, c.Height - 2 * pad);
        int half = (sw - pad) / 2;
        _buttons.Add((new Rectangle(_sidePane.X, _sidePane.Y + 20 * u, half, btnH), "addfolder", "Add folder"));
        _buttons.Add((new Rectangle(_sidePane.X + half + pad, _sidePane.Y + 20 * u, sw - half - pad, btnH), "rescan", App.Library.Scanning ? "Stop scan" : "Rescan"));
        int listY = _sidePane.Y + 20 * u + btnH + pad;
        _sideList = new Rectangle(_sidePane.X, listY, sw - 10 * u, _sidePane.Bottom - listY);
        _sideScroll = new Rectangle(_sideList.Right, _sideList.Y, 10 * u, _sideList.Height);

        int rx = _sidePane.Right + pad, rw = c.Right - pad - rx;
        _buttons.Add((new Rectangle(rx, c.Y + pad, 24 * u, btnH), "back", "◀"));
        _searchRect = new Rectangle(rx + 28 * u, c.Y + pad, rw - 28 * u, btnH);
        int th = _search.PreferredHeight;
        _search.Bounds = new Rectangle(_searchRect.X + 5 * u, _searchRect.Y + (btnH - th) / 2, _searchRect.Width - 10 * u, th);
        _titleRect = new Rectangle(rx, _searchRect.Bottom + pad, rw - 96 * u, 34 * u);
        _buttons.Add((new Rectangle(c.Right - pad - 90 * u, _titleRect.Y + 7 * u, 90 * u, btnH), "np", "Now Playing"));

        int by = c.Bottom - pad - btnH;
        _buttons.Add((new Rectangle(rx, by, 52 * u, btnH), "play", "Play"));
        _buttons.Add((new Rectangle(rx + 56 * u, by, 68 * u, btnH), "enqueue", "Enqueue"));
        _buttons.Add((new Rectangle(rx + 128 * u, by, 52 * u, btnH), "more", "More ▾"));
        _status = new Rectangle(rx + 186 * u, by, rw - 186 * u, btnH);

        _grid = new Rectangle(rx, _titleRect.Bottom + pad, rw, by - pad - (_titleRect.Bottom + pad));
        _gridHeader = new Rectangle(_grid.X, _grid.Y, _grid.Width - 10 * u, 18 * u);
        _gridRows = new Rectangle(_grid.X, _grid.Y + 18 * u, _grid.Width - 10 * u, _grid.Height - 18 * u);
        _gridScroll = new Rectangle(_gridRows.Right, _grid.Y, 10 * u, _grid.Height);
        ClampScroll();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (LW > 0) DoLayout();
        Invalidate();
    }

    void ClampScroll()
    {
        _top = Math.Clamp(_top, 0, Math.Max(0, (_view?.Count ?? 0) - VisibleRows));
        _sideTop = Math.Clamp(_sideTop, 0, Math.Max(0, _side.Count - SideVisible));
    }

    void EnsureVisible(int i)
    {
        if (i < _top) _top = i;
        else if (i >= _top + VisibleRows) _top = i - VisibleRows + 1;
        ClampScroll();
    }

    (int x, int w)[] ColumnX()
    {
        var cols = Columns;
        int u = S, total = _gridRows.Width;
        int fixedW = cols.Sum(c => c.Fixed * u), weights = Math.Max(1, cols.Sum(c => c.Weight));
        int free = Math.Max(0, total - fixedW);
        var res = new (int, int)[cols.Length];
        int x = _gridRows.X;
        for (int i = 0; i < cols.Length; i++)
        {
            int w = cols[i].Fixed > 0 ? cols[i].Fixed * u : free * cols[i].Weight / weights;
            if (i == cols.Length - 1) w = _gridRows.Right - x;
            res[i] = (x, w);
            x += w;
        }
        return res;
    }

    // ---------------------------------------------------------------- drawing

    string TitleText => "RINAMP LIBRARY";

    int TitleWidthL()
    {
        EnsureFonts();
        return (int)Math.Ceiling(TextRenderer.MeasureText(TitleText, _titleFont).Width / (double)S) + 6;
    }

    protected override void Render(Graphics g)
    {
        var sk = App.Skin;
        int ay = IsActive ? 0 : 21;
        // title bar: corners, fill, and the title's own piece in the middle
        sk.Draw(g, "gen", 0, ay, 25, 20, 0, 0);
        for (int x = 25; x < LW - 25; x += 25) sk.Draw(g, "gen", 104, ay, Math.Min(25, LW - 25 - x), 20, x, 0);
        int tw = TitleWidthL(), tx = (LW - tw) / 2;
        sk.Draw(g, "gen", 26, ay, 25, 20, tx - 25, 0);
        for (int x = tx; x < tx + tw; x += 25) sk.Draw(g, "gen", 52, ay, Math.Min(25, tx + tw - x), 20, x, 0);
        sk.Draw(g, "gen", 78, ay, 25, 20, tx + tw, 0);
        sk.Draw(g, "gen", 130, ay, 25, 20, LW - 25, 0);
        if (_closePressed) sk.Draw(g, "gen", 148, 42, 9, 9, LW - 12, 4);

        // sides and bottom
        for (int y = FrameT; y < LH - FrameB; y += 29)
        {
            int h = Math.Min(29, LH - FrameB - y);
            sk.Draw(g, "gen", 127, 42, 11, h, 0, y);
            sk.Draw(g, "gen", 139, 42, 8, h, LW - 8, y);
        }
        for (int x = 125; x < LW - 125; x += 25) sk.Draw(g, "gen", 127, 72, Math.Min(25, LW - 125 - x), 14, x, LH - 14);
        sk.Draw(g, "gen", 0, 42, Math.Min(125, LW / 2 + 1), 14, 0, LH - 14);
        sk.Draw(g, "gen", 0 + Math.Max(0, 125 - (LW - LW / 2)), 57, Math.Min(125, LW - LW / 2), 14, Math.Max(LW - 125, LW / 2), LH - 14);

        using var bg = new SolidBrush(sk.Gen.WinBg);
        g.FillRectangle(bg, FrameL, FrameT, LW - FrameL - FrameR, LH - FrameT - FrameB);
    }

    const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

    protected override void RenderOverlay(Graphics g, int s)
    {
        if (_view == null) return;
        EnsureFonts();
        var c = App.Skin.Gen;
        _search.BackColor = c.ItemBg;
        _search.ForeColor = c.ItemFg;

        // window title
        TextRenderer.DrawText(g, TitleText, _titleFont, new Rectangle(0, 0, ClientSize.Width, FrameT * s), c.WinText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        using var itemBg = new SolidBrush(c.ItemBg);
        using var selBg = new SolidBrush(c.SelBg);
        using var headBg = new SolidBrush(c.HeadBg);
        using var divider = new Pen(c.Divider);

        // sidebar
        TextRenderer.DrawText(g, "Local music", _bold, new Rectangle(_sidePane.X, _sidePane.Y, _sidePane.Width, 18 * s), c.WinText, Flags);
        g.FillRectangle(itemBg, _sideList.X, _sideList.Y, _sideList.Width + _sideScroll.Width, _sideList.Height);
        g.DrawRectangle(divider, _sideList.X, _sideList.Y, _sideList.Width + _sideScroll.Width - 1, _sideList.Height - 1);
        for (int r = 0; r < SideVisible; r++)
        {
            int i = _sideTop + r;
            if (i >= _side.Count) break;
            var it = _side[i];
            var row = new Rectangle(_sideList.X + 1, _sideList.Y + r * RowH, _sideList.Width - 1, RowH);
            if (it.Key is { } k && k == _key) g.FillRectangle(selBg, row);
            int x = row.X + (4 + it.Indent * 12) * s;
            if (it.Node is { Children.Count: > 0 } n)
                TextRenderer.DrawText(g, _expanded.Contains(n.Path) ? "▾" : "▸", _font, new Rectangle(x - 11 * s, row.Y, 11 * s, row.Height), c.ItemFg, Flags);
            TextRenderer.DrawText(g, it.Text, it.Header ? _bold : _font, new Rectangle(x, row.Y, row.Right - x - 2 * s, row.Height), c.ItemFg, Flags);
        }
        DrawScroll(g, _sideScroll, _sideTop, SideVisible, _side.Count, c);

        // search box and title
        g.FillRectangle(itemBg, _searchRect);
        g.DrawRectangle(divider, _searchRect.X, _searchRect.Y, _searchRect.Width - 1, _searchRect.Height - 1);
        TextRenderer.DrawText(g, _view.Title, _big, new Rectangle(_titleRect.X, _titleRect.Y, _titleRect.Width, 19 * s), c.WinText, Flags);
        TextRenderer.DrawText(g, _view.Subtitle, _font, new Rectangle(_titleRect.X, _titleRect.Y + 19 * s, _titleRect.Width, 15 * s), c.WinText, Flags);

        // list
        g.FillRectangle(itemBg, _grid);
        g.FillRectangle(headBg, _gridHeader.X, _gridHeader.Y, _grid.Width, _gridHeader.Height);
        var cols = Columns;
        var xs = ColumnX();
        for (int i = 0; i < cols.Length; i++)
        {
            var hr = new Rectangle(xs[i].x, _gridHeader.Y, xs[i].w, _gridHeader.Height);
            string head = cols[i].Head + (_sort != SortBy.Default && _sort == cols[i].Sort ? (_desc ? " ▾" : " ▴") : "");
            TextRenderer.DrawText(g, head, _bold, Inset(hr, 4 * s), c.HeadText, Flags | (cols[i].Right ? TextFormatFlags.Right : 0));
            if (i > 0) g.DrawLine(divider, hr.X, hr.Y + 2 * s, hr.X, hr.Bottom - 3 * s);
        }

        var current = App.Pl.CurrentItem?.Path;
        int queuePos = App.Pl.Current;
        for (int r = 0; r < VisibleRows; r++)
        {
            int i = _top + r;
            if (i >= _view.Count) break;
            var row = new Rectangle(_gridRows.X, _gridRows.Y + r * RowH, _gridRows.Width, RowH);
            if (_sel.Contains(i)) g.FillRectangle(selBg, row);
            string[] cells;
            bool playing = false;
            if (_view.Songs is { } songs)
            {
                var t = songs[i];
                playing = _key.Kind == ViewKind.Queue ? i == queuePos : current != null && string.Equals(t.Path, current, StringComparison.OrdinalIgnoreCase);
                string num = _key.Kind == ViewKind.Album && t.TrackNo > 0 ? t.TrackNo.ToString() : (i + 1).ToString();
                cells = new[] { playing ? "▶ " + num : num, t.Title, t.Artist, t.Album, t.DurationMs > 0 ? LibraryViews.FormatTime(t.DurationMs) : "" };
            }
            else
            {
                var gr = _view.Groups![i];
                string time = LibraryViews.FormatLong(gr.DurationMs);
                cells = _key.Kind switch
                {
                    ViewKind.Albums => new[] { gr.Name, gr.Sub, gr.Year > 0 ? gr.Year.ToString() : "", gr.Count.ToString("N0"), time },
                    ViewKind.Artists => new[] { gr.Name, gr.Sub, gr.Count.ToString("N0"), time },
                    _ => new[] { gr.Name, gr.Count.ToString("N0"), time },
                };
            }
            var font = playing ? _bold : _font;
            for (int k = 0; k < cols.Length && k < cells.Length; k++)
                TextRenderer.DrawText(g, cells[k], font, Inset(new Rectangle(xs[k].x, row.Y, xs[k].w, row.Height), 4 * s), c.ItemFg,
                    Flags | (cols[k].Right ? TextFormatFlags.Right : 0));
            if (i == _focus && ContainsFocus && !_search.Focused)
                using (var pen = new Pen(c.ItemFg) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot })
                    g.DrawRectangle(pen, row.X, row.Y, row.Width - 1, row.Height - 1);
        }
        if (_view.Count == 0)
        {
            string msg = App.S.LibraryFolders.Count == 0 ? "Add a music folder to see your songs here."
                : App.Library.Scanning ? "Looking for your music..." : "Nothing here.";
            TextRenderer.DrawText(g, msg, _font, Inset(_gridRows, 8 * s), c.ItemFg, Flags | TextFormatFlags.HorizontalCenter);
        }
        g.DrawRectangle(divider, _grid.X, _grid.Y, _grid.Width - 1, _grid.Height - 1);
        DrawScroll(g, _gridScroll, _top, VisibleRows, _view.Count, c);

        // buttons
        // genex's button text colour is meant for a light face (classic grey) or a dark one: pick the face to match
        bool darkText = c.ButtonText.GetBrightness() < 0.5f;
        var face = Blend(c.WinBg, darkText ? Color.White : Color.Black, 0.55f);
        foreach (var (r, id, text) in _buttons)
        {
            using var b = new SolidBrush(_pressed == id ? Blend(face, c.WinBg, 0.5f) : face);
            g.FillRectangle(b, r);
            g.DrawRectangle(divider, r.X, r.Y, r.Width - 1, r.Height - 1);
            var label = id == "rescan" ? (App.Library.Scanning ? "Stop scan" : "Rescan") : text;
            TextRenderer.DrawText(g, label, _bold, r, c.ButtonText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        // status: scan progress, else the number of rows
        var st = App.Library.LastStatus;
        string status = App.Library.Scanning
            ? (st.Total > 0 ? $"{st.Phase}: {st.Done:N0} / {st.Total:N0}" : $"{st.Phase}: {st.Done:N0} files")
            : _sel.Count > 1 ? $"{_sel.Count:N0} of {_view.Count:N0} selected" : $"{_view.Count:N0} items";
        TextRenderer.DrawText(g, status, _font, _status, c.WinText, Flags | TextFormatFlags.Right);
    }

    void DrawScroll(Graphics g, Rectangle r, int top, int visible, int count, GenColors c)
    {
        using var bg = new SolidBrush(c.ScrollBg);
        using var fg = new SolidBrush(c.ScrollFg);
        g.FillRectangle(bg, r);
        if (count <= visible) return;
        int h = Math.Max(14 * S, r.Height * visible / count);
        int y = r.Y + (int)((long)(r.Height - h) * top / Math.Max(1, count - visible));
        g.FillRectangle(fg, r.X + 2 * S, y, r.Width - 4 * S, h);
    }

    static Color Blend(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    static Rectangle Inset(Rectangle r, int dx) => new(r.X + dx, r.Y, Math.Max(0, r.Width - 2 * dx), r.Height);

    // ---------------------------------------------------------------- mouse

    Rectangle CloseRect => new(ClientSize.Width - 13 * S, 3 * S, 11 * S, 11 * S);
    Rectangle GripRect => new(ClientSize.Width - 14 * S, ClientSize.Height - 14 * S, 14 * S, 14 * S);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var p = e.Location;
        if (!_search.Focused || !_searchRect.Contains(p)) Focus();

        if (e.Button == MouseButtons.Right)
        {
            if (_gridRows.Contains(p) && RowAt(p) is var ri && ri >= 0)
            {
                if (!_sel.Contains(ri)) { _sel.Clear(); _sel.Add(ri); _focus = _anchor = ri; Invalidate(); }
                ShowMore(Cursor.Position);
            }
            else if (p.Y < FrameT * S) App.ShowMainMenu(this, Cursor.Position);
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        if (p.Y < FrameT * S)
        {
            if (CloseRect.Contains(p)) { _closePressed = true; Invalidate(); }
            else BeginMove();
            return;
        }
        if (GripRect.Contains(p)) { _resizing = true; _resStart = Cursor.Position; _resSize = new Size(LW, LH); return; }
        foreach (var (r, id, _) in _buttons)
            if (r.Contains(p)) { _pressed = id; Invalidate(r); return; }
        if (_gridScroll.Contains(p)) { _dragGridScroll = true; ScrollGridTo(p.Y); return; }
        if (_sideScroll.Contains(p)) { _dragSideScroll = true; ScrollSideTo(p.Y); return; }
        if (_sideList.Contains(p)) { ClickSide(p, e.Clicks >= 2); return; }
        if (_gridHeader.Contains(p)) { ClickHeader(p); return; }
        if (_gridRows.Contains(p)) { ClickRow(RowAt(p), e.Clicks >= 2); return; }
        if (!_content.Contains(p)) BeginMove();   // the frame's edges move the window
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_resizing)
        {
            var cpos = Cursor.Position;
            int w = Math.Max(MinW, _resSize.Width + (cpos.X - _resStart.X) / S);
            int h = Math.Max(MinH, _resSize.Height + (cpos.Y - _resStart.Y) / S);
            if (w != LW || h != LH) { SetLogicalSize(w, h); App.S.LibW = w; App.S.LibH = h; }
        }
        else if (_dragGridScroll) ScrollGridTo(e.Y);
        else if (_dragSideScroll) ScrollSideTo(e.Y);
        Cursor = GripRect.Contains(e.Location) || _resizing ? Cursors.SizeNWSE : Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _resizing = _dragGridScroll = _dragSideScroll = false;
        if (_closePressed)
        {
            _closePressed = false;
            if (CloseRect.Contains(e.Location)) App.ToggleLibrary();
            Invalidate();
        }
        var id = _pressed;
        _pressed = null;
        if (id == null) return;
        Invalidate();
        if (!_buttons.Any(b => b.id == id && b.r.Contains(e.Location))) return;
        var btn = _buttons.First(b => b.id == id).r;
        switch (id)
        {
            case "addfolder": App.AddLibraryFolderDialog(); break;
            case "rescan": if (App.Library.Scanning) App.Library.CancelScan(); else App.RescanLibrary(); break;
            case "back": GoBack(); break;
            case "np": App.ShowNowPlaying(); break;
            case "play": PlaySelection(); break;
            case "enqueue": App.Enqueue(SelectedOrAll()); break;
            case "more": ShowMore(PointToScreen(new Point(btn.X, btn.Bottom))); break;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int d = -Math.Sign(e.Delta) * 3;
        if (_sidePane.Contains(e.Location)) _sideTop += d; else _top += d;
        ClampScroll();
        Invalidate();
    }

    int RowAt(Point p) => p.Y < _gridRows.Y ? -1 : _top + (p.Y - _gridRows.Y) / RowH is var i && i < (_view?.Count ?? 0) ? i : -1;

    void ScrollGridTo(int y)
    {
        int count = _view?.Count ?? 0;
        float f = Math.Clamp((y - _gridScroll.Y) / (float)Math.Max(1, _gridScroll.Height), 0, 1);
        _top = (int)(f * Math.Max(0, count - VisibleRows));
        ClampScroll();
        Invalidate();
    }

    void ScrollSideTo(int y)
    {
        float f = Math.Clamp((y - _sideScroll.Y) / (float)Math.Max(1, _sideScroll.Height), 0, 1);
        _sideTop = (int)(f * Math.Max(0, _side.Count - SideVisible));
        ClampScroll();
        Invalidate();
    }

    void ClickSide(Point p, bool dbl)
    {
        int i = _sideTop + (p.Y - _sideList.Y) / RowH;
        if (i < 0 || i >= _side.Count) return;
        var it = _side[i];
        if (it.Action == "addfolder") { App.AddLibraryFolderDialog(); return; }
        if (it.Node is { Children.Count: > 0 } n)
        {
            int arrowRight = _sideList.X + (4 + it.Indent * 12) * S;
            if (p.X < arrowRight || dbl)
            {
                if (!_expanded.Remove(n.Path)) _expanded.Add(n.Path);
                BuildSide(); ClampScroll(); Invalidate();
                if (p.X < arrowRight) return;
            }
        }
        if (it.Key is { } k)
        {
            Navigate(k);
            if (dbl && k.Kind != ViewKind.Queue && _view?.Songs is { Count: > 0 } songs) App.PlayTracks(songs, 0);
        }
    }

    void ClickHeader(Point p)
    {
        var xs = ColumnX();
        var cols = Columns;
        for (int i = 0; i < cols.Length; i++)
        {
            if (p.X < xs[i].x || p.X >= xs[i].x + xs[i].w) continue;
            if (_key.Kind == ViewKind.Queue) return;   // the queue keeps its order
            if (_sort == cols[i].Sort) _desc = !_desc; else { _sort = cols[i].Sort; _desc = false; }
            Rebuild();
            return;
        }
    }

    void ClickRow(int i, bool dbl)
    {
        if (i < 0) { _sel.Clear(); _focus = -1; Invalidate(); return; }
        if (dbl) { OpenRow(i); return; }
        var mods = ModifierKeys;
        if ((mods & Keys.Shift) != 0 && _anchor >= 0)
        {
            if ((mods & Keys.Control) == 0) _sel.Clear();
            for (int k = Math.Min(_anchor, i); k <= Math.Max(_anchor, i); k++) _sel.Add(k);
        }
        else if ((mods & Keys.Control) != 0) { if (!_sel.Remove(i)) _sel.Add(i); _anchor = i; }
        else { _sel.Clear(); _sel.Add(i); _anchor = i; }
        _focus = i;
        Invalidate();
    }

    // ---------------------------------------------------------------- keyboard

    void MoveFocus(int to)
    {
        int n = _view?.Count ?? 0;
        if (n == 0) return;
        to = Math.Clamp(to, 0, n - 1);
        if ((ModifierKeys & Keys.Shift) != 0 && _anchor >= 0)
        {
            _sel.Clear();
            for (int k = Math.Min(_anchor, to); k <= Math.Max(_anchor, to); k++) _sel.Add(k);
        }
        else { _sel.Clear(); _sel.Add(to); _anchor = to; }
        _focus = to;
        EnsureVisible(to);
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_search.Focused) { base.OnKeyDown(e); return; }
        int f = _focus < 0 ? 0 : _focus;
        bool handled = true;
        switch (e.KeyCode)
        {
            case Keys.Up when !e.Alt: MoveFocus(f - 1); break;
            case Keys.Down when !e.Alt: MoveFocus(_focus < 0 ? 0 : f + 1); break;
            case Keys.PageUp: MoveFocus(f - VisibleRows); break;
            case Keys.PageDown: MoveFocus(f + VisibleRows); break;
            case Keys.Home when !e.Alt: MoveFocus(0); break;
            case Keys.End when !e.Alt: MoveFocus(int.MaxValue); break;
            case Keys.Enter: OpenRow(_focus); break;
            case Keys.Back: GoBack(); break;
            case Keys.Delete when _key.Kind == ViewKind.Queue: App.RemoveFromQueue(_sel); _sel.Clear(); break;
            case Keys.A when e.Control: for (int i = 0; i < (_view?.Count ?? 0); i++) _sel.Add(i); Invalidate(); break;
            case Keys.F when e.Control: _search.Focus(); _search.SelectAll(); break;
            default: handled = false; break;
        }
        if (handled) { e.Handled = true; e.SuppressKeyPress = true; return; }
        base.OnKeyDown(e);
    }

    // ---------------------------------------------------------------- menus

    void ShowMore(Point screen)
    {
        var m = new ContextMenuStrip();
        var items = m.Items;
        bool songs = _view?.Songs != null;
        items.Add("Play", null, (_, _) => PlaySelection());
        items.Add("Play next", null, (_, _) => App.PlayNext(SelectedOrAll()));
        items.Add("Enqueue", null, (_, _) => App.Enqueue(SelectedOrAll()));
        items.Add("Shuffle play", null, (_, _) =>
        {
            var l = SelectedOrAll();
            Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(l));
            if (l.Count > 0) App.PlayTracks(l, 0);
        });
        if (songs && _focus >= 0 && _focus < _view!.Count)
        {
            var t = _view.Songs![_focus];
            items.Add(new ToolStripSeparator());
            items.Add("Go to album", null, (_, _) => Navigate(new ViewKey(ViewKind.Album, LibraryViews.AlbumKey(t))));
            items.Add("Go to artist", null, (_, _) => Navigate(new ViewKey(ViewKind.Artist, t.GroupArtist)));
            items.Add("Show in folder", null, (_, _) => App.ShowInFolder(t.Path));
        }
        if (_key.Kind == ViewKind.Queue)
        {
            items.Add(new ToolStripSeparator());
            items.Add("Remove from Now playing", null, (_, _) => { App.RemoveFromQueue(_sel); _sel.Clear(); });
            items.Add("Clear Now playing", null, (_, _) => App.ClearQueue());
            items.Add("Save as playlist...", null, (_, _) => App.SaveQueueDialog());
        }
        if (_key.Kind == ViewKind.Folder && App.S.LibraryFolders.Any(r => string.Equals(r.TrimEnd('\\', '/'), _key.Arg, StringComparison.OrdinalIgnoreCase)))
        {
            items.Add(new ToolStripSeparator());
            var root = _key.Arg;
            items.Add("Remove this music folder", null, (_, _) => { App.RemoveLibraryFolder(root); Navigate(new ViewKey(ViewKind.AllSongs)); });
        }
        items.Add(new ToolStripSeparator());
        items.Add("Rescan music folders", null, (_, _) => App.RescanLibrary());
        items.Add("Read all tags again", null, (_, _) => App.RescanLibrary(force: true));
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(screen);
    }

    public void FolderAdded(string path)
    {
        _tree = null;
        _expanded.Add(path.TrimEnd('\\', '/'));
        Rebuild(keepScroll: true);
    }

    public void InvalidateTree() { _tree = null; Rebuild(keepScroll: true); }

    protected override void OnFilesDropped(string[] files, Point client)
    {
        var folders = files.Where(Directory.Exists).ToArray();
        foreach (var f in folders) App.AddLibraryFolder(f);
        var rest = files.Where(f => !Directory.Exists(f)).ToArray();
        if (rest.Length > 0) App.AddPaths(rest, replace: false, play: false);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; App.ToggleLibrary(); }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _font?.Dispose(); _bold?.Dispose(); _big?.Dispose(); _titleFont?.Dispose(); _searchTimer.Dispose(); }
        base.Dispose(disposing);
    }
}
