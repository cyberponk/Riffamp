using Rinamp.Core;
using Rinamp.Core.Library;

using Rinamp.Core.YouTube;

namespace Rinamp.UI;

/// <summary>
/// The library, laid out and coloured like our Soranix fork's: a sidebar with the "Local music" and
/// "YouTube Music" roots, a search bar, a sortable song list and Play / Enqueue / More. The frame
/// comes from the skin (gen.bmp); the inside is drawn at screen resolution.
/// The splitter, the columns (order, widths, which ones), the sort, the folded roots and the open
/// folders are remembered.
/// </summary>
public sealed class LibraryWindow : SkinForm
{
    const int FrameL = 11, FrameR = 8, FrameT = 20, FrameB = 14;
    public const int MinW = 420, MinH = 240;

    // ---- Soranix colours (style.css)
    static readonly Color Black = Color.Black;
    static readonly Color TreeHover = C("#1a1d33"), SelBg = C("#0000c6"), Green = C("#00f800");
    static readonly Color Grey = C("#a8abbe"), GreyHover = C("#e6e8f2"), Dim = C("#7a7e9c"), RootLine = C("#2a2d45"), Red = C("#ff2a2a");
    static readonly Color HeadText = C("#e6e8ff"), SubText = C("#9aa0c4");
    static Color C(string hex) => ColorTranslator.FromHtml(hex);

    // ---- columns
    sealed record ColDef(string Id, string Head, int Width, SortBy Sort, bool Right, Func<LibraryWindow, Track, int, string>? Song, Func<GroupRow, string>? Group);

    static readonly ColDef[] SongCols =
    {
        new("num", "#", 40, SortBy.Number, true, (w, t, i) => w.NumText(t, i), null),
        new("title", "Title", 220, SortBy.Title, false, (w, t, i) => t.Title, null),
        new("artist", "Artist", 150, SortBy.Artist, false, (w, t, i) => t.Artist, null),
        new("album", "Album", 150, SortBy.Album, false, (w, t, i) => t.Album, null),
        new("albumartist", "Album artist", 130, SortBy.AlbumArtist, false, (w, t, i) => t.AlbumArtist, null),
        new("year", "Year", 44, SortBy.Year, true, (w, t, i) => t.Year > 0 ? t.Year.ToString() : "", null),
        new("genre", "Genre", 90, SortBy.Genre, false, (w, t, i) => t.Genre, null),
        new("time", "Time", 52, SortBy.Time, true, (w, t, i) => t.DurationMs > 0 ? LibraryViews.FormatTime(t.DurationMs) : "", null),
        new("plays", "Plays", 48, SortBy.Plays, true, (w, t, i) => t.PlayCount > 0 ? t.PlayCount.ToString() : "", null),
        new("bitrate", "Kbps", 48, SortBy.Bitrate, true, (w, t, i) => t.Bitrate > 0 ? t.Bitrate.ToString() : "", null),
        new("added", "Added", 84, SortBy.Added, false, (w, t, i) => t.Added > 0 ? new DateTime(t.Added, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd") : "", null),
        new("lastplayed", "Last played", 110, SortBy.LastPlayed, false, (w, t, i) => t.LastPlayed > 0 ? new DateTime(t.LastPlayed, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "", null),
        new("fav", "♥", 24, SortBy.Default, false, (w, t, i) => t.Rating > 0 ? "♥" : "", null),
        new("file", "File", 180, SortBy.File, false, (w, t, i) => t.Path, null),
    };
    const string DefaultSongCols = "num:40,title:240,artist:160,album:160,time:52";

    static readonly ColDef[] AlbumCols =
    {
        new("name", "Album", 240, SortBy.Default, false, null, g => g.Name),
        new("sub", "Artist", 170, SortBy.Artist, false, null, g => g.Sub),
        new("year", "Year", 44, SortBy.Year, true, null, g => g.Year > 0 ? g.Year.ToString() : ""),
        new("count", "Songs", 52, SortBy.Number, true, null, g => g.Count.ToString("N0")),
        new("time", "Time", 76, SortBy.Time, true, null, g => LibraryViews.FormatLong(g.DurationMs)),
    };
    static readonly ColDef[] ArtistCols =
    {
        new("name", "Artist", 260, SortBy.Default, false, null, g => g.Name),
        new("sub", "Albums", 90, SortBy.Default, false, null, g => g.Sub),
        new("count", "Songs", 52, SortBy.Number, true, null, g => g.Count.ToString("N0")),
        new("time", "Time", 76, SortBy.Time, true, null, g => LibraryViews.FormatLong(g.DurationMs)),
    };
    static readonly ColDef[] NameCols =
    {
        new("name", "Name", 260, SortBy.Default, false, null, g => g.Name),
        new("count", "Songs", 52, SortBy.Number, true, null, g => g.Count.ToString("N0")),
        new("time", "Time", 76, SortBy.Time, true, null, g => LibraryViews.FormatLong(g.DurationMs)),
    };

    static string SetOf(ViewKind k, bool groups) => !groups ? "songs" : k switch { ViewKind.Albums => "albums", ViewKind.Artists => "artists", _ => "names" };
    string ColSet => SetOf(_key.Kind, _view?.Groups != null);
    ColDef[] AllCols => ColSet switch { "songs" => SongCols, "albums" => AlbumCols, "artists" => ArtistCols, _ => NameCols };

    /// <summary>The visible columns of the current set, in order, with their widths (skin pixels).</summary>
    List<(ColDef def, int w)> Cols()
    {
        var all = AllCols;
        var stored = App.S.LibColumns.GetValueOrDefault(ColSet) ?? (ColSet == "songs" ? DefaultSongCols : string.Join(",", all.Select(c => $"{c.Id}:{c.Width}")));
        var list = new List<(ColDef, int)>();
        foreach (var part in stored.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split(':');
            var def = all.FirstOrDefault(c => c.Id == kv[0]);
            if (def == null || list.Any(x => x.Item1 == def)) continue;
            list.Add((def, kv.Length > 1 && int.TryParse(kv[1], out var w) ? Math.Max(16, w) : def.Width));
        }
        if (list.Count == 0) list.Add((all[0], all[0].Width));
        return list;
    }

    void SaveCols(List<(ColDef def, int w)> cols) =>
        App.S.LibColumns[ColSet] = string.Join(",", cols.Select(c => $"{c.def.Id}:{c.w}"));

    // ---- tree
    enum TK { Root, Group, Item, Action }
    sealed record TItem(TK Kind, string Text, int Level, ViewKey? Key = null, string? Root = null, string? Action = null,
        FolderTree.Node? Node = null, string? Playlist = null, bool Other = false);

    // ---- state
    readonly SearchBox _search;
    readonly FocusSink _sink;
    readonly System.Windows.Forms.Timer _searchTimer, _flashTimer;
    ViewKey _key = new(ViewKind.AllSongs);
    readonly Stack<ViewKey> _back = new();
    ViewResult? _view;
    SortBy _sort;
    bool _desc;
    int _top, _sideTop, _focus = -1, _anchor = -1, _sideHover = -1;
    readonly HashSet<int> _sel = new();
    List<TItem> _side = new();
    FolderTree? _tree;
    bool _treeFocused;
    string? _flash;

    string? _pressed;
    enum Drag { None, Resize, GridScroll, SideScroll, Split, ColResize, ColMove, ColPress }
    Drag _drag;
    Point _dragStart;
    Size _resSize;
    int _dragCol, _dragColW, _dragColTarget, _dragX;
    bool _closePressed;
    Font? _font, _bold, _small, _smallBold, _big, _titleFont, _mono;
    int _fontScale;

    // layout, in screen pixels
    Rectangle _content, _treeCol, _treeHead, _sideList, _sideScroll, _split, _searchRect, _titleRect, _grid, _gridHeader, _gridRows, _gridScroll, _status;
    readonly List<(Rectangle r, string id, string text)> _buttons = new();

    /// <summary>Takes the keyboard for the list and the sidebar (a Form gives its focus to the search box otherwise).</summary>
    sealed class FocusSink : Control
    {
        public FocusSink() { SetStyle(ControlStyles.Selectable, true); TabStop = true; }
        protected override bool IsInputKey(Keys k) =>
            (k & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.PageUp or Keys.PageDown
                or Keys.Home or Keys.End or Keys.Enter or Keys.Delete or Keys.Back or Keys.Escape || base.IsInputKey(k);
    }

    /// <summary>The search field, Soranix style (black, green monospace).</summary>
    sealed class SearchBox : TextBox
    {
        public SearchBox() { BorderStyle = BorderStyle.None; BackColor = Color.Black; ForeColor = C("#00f800"); }
    }

    public LibraryWindow(App app) : base(app)
    {
        Text = "Rinamp Library";
        _sink = new FocusSink { Bounds = new Rectangle(-20, -20, 1, 1) };
        _sink.GotFocus += (_, _) => Invalidate();
        _sink.LostFocus += (_, _) => Invalidate();
        Controls.Add(_sink);
        _search = new SearchBox { PlaceholderText = "Search (? for commands)" };
        _searchTimer = new System.Windows.Forms.Timer { Interval = 300 };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); DoSearch(); };
        _flashTimer = new System.Windows.Forms.Timer { Interval = 3500 };
        _flashTimer.Tick += (_, _) => { _flashTimer.Stop(); _flash = null; Invalidate(_status); };
        _search.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
        _search.GotFocus += (_, _) => Invalidate(_searchRect);
        _search.LostFocus += (_, _) => Invalidate(_searchRect);
        _search.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { _searchTimer.Stop(); DoSearch(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape) { _search.Text = ""; FocusList(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Down) { FocusList(); MoveFocus(_focus < 0 ? 0 : _focus); e.SuppressKeyPress = true; }
        };
        Controls.Add(_search);

        var s = app.S;
        if (Enum.TryParse<ViewKind>(s.LibView, out var k) && k is not (ViewKind.Search or ViewKind.YtSearch) && (k is not (ViewKind.YtLiked or ViewKind.YtPlaylist) || YtAccount.SignedIn)) _key = new ViewKey(k, s.LibViewArg ?? "");
        if (_key.Kind == ViewKind.Playlist && !MyPlaylists.Exists(_key.Arg)) _key = new ViewKey(ViewKind.AllSongs);
        LoadSort();
        SetLogicalSize(Math.Max(MinW, s.LibW), Math.Max(MinH, s.LibH));

        app.Library.Changed += () => { _tree = null; Rebuild(keepScroll: true); };
        app.Library.Progress += _ => { if (Visible) Invalidate(); };
        app.Pl.Changed += () => { if (_key.Kind == ViewKind.Queue) Rebuild(keepScroll: true); else { BuildSide(); Invalidate(); } };
        MyPlaylists.Changed += () =>
        {
            if (IsDisposed) return;
            if (_key.Kind == ViewKind.Playlist && !MyPlaylists.Exists(_key.Arg)) Navigate(new ViewKey(ViewKind.AllSongs), push: false);
            else Rebuild(keepScroll: true);
        };
        Rebuild();
    }

    public ViewKey CurrentView => _key;
    public void ShowView(ViewKey key) => Navigate(key);

    protected override void OnShown(EventArgs e) { base.OnShown(e); FocusList(); }
    protected override void OnActivated(EventArgs e) { base.OnActivated(e); if (!_search.Focused) _sink.Focus(); }

    void FocusList() { _treeFocused = false; _sink.Focus(); Invalidate(); }

    void Flash(string text)
    {
        _flash = text;
        _flashTimer.Stop(); _flashTimer.Start();
        Invalidate(_status);
    }

    // ---------------------------------------------------------------- data

    void LoadSort()
    {
        _sort = SortBy.Default; _desc = false;
        if (_key.Kind is ViewKind.Queue or ViewKind.Playlist) return;   // their own order
        var groups = _key.Kind is ViewKind.Albums or ViewKind.Artists or ViewKind.Genres or ViewKind.Years;
        if (App.S.LibSort.GetValueOrDefault(SetOf(_key.Kind, groups)) is { } v)
        {
            var p = v.Split(' ');
            if (Enum.TryParse<SortBy>(p[0], out var sb)) _sort = sb;
            _desc = p.Length > 1 && p[1] == "desc";
        }
    }

    void SaveSort()
    {
        if (_key.Kind is ViewKind.Queue or ViewKind.Playlist) return;
        App.S.LibSort[ColSet] = _sort + (_desc ? " desc" : "");
    }

    IReadOnlyList<Track> ListFor(ViewKey key) => key.Kind switch
    {
        ViewKind.Queue => App.QueueTracks(),
        ViewKind.Playlist => MyPlaylists.Tracks(key.Arg, App.Library),
        _ when IsYt(key.Kind) => _yt.TryGetValue(key, out var found) ? found : Array.Empty<Track>(),
        _ => Array.Empty<Track>(),
    };

    // ---------------------------------------------------------------- YouTube Music

    static bool IsYt(ViewKind k) => k is ViewKind.YtSearch or ViewKind.YtDiscover or ViewKind.YtLiked or ViewKind.YtPlaylist;

    readonly Dictionary<ViewKey, List<Track>> _yt = new();         // lists got, by view
    readonly HashSet<ViewKey> _ytBusy = new();
    readonly Dictionary<ViewKey, string> _ytError = new();
    string _ytLast = "";

    /// <summary>Gets a YouTube Music list (once; again with <paramref name="refresh"/>) and shows it when it comes.</summary>
    void YtLoad(ViewKey key, bool refresh = false)
    {
        if (key.Kind == ViewKind.YtSearch && key.Arg.Length == 0) return;
        if (_ytBusy.Contains(key) || !refresh && _yt.ContainsKey(key)) return;
        _ytBusy.Add(key);
        _ytError.Remove(key);
        Invalidate();
        var ct = CancellationToken.None;
        Task<List<Track>> task = key.Kind switch
        {
            ViewKind.YtSearch => YtMusic.SearchSongs(key.Arg, ct),
            ViewKind.YtDiscover => YtMusic.Discover(ct),
            ViewKind.YtLiked => YtMusic.Liked(ct),
            _ => YtMusic.Playlist(key.Arg, ct),
        };
        task.ContinueWith(t =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                _ytBusy.Remove(key);
                if (t.IsFaulted) _ytError[key] = t.Exception!.GetBaseException().Message;
                else _yt[key] = t.Result;
                if (_key == key) Rebuild(keepScroll: refresh); else Invalidate();
            });
        }, TaskScheduler.Default);
    }

    /// <summary>Searches YouTube Music for songs and shows them (searched once per words).</summary>
    void YtSearch(string q)
    {
        _ytLast = q;
        var key = new ViewKey(ViewKind.YtSearch, q);
        if (_key != key) Navigate(key); else Rebuild(keepScroll: true);
    }

    /// <summary>For --render: shows Discover got elsewhere.</summary>
    public void ShowYtDiscover(List<Track> found)
    {
        _yt[new ViewKey(ViewKind.YtDiscover)] = found;
        Navigate(new ViewKey(ViewKind.YtDiscover));
    }

    /// <summary>For --render: shows search results got elsewhere.</summary>
    public void ShowYtResults(string q, List<Track> found)
    {
        _yt[new ViewKey(ViewKind.YtSearch, q)] = found;
        _search.Text = q; _searchTimer.Stop();
        YtSearch(q);
    }

    /// <summary>"Search YouTube Music" in the tree: the last search, and the search box ready for words.</summary>
    void OpenYtSearch()
    {
        YtSearch(_ytLast);
        if (_search.Text != _ytLast) { _search.Text = _ytLast; _searchTimer.Stop(); }
        _search.Focus();
        _search.SelectAll();
    }

    static List<(string id, string name)> YtPlaylists(Settings s) =>
        s.YtPlaylists.Select(x => x.Split('\t', 2)).Where(x => x.Length == 2).Select(x => (x[0], x[1])).ToList();

    /// <summary>Your playlists from YouTube Music, for the tree (kept in the settings for the next start).</summary>
    void YtRefreshPlaylists()
    {
        if (!YtAccount.SignedIn) return;
        YtMusic.Playlists(CancellationToken.None).ContinueWith(t =>
        {
            if (IsDisposed || t.IsFaulted) return;
            BeginInvoke(() =>
            {
                App.S.YtPlaylists = t.Result.Select(p => p.id + "\t" + p.name).ToList();
                BuildSide();
                Invalidate();
            });
        }, TaskScheduler.Default);
    }

    /// <summary>At start, signed in: your playlists' names may have changed on YouTube Music.</summary>
    public void YtStartup() => YtRefreshPlaylists();

    void YtSignIn()
    {
        using var w = new YtSignInWindow(App, App.S.YtForget);
        if (w.ShowDialog(this) != DialogResult.OK) return;
        Flash(YtAccount.Name.Length > 0 ? $"Signed in to YouTube Music as {YtAccount.Name}" : "Signed in to YouTube Music");
        _yt.Remove(new ViewKey(ViewKind.YtDiscover));   // picked for you now
        YtRefreshPlaylists();
        Navigate(new ViewKey(ViewKind.YtLiked));
    }

    void YtSignOut()
    {
        var who = YtAccount.Name.Length > 0 ? $" ({YtAccount.Name})" : "";
        if (MessageBox.Show(this, $"Sign out of YouTube Music{who}?\n\nRinamp forgets this Google sign-in; you can sign in again from the library.",
                "Sign out", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        YtAccount.SignOut();
        App.S.YtForget = true;
        App.S.YtPlaylists.Clear();
        foreach (var k in _yt.Keys.Where(k => k.Kind is ViewKind.YtLiked or ViewKind.YtPlaylist or ViewKind.YtDiscover).ToList()) _yt.Remove(k);
        if (_key.Kind is ViewKind.YtLiked or ViewKind.YtPlaylist) Navigate(new ViewKey(ViewKind.YtDiscover), push: false);
        else { BuildSide(); Invalidate(); }
        Flash("Signed out of YouTube Music");
    }

    public void Rebuild(bool keepScroll = false)
    {
        _tree ??= FolderTree.Build(App.S.LibraryFolders, App.Library.Tracks);
        _view = LibraryViews.Build(App.Library, _key, ListFor(_key), _sort, _desc);
        if (_key.Kind == ViewKind.YtPlaylist && YtPlaylists(App.S).FirstOrDefault(p => p.id == _key.Arg).name is { } plName) _view.Title = plName;
        if (!keepScroll) { _top = 0; _sel.Clear(); _focus = _anchor = -1; }
        else
        {
            _sel.RemoveWhere(i => i >= _view.Count);
            if (_focus >= _view.Count) _focus = _view.Count - 1;
        }
        BuildSide();
        ClampScroll();
        Invalidate();
    }

    void BuildSide()
    {
        var lib = App.Library;
        var s = App.S;
        var list = new List<TItem>
        {
            new(TK.Item, $"Now playing ({App.Pl.Count:N0})", 0, new ViewKey(ViewKind.Queue)),
        };

        // Local music
        list.Add(new TItem(TK.Root, "Local music", 0, Root: "lf"));
        if (!s.LibFolded.Contains("lf"))
        {
            int favs = lib.Tracks.Count(t => t.Rating > 0);
            list.Add(new TItem(TK.Group, $"My music ({lib.Tracks.Count:N0})", 1));
            list.Add(new TItem(TK.Item, "All songs", 1, new ViewKey(ViewKind.AllSongs)));
            list.Add(new TItem(TK.Item, "Albums", 1, new ViewKey(ViewKind.Albums)));
            list.Add(new TItem(TK.Item, "Artists", 1, new ViewKey(ViewKind.Artists)));
            list.Add(new TItem(TK.Item, "Genres", 1, new ViewKey(ViewKind.Genres)));
            list.Add(new TItem(TK.Item, "Years", 1, new ViewKey(ViewKind.Years)));
            list.Add(new TItem(TK.Item, favs > 0 ? $"Favorites ({favs:N0})" : "Favorites", 1, new ViewKey(ViewKind.Favorites)));
            list.Add(new TItem(TK.Item, "Recently added", 1, new ViewKey(ViewKind.RecentlyAdded)));
            list.Add(new TItem(TK.Item, "Recently played", 1, new ViewKey(ViewKind.RecentlyPlayed)));
            list.Add(new TItem(TK.Item, "Most played", 1, new ViewKey(ViewKind.MostPlayed)));

            var pls = MyPlaylists.Names();
            list.Add(new TItem(TK.Group, pls.Count > 0 ? $"My playlists ({pls.Count})" : "My playlists", 1));
            foreach (var p in pls) list.Add(new TItem(TK.Item, p, 1, new ViewKey(ViewKind.Playlist, p), Playlist: p));
            list.Add(new TItem(TK.Action, "+ New playlist...", 1, Action: "newpl"));

            list.Add(new TItem(TK.Group, s.LibraryFolders.Count > 0 ? $"Folders ({s.LibraryFolders.Count})" : "Folders", 1));
            if (_tree is { Roots.Count: > 0 })
            {
                void Add(FolderTree.Node n, int level)
                {
                    list.Add(new TItem(TK.Item, $"{n.Name} ({n.Count:N0})", level, new ViewKey(ViewKind.Folder, n.Path), Node: n));
                    if (s.LibExpanded.Contains(n.Path, StringComparer.OrdinalIgnoreCase))
                        foreach (var c in n.Children) Add(c, level + 1);
                }
                foreach (var r in _tree.Roots) Add(r, 1);
            }
            else list.Add(new TItem(TK.Action, "No folders yet — click Add folder", 1, Action: "addfolder"));
        }

        // YouTube Music comes with a later stage: its items are there, grey, as in the fork's combined tree
        list.Add(new TItem(TK.Root, "YouTube Music", 0, Root: "ytm", Other: true));
        if (!s.LibFolded.Contains("ytm"))
        {
            list.Add(new TItem(TK.Group, "Find music", 1));
            list.Add(new TItem(TK.Item, "Search YouTube Music", 1, new ViewKey(ViewKind.YtSearch, _ytLast), Other: true));
            list.Add(new TItem(TK.Item, "Discover new music", 1, new ViewKey(ViewKind.YtDiscover), Other: true));
            if (YtAccount.SignedIn)
            {
                list.Add(new TItem(TK.Group, "Your library", 1));
                list.Add(new TItem(TK.Item, "Liked music", 1, new ViewKey(ViewKind.YtLiked), Other: true));
                var pls = YtPlaylists(s);
                if (pls.Count > 0)
                {
                    list.Add(new TItem(TK.Group, $"Playlists ({pls.Count})", 1));
                    foreach (var (id, name) in pls) list.Add(new TItem(TK.Item, name, 1, new ViewKey(ViewKind.YtPlaylist, id), Other: true));
                }
                list.Add(new TItem(TK.Action, YtAccount.Name.Length > 0 ? $"Sign out ({YtAccount.Name})" : "Sign out", 1, Action: "ytout", Other: true));
            }
            else
            {
                list.Add(new TItem(TK.Group, "Your library", 1));
                list.Add(new TItem(TK.Action, "Sign in to YouTube Music", 1, Action: "ytin", Other: true));
            }
        }
        _side = list;
    }

    void Navigate(ViewKey key, bool push = true)
    {
        if (key == _key && _view != null) { Rebuild(keepScroll: true); return; }
        if (push) _back.Push(_key);
        _key = key;
        LoadSort();
        if (key.Kind is not (ViewKind.Search or ViewKind.YtSearch) && _search.Text.Length > 0) { _search.Text = ""; _searchTimer.Stop(); }
        bool yt = key.Kind == ViewKind.YtSearch;
        _search.PlaceholderText = yt ? "Search YouTube Music (Enter)" : "Search (? for commands)";
        _searchTimer.Interval = yt ? 700 : 300;
        if (IsYt(key.Kind)) YtLoad(key);
        if (key.Kind is not (ViewKind.Search or ViewKind.YtSearch)) { App.S.LibView = key.Kind.ToString(); App.S.LibViewArg = key.Arg; }
        Rebuild();
        EnsureSideVisible();
    }

    void EnsureSideVisible()
    {
        int i = _side.FindIndex(t => t.Key is { } k && k == _key);
        if (i < 0) return;
        if (i < _sideTop) _sideTop = i;
        else if (i >= _sideTop + SideVisible) _sideTop = i - SideVisible + 1;
        ClampScroll();
    }

    void GoBack()
    {
        if (_back.Count == 0) return;
        Navigate(_back.Pop(), push: false);
    }

    void DoSearch()
    {
        var text = _search.Text.Trim();
        if (_key.Kind == ViewKind.YtSearch) { if (text.Length > 0) YtSearch(text); return; }
        if (text == "?") { ShowSearchHelp(); return; }
        if (text.Length == 0)
        {
            if (_key.Kind == ViewKind.Search) GoBack();
            return;
        }
        if (_key.Kind == ViewKind.Search) { _key = new ViewKey(ViewKind.Search, text); Rebuild(); }
        else Navigate(new ViewKey(ViewKind.Search, text));
    }

    void ShowSearchHelp() =>
        MessageBox.Show(this, SearchCommands.Help, "Search commands", MessageBoxButtons.OK, MessageBoxIcon.Information);

    bool IsSongList => _view?.Songs != null;
    bool IsLibraryList => IsSongList && _key.Kind is not (ViewKind.Queue or ViewKind.Playlist) && !IsYt(_key.Kind);

    List<int> SelRows() => _sel.OrderBy(i => i).ToList();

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

    List<Track> Selected() => TracksOf(_sel.Count > 0 ? _sel : _focus >= 0 ? new[] { _focus } : Array.Empty<int>());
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
        if (_view.Songs != null && _sel.Count <= 1) { OpenRow(_sel.Count == 1 ? _sel.First() : Math.Max(0, _focus)); return; }
        var list = SelectedOrAll();
        if (list.Count > 0) App.PlayTracks(list, 0);
    }

    /// <summary>Delete: out of the queue or playlist that is open, else out of the library (the files stay).</summary>
    void RemoveSelected()
    {
        if (_view == null || _sel.Count == 0 && _focus < 0) return;
        var rows = _sel.Count > 0 ? SelRows() : new List<int> { _focus };
        int first = rows.Min();
        switch (_key.Kind)
        {
            case ViewKind.Queue:
                App.RemoveFromQueue(rows);
                break;
            case ViewKind.Playlist:
                MyPlaylists.RemoveAt(_key.Arg, rows);
                break;
            default:
                if (!IsLibraryList) return;
                var t = TracksOf(rows);
                App.RemoveFromLibrary(t);
                Flash(t.Count == 1 ? "Removed from the library (file kept)" : $"{t.Count:N0} removed from the library (files kept)");
                break;
        }
        _sel.Clear();
        if (_view != null && _view.Count > 0)
        {
            _focus = _anchor = Math.Min(first, _view.Count - 1);
            _sel.Add(_focus);
            EnsureVisible(_focus);
        }
        Invalidate();
    }

    string NumText(Track t, int i)
    {
        bool playing = _key.Kind == ViewKind.Queue ? i == App.Pl.Current
            : App.Pl.CurrentItem?.Path is { } p && string.Equals(t.Path, p, StringComparison.OrdinalIgnoreCase);
        string num = _key.Kind == ViewKind.Album && t.TrackNo > 0 ? t.TrackNo.ToString() : (i + 1).ToString();
        return playing ? "▶ " + num : num;
    }

    // ---------------------------------------------------------------- layout

    void EnsureFonts()
    {
        if (_font != null && _fontScale == S) return;
        foreach (var f in new[] { _font, _bold, _small, _smallBold, _big, _titleFont, _mono }) f?.Dispose();
        _font = new Font("Arial", 12f * S, GraphicsUnit.Pixel);
        _bold = new Font("Arial", 12f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _small = new Font("Arial", 11f * S, GraphicsUnit.Pixel);
        _smallBold = new Font("Arial", 11f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _big = new Font("Arial", 14f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _titleFont = new Font("Arial", 8.5f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _mono = new Font("Consolas", 12f * S, GraphicsUnit.Pixel);
        _search.Font = _mono;
        _fontScale = S;
    }

    int RowH => 18 * S;
    int VisibleRows => Math.Max(1, _gridRows.Height / RowH);
    int SideVisible => Math.Max(1, (_sideList.Height - 6 * S) / RowH);

    void DoLayout()
    {
        EnsureFonts();
        int u = S, pad = 4 * u, btnH = 20 * u;
        _buttons.Clear();
        var c = _content = new Rectangle(FrameL * u, FrameT * u, ClientSize.Width - (FrameL + FrameR) * u, ClientSize.Height - (FrameT + FrameB) * u);
        int inner = c.Width - 2 * pad;
        int split = Math.Clamp(App.S.LibSplit * u, 130 * u, Math.Max(130 * u, inner - 240 * u));

        // the sidebar: its header (title, rescan, Add folder / Open file(s), Sort) and the tree
        _treeCol = new Rectangle(c.X + pad, c.Y + pad, split, c.Height - 2 * pad);
        int hh = 5 * u + 16 * u + 5 * u + 20 * u + 4 * u + 20 * u + 6 * u;
        _treeHead = new Rectangle(_treeCol.X, _treeCol.Y, _treeCol.Width, hh);
        int bx = _treeHead.X + 5 * u, bw = _treeHead.Width - 10 * u;
        _buttons.Add((new Rectangle(_treeHead.Right - 5 * u - 24 * u, _treeHead.Y + 4 * u, 24 * u, 18 * u), "rescan", "⟳"));
        int chipY = _treeHead.Y + 5 * u + 16 * u + 5 * u;
        int half = (bw - 4 * u) / 2;
        _buttons.Add((new Rectangle(bx, chipY, half, 20 * u), "addfolder", "Add folder"));
        _buttons.Add((new Rectangle(bx + half + 4 * u, chipY, bw - half - 4 * u, 20 * u), "openfiles", "Open file(s)"));
        _buttons.Add((new Rectangle(bx, chipY + 24 * u, bw, 20 * u), "sort", "Sort"));
        int ty = _treeHead.Bottom + pad;
        _sideList = new Rectangle(_treeCol.X, ty, _treeCol.Width - 12 * u, _treeCol.Bottom - ty);
        _sideScroll = new Rectangle(_sideList.Right, _sideList.Y, 12 * u, _sideList.Height);
        _split = new Rectangle(_treeCol.Right, c.Y + pad, pad, c.Height - 2 * pad);

        // the right pane
        int rx = _treeCol.Right + pad, rw = c.Right - pad - rx;
        _buttons.Add((new Rectangle(rx, c.Y + pad, 26 * u, 22 * u), "back", "◀"));
        _buttons.Add((new Rectangle(c.Right - pad - 22 * u, c.Y + pad, 22 * u, 22 * u), "help", "?"));
        _searchRect = new Rectangle(rx + 30 * u, c.Y + pad, rw - 56 * u, 22 * u);
        int th = _search.PreferredHeight;
        _search.Bounds = new Rectangle(_searchRect.X + 6 * u, _searchRect.Y + (_searchRect.Height - th) / 2, _searchRect.Width - 12 * u, th);
        _titleRect = new Rectangle(rx, _searchRect.Bottom + pad, rw - 100 * u, 32 * u);
        _buttons.Add((new Rectangle(c.Right - pad - 96 * u, _titleRect.Y + 6 * u, 96 * u, 20 * u), "np", "Now Playing"));

        int by = c.Bottom - pad - btnH;
        _buttons.Add((new Rectangle(rx, by, 54 * u, btnH), "play", "Play"));
        _buttons.Add((new Rectangle(rx + 58 * u, by, 70 * u, btnH), "enqueue", "Enqueue"));
        _buttons.Add((new Rectangle(rx + 132 * u, by, 64 * u, btnH), "more", "More ▾"));
        _status = new Rectangle(rx + 200 * u, by, rw - 200 * u, btnH);

        _grid = new Rectangle(rx, _titleRect.Bottom + pad, rw, by - pad - (_titleRect.Bottom + pad));
        _gridHeader = new Rectangle(_grid.X + 1, _grid.Y + 1, _grid.Width - 2 - 12 * u, 18 * u);
        _gridRows = new Rectangle(_grid.X + 1, _gridHeader.Bottom, _grid.Width - 2 - 12 * u, _grid.Bottom - 1 - _gridHeader.Bottom);
        _gridScroll = new Rectangle(_gridRows.Right, _grid.Y + 1, 12 * u, _grid.Height - 2);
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

    /// <summary>Screen x and width of each visible column; the last one takes the space left.</summary>
    List<(ColDef def, int x, int w)> ColumnX()
    {
        var cols = Cols();
        var res = new List<(ColDef, int, int)>(cols.Count);
        int x = _gridRows.X;
        // when they don't fit, the wide columns shrink together (narrow ones such as # and Time keep
        // their width), so none is pushed out of sight
        const int Narrow = 64;
        long fixedW = cols.Where(c => c.w <= Narrow).Sum(c => (long)c.w * S);
        long wide = cols.Where(c => c.w > Narrow).Sum(c => (long)c.w * S);
        double f = fixedW + wide > _gridRows.Width && wide > 0 ? Math.Max(0.1, (_gridRows.Width - fixedW) / (double)wide) : 1;
        for (int i = 0; i < cols.Count; i++)
        {
            int w = cols[i].w <= Narrow ? cols[i].w * S : Math.Max(24 * S, (int)(cols[i].w * S * f));
            if (i == cols.Count - 1) w = Math.Max(w, _gridRows.Right - x);
            res.Add((cols[i].def, x, w));
            x += w;
        }
        return res;
    }

    // ---------------------------------------------------------------- drawing

    const string TitleText = "LIBRARY";

    int TitleWidthL()
    {
        EnsureFonts();
        return (int)Math.Ceiling(TextRenderer.MeasureText(TitleText, _titleFont).Width / (double)S) + 6;
    }

    protected override void Render(Graphics g) => DrawGenFrame(g, TitleWidthL(), _closePressed);

    const TextFormatFlags Flags = TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
    const TextFormatFlags ArrowFlags = TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;

    /// <summary>
    /// A button as Soranix draws it with a skin: flat, in the list header's colour, a divider-coloured
    /// border; lighter while pressed. Text that can't be read on it switches to one that can.
    /// </summary>
    void DrawButton(Graphics g, Rectangle r, string text, bool pressed, Font? font = null)
    {
        var c = App.Skin.Gen;
        using (var b = new SolidBrush(pressed ? Lighter(c.HeadBg, 1.3) : c.HeadBg)) g.FillRectangle(b, r);
        using (var p = new Pen(c.Divider)) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
        var tr = pressed ? new Rectangle(r.X + 1, r.Y + 1, r.Width, r.Height) : r;
        TextRenderer.DrawText(g, text, font ?? _smallBold, tr, ButtonText(c), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    /// <summary>Soranix's rule: the skin's button text, unless it can't be read on the header colour.</summary>
    static Color ButtonText(GenColors c)
    {
        if (Contrast(c.ButtonText, c.HeadBg) >= 3) return c.ButtonText;
        foreach (var t in new[] { c.HeadText, Color.White, Color.Black })
            if (Contrast(t, c.HeadBg) >= 4.5) return t;
        return c.HeadText;
    }

    static double Contrast(Color a, Color b)
    {
        static double Lum(Color c)
        {
            static double Ch(int v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }
        double x = Lum(a), y = Lum(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    static Color Lighter(Color c, double f) =>
        Color.FromArgb(Math.Min(255, (int)(c.R * f) + 8), Math.Min(255, (int)(c.G * f) + 8), Math.Min(255, (int)(c.B * f) + 8));

    void DrawScroll(Graphics g, Rectangle r, int top, int visible, int count)
    {
        var c = App.Skin.Gen;
        using var bg = new SolidBrush(c.ScrollBg);
        g.FillRectangle(bg, r);
        if (count <= visible) return;
        int h = Math.Max(16 * S, r.Height * visible / count);
        int y = r.Y + (int)((long)(r.Height - h) * top / Math.Max(1, count - visible));
        var thumb = new Rectangle(r.X + 1 * S, y, r.Width - 2 * S, h);
        // skins that draw their thumb from pictures give it the track's colour: then it is drawn like a button
        bool plain = Contrast(c.ScrollFg, c.ScrollBg) < 1.4;
        using (var fg = new SolidBrush(plain ? c.HeadBg : c.ScrollFg)) g.FillRectangle(fg, thumb);
        if (plain) using (var p = new Pen(c.Divider)) g.DrawRectangle(p, thumb.X, thumb.Y, thumb.Width - 1, thumb.Height - 1);
    }

    string SortLabel() => (_key.Kind is ViewKind.Queue or ViewKind.Playlist ? "List order"
        : _key.Kind == ViewKind.YtSearch && _sort == SortBy.Default ? "Best match"
        : IsYt(_key.Kind) && _sort == SortBy.Default ? "List order" : _sort switch
    {
        SortBy.Default => "Artist & album",
        SortBy.Number => "Track number",
        SortBy.AlbumArtist => "Album artist",
        SortBy.LastPlayed => "Last played",
        SortBy.Added => "Recently added",
        SortBy.Plays => "Most played",
        SortBy.File => "File name",
        var x => x.ToString(),
    } + (_desc ? " ↓" : ""));

    protected override void RenderOverlay(Graphics g, int s)
    {
        if (_view == null) return;
        EnsureFonts();
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        TextRenderer.DrawText(g, TitleText, _titleFont, new Rectangle(0, 0, ClientSize.Width, FrameT * s), App.Skin.Gen.WinText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        using var black = new SolidBrush(Black);
        using var selBg = new SolidBrush(SelBg);
        using var hover = new SolidBrush(TreeHover);

        // ---- sidebar header
        g.FillRectangle(black, _treeHead);
        TextRenderer.DrawText(g, "Local player", _bold, new Rectangle(_treeHead.X + 5 * s, _treeHead.Y + 5 * s, _treeHead.Width - 40 * s, 16 * s), Green, Flags);

        // ---- tree
        g.FillRectangle(black, _sideList.X, _sideList.Y, _sideList.Width + _sideScroll.Width, _sideList.Height);
        var clip = g.Clip;
        g.SetClip(_sideList);
        int y0 = _sideList.Y + 3 * s;
        for (int r = 0; r < SideVisible + 1; r++)
        {
            int i = _sideTop + r;
            if (i >= _side.Count) break;
            var it = _side[i];
            var row = new Rectangle(_sideList.X, y0 + r * RowH, _sideList.Width, RowH);
            bool sel = it.Key is { } k && k == _key;
            int x = row.X + (6 + it.Level * 12) * s;
            switch (it.Kind)
            {
                case TK.Root:
                {
                    using (var line = new Pen(RootLine)) g.DrawLine(line, row.X, row.Bottom - 1, row.Right, row.Bottom - 1);
                    bool open = !App.S.LibFolded.Contains(it.Root!);
                    TextRenderer.DrawText(g, open ? "▾" : "▸", _bold, new Rectangle(row.X + 4 * s, row.Y, 14 * s, row.Height), Red, ArrowFlags);
                    // the open service is white, the other grey
                    TextRenderer.DrawText(g, it.Text, _bold, new Rectangle(row.X + 18 * s, row.Y, row.Width - 20 * s, row.Height), it.Other ? Grey : Color.White, Flags);
                    break;
                }
                case TK.Group:
                    TextRenderer.DrawText(g, it.Text, _bold, new Rectangle(x, row.Y, row.Right - x - 2 * s, row.Height), Green, Flags);
                    break;
                default:
                {
                    if (sel) g.FillRectangle(selBg, row);
                    else if (i == _sideHover) g.FillRectangle(hover, row);
                    var col = sel ? Color.White : it.Kind == TK.Action && !it.Other ? Dim : i == _sideHover ? GreyHover : it.Other ? Dim : Grey;
                    if (it.Node is { } n)
                    {
                        bool open = App.S.LibExpanded.Contains(n.Path, StringComparer.OrdinalIgnoreCase);
                        if (n.Children.Count > 0)
                            TextRenderer.DrawText(g, open ? "▾" : "▸", _font, new Rectangle(x - 3 * s, row.Y, 14 * s, row.Height), sel ? Color.White : Dim, ArrowFlags);
                        x += 12 * s;
                    }
                    TextRenderer.DrawText(g, it.Text, _font, new Rectangle(x, row.Y, row.Right - x - 4 * s, row.Height), col, Flags);
                    break;
                }
            }
        }
        g.Clip = clip;
        DrawScroll(g, _sideScroll, _sideTop, SideVisible, _side.Count);
        if (_treeFocused && _sink.Focused)
            using (var p = new Pen(C("#33ff33")) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot })
                g.DrawRectangle(p, _sideList.X, _sideList.Y, _sideList.Width + _sideScroll.Width - 1, _sideList.Height - 1);

        // ---- search bar and view title
        g.FillRectangle(black, _searchRect);
        using (var p = new Pen(_search.Focused ? C("#00aa00") : C("#333333"))) g.DrawRectangle(p, _searchRect.X, _searchRect.Y, _searchRect.Width - 1, _searchRect.Height - 1);
        TextRenderer.DrawText(g, _view.Title, _big, new Rectangle(_titleRect.X, _titleRect.Y, _titleRect.Width, 18 * s), HeadText, Flags);
        TextRenderer.DrawText(g, _view.Subtitle, _small, new Rectangle(_titleRect.X, _titleRect.Y + 18 * s, _titleRect.Width, 14 * s), SubText, Flags);

        // ---- the list
        g.FillRectangle(black, _grid);
        var cols = ColumnX();
        var gen = App.Skin.Gen;
        using (var hb = new SolidBrush(gen.HeadBg)) g.FillRectangle(hb, _gridHeader);
        g.SetClip(new Rectangle(_gridHeader.X, _gridHeader.Y, _gridHeader.Width, _grid.Bottom - _gridHeader.Y));
        bool ownOrder = _key.Kind is ViewKind.Queue or ViewKind.Playlist;
        using (var line = new Pen(gen.Divider))
        {
            foreach (var (def, x, w) in cols)
            {
                var hr = new Rectangle(x, _gridHeader.Y, w, _gridHeader.Height);
                bool sorted = !ownOrder && _sort != SortBy.Default && _sort == def.Sort;
                var head = def.Head + (sorted ? (_desc ? " ▾" : " ▴") : "");
                TextRenderer.DrawText(g, head, _smallBold, Inset(hr, 5 * s), gen.HeadText, Flags | (def.Right ? TextFormatFlags.Right : 0));
                g.DrawLine(line, hr.Right - 1, hr.Y, hr.Right - 1, hr.Bottom - 1);
            }
            g.DrawLine(line, _gridHeader.X, _gridHeader.Bottom - 1, _gridHeader.Right, _gridHeader.Bottom - 1);
        }

        var current = App.Pl.CurrentItem?.Path;
        g.SetClip(_gridRows);
        for (int r = 0; r < VisibleRows + 1; r++)
        {
            int i = _top + r;
            if (i >= _view.Count) break;
            var row = new Rectangle(_gridRows.X, _gridRows.Y + r * RowH, _gridRows.Width, RowH);
            if (row.Y >= _gridRows.Bottom) break;
            bool sel = _sel.Contains(i);
            if (sel) g.FillRectangle(selBg, row);
            bool playing = false;
            Track? t = null;
            GroupRow? gr = null;
            if (_view.Songs is { } songs)
            {
                t = songs[i];
                playing = _key.Kind == ViewKind.Queue ? i == App.Pl.Current : current != null && string.Equals(t.Path, current, StringComparison.OrdinalIgnoreCase);
            }
            else gr = _view.Groups![i];
            var color = sel || playing ? Color.White : Green;
            foreach (var (def, x, w) in cols)
            {
                var text = t != null ? def.Song?.Invoke(this, t, i) ?? "" : def.Group?.Invoke(gr!) ?? "";
                TextRenderer.DrawText(g, text, _font, Inset(new Rectangle(x, row.Y, w, row.Height), 5 * s), color, Flags | (def.Right ? TextFormatFlags.Right : 0));
            }
            if (i == _focus && _sink.Focused && !_treeFocused)
                using (var pen = new Pen(color) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot })
                    g.DrawRectangle(pen, row.X, row.Y, row.Width - 1, row.Height - 1);
        }
        if (_view.Count == 0)
        {
            string msg = App.S.LibraryFolders.Count == 0 && IsLibraryList ? "Add a music folder to see your songs here."
                : App.Library.Scanning && IsLibraryList ? "Looking for your music..."
                : IsYt(_key.Kind) ? (_ytBusy.Contains(_key) ? (_key.Kind == ViewKind.YtSearch ? "Searching YouTube Music..." : "Getting it from YouTube Music...")
                    : _ytError.TryGetValue(_key, out var err) ? "Could not reach YouTube Music: " + err + "  (F5 tries again)"
                    : _key.Kind == ViewKind.YtSearch && _key.Arg.Length == 0 ? "Type what to look for in the search box above and press Enter."
                    : _key.Kind == ViewKind.YtSearch ? "Nothing found on YouTube Music."
                    : "Nothing here yet.")
                : _key.Kind == ViewKind.Playlist ? "This playlist is empty: right-click songs → Add to My playlists."
                : _key.Kind == ViewKind.Favorites ? "No favorites yet: right-click songs → Add to Favorites."
                : "Nothing here.";
            TextRenderer.DrawText(g, msg, _font, Inset(new Rectangle(_gridRows.X, _gridRows.Y + 6 * s, _gridRows.Width, RowH * 2), 10 * s), SubText, Flags);
        }

        // a column being moved: where it will go
        if (_drag == Drag.ColMove && _dragCol < cols.Count)
        {
            g.SetClip(new Rectangle(_gridHeader.X, _gridHeader.Y, _gridHeader.Width, _grid.Bottom - _gridHeader.Y));
            int ix = _dragColTarget >= cols.Count ? cols[^1].x + cols[^1].w - 2 * s : cols[_dragColTarget].x;
            using var p = new Pen(C("#33ff33"), 2 * s);
            g.DrawLine(p, ix, _gridHeader.Y, ix, _gridHeader.Bottom + RowH);
            var hr = new Rectangle(_dragX - Math.Min(cols[_dragCol].w, 160 * s) / 2, _gridHeader.Y, Math.Min(cols[_dragCol].w, 160 * s), _gridHeader.Height);
            using var ghost = new SolidBrush(Color.FromArgb(200, Lighter(gen.HeadBg, 1.3)));
            g.FillRectangle(ghost, hr);
            TextRenderer.DrawText(g, cols[_dragCol].def.Head, _smallBold, Inset(hr, 5 * s), gen.HeadText, Flags);
        }
        g.Clip = clip;
        DrawScroll(g, _gridScroll, _top, VisibleRows, _view.Count);

        // ---- buttons
        foreach (var (r, id, text) in _buttons)
        {
            var label = id switch
            {
                "rescan" => App.Library.Scanning ? "■" : "⟳",
                "sort" => "Sort: " + SortLabel() + " ▾",
                _ => text,
            };
            DrawButton(g, r, label, _pressed == id, font: id is "rescan" or "back" ? _bold : null);
        }

        // ---- status: a message, scan progress, or the count
        var st = App.Library.LastStatus;
        string status = _flash
            ?? (App.Library.Scanning ? (st.Total > 0 ? $"{st.Phase}: {st.Done:N0} / {st.Total:N0}" : $"{st.Phase}: {st.Done:N0} files")
            : _sel.Count > 1 ? $"{_sel.Count:N0} of {_view.Count:N0} selected" : $"{_view.Count:N0} items");
        TextRenderer.DrawText(g, status, _small, _status, SubText, Flags | TextFormatFlags.Right);
    }

    static Rectangle Inset(Rectangle r, int dx) => new(r.X + dx, r.Y, Math.Max(0, r.Width - 2 * dx), r.Height);

    // ---------------------------------------------------------------- mouse

    Rectangle CloseRect => new(ClientSize.Width - 13 * S, 3 * S, 11 * S, 11 * S);
    Rectangle GripRect => new(ClientSize.Width - 14 * S, ClientSize.Height - 14 * S, 14 * S, 14 * S);

    int SideAt(Point p)
    {
        if (p.Y < _sideList.Y + 3 * S) return -1;
        int i = _sideTop + (p.Y - _sideList.Y - 3 * S) / RowH;
        return i < _side.Count ? i : -1;
    }

    int RowAt(Point p)
    {
        if (p.Y < _gridRows.Y) return -1;
        int i = _top + (p.Y - _gridRows.Y) / RowH;
        return i < (_view?.Count ?? 0) ? i : -1;
    }

    /// <summary>The column whose right edge is under x (for resizing), or -1.</summary>
    int ColEdgeAt(int x)
    {
        var cols = ColumnX();
        for (int i = 0; i < cols.Count - 1; i++)
            if (Math.Abs(cols[i].x + cols[i].w - x) <= 4 * S) return i;
        return -1;
    }

    int ColAt(int x)
    {
        var cols = ColumnX();
        for (int i = 0; i < cols.Count; i++) if (x >= cols[i].x && x < cols[i].x + cols[i].w) return i;
        return -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var p = e.Location;
        if (!_searchRect.Contains(p)) { _treeFocused = _sideList.Contains(p); _sink.Focus(); }

        if (e.Button == MouseButtons.Right)
        {
            if (_gridRows.Contains(p) && RowAt(p) is var ri && ri >= 0)
            {
                if (!_sel.Contains(ri)) { _sel.Clear(); _sel.Add(ri); _focus = _anchor = ri; Invalidate(); }
                ShowRowMenu(Cursor.Position);
            }
            else if (_gridHeader.Contains(p)) ShowColumnsMenu(Cursor.Position);
            else if (_sideList.Contains(p) && SideAt(p) is var si && si >= 0) ShowSideMenu(_side[si], Cursor.Position);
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
        if (GripRect.Contains(p)) { _drag = Drag.Resize; _dragStart = Cursor.Position; _resSize = new Size(LW, LH); return; }
        foreach (var (r, id, _) in _buttons)
            if (r.Contains(p)) { _pressed = id; Invalidate(r); return; }
        if (_split.Contains(p)) { _drag = Drag.Split; _dragStart = p; _dragColW = _treeCol.Width / S; return; }
        if (_gridScroll.Contains(p)) { _drag = Drag.GridScroll; ScrollGridTo(p.Y); return; }
        if (_sideScroll.Contains(p)) { _drag = Drag.SideScroll; ScrollSideTo(p.Y); return; }
        if (_sideList.Contains(p)) { ClickSide(p, e.Clicks >= 2); return; }
        if (_gridHeader.Contains(p))
        {
            int edge = ColEdgeAt(p.X);
            if (edge >= 0)
            {
                // from here on the widths are the ones shown
                var shown = ColumnX();
                SaveCols(shown.Select(c => (c.def, Math.Max(16, c.w / S))).ToList());
                _drag = Drag.ColResize; _dragCol = edge; _dragStart = p; _dragColW = shown[edge].w / S;
                return;
            }
            int c = ColAt(p.X);
            if (c >= 0) { _drag = Drag.ColPress; _dragCol = c; _dragStart = p; _dragX = p.X; _dragColTarget = c; }
            return;
        }
        if (_gridRows.Contains(p)) { ClickRow(RowAt(p), e.Clicks >= 2); return; }
        if (!_content.Contains(p)) BeginMove();   // the frame's edges move the window
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.Location;
        switch (_drag)
        {
            case Drag.Resize:
            {
                var c = Cursor.Position;
                int w = Math.Max(MinW, _resSize.Width + (c.X - _dragStart.X) / S);
                int h = Math.Max(MinH, _resSize.Height + (c.Y - _dragStart.Y) / S);
                if (w != LW || h != LH) { SetLogicalSize(w, h); App.S.LibW = w; App.S.LibH = h; }
                break;
            }
            case Drag.Split:
            {
                int v = Math.Max(130, _dragColW + (p.X - _dragStart.X) / S);
                if (v != App.S.LibSplit) { App.S.LibSplit = v; DoLayout(); Invalidate(); }
                break;
            }
            case Drag.GridScroll: ScrollGridTo(p.Y); break;
            case Drag.SideScroll: ScrollSideTo(p.Y); break;
            case Drag.ColResize:
            {
                var cols = Cols();
                int w = Math.Max(16, _dragColW + (p.X - _dragStart.X) / S);
                if (_dragCol < cols.Count && cols[_dragCol].w != w) { cols[_dragCol] = (cols[_dragCol].def, w); SaveCols(cols); Invalidate(); }
                break;
            }
            case Drag.ColPress:
                if (Math.Abs(p.X - _dragStart.X) <= 6 * S) break;
                _drag = Drag.ColMove;
                goto case Drag.ColMove;
            case Drag.ColMove:
            {
                _dragX = p.X;
                var cols = ColumnX();
                int t = cols.Count;
                for (int i = 0; i < cols.Count; i++) if (p.X < cols[i].x + cols[i].w / 2) { t = i; break; }
                _dragColTarget = t;
                Invalidate();
                break;
            }
        }

        // hover in the tree; the right cursor for each place
        int hov = _drag == Drag.None && _sideList.Contains(p) ? SideAt(p) : -1;
        if (hov >= 0 && _side[hov].Kind is TK.Group or TK.Root) hov = -1;
        if (hov != _sideHover) { _sideHover = hov; Invalidate(); }
        Cursor = _drag == Drag.Resize || GripRect.Contains(p) ? Cursors.SizeNWSE
            : _drag is Drag.Split or Drag.ColResize || _split.Contains(p) || (_gridHeader.Contains(p) && ColEdgeAt(p.X) >= 0) ? Cursors.VSplit
            : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_sideHover >= 0) { _sideHover = -1; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var drag = _drag;
        _drag = Drag.None;
        if (drag is Drag.Resize or Drag.Split or Drag.ColResize) App.SaveLayout();
        if (drag == Drag.ColPress) { ClickHeader(_dragCol); return; }
        if (drag == Drag.ColMove)
        {
            var cols = Cols();
            int to = _dragColTarget > _dragCol ? _dragColTarget - 1 : _dragColTarget;
            if (_dragCol < cols.Count && to != _dragCol)
            {
                var c = cols[_dragCol];
                cols.RemoveAt(_dragCol);
                cols.Insert(Math.Clamp(to, 0, cols.Count), c);
                SaveCols(cols);
                App.SaveLayout();
            }
            Invalidate();
            return;
        }
        if (drag != Drag.None) return;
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
            case "addfolder": App.AddLibraryFolderDialog(this); break;
            case "openfiles": App.OpenFilesDialog(replace: false); break;
            case "rescan":
                if (App.Library.Scanning) App.Library.CancelScan();
                else { Flash("Rescanning local music..."); App.RescanLibrary(); }
                break;
            case "sort": ShowSortMenu(PointToScreen(new Point(btn.X, btn.Bottom))); break;
            case "back": GoBack(); break;
            case "help": ShowSearchHelp(); break;
            case "np": App.ShowNowPlaying(); break;
            case "play": PlaySelection(); break;
            case "enqueue": Enqueue(SelectedOrAll()); break;
            case "more": ShowRowMenu(PointToScreen(new Point(btn.X, btn.Bottom)), more: true); break;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int d = -Math.Sign(e.Delta) * 3;
        if (_treeCol.Contains(e.Location)) _sideTop += d; else _top += d;
        ClampScroll();
        Invalidate();
    }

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

    void ToggleFold(string root)
    {
        if (!App.S.LibFolded.Remove(root)) App.S.LibFolded.Add(root);
        BuildSide(); ClampScroll(); Invalidate();
    }

    void ToggleExpand(string path)
    {
        var list = App.S.LibExpanded;
        int i = list.FindIndex(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) list.RemoveAt(i); else list.Add(path);
        BuildSide(); ClampScroll(); Invalidate();
    }

    void ClickSide(Point p, bool dbl)
    {
        int i = SideAt(p);
        if (i < 0) return;
        var it = _side[i];
        bool arrow = it.Node is { Children.Count: > 0 } && p.X < _sideList.X + (6 + it.Level * 12 + 11) * S;
        ActivateSide(i, dbl, arrow);
    }

    void ActivateSide(int i, bool dbl = false, bool arrowClick = false)
    {
        var it = _side[i];
        switch (it.Kind)
        {
            case TK.Root: ToggleFold(it.Root!); return;
            case TK.Group: return;
            case TK.Action:
                if (it.Action == "addfolder") App.AddLibraryFolderDialog(this);
                else if (it.Action == "newpl") App.NewPlaylistWith(Array.Empty<Track>(), this);
                else if (it.Action == "ytin") YtSignIn();
                else if (it.Action == "ytout") YtSignOut();
                return;
        }
        if (it.Node is { Children.Count: > 0 } n && (arrowClick || dbl))
        {
            ToggleExpand(n.Path);
            if (arrowClick) return;
        }
        if (it.Key is { Kind: ViewKind.YtSearch }) { OpenYtSearch(); return; }
        if (it.Key is { } k)
        {
            Navigate(k);
            if (dbl && k.Kind != ViewKind.Queue && _view?.Songs is { Count: > 0 } songs) App.PlayTracks(songs, 0);
        }
    }

    void ClickHeader(int col)
    {
        if (_key.Kind is ViewKind.Queue or ViewKind.Playlist) return;   // their own order
        var cols = Cols();
        if (col >= cols.Count) return;
        var def = cols[col].def;
        if (def.Sort == SortBy.Default && def.Id != "name") return;
        if (_sort == def.Sort) _desc = !_desc; else { _sort = def.Sort; _desc = false; }
        SaveSort();
        Rebuild();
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
        else if ((ModifierKeys & Keys.Control) == 0) { _sel.Clear(); _sel.Add(to); _anchor = to; }
        _focus = to;
        EnsureVisible(to);
        Invalidate();
    }

    void MoveSide(int delta)
    {
        int i = _side.FindIndex(t => t.Key is { } k && k == _key);
        int step = Math.Sign(delta);
        int j = i < 0 ? 0 : i;
        for (int n = Math.Abs(delta); n > 0;)
        {
            int next = j + step;
            if (next < 0 || next >= _side.Count) break;
            j = next;
            if (_side[j].Key != null) n--;
        }
        if (j != i && _side[j].Key is { } key) Navigate(key);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_search.Focused) { base.OnKeyDown(e); return; }
        bool handled = true;
        if (_treeFocused)
        {
            int i = _side.FindIndex(t => t.Key is { } k && k == _key);
            var node = i >= 0 ? _side[i].Node : null;
            bool open = node != null && App.S.LibExpanded.Contains(node.Path, StringComparer.OrdinalIgnoreCase);
            switch (e.KeyCode)
            {
                case Keys.Up: MoveSide(-1); break;
                case Keys.Down: MoveSide(1); break;
                case Keys.PageUp: MoveSide(-SideVisible); break;
                case Keys.PageDown: MoveSide(SideVisible); break;
                case Keys.Home when !e.Alt: MoveSide(-_side.Count); break;
                case Keys.End when !e.Alt: MoveSide(_side.Count); break;
                case Keys.Right when node is { Children.Count: > 0 } && !open: ToggleExpand(node.Path); break;
                case Keys.Left when node != null && open: ToggleExpand(node.Path); break;
                case Keys.Enter: _treeFocused = false; MoveFocus(Math.Max(0, _focus)); break;
                default: handled = false; break;
            }
        }
        else
        {
            int f = _focus < 0 ? 0 : _focus;
            switch (e.KeyCode)
            {
                case Keys.Up when !e.Alt: MoveFocus(_focus < 0 ? 0 : f - 1); break;
                case Keys.Down when !e.Alt: MoveFocus(_focus < 0 ? 0 : f + 1); break;
                case Keys.PageUp: MoveFocus(f - VisibleRows); break;
                case Keys.PageDown: MoveFocus(_focus < 0 ? VisibleRows - 1 : f + VisibleRows); break;
                case Keys.Home when !e.Alt: MoveFocus(0); break;
                case Keys.End when !e.Alt: MoveFocus(int.MaxValue); break;
                case Keys.Space when e.Control: if (_focus >= 0) { if (!_sel.Remove(_focus)) _sel.Add(_focus); Invalidate(); } break;
                case Keys.Enter: if (_sel.Count > 1) PlaySelection(); else OpenRow(f); break;
                case Keys.Back: GoBack(); break;
                case Keys.Delete: RemoveSelected(); break;
                case Keys.A when e.Control && !e.Alt:
                    for (int i = 0; i < (_view?.Count ?? 0); i++) _sel.Add(i);
                    if (_focus < 0 && _sel.Count > 0) _focus = _anchor = 0;
                    Invalidate();
                    break;
                case Keys.C when e.Control: CopyArtistTitle(Selected()); break;
                case Keys.Q when !e.Control && !e.Alt: AddToQueue(Selected()); break;
                case Keys.E when !e.Control && !e.Alt: Enqueue(Selected()); break;
                case Keys.M when !e.Control && !e.Alt: ShowMyPlaylistsMenu(); break;
                case Keys.T when !e.Control && !e.Alt: ShowSleepMenu(); break;
                case Keys.L when !e.Control && !e.Alt && !e.Shift && IsSongList: App.ToggleFavorite(Selected()); break;
                case Keys.A when e.Alt: GoArtist(Selected().FirstOrDefault()); break;
                case Keys.A when !e.Control && !e.Shift && IsSongList: GoAlbum(Selected().FirstOrDefault()); break;
                case Keys.F when e.Control: _search.Focus(); _search.SelectAll(); break;
                case Keys.F5: if (IsYt(_key.Kind)) YtLoad(_key, refresh: true); else App.RescanLibrary(); break;
                default: handled = false; break;
            }
        }
        if (handled) { e.Handled = true; e.SuppressKeyPress = true; return; }
        base.OnKeyDown(e);   // the player's keys (X, C, V, B...)
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        // Tab switches between the sidebar and the list instead of moving the focus to the search box
        if ((keyData & Keys.KeyCode) == Keys.Tab && _sink.Focused) { _treeFocused = !_treeFocused; Invalidate(); return true; }
        return base.ProcessDialogKey(keyData);
    }

    // ---------------------------------------------------------------- actions

    void Enqueue(List<Track> t)
    {
        if (t.Count == 0) return;
        App.Enqueue(t);
        Flash(t.Count == 1 ? "Added 1 song to the Rinamp playlist" : $"Added {t.Count:N0} songs to the Rinamp playlist");
    }

    void AddToQueue(List<Track> t)
    {
        if (t.Count == 0) return;
        App.AddToQueue(t);
        Flash(t.Count == 1 ? "1 song plays next" : $"{t.Count:N0} songs play next");
    }

    void CopyArtistTitle(List<Track> t)
    {
        if (t.Count == 0) return;
        App.CopyText(string.Join(Environment.NewLine, t.Select(x => x.Artist.Length > 0 ? $"{x.Artist} - {x.Title}" : x.Title)));
        Flash("Copied");
    }

    void GoAlbum(Track? t)
    {
        if (t == null) return;
        var a = LibraryViews.Albums(App.Library).Of(t);
        if (a != null) Navigate(new ViewKey(ViewKind.Album, a.Id));
    }

    void GoArtist(Track? t)
    {
        if (t == null) return;
        var who = t.Artist.Length > 0 ? t.Artist : t.GroupArtist;
        if (who.Length > 0) Navigate(new ViewKey(ViewKind.Artist, who));
    }

    static ToolStripMenuItem Mi(string text, Action click, string? keys = null, bool enabled = true, bool check = false)
    {
        var i = new ToolStripMenuItem(text, null, (_, _) => click()) { Enabled = enabled, Checked = check };
        if (keys != null) i.ShortcutKeyDisplayString = keys;
        return i;
    }

    static ToolStripMenuItem Sub(string text, string? keys, params ToolStripItem[] items)
    {
        var m = new ToolStripMenuItem(text);
        if (keys != null) m.ShortcutKeyDisplayString = keys;
        m.DropDownItems.AddRange(items);
        return m;
    }

    ToolStripItem[] MyPlaylistItems(List<Track> tracks)
    {
        var list = new List<ToolStripItem> { Mi("New playlist...", () => App.NewPlaylistWith(tracks, this)) };
        var names = MyPlaylists.Names();
        if (names.Count > 0) list.Add(new ToolStripSeparator());
        foreach (var n in names)
        {
            var name = n;
            list.Add(Mi(name, () =>
            {
                MyPlaylists.Add(name, tracks);
                Flash(tracks.Count == 1 ? $"Added 1 song to {name}" : $"Added {tracks.Count:N0} songs to {name}");
            }, enabled: tracks.Count > 0));
        }
        return list.ToArray();
    }

    void Show(ContextMenuStrip m, Point screen)
    {
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(screen);
    }

    Point MenuPoint()
    {
        int row = _focus >= _top && _focus < _top + VisibleRows ? _focus - _top : 0;
        return PointToScreen(new Point(_gridRows.X + 40 * S, _gridRows.Y + (row + 1) * RowH));
    }

    void ShowMyPlaylistsMenu()
    {
        var m = new ContextMenuStrip();
        m.Items.AddRange(MyPlaylistItems(Selected()));
        Show(m, MenuPoint());
    }

    void ShowSleepMenu()
    {
        var m = new ContextMenuStrip();
        m.Items.AddRange(App.SleepMenuItems());
        Show(m, MenuPoint());
    }

    /// <summary>The song menu, as Soranix's for local songs (also the More button's).</summary>
    void ShowRowMenu(Point screen, bool more = false)
    {
        if (_view == null) return;
        var m = new ContextMenuStrip();
        var items = m.Items;
        if (_view.Groups != null)
        {
            // an album, artist, genre or year: Soranix's container menu
            var tracks = _sel.Count > 0 ? Selected() : SelectedOrAll();
            var rows = SelRows();
            items.Add(Mi("Open", () => OpenRow(rows[0]), "Enter", rows.Count == 1));
            items.Add(Mi("Play", () => App.PlayTracks(tracks, 0), enabled: tracks.Count > 0));
            items.Add(Mi("Shuffle play", () => ShufflePlay(tracks), enabled: tracks.Count > 0));
            items.Add(Mi("Add to queue", () => AddToQueue(tracks), "Q", tracks.Count > 0));
            items.Add(Mi("Add to Rinamp playlist", () => Enqueue(tracks), "E", tracks.Count > 0));
            items.Add(Sub("Add to My playlists", "M", MyPlaylistItems(tracks)));
            items.Add(new ToolStripSeparator());
            items.Add(Sub("Share", "S", Mi("Copy names", () => { App.CopyText(string.Join(Environment.NewLine, rows.Select(r => _view.Groups[r].Name))); Flash("Copied"); }, enabled: rows.Count > 0)));
        }
        else
        {
            var tracks = _sel.Count > 0 || !more ? Selected() : SelectedOrAll();
            var one = tracks.Count == 1 ? tracks[0] : null;
            bool any = tracks.Count > 0;
            var inLib = tracks.Where(t => App.Library.Find(t.Path) == t).ToList();
            items.Add(Mi(tracks.Count > 1 ? $"Play {tracks.Count:N0} songs" : "Play", PlaySelection, "Enter", any));
            items.Add(Mi("Add to queue", () => AddToQueue(tracks), "Q", any));
            if (_key.Kind != ViewKind.Queue) items.Add(Mi("Add to Rinamp playlist", () => Enqueue(tracks), "E", any));
            items.Add(Sub("Add to My playlists", "M", MyPlaylistItems(tracks)));
            if (_key.Kind == ViewKind.Playlist)
            {
                var name = _key.Arg;
                var rows = SelRows();
                items.Add(Mi("Remove from this playlist", RemoveSelected, "Del", any));
                if (rows.Count == 1)
                {
                    int r0 = rows[0];
                    items.Add(Mi("Move up", () => { MyPlaylists.Move(name, r0, r0 - 1); SelectOnly(r0 - 1); }, enabled: r0 > 0));
                    items.Add(Mi("Move down", () => { MyPlaylists.Move(name, r0, r0 + 1); SelectOnly(r0 + 1); }, enabled: r0 < _view.Count - 1));
                }
            }
            if (_key.Kind == ViewKind.Queue) items.Add(Mi("Remove from Now playing", RemoveSelected, "Del", any));
            if (one != null && !SingleInstance.IsUrl(one.Path)) items.Add(Mi("Show in folder", () => App.ShowInFolder(one.Path)));
            items.Add(new ToolStripSeparator());
            bool allFav = inLib.Count > 0 && inLib.All(t => t.Rating > 0);
            items.Add(Mi(allFav ? "Remove from Favorites" : "Add to Favorites", () => App.ToggleFavorite(inLib), "L", inLib.Count > 0));
            if (IsLibraryList) items.Add(Mi("Remove from library", RemoveSelected, "Del", inLib.Count > 0));
            items.Add(new ToolStripSeparator());
            items.Add(Sub("Sleep timer", "T", App.SleepMenuItems()));
            items.Add(new ToolStripSeparator());
            items.Add(Mi("Go to artist", () => GoArtist(one), "Alt+A", one != null && one.GroupArtist.Length > 0));
            items.Add(Mi("Go to album", () => GoAlbum(one), "A", one != null && LibraryViews.Albums(App.Library).Of(one) != null));
            items.Add(new ToolStripSeparator());
            items.Add(Sub("Share", "S",
                Mi(tracks.Count > 1 ? "Copy \"Artist - Title\" (all)" : "Copy \"Artist - Title\"", () => CopyArtistTitle(tracks), "Ctrl+C", any),
                Mi(tracks.Count > 1 ? "Copy file paths" : "Copy file path", () => { App.CopyText(string.Join(Environment.NewLine, tracks.Select(t => t.Path))); Flash("Copied"); }, enabled: any)));
            if (more)
            {
                items.Add(new ToolStripSeparator());
                items.Add(Mi("Shuffle play", () => ShufflePlay(SelectedOrAll())));
                if (_key.Kind == ViewKind.Queue)
                {
                    items.Add(Mi("Clear Now playing", App.ClearQueue));
                    items.Add(Mi("Save Now playing as a playlist...", () => App.NewPlaylistWith(App.QueueTracks(), this)));
                }
            }
        }
        if (more)
        {
            items.Add(new ToolStripSeparator());
            items.Add(Mi("Rescan music folders", () => App.RescanLibrary(), "F5"));
            items.Add(Mi("Read all tags again", () => App.RescanLibrary(force: true)));
            items.Add(Mi("Library options...", () => App.ShowPreferences("Library")));
        }
        Show(m, screen);
    }

    void SelectOnly(int i)
    {
        _sel.Clear();
        if (i >= 0) { _sel.Add(i); _focus = _anchor = i; }
        Invalidate();
    }

    void ShufflePlay(List<Track> l)
    {
        Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(l));
        if (l.Count > 0) App.PlayTracks(l, 0);
    }

    void ShowSideMenu(TItem it, Point screen)
    {
        var m = new ContextMenuStrip();
        if (it.Playlist is { } name)
        {
            m.Items.Add(Mi("Play", () => App.PlayTracks(MyPlaylists.Tracks(name, App.Library), 0)));
            m.Items.Add(Mi("Add to Rinamp playlist", () => Enqueue(MyPlaylists.Tracks(name, App.Library)), "E"));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Mi("Rename...", () =>
            {
                var n = Dialogs.AskText(this, "Rename playlist", "New name:", name);
                if (n == null) return;
                if (!MyPlaylists.Rename(name, n)) Flash("There is already a playlist with that name");
                else if (_key.Kind == ViewKind.Playlist && _key.Arg == name) Navigate(new ViewKey(ViewKind.Playlist, MyPlaylists.CleanName(n)), push: false);
            }));
            m.Items.Add(Mi("Delete...", () =>
            {
                if (MessageBox.Show(this, $"Delete the playlist \"{name}\"? Its songs stay in the library.", "Rinamp", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                    MyPlaylists.Delete(name);
            }));
        }
        else if (it.Node is { } n)
        {
            var path = n.Path;
            List<Track> Songs() => LibraryViews.Build(App.Library, new ViewKey(ViewKind.Folder, path), Array.Empty<Track>()).Songs!.ToList();
            m.Items.Add(Mi("Open", () => Navigate(new ViewKey(ViewKind.Folder, path))));
            m.Items.Add(Mi("Play", () => App.PlayTracks(Songs(), 0)));
            m.Items.Add(Mi("Shuffle play", () => ShufflePlay(Songs())));
            m.Items.Add(Mi("Add to queue", () => AddToQueue(Songs()), "Q"));
            m.Items.Add(Mi("Add to Rinamp playlist", () => Enqueue(Songs()), "E"));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Mi("Show in folder", () => App.ShowInFolder(path)));
            m.Items.Add(Mi("Rescan music folders", () => App.RescanLibrary(), "F5"));
            if (App.S.LibraryFolders.Any(r => string.Equals(r.TrimEnd('\\', '/'), path, StringComparison.OrdinalIgnoreCase)))
                m.Items.Add(Mi("Remove this music folder", () => { App.RemoveLibraryFolder(path); Navigate(new ViewKey(ViewKind.AllSongs)); }));
        }
        else if (it.Key is { Kind: ViewKind.Queue })
        {
            m.Items.Add(Mi("Clear Now playing", App.ClearQueue));
            m.Items.Add(Mi("Save as a playlist...", () => App.NewPlaylistWith(App.QueueTracks(), this)));
        }
        else if (it.Kind == TK.Root)
        {
            m.Items.Add(Mi(App.S.LibFolded.Contains(it.Root!) ? "Unfold" : "Fold", () => ToggleFold(it.Root!)));
            if (it.Root == "lf")
            {
                m.Items.Add(Mi("Add a music folder...", () => App.AddLibraryFolderDialog(this)));
                m.Items.Add(Mi("Rescan music folders", () => App.RescanLibrary(), "F5"));
            }
        }
        else return;
        Show(m, screen);
    }

    void ShowSortMenu(Point screen)
    {
        var m = new ContextMenuStrip();
        void Set(SortBy s) { _sort = s; if (s == SortBy.Default) _desc = false; SaveSort(); Rebuild(); }
        foreach (var (s, label) in new[]
        {
            (SortBy.Default, "Artist & album"), (SortBy.Title, "Title"), (SortBy.Artist, "Artist"), (SortBy.Album, "Album"),
            (SortBy.Year, "Year"), (SortBy.Added, "Recently added"), (SortBy.Plays, "Most played"), (SortBy.LastPlayed, "Last played"),
            (SortBy.File, "File name"),
        })
        {
            var k = s;
            m.Items.Add(Mi(label, () => Set(k), check: _sort == k));
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Mi("Descending", () => { _desc = !_desc; SaveSort(); Rebuild(); }, check: _desc));
        if (_key.Kind is ViewKind.Queue or ViewKind.Playlist)
            foreach (ToolStripItem i in m.Items) i.Enabled = false;
        Show(m, screen);
    }

    void ShowColumnsMenu(Point screen)
    {
        var m = new ContextMenuStrip();
        var cols = Cols();
        foreach (var def in AllCols)
        {
            var d = def;
            m.Items.Add(Mi(d.Head == "♥" ? "♥ Favorite" : d.Head, () =>
            {
                var now = Cols();
                if (now.Any(c => c.def == d)) { if (now.Count > 1) now.RemoveAll(c => c.def == d); }
                else now.Add((d, d.Width));
                SaveCols(now);
                Invalidate();
            }, check: cols.Any(c => c.def == d)));
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Mi("Reset columns", () => { App.S.LibColumns.Remove(ColSet); Invalidate(); }));
        Show(m, screen);
    }

    public void FolderAdded(string path)
    {
        _tree = null;
        Rebuild(keepScroll: true);
    }

    public void InvalidateTree() { _tree = null; Rebuild(keepScroll: true); }

    protected override void OnFilesDropped(string[] files, Point client)
    {
        foreach (var f in files.Where(Directory.Exists)) App.AddLibraryFolder(f);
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
        if (disposing)
        {
            foreach (var f in new[] { _font, _bold, _small, _smallBold, _big, _titleFont, _mono }) f?.Dispose();
            _searchTimer.Dispose();
            _flashTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
