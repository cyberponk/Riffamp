using Riffamp.Core;
using Riffamp.Core.Library;

using Riffamp.Core.Radio;
using Riffamp.Core.YouTube;

namespace Riffamp.UI;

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
    protected override Size MinLogicalSize => new(MinW, MinH);

    // ---- Soranix colours (style.css)
    static readonly Color Black = Color.Black;
    static readonly Color TreeHover = C("#1a1d33"), SelBg = C("#0000c6"), Green = C("#00f800");
    static readonly Color Grey = C("#c4c7d8"), GreyHover = C("#eef0f8"), Dim = C("#9a9eb8"), RootLine = C("#2a2d45"), Red = C("#ff2a2a");
    static readonly Color HeadText = C("#e6e8ff"), SubText = C("#9aa0c4");
    static Color C(string hex) => ColorTranslator.FromHtml(hex);

    // ---- columns
    sealed record ColDef(string Id, string Head, int Width, SortBy Sort, bool Right, Func<LibraryWindow, Track, int, string>? Song, Func<GroupRow, string>? Group);

    static readonly ColDef[] SongCols =
    {
        new("num", "#", 58, SortBy.Number, true, (w, t, i) => w.NumText(t, i), null),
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
    const string DefaultSongCols = "num:58,title:240,artist:160,album:160,time:52";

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
            // the # column holds a cover too: never narrower than cover and a number
            list.Add((def, kv.Length > 1 && int.TryParse(kv[1], out var w) ? Math.Max(def.Id == "num" ? 50 : 16, w) : def.Width));
        }
        if (list.Count == 0) list.Add((all[0], all[0].Width));
        return list;
    }

    void SaveCols(List<(ColDef def, int w)> cols) =>
        App.S.LibColumns[ColSet] = string.Join(",", cols.Select(c => $"{c.def.Id}:{c.w}"));

    // ---- tree
    enum TK { Root, Group, Item, Action, Space }
    // Svc: the service ("lf", "ytm") the row belongs to; Hidden: a hidden YouTube Music playlist shown anyway
    sealed record TItem(TK Kind, string Text, int Level, ViewKey? Key = null, string? Root = null, string? Action = null,
        FolderTree.Node? Node = null, string? Playlist = null, bool Other = false, string? Svc = null, bool Hidden = false, string? Exp = null);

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
    enum Drag { None, GridScroll, SideScroll, Split, ColResize, ColMove, ColPress }
    Drag _drag;
    Point _dragStart;
    int _dragCol, _dragColW, _dragColTarget, _dragX;
    List<(ColDef def, int w)>? _dragCols;   // the widths shown when a column's edge was taken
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
        Text = "Riffamp Library";
        _sink = new FocusSink { Bounds = new Rectangle(-20, -20, 1, 1) };
        _sink.GotFocus += (_, _) => Invalidate();
        _sink.LostFocus += (_, _) => Invalidate();
        Controls.Add(_sink);
        _search = new SearchBox { PlaceholderText = "Search (? for commands)" };
        _searchTimer = new System.Windows.Forms.Timer { Interval = 300 };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); DoSearch(); };
        _flashTimer = new System.Windows.Forms.Timer { Interval = 3500 };
        _flashTimer.Tick += (_, _) => { _flashTimer.Stop(); _flash = null; Invalidate(_status); };
        _coverTimer = new System.Windows.Forms.Timer { Interval = 120 };
        _coverTimer.Tick += (_, _) => { _coverTimer.Stop(); Invalidate(); };
        CoverThumbs.Loaded += CoverCame;
        _search.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
        _search.GotFocus += (_, _) => Invalidate(_searchRect);
        _search.LostFocus += (_, _) => Invalidate(_searchRect);
        _search.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { _searchTimer.Stop(); DoSearch(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape) { _search.Text = ""; _searchTimer.Stop(); DoSearch(); FocusList(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Down) { FocusList(); MoveFocus(_focus < 0 ? 0 : _focus); e.SuppressKeyPress = true; }
        };
        // "?" opens the commands menu at once (it isn't typed)
        _search.KeyPress += (_, e) => { if (e.KeyChar == '?') { e.Handled = true; BeginInvoke(ShowSearchHelp); } };
        Controls.Add(_search);

        var s = app.S;
        if (Enum.TryParse<ViewKind>(s.LibView, out var k) && k is not (ViewKind.Search or ViewKind.YtSearch or ViewKind.RadioSearch) && (k is not (ViewKind.YtLiked or ViewKind.YtPlaylist or ViewKind.YtArtist or ViewKind.YtAlbum or ViewKind.YtAllPlaylists or ViewKind.YtAllArtists) || YtAccount.SignedIn)) _key = new ViewKey(k, s.LibViewArg ?? "");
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

    readonly System.Windows.Forms.Timer _coverTimer;

    void CoverCame()
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(() => { if (!_coverTimer.Enabled) _coverTimer.Start(); }); } catch (InvalidOperationException) { }
    }

    /// <summary>The song whose cover heads the list: the album's, the folder's, the playlist's first.</summary>
    Track? HeadSong => _view?.Songs is { Count: > 0 } l && _key.Kind != ViewKind.Queue ? l[0]
        : _key.Kind == ViewKind.Queue && App.Pl.CurrentItem?.Path is { } p ? (App.Library.Find(p) ?? YtMusic.Find(p)) : null;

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
        if (_key.Kind is ViewKind.Queue or ViewKind.Playlist or ViewKind.ShuffleMix) return;   // their own order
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
        if (_key.Kind is ViewKind.Queue or ViewKind.Playlist or ViewKind.ShuffleMix) return;
        App.S.LibSort[ColSet] = _sort + (_desc ? " desc" : "");
    }

    IReadOnlyList<Track> ListFor(ViewKey key) => key.Kind switch
    {
        ViewKind.Queue => _loadingIn == ViewKind.Queue && _loading != null ? Array.Empty<Track>() : App.QueueTracks(),
        ViewKind.ShuffleMix => _loadingIn == ViewKind.ShuffleMix && _loading != null ? Array.Empty<Track>() : ShuffleMix.Songs(App),
        ViewKind.Playlist => MyPlaylists.Tracks(key.Arg, App.Library),
        _ when IsYt(key.Kind) => _yt.TryGetValue(DataKey(key), out var found) ? YtFiltered(key, found) : Array.Empty<Track>(),
        ViewKind.RadioFavs => App.S.RadioFavs.Select(st => RadioBrowser.TrackOf(st)).ToList(),
        _ when IsRadio(key.Kind) => _yt.TryGetValue(DataKey(key), out var stations) ? stations : Array.Empty<Track>(),
        _ => Array.Empty<Track>(),
    };

    // ---- Now playing or the Shuffle mix while a shuffled mix is gathered: empty, saying so
    string? _loading;
    ViewKind _loadingIn = ViewKind.Queue;

    /// <summary>Shows the list (Now playing or the Shuffle mix) at once with <paramref name="msg"/> (null: the list again).</summary>
    public void SetLoading(string? msg, ViewKind where)
    {
        bool was = _loading != null && _loadingIn == where;
        _loading = msg;
        _loadingIn = where;
        if (msg != null && !was)
        {
            if (!Visible) App.ToggleLibrary();
            Navigate(new ViewKey(where));
        }
        else if (_key.Kind == where) Rebuild(keepScroll: msg != null);
    }

    /// <summary>The Shuffle mix has new songs.</summary>
    public void MixChanged()
    {
        if (_key.Kind == ViewKind.ShuffleMix) Rebuild(keepScroll: true);
        BuildSide(); Invalidate();
    }

    /// <summary>Opens the Shuffle mix's list.</summary>
    public void ShowMix()
    {
        if (!Visible) App.ToggleLibrary();
        Navigate(new ViewKey(ViewKind.ShuffleMix));
    }

    // ---------------------------------------------------------------- Radio (Radio Browser, as in Soranix)

    static bool IsRadio(ViewKind k) => k is ViewKind.RadioSearch or ViewKind.RadioShelf or ViewKind.RadioFavs;
    static bool IsOnline(ViewKind k) => IsYt(k) || IsRadio(k);

    string _radioBy = "name";    // the search finds stations by name, genre (tag) or country
    string _radioLast = "";

    void SetRadioBy(string by)
    {
        if (_radioBy == by) return;
        _radioBy = by;
        _search.PlaceholderText = RadioPlaceholder;
        if (_key.Kind == ViewKind.RadioSearch) YtLoad(_key);
        Rebuild();
    }

    string RadioPlaceholder => _radioBy switch
    {
        "tag" => "A genre, e.g. jazz, lofi, rock (Enter)",
        "country" => "A country, e.g. Brazil, Germany, UK (Enter)",
        _ => "Search radio stations (Enter)",
    };

    void RadioSearch(string q)
    {
        _radioLast = q;
        var key = new ViewKey(ViewKind.RadioSearch, q);
        if (_key != key) Navigate(key); else Rebuild(keepScroll: true);
    }

    void OpenRadioSearch()
    {
        RadioSearch(_radioLast);
        if (_search.Text != _radioLast) { _search.Text = _radioLast; _searchTimer.Stop(); }
        _search.Focus();
        _search.SelectAll();
    }

    /// <summary>Radio's box tops the tree: one of its lists is open, or (Now playing) a station plays.</summary>
    bool RadioBox => IsRadio(_key.Kind) || _key.Kind == ViewKind.Queue && PlayingSvc == "rad";

    bool IsFavStation(Track t) => App.S.RadioFavs.Any(s => s.Url.Equals(t.Path, StringComparison.OrdinalIgnoreCase));

    void RadioFav(List<Track> stations, bool add)
    {
        int n = 0;
        foreach (var t in stations)
        {
            if (RadioBrowser.Find(t.Path) is not { } st) continue;
            bool has = IsFavStation(t);
            if (add && !has) { App.S.RadioFavs.Add(st); n++; }
            if (!add && has) { App.S.RadioFavs.RemoveAll(s => s.Url.Equals(t.Path, StringComparison.OrdinalIgnoreCase)); n++; }
        }
        App.S.Save();
        Flash(add ? (n == 1 ? "Added to your favorite stations" : $"{n} added to your favorite stations")
                  : (n == 1 ? "Removed from your favorite stations" : $"{n} removed from your favorite stations"));
        if (_key.Kind == ViewKind.RadioFavs) Rebuild(keepScroll: true); else { BuildSide(); Invalidate(); }
    }

    // ---------------------------------------------------------------- YouTube Music

    static bool IsYt(ViewKind k) => k is ViewKind.YtSearch or ViewKind.YtDiscover or ViewKind.YtLiked or ViewKind.YtPlaylist or ViewKind.YtArtist or ViewKind.YtAlbum or ViewKind.YtAllPlaylists or ViewKind.YtAllArtists;

    // Soranix's All / Songs / Videos buttons: a search asks YouTube Music for that kind, other lists are filtered here
    string _ytFilter = "all";
    readonly Dictionary<string, string> _ytNames = new();                       // artist / album id -> name, for titles
    readonly Dictionary<string, List<(string id, string name, string sub)>> _ytAlbums = new();   // artist id -> albums
    readonly HashSet<string> _ytAlbumsBusy = new();
    bool _ytArtistsBusy;

    ViewKey DataKey(ViewKey k) => k.Kind == ViewKind.YtSearch ? new ViewKey(k.Kind, _ytFilter + "\n" + k.Arg)
        : k.Kind == ViewKind.RadioSearch ? new ViewKey(k.Kind, _radioBy + "\n" + k.Arg) : k;

    IReadOnlyList<Track> YtFiltered(ViewKey key, List<Track> l) =>
        key.Kind == ViewKind.YtSearch || _ytFilter == "all" ? l
        : l.Where(t => YtMusic.IsVideo(t.Path) == (_ytFilter == "videos")).ToList();

    void SetYtFilter(string f)
    {
        if (_ytFilter == f) return;
        _ytFilter = f;
        if (_key.Kind == ViewKind.YtSearch) YtLoad(_key);
        Rebuild();
    }

    readonly Dictionary<ViewKey, List<Track>> _yt = new();         // lists got, by view
    readonly HashSet<ViewKey> _ytBusy = new();
    readonly Dictionary<ViewKey, string> _ytError = new();
    string _ytLast = "";

    /// <summary>Gets a YouTube Music list (once; again with <paramref name="refresh"/>) and shows it when it comes.</summary>
    void YtLoad(ViewKey key, bool refresh = false)
    {
        if (key.Kind is ViewKind.YtSearch or ViewKind.RadioSearch && key.Arg.Length == 0 || key.Kind == ViewKind.RadioFavs) return;
        var view = key;
        var radioBy = _radioBy;
        key = DataKey(key);
        if (_ytBusy.Contains(key) || !refresh && _yt.ContainsKey(key)) return;
        _ytBusy.Add(key);
        _ytError.Remove(key);
        Invalidate();
        var ct = CancellationToken.None;
        var myLists = YtPlaylists(App.S).Where(p => !App.S.YtHidden.Contains(p.id)).Select(p => p.id).ToList();
        var myArtists = YtArtists(App.S).Select(a => a.id).ToList();
        if (view.Kind == ViewKind.YtAllArtists && myArtists.Count == 0) { _ytBusy.Remove(key); YtLoadArtists(); return; }   // (the list first: it loads them after)
        // (on the thread pool: nothing waits for this window's thread)
        Task<List<Track>> task = Task.Run(() => view.Kind switch
        {
            ViewKind.YtSearch => YtMusic.Search(view.Arg, _ytFilter, ct),
            ViewKind.YtDiscover => YtDiscoverSongs(view.Arg, ct),
            ViewKind.YtAllPlaylists => YtMusic.PlaylistsSongs(myLists, ct),
            ViewKind.YtAllArtists => YtMusic.ArtistsSongs(myArtists, ct),
            ViewKind.YtLiked => YtMusic.Liked(ct),
            ViewKind.YtArtist => YtMusic.ArtistSongs(view.Arg, ct),
            ViewKind.YtAlbum => YtMusic.AlbumSongs(view.Arg, ct),
            ViewKind.RadioSearch => RadioBrowser.Search(view.Arg, radioBy, ct),
            ViewKind.RadioShelf => RadioBrowser.Shelf(view.Arg, ct),
            _ => YtMusic.Playlist(view.Arg, ct),
        });
        task.ContinueWith(t =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                _ytBusy.Remove(key);
                if (t.IsFaulted) _ytError[key] = t.Exception!.GetBaseException().Message;
                else _yt[key] = t.Result;
                if (DataKey(_key) == key) Rebuild(keepScroll: refresh); else Invalidate();
            });
        }, TaskScheduler.Default);
    }

    // ---- Discover new music: YouTube Music's home sections (Soranix's), as buttons left of Now Playing
    volatile List<YtMusic.HomeShelf>? _ytHome;

    async Task<List<Track>> YtDiscoverSongs(string section, CancellationToken ct)
    {
        var home = _ytHome ??= await YtMusic.Home(ct);
        var shelf = home.FirstOrDefault(h => h.Title == section) ?? home.FirstOrDefault();
        return shelf == null ? new List<Track>() : await YtMusic.ShelfSongs(shelf, ct);
    }

    string? DiscoverSection => _key.Kind != ViewKind.YtDiscover || _ytHome is not { Count: > 0 } home ? null
        : home.Any(h => h.Title == _key.Arg) ? _key.Arg : home[0].Title;

    void ShowDiscoverMore(Point screen)
    {
        var m = new ContextMenuStrip();
        foreach (var h in _ytHome ?? new())
        {
            var t = h.Title;
            m.Items.Add(Mi(t, () => Navigate(new ViewKey(ViewKind.YtDiscover, t), push: false), check: t == DiscoverSection));
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Mi("Get them again", () => { _ytHome = null; foreach (var k in _yt.Keys.Where(k => k.Kind == ViewKind.YtDiscover).ToList()) _yt.Remove(k); YtLoad(_key, refresh: true); }, "F5"));
        Show(m, screen);
    }

    /// <summary>Searches YouTube Music for songs and shows them (searched once per words).</summary>
    void YtSearch(string q)
    {
        _ytLast = q;
        var key = new ViewKey(ViewKind.YtSearch, q);
        if (_key != key) Navigate(key); else Rebuild(keepScroll: true);
    }

    public bool YtLoading => _ytBusy.Count > 0;

    /// <summary>For --render: shows Discover got elsewhere.</summary>
    public void ShowYtDiscover(List<Track> found)
    {
        _yt[new ViewKey(ViewKind.YtDiscover)] = found;
        Navigate(new ViewKey(ViewKind.YtDiscover));
    }

    /// <summary>For --render: shows search results got elsewhere.</summary>
    public void ShowYtResults(string q, List<Track> found)
    {
        _yt[DataKey(new ViewKey(ViewKind.YtSearch, q))] = found;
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

    internal static List<(string id, string name)> YtPlaylists(Settings s) =>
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
        _ytHome = null;   // picked for you now
        foreach (var k in _yt.Keys.Where(k => k.Kind == ViewKind.YtDiscover).ToList()) _yt.Remove(k);
        YtRefreshPlaylists();
        Navigate(new ViewKey(ViewKind.YtLiked));
    }

    void YtNewPlaylist()
    {
        var name = Dialogs.AskText(this, "New YouTube Music playlist", "Name:", "");
        if (string.IsNullOrWhiteSpace(name)) return;
        Flash("Making the playlist...");
        YtMusic.CreatePlaylist(name.Trim(), CancellationToken.None).ContinueWith(t =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                if (t.IsFaulted) { Flash("Could not make it: " + t.Exception!.GetBaseException().Message); return; }
                App.S.YtPlaylists.Insert(0, t.Result + "\t" + name.Trim());
                BuildSide(); Invalidate();
                Flash($"Playlist \"{name.Trim()}\" made on YouTube Music");
                YtRefreshPlaylists();
            });
        }, TaskScheduler.Default);
    }

    /// <summary>Every song of your (shown) playlists, played; shuffled if asked or if Shuffle is on.</summary>
    void YtPlayAllPlaylists(bool shuffle) => YtPlayAll(new ViewKey(ViewKind.YtAllPlaylists), shuffle, "Reading your playlists...");

    /// <summary>Every song of a YouTube Music list that gathers others (all playlists, all artists), played; shuffled if asked or if Shuffle is on.</summary>
    void YtPlayAll(ViewKey key, bool shuffle, string reading)
    {
        Navigate(key);
        void Go()
        {
            if (!_yt.TryGetValue(key, out var l) || l.Count == 0) return;
            var list = l.ToList();
            if (shuffle) ShufflePlay(list);
            else App.PlayTracks(list, App.S.Shuffle ? Random.Shared.Next(list.Count) : 0);
        }
        if (_yt.ContainsKey(key)) { Go(); return; }
        Flash(reading);
        void Wait() { if (_ytBusy.Contains(key)) BeginInvoke(async () => { await Task.Delay(300); Wait(); }); else Go(); }
        Wait();
    }

    void YtRenamePlaylist(string id)
    {
        var old = YtPlaylists(App.S).FirstOrDefault(p => p.id == id).name ?? "";
        var name = Dialogs.AskText(this, "Rename playlist", "New name:", old)?.Trim();
        if (string.IsNullOrEmpty(name) || name == old) return;
        Flash("Renaming...");
        YtMusic.RenamePlaylist(id, name, CancellationToken.None).ContinueWith(t =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                if (t.IsFaulted) { Flash("Could not rename: " + t.Exception!.GetBaseException().Message); return; }
                int i = App.S.YtPlaylists.FindIndex(x => x.StartsWith(id + "\t"));
                if (i >= 0) App.S.YtPlaylists[i] = id + "\t" + name;
                if (_key.Kind == ViewKind.YtPlaylist && _key.Arg == id) Rebuild(keepScroll: true); else { BuildSide(); Invalidate(); }
                Flash($"Renamed to \"{name}\"");
            });
        }, TaskScheduler.Default);
    }

    void YtSignOut()
    {
        var who = YtAccount.Name.Length > 0 ? $" ({YtAccount.Name})" : "";
        if (!SkinMessage.Ask(App, this, "Sign out", $"Sign out of YouTube Music{who}?\n\nRiffamp forgets this Google sign-in; you can sign in again from the library.", "Sign out")) return;
        YtAccount.SignOut();
        App.S.YtForget = true;
        App.S.YtPlaylists.Clear();
        App.S.YtArtists.Clear();
        _ytAlbums.Clear();
        foreach (var k in _yt.Keys.Where(k => k.Kind is ViewKind.YtLiked or ViewKind.YtPlaylist or ViewKind.YtDiscover).ToList()) _yt.Remove(k);
        if (_key.Kind is ViewKind.YtLiked or ViewKind.YtPlaylist or ViewKind.YtArtist or ViewKind.YtAlbum) Navigate(new ViewKey(ViewKind.YtDiscover), push: false);
        else { BuildSide(); Invalidate(); }
        Flash("Signed out of YouTube Music");
    }

    public void Rebuild(bool keepScroll = false)
    {
        _tree ??= FolderTree.Build(App.S.LibraryFolders, App.Library.Tracks);
        _view = LibraryViews.Build(App.Library, _key, ListFor(_key), _sort, _desc);
        if (_key.Kind == ViewKind.YtPlaylist && YtPlaylists(App.S).FirstOrDefault(p => p.id == _key.Arg).name is { } plName) _view.Title = plName;
        if (_key.Kind is ViewKind.YtArtist or ViewKind.YtAlbum && _ytNames.TryGetValue(_key.Arg, out var ytName)) _view.Title = ytName;
        if (IsRadio(_key.Kind) && _view.Songs != null) _view.Subtitle = _view.Songs.Count == 1 ? "1 station" : $"{_view.Songs.Count:N0} stations";
        if (DiscoverSection is { } sec && _view.Songs != null) _view.Subtitle = $"{sec}: {_view.Songs.Count:N0} songs";
        ApplyFilter();
        DoLayout();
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

    // ---- the search box filters the list that is open (Soranix: "search in this folder / playlist")
    string _filter = "";
    int[]? _rowMap;   // filtered row -> its place in the whole list (the queue and playlists act on places)

    int Orig(int row) => _rowMap != null && row >= 0 && row < _rowMap.Length ? _rowMap[row] : row;

    void ApplyFilter()
    {
        _rowMap = null;
        if (_view == null || _filter.Length == 0 || _key.Kind is ViewKind.YtSearch or ViewKind.RadioSearch) return;
        var v = _view;
        if (v.Songs != null)
        {
            var hits = LibraryViews.Search(v.Songs, _filter);
            var set = new HashSet<Track>(hits, ReferenceEqualityComparer.Instance);
            var map = new List<int>();
            var songs = new List<Track>();
            for (int i = 0; i < v.Songs.Count; i++) if (set.Contains(v.Songs[i])) { map.Add(i); songs.Add(v.Songs[i]); }
            _rowMap = map.ToArray();
            _view = new ViewResult { Key = v.Key, Title = v.Title, Subtitle = $"{songs.Count:N0} of {v.Songs.Count:N0} songs match \"{_filter}\"", Songs = songs };
        }
        else if (v.Groups != null)
        {
            var words = _filter.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var groups = v.Groups.Where(g => words.All(w => (g.Name + " " + g.Sub).ToLowerInvariant().Contains(w))).ToList();
            _view = new ViewResult { Key = v.Key, Title = v.Title, Subtitle = $"{groups.Count:N0} of {v.Groups.Count:N0} match \"{_filter}\"", Groups = groups };
        }
    }

    void BuildSide()
    {
        var lib = App.Library;
        var s = App.S;
        var list = new List<TItem>
        {
            new(TK.Item, $"Now playing ({App.Pl.Count:N0})", 0, new ViewKey(ViewKind.Queue)),
            new(TK.Item, ShuffleMix.Count(App) is > 0 and var mixed ? $"Shuffle mix ({mixed:N0})" : "Shuffle mix", 0, new ViewKey(ViewKind.ShuffleMix)),
        };
        list.Add(new TItem(TK.Space, "", 0));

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

            list.Add(new TItem(TK.Group, s.LibraryFolders.Count > 0 ? $"Folders ({s.LibraryFolders.Count})" : "Folders", 1, new ViewKey(ViewKind.Folder, ""), Action: "folders"));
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

        // YouTube Music, a row apart
        list.Add(new TItem(TK.Space, "", 0));
        list.Add(new TItem(TK.Root, "YouTube Music", 0, Root: "ytm"));
        if (!s.LibFolded.Contains("ytm"))
        {
            list.Add(new TItem(TK.Group, "Find music", 1));
            list.Add(new TItem(TK.Item, "Search YouTube Music", 1, new ViewKey(ViewKind.YtSearch, _ytLast), Other: true));
            list.Add(new TItem(TK.Item, "Discover new music", 1, new ViewKey(ViewKind.YtDiscover), Other: true));
            if (YtAccount.SignedIn)
            {
                list.Add(new TItem(TK.Group, "Your library", 1));
                list.Add(new TItem(TK.Item, "Liked music", 1, new ViewKey(ViewKind.YtLiked), Other: true));
                list.Add(new TItem(TK.Action, "Shuffle all YouTube Music", 1, Action: "ytshuffle"));
                var artists = YtArtists(s);
                list.Add(new TItem(TK.Item, artists.Count > 0 ? $"Artists ({artists.Count})" : "Artists", 1, new ViewKey(ViewKind.YtAllArtists), Other: true, Exp: "ytartists"));
                if (IsOpen("ytartists"))
                {
                    if (artists.Count == 0)
                        list.Add(new TItem(TK.Action, _ytArtistsBusy ? "Getting your artists..." : "No subscribed artists", 2, Action: "ytartists"));
                    foreach (var (aid, aname) in artists)
                    {
                        _ytNames[aid] = aname;
                        list.Add(new TItem(TK.Item, aname, 2, new ViewKey(ViewKind.YtArtist, aid), Other: true, Exp: "ytartist:" + aid));
                        if (!IsOpen("ytartist:" + aid)) continue;
                        if (_ytAlbums.TryGetValue(aid, out var albums))
                        {
                            if (albums.Count == 0) list.Add(new TItem(TK.Action, "No albums", 3, Action: "none"));
                            foreach (var al in albums)
                            {
                                _ytNames[al.id] = al.name;
                                list.Add(new TItem(TK.Item, al.sub.Length > 0 ? $"{al.name} ({al.sub})" : al.name, 3, new ViewKey(ViewKind.YtAlbum, al.id), Other: true));
                            }
                        }
                        else list.Add(new TItem(TK.Action, "Getting albums...", 3, Action: "none"));
                    }
                }
                var pls = YtPlaylists(s);
                var shown = pls.Where(p => s.YtShowHidden || !s.YtHidden.Contains(p.id)).ToList();
                list.Add(new TItem(TK.Group, $"Playlists ({shown.Count})", 1, new ViewKey(ViewKind.YtAllPlaylists), Action: "ytplaylists"));
                foreach (var (id, name) in shown)
                    list.Add(new TItem(TK.Item, name, 1, new ViewKey(ViewKind.YtPlaylist, id), Hidden: s.YtHidden.Contains(id)));
            }
            else
            {
                list.Add(new TItem(TK.Group, "Your library", 1));
                list.Add(new TItem(TK.Action, "Sign in to YouTube Music", 1, Action: "ytin"));
            }
        }

        // Radio, a row apart
        list.Add(new TItem(TK.Space, "", 0));
        list.Add(new TItem(TK.Root, "Radio", 0, Root: "rad"));
        if (!s.LibFolded.Contains("rad"))
        {
            list.Add(new TItem(TK.Group, "Find stations", 1));
            list.Add(new TItem(TK.Item, "Search radio", 1, new ViewKey(ViewKind.RadioSearch, _radioLast), Other: true));
            foreach (var (id, name, _) in RadioBrowser.Shelves)
                list.Add(new TItem(TK.Item, name, 1, new ViewKey(ViewKind.RadioShelf, id), Other: true));
            list.Add(new TItem(TK.Group, "Your stations", 1));
            list.Add(new TItem(TK.Item, s.RadioFavs.Count > 0 ? $"Favorites ({s.RadioFavs.Count})" : "Favorites", 1, new ViewKey(ViewKind.RadioFavs), Other: true));
        }

        // rows inside a green group are indented under it; each row knows its service
        string? svc = null;
        bool inGroup = false;
        for (int i = 0; i < list.Count; i++)
        {
            var it = list[i];
            if (it.Kind == TK.Root) { svc = it.Root; inGroup = false; list[i] = it with { Svc = svc }; continue; }
            if (it.Kind == TK.Space) { svc = null; inGroup = false; continue; }
            if (it.Kind == TK.Group) { inGroup = true; list[i] = it with { Svc = svc }; continue; }
            list[i] = it with { Svc = svc, Level = it.Level + (inGroup ? 1 : 0) };
        }
        _side = list;
    }

    static List<(string id, string name)> YtArtists(Settings s) =>
        s.YtArtists.Select(x => x.Split('\t', 2)).Where(x => x.Length == 2).Select(x => (x[0], x[1])).ToList();

    bool IsOpen(string exp) => App.S.LibExpanded.Contains(exp, StringComparer.OrdinalIgnoreCase);

    /// <summary>The key a row opens and closes with (a folder with folders in it, or the YouTube Music artists).</summary>
    static string? ExpKey(TItem it) => it.Node is { Children.Count: > 0 } n ? n.Path : it.Exp;

    /// <summary>Your subscribed artists, from YouTube Music (kept for the next start).</summary>
    void YtLoadArtists()
    {
        if (_ytArtistsBusy || !YtAccount.SignedIn) return;
        _ytArtistsBusy = true;
        YtMusic.Subscriptions(CancellationToken.None).ContinueWith(t =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                _ytArtistsBusy = false;
                if (t.IsFaulted) Flash("Could not get your artists: " + t.Exception!.GetBaseException().Message);
                else
                {
                    App.S.YtArtists = WithoutUnfollowed(t.Result).Select(a => a.id + "\t" + a.name).ToList();
                    _yt.Remove(new ViewKey(ViewKind.YtAllArtists));   // (their songs: read again for the new list)
                    if (_key.Kind == ViewKind.YtAllArtists) YtLoad(_key);
                }
                BuildSide(); ClampScroll(); Invalidate();
            });
        }, TaskScheduler.Default);
    }

    /// <summary>"Add artist to Favorites" / "Add all artists to Favorites": subscribes to the songs' (first) artists on YouTube Music.</summary>
    void YtFollowArtists(IEnumerable<Track> songs)
    {
        // one song per artist
        var todo = songs.Where(t => YtMusic.IsYouTube(t.Path) && t.Artist.Length > 0)
            .GroupBy(t => t.Artist.Split(", ")[0].Trim(), StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (name: g.Key, song: g.First())).ToList();
        if (todo.Count == 0) return;
        Flash(todo.Count == 1 ? $"Adding {todo[0].name} to your favorites..." : $"Adding {todo.Count} artists to your favorites...");
        Task.Run(async () =>
        {
            var done = new List<(string id, string name)>();
            var failed = new List<string>();
            foreach (var (name, song) in todo)
                try
                {
                    var id = await YtMusic.ArtistIdOf(song, CancellationToken.None) ?? throw new InvalidOperationException("YouTube Music has no artist page for " + name);
                    await YtMusic.Subscribe(id, true, CancellationToken.None);
                    done.Add((id, name));
                }
                catch (Exception e)
                {
                    App.LogError($"subscribe {name}: {e.Message}");
                    failed.Add(todo.Count == 1 ? e.Message : name);
                }
            return (done, failed);
        }).ContinueWith(task =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                var (done, failed) = task.Result;
                foreach (var a in done) YtUnfollowed.Remove(a.id);
                var have = YtArtists(App.S);
                foreach (var a in done) if (!have.Any(h => h.id == a.id)) have.Add(a);
                App.S.YtArtists = have.OrderBy(a => a.name, StringComparer.CurrentCultureIgnoreCase).Select(a => a.id + "\t" + a.name).ToList();
                _yt.Remove(new ViewKey(ViewKind.YtAllArtists));
                BuildSide(); ClampScroll(); Invalidate();
                Flash(failed.Count == 0
                        ? (done.Count == 1 ? $"{done[0].name} is in your favorite artists (subscribed on YouTube Music)" : $"{done.Count} artists added to your favorites (subscribed on YouTube Music)")
                    : todo.Count == 1 ? "Could not add the artist: " + failed[0]
                    : $"{done.Count} artists added; could not add {string.Join(", ", failed)}");
            });
        }, TaskScheduler.Default);
    }

    /// <summary>"Remove from favorites" on an artist: ends the subscription on YouTube Music, after asking,
    /// then reads the subscriptions again to be sure it is gone.</summary>
    // artists just unsubscribed: left out of the subscriptions read for a while, as YouTube's list lags behind
    static readonly Dictionary<string, DateTime> YtUnfollowed = new();

    static IEnumerable<(string id, string name)> WithoutUnfollowed(IEnumerable<(string id, string name)> list)
    {
        foreach (var k in YtUnfollowed.Where(x => DateTime.UtcNow - x.Value > TimeSpan.FromMinutes(30)).Select(x => x.Key).ToList()) YtUnfollowed.Remove(k);
        return list.Where(a => !YtUnfollowed.ContainsKey(a.id));
    }

    void YtUnfollowArtist(string id, string name)
    {
        if (!SkinMessage.Ask(App, this, "Favorite artists", $"Remove {name} from your favorite artists?\n\nThis unsubscribes from them on YouTube Music.", "Remove")) return;
        var before = App.S.YtArtists.ToList();
        App.S.YtArtists.RemoveAll(x => x.StartsWith(id + "\t"));   // (off the list now; back if it fails)
        _yt.Remove(new ViewKey(ViewKind.YtAllArtists));
        if (_key.Kind == ViewKind.YtArtist && _key.Arg == id) Navigate(new ViewKey(ViewKind.YtAllArtists), push: false);
        else { BuildSide(); ClampScroll(); Invalidate(); }
        Flash($"Removing {name} from your favorites...");
        YtMusic.Subscribe(id, false, CancellationToken.None).ContinueWith(task =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                if (task.IsFaulted)
                {
                    var ex = task.Exception!.GetBaseException();
                    App.LogError($"unsubscribe {id} ({name}): {ex.Message}");
                    App.S.YtArtists = before;
                    Flash(ex is NotSubscribedException
                        ? $"{name} is not a subscription: YouTube Music lists them for songs in your library"
                        : "Could not remove the artist: " + ex.Message);
                }
                else
                {
                    // YouTube's answer says it is over; its list of subscriptions catches up a little later
                    YtUnfollowed[id] = DateTime.UtcNow;
                    App.S.YtArtists.RemoveAll(x => x.StartsWith(id + "\t"));
                    Flash($"{name} removed from your favorite artists");
                }
                _yt.Remove(new ViewKey(ViewKind.YtAllArtists));
                BuildSide(); ClampScroll(); Invalidate();
            });
        }, TaskScheduler.Default);
    }

    void YtLoadAlbums(string artistId)
    {
        if (_ytAlbums.ContainsKey(artistId) || !_ytAlbumsBusy.Add(artistId)) return;
        YtMusic.ArtistAlbums(artistId, CancellationToken.None).ContinueWith(t =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                _ytAlbumsBusy.Remove(artistId);
                if (t.IsFaulted) { Flash("Could not get the albums: " + t.Exception!.GetBaseException().Message); App.S.LibExpanded.Remove("ytartist:" + artistId); }
                else _ytAlbums[artistId] = t.Result;
                BuildSide(); ClampScroll(); Invalidate();
            });
        }, TaskScheduler.Default);
    }

    /// <summary>YouTube Music's box tops the tree: one of its lists is open, or (Now playing) its song plays.</summary>
    bool YtBox => IsYt(_key.Kind) || _key.Kind == ViewKind.Queue && PlayingSvc == "ytm";

    void ShowYtAccountMenu(Point screen)
    {
        var m = new ContextMenuStrip();
        m.Items.Add(new ToolStripMenuItem("Signed in" + (YtAccount.Name.Length > 0 ? " as " + YtAccount.Name : "")) { Enabled = false });
        m.Items.Add(Mi("Open YouTube Music in the browser", () => App.OpenUrl("https://music.youtube.com")));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Mi("Sign out...", YtSignOut));
        Show(m, screen);
    }

    /// <summary>The service of the song playing: its tree root is white.</summary>
    string PlayingSvc => YtMusic.IsYouTube(App.Pl.CurrentItem?.Path) ? "ytm" : RadioBrowser.IsStation(App.Pl.CurrentItem?.Path) ? "rad" : "lf";

    Font? _strike;
    Font Strike()
    {
        if (_strike == null || _strike.Size != _font!.Size) { _strike?.Dispose(); _strike = new Font(_font!, FontStyle.Strikeout); }
        return _strike;
    }

    void Navigate(ViewKey key, bool push = true)
    {
        if (key == _key && _view != null) { Rebuild(keepScroll: true); return; }
        if (push) _back.Push(_key);
        _key = key;
        LoadSort();
        if (key.Kind is not (ViewKind.YtSearch or ViewKind.RadioSearch) && _search.Text.Length > 0) { _search.Text = ""; _searchTimer.Stop(); }
        _filter = "";
        bool yt = key.Kind == ViewKind.YtSearch, rad = key.Kind == ViewKind.RadioSearch;
        _search.PlaceholderText = yt ? "Search YouTube Music (Enter)" : rad ? RadioPlaceholder : "Search in this list (? for commands)";
        _searchTimer.Interval = yt || rad ? 700 : 300;
        if (IsOnline(key.Kind)) YtLoad(key);
        if (key.Kind is not (ViewKind.Search or ViewKind.YtSearch or ViewKind.RadioSearch)) { App.S.LibView = key.Kind.ToString(); App.S.LibViewArg = key.Arg; }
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
        if (_key.Kind == ViewKind.RadioSearch && !text.EndsWith('?')) { if (text.Length > 0) RadioSearch(text); return; }
        if (text.EndsWith('?'))
        {
            // "?" typed: the commands, as a menu (Soranix's)
            _search.Text = text[..^1];
            _search.SelectionStart = _search.Text.Length;
            ShowSearchHelp();
            return;
        }
        if (text == _filter) return;
        _filter = text;
        Rebuild();
    }

    /// <summary>The search commands as a menu: a click puts one in the search box, ready for its value.</summary>
    void ShowSearchHelp()
    {
        var m = new ContextMenuStrip();
        void Put(string cmd, int back)
        {
            var t = _search.Text.TrimEnd();
            _search.Text = (t.Length > 0 ? t + " " : "") + cmd;
            _search.Focus();
            _search.SelectionStart = _search.Text.Length - back;
        }
        if (_key.Kind == ViewKind.RadioSearch)
        {
            m.Items.Add(new ToolStripMenuItem("Words find radio stations (Enter)") { Enabled = false });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Mi("By name   e.g. Radio Paradise", () => SetRadioBy("name"), check: _radioBy == "name"));
            m.Items.Add(Mi("By genre   e.g. jazz, lofi, rock", () => SetRadioBy("tag"), check: _radioBy == "tag"));
            m.Items.Add(Mi("By country   e.g. Brazil, Germany, UK", () => SetRadioBy("country"), check: _radioBy == "country"));
            Show(m, PointToScreen(new Point(_searchRect.X, _searchRect.Bottom)));
            return;
        }
        m.Items.Add(new ToolStripMenuItem(_key.Kind == ViewKind.YtSearch ? "Words find songs on YouTube Music (Enter)" : "Words find songs in this list (all of them must appear)") { Enabled = false });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Mi("artist:\"Name\"   songs by that artist", () => Put("artist:\"\"", 1)));
        m.Items.Add(Mi("album:\"Name\"   songs on that album", () => Put("album:\"\"", 1)));
        m.Items.Add(Mi("track:\"Name\"   songs with that title (song: or title: too)", () => Put("track:\"\"", 1)));
        m.Items.Add(Mi("year:1994   songs of that year", () => Put("year:", 0)));
        m.Items.Add(Mi("year:1990-1999   songs of those years", () => Put("year:1990-1999", 0)));
        if (_search.Text.Length > 0)
        {
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Mi("Clear the search", () => { _search.Text = ""; _filter = ""; Rebuild(); }, "Esc"));
        }
        Show(m, PointToScreen(new Point(_searchRect.X, _searchRect.Bottom)));
    }

    bool IsSongList => _view?.Songs != null;
    bool IsLibraryList => IsSongList && _key.Kind is not (ViewKind.Queue or ViewKind.Playlist or ViewKind.ShuffleMix) && !IsOnline(_key.Kind);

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
        else if (_key.Kind == ViewKind.Queue) App.PlayIndex(Orig(i));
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
                App.RemoveFromQueue(rows.Select(Orig).ToList());
                break;
            case ViewKind.Playlist:
                MyPlaylists.RemoveAt(_key.Arg, rows.Select(Orig).ToList());
                break;
            case ViewKind.YtPlaylist or ViewKind.YtLiked:
                YtRemove(TracksOf(rows));
                return;
            case ViewKind.RadioFavs:
                RadioFav(TracksOf(rows), add: false);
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

    /// <summary>Our fork's "Remove from playlist" / "Remove from Liked music": on YouTube Music itself, after asking.</summary>
    void YtRemove(List<Track> tracks)
    {
        if (tracks.Count == 0 || !YtAccount.SignedIn) return;
        var key = _key;
        bool liked = key.Kind == ViewKind.YtLiked;
        var where = liked ? "Liked music" : $"the playlist \"{_view?.Title}\"";
        var what = tracks.Count == 1 ? $"\"{tracks[0].Artist} - {tracks[0].Title}\"" : $"{tracks.Count:N0} songs";
        if (!SkinMessage.Ask(App, this, "YouTube Music", $"Remove {what} from {where} on YouTube Music?", "Remove")) return;
        var paths = tracks.Select(t => t.Path).ToList();
        Flash("Removing...");
        Task task = liked ? YtMusic.Like(paths, false, CancellationToken.None) : YtMusic.RemoveFromPlaylist(key.Arg, paths, CancellationToken.None);
        task.ContinueWith(t =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                if (t.IsFaulted) { Flash("Could not remove: " + t.Exception!.GetBaseException().Message); return; }
                if (_yt.TryGetValue(key, out var l)) l.RemoveAll(x => paths.Contains(x.Path));
                if (_key == key) { int f = _focus; Rebuild(keepScroll: true); _sel.Clear(); if (_view!.Count > 0) SelectOnly(Math.Min(Math.Max(f, 0), _view.Count - 1)); }
                Flash(paths.Count == 1 ? $"Removed from {where}" : $"{paths.Count:N0} removed from {where}");
            });
        }, TaskScheduler.Default);
    }

    void YtLike(List<Track> tracks, bool like)
    {
        var paths = tracks.Where(t => YtMusic.IsYouTube(t.Path)).Select(t => t.Path).ToList();
        if (paths.Count == 0) return;
        YtMusic.Like(paths, like, CancellationToken.None).ContinueWith(t =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                if (t.IsFaulted) { Flash("Could not save: " + t.Exception!.GetBaseException().Message); return; }
                _yt.Remove(new ViewKey(ViewKind.YtLiked));
                Flash(paths.Count == 1 ? "Saved to Liked music" : $"{paths.Count:N0} saved to Liked music");
            });
        }, TaskScheduler.Default);
    }

    void YtAddTo(string plId, string name, List<Track> tracks)
    {
        var paths = tracks.Where(t => YtMusic.IsYouTube(t.Path)).Select(t => t.Path).ToList();
        if (paths.Count == 0) return;
        YtMusic.AddToPlaylist(plId, paths, CancellationToken.None).ContinueWith(t =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                if (t.IsFaulted) { Flash("Could not add: " + t.Exception!.GetBaseException().Message); return; }
                _yt.Remove(new ViewKey(ViewKind.YtPlaylist, plId));
                Flash(paths.Count == 1 ? $"Added to {name}" : $"{paths.Count:N0} added to {name}");
            });
        }, TaskScheduler.Default);
    }

    /// <summary>Soranix's Download: the songs as MP3s where you choose (a whole list: in a folder named after it).</summary>
    void YtDownloadTracks(List<Track> tracks, bool whole = false) =>
        App.DownloadSongs(this, tracks, whole && tracks.Count > 1 ? _view?.Title : null, Flash);

    string NumText(Track t, int i)
    {
        bool playing = _key.Kind == ViewKind.Queue ? Orig(i) == App.Pl.Current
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

    Rectangle _dockRect;
    bool _fitQueued;

    /// <summary>Where the main window sits when docked (client pixels), after laying the window out.</summary>
    public Rectangle DockRect { get { if (LW > 0) DoLayout(); return _dockRect; } }

    /// <summary>The same place on the screen: dropping the main window near it docks it.</summary>
    public Rectangle DockTargetScreen => RectangleToScreen(DockRect);

    /// <summary>The window lays itself out again (the main window docked or undocked).</summary>
    public void Relayout() { if (LW > 0) DoLayout(); Invalidate(); }

    void DoLayout()
    {
        DoLayoutCore();
        // docked: the main window follows the splitter and the window's size
        if (App.MainDocked && App.Main.Bounds != _dockRect && !_fitQueued && IsHandleCreated)
        {
            _fitQueued = true;
            BeginInvoke(() => { _fitQueued = false; App.FitDockedMain(); });
        }
    }

    void DoLayoutCore()
    {
        EnsureFonts();
        int u = S, pad = 4 * u, btnH = 20 * u;
        _buttons.Clear();
        var c = _content = new Rectangle(FrameL * u, FrameT * u, ClientSize.Width - (FrameL + FrameR) * u, ClientSize.Height - (FrameT + FrameB) * u);
        int inner = c.Width - 2 * pad;
        int split = Math.Clamp(App.S.LibSplit * u, 130 * u, Math.Max(130 * u, inner - 240 * u));

        // the main window's place when docked: the library's top-left corner (its title bar beside the
        // library's), as far right as the splitter
        int dockW = c.X + pad + split;
        int dockH = (int)Math.Round(dockW * (double)App.Main.LH / Math.Max(1, App.Main.LW));
        _dockRect = new Rectangle(0, 0, dockW, dockH);
        int top0 = App.MainDocked ? _dockRect.Bottom + pad : c.Y + pad;

        // the sidebar: its header (title, rescan, Add folder / Open file(s), Sort) and the tree
        _treeCol = new Rectangle(c.X + pad, top0, split, Math.Max(0, c.Bottom - pad - top0));
        int hh = 5 * u + 16 * u + 5 * u + 20 * u + 4 * u + 20 * u + 6 * u;
        _treeHead = new Rectangle(_treeCol.X, _treeCol.Y, _treeCol.Width, hh);
        int bx = _treeHead.X + 5 * u, bw = _treeHead.Width - 10 * u;
        int chipY = _treeHead.Y + 5 * u + 16 * u + 5 * u;
        int half = (bw - 4 * u) / 2;
        if (RadioBox)
        {
            // Radio's box: tune in, search, favorites
            _buttons.Add((new Rectangle(_treeHead.Right - 5 * u - 24 * u, _treeHead.Y + 4 * u, 24 * u, 18 * u), "radrefresh", "⟳"));
            _buttons.Add((new Rectangle(bx, chipY, half, 20 * u), "radsearch", "Search stations"));
            _buttons.Add((new Rectangle(bx + half + 4 * u, chipY, bw - half - 4 * u, 20 * u), "radfavs", "Favorites"));
        }
        else if (YtBox)
        {
            // YouTube Music's box (its view is open, or its song plays): its own buttons
            _buttons.Add((new Rectangle(_treeHead.Right - 5 * u - 24 * u, _treeHead.Y + 4 * u, 24 * u, 18 * u), "ytrefresh", "⟳"));
            if (YtAccount.SignedIn)
            {
                _buttons.Add((new Rectangle(bx, chipY, half, 20 * u), "ytnewpl", "New playlist"));
                _buttons.Add((new Rectangle(bx + half + 4 * u, chipY, bw - half - 4 * u, 20 * u), "ytshuf", "Shuffle all"));
                _buttons.Add((new Rectangle(_treeHead.Right - 5 * u - 24 * u - 4 * u - 70 * u, _treeHead.Y + 4 * u, 70 * u, 18 * u), "ytacct", "Account ▾"));
            }
            else
            {
                _buttons.Add((new Rectangle(bx, chipY, half, 20 * u), "ytin", "Sign in"));
                _buttons.Add((new Rectangle(bx + half + 4 * u, chipY, bw - half - 4 * u, 20 * u), "ytdisc", "Discover"));
            }
        }
        else
        {
            _buttons.Add((new Rectangle(_treeHead.Right - 5 * u - 24 * u, _treeHead.Y + 4 * u, 24 * u, 18 * u), "rescan", "⟳"));
            _buttons.Add((new Rectangle(bx, chipY, half, 20 * u), "addfolder", "Add folder"));
            _buttons.Add((new Rectangle(bx + half + 4 * u, chipY, bw - half - 4 * u, 20 * u), "openfiles", "Open file(s)"));
        }
        _buttons.Add((new Rectangle(bx, chipY + 24 * u, bw, 20 * u), "sort", "Sort"));
        int ty = _treeHead.Bottom + pad;
        _sideList = new Rectangle(_treeCol.X, ty, _treeCol.Width - 12 * u, _treeCol.Bottom - ty);
        _sideScroll = new Rectangle(_sideList.Right, _sideList.Y, 12 * u, _sideList.Height);
        _split = new Rectangle(_treeCol.Right, c.Y + pad, pad, c.Height - 2 * pad);

        // the right pane
        int rx = _treeCol.Right + pad, rw = c.Right - pad - rx;
        _buttons.Add((new Rectangle(c.Right - pad - 22 * u, c.Y + pad, 22 * u, 22 * u), "help", "?"));
        bool ytView = IsYt(_key.Kind);
        int sx = rx;
        if (ytView)
        {
            // Soranix's YouTube Music filters, left of the search box: All / Songs / Videos
            foreach (var (id, label, w) in new[] { ("yt:all", "All", 34), ("yt:songs", "Songs", 46), ("yt:videos", "Videos", 50) })
            {
                _buttons.Add((new Rectangle(sx, c.Y + pad, w * u, 22 * u), id, label));
                sx += w * u + 2 * u;
            }
            sx += 2 * u;
        }
        else if (_key.Kind == ViewKind.RadioSearch)
        {
            // stations by name, genre or country
            foreach (var (id, label, w) in new[] { ("rad:name", "Name", 44), ("rad:tag", "Genre", 46), ("rad:country", "Country", 56) })
            {
                _buttons.Add((new Rectangle(sx, c.Y + pad, w * u, 22 * u), id, label));
                sx += w * u + 2 * u;
            }
            sx += 2 * u;
        }
        _buttons.Add((new Rectangle(c.Right - pad - 22 * u - 4 * u - 60 * u, c.Y + pad, 60 * u, 22 * u), "search", "Search"));
        _searchRect = new Rectangle(sx, c.Y + pad, c.Right - pad - 26 * u - 64 * u - sx, 22 * u);
        int th = _search.PreferredHeight;
        _search.Bounds = new Rectangle(_searchRect.X + 6 * u, _searchRect.Y + (_searchRect.Height - th) / 2, _searchRect.Width - 12 * u, th);
        _titleRect = new Rectangle(rx, _searchRect.Bottom + pad, rw - 100 * u, 40 * u);
        _buttons.Add((new Rectangle(c.Right - pad - 96 * u, _titleRect.Y + 10 * u, 96 * u, 20 * u), "np", "Now Playing"));
        if (DiscoverSection is { } cur && _ytHome is { } home)
        {
            // the home page's sections in two rows, between the title (kept whole) and Now Playing;
            // what doesn't fit goes under "▾"
            EnsureFonts();
            int titleW = Math.Max(TextRenderer.MeasureText(_view?.Title ?? "", _big).Width,
                Math.Min(TextRenderer.MeasureText(_view?.Subtitle ?? "", _small).Width, rw / 4));
            int coverW = HeadSong != null ? 40 * u + 8 * u : 0;   // (the cover left of the title)
            int right = c.Right - pad - 96 * u - 2 * u - 28 * u, minLeft = rx + coverW + titleW + 12 * u;
            int more = 22 * u, rowH = 18 * u, gap = 2 * u;
            int[] rowY = { _titleRect.Y + 1 * u, _titleRect.Y + 1 * u + rowH + 3 * u };
            right -= more;
            _buttons.Add((new Rectangle(right, rowY[0], more, rowH), "discmore", "▾"));
            int x2 = right - gap;
            var widths = home.Select(h => TextRenderer.MeasureText(h.Title, _smallBold).Width + 12 * u).ToList();
            // the rows the shown ones take, in their order: null when they don't fit in two
            List<List<int>>? Rows(IEnumerable<int> idx)
            {
                var rows = new List<List<int>> { new() };
                int w = 0;
                foreach (int i in idx.OrderBy(i => i))
                {
                    if (rows[^1].Count > 0 && w + gap + widths[i] > x2 - minLeft) { rows.Add(new()); w = 0; }
                    if (rows.Count > 2 || widths[i] > x2 - minLeft) return null;
                    w += (rows[^1].Count > 0 ? gap : 0) + widths[i];
                    rows[^1].Add(i);
                }
                return rows;
            }
            // as many as fit, the chosen one always among them
            var show = new List<int>();
            int curIdx = Math.Max(0, home.FindIndex(h => h.Title == cur));
            foreach (int i in new[] { curIdx }.Concat(Enumerable.Range(0, home.Count).Where(i => i != curIdx)))
                if (Rows(show.Append(i)) != null) show.Add(i);
            var laid = Rows(show) ?? new();
            for (int r = 0; r < laid.Count; r++)
            {
                // each row ends at the right, by "▾"
                int bx3 = x2 - (laid[r].Sum(i => widths[i]) + gap * (laid[r].Count - 1));
                foreach (int i in laid[r])
                {
                    _buttons.Add((new Rectangle(bx3, rowY[r], widths[i], rowH), "sec:" + home[i].Title, home[i].Title));
                    bx3 += widths[i] + gap;
                }
            }
            _titleRect.Width = coverW + titleW + 4 * u + 28 * u;   // (the download icon takes its 28 below)
        }
        if (ytView)
        {
            // Soranix's download icon, just left of Now Playing
            _buttons.Add((new Rectangle(c.Right - pad - 96 * u - 2 * u - 24 * u, _titleRect.Y + 9 * u, 24 * u, 22 * u), "ytdl", "Download"));
            _titleRect.Width -= 28 * u;
        }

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

    string? _followedPath;   // the song playing when the list last followed it

    /// <summary>
    /// A new song plays: when the list on show is the one it plays from (it has this song and the one
    /// before), it scrolls to the song.
    /// </summary>
    public void FollowPlaying()
    {
        var path = App.Pl.CurrentItem?.Path;
        var before = _followedPath;
        _followedPath = path;
        if (path == null || path == before || !Visible || _view?.Songs is not { Count: > 0 } songs) return;
        int RowOf(string p, bool current) => _key.Kind == ViewKind.Queue
            ? (current ? Enumerable.Range(0, songs.Count).FirstOrDefault(i => Orig(i) == App.Pl.Current, -1) : songs.FindIndex(t => string.Equals(t.Path, p, StringComparison.OrdinalIgnoreCase)))
            : songs.FindIndex(t => string.Equals(t.Path, p, StringComparison.OrdinalIgnoreCase));
        int row = RowOf(path, true);
        if (row < 0 || before != null && RowOf(before, false) < 0) return;
        if (row >= _top && row < _top + VisibleRows) { Invalidate(); return; }
        _top = row - Math.Min(2, VisibleRows / 4);   // (a couple of rows above it stay in sight)
        ClampScroll();
        Invalidate();
    }

    void EnsureVisible(int i)
    {
        if (i < _top) _top = i;
        else if (i >= _top + VisibleRows) _top = i - VisibleRows + 1;
        ClampScroll();
    }

    /// <summary>
    /// Column <paramref name="i"/> at width <paramref name="w"/>: growing, it takes the room from the
    /// columns after it (the last first), so the whole still fits and its edge stays under the mouse.
    /// </summary>
    List<(ColDef def, int w)> Resized(List<(ColDef def, int w)> start, int i, int w)
    {
        var cols = start.ToList();
        w = Math.Max(16, w);
        int grow = w - cols[i].w;
        if (grow > 0)
        {
            int room = Math.Max(0, _gridRows.Width / S - cols.Sum(c => c.w));   // free space first
            int need = grow - room;
            for (int j = cols.Count - 1; j > i && need > 0; j--)
            {
                int take = Math.Min(need, cols[j].w - 24);
                if (take <= 0) continue;
                cols[j] = (cols[j].def, cols[j].w - take);
                need -= take;
            }
            if (need > 0) w -= need;   // nothing left to take
        }
        cols[i] = (cols[i].def, w);
        return cols;
    }

    /// <summary>Double-click on a column's edge: as wide as its widest text (header and rows).</summary>
    void AutoFit(int i)
    {
        var cols = Cols();
        if (_view == null || i >= cols.Count) return;
        EnsureFonts();
        var def = cols[i].def;
        int widest = TextRenderer.MeasureText(def.Head + " ▾", _smallBold).Width;
        int n = _view.Count;
        // every row of an ordinary list; a few thousand spread over a very long one
        int step = Math.Max(1, n / 3000);
        for (int r = 0; r < n; r += step)
        {
            string text = _view.Songs is { } songs ? def.Song?.Invoke(this, songs[r], r) ?? "" : def.Group?.Invoke(_view.Groups![r]) ?? "";
            if (text.Length == 0) continue;
            int tw = TextRenderer.MeasureText(text, _font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
            if (tw > widest) widest = tw;
        }
        if (def.Id == "num" && _view.Songs != null) widest += RowH;   // the cover (the source icon's room is added on top)
        SaveCols(Resized(cols, i, (widest + 12 * S) / S + 1));
        Invalidate();
        App.SaveLayout();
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
            if (cols[i].def.Id == "num" && ShowsSource && _view?.Songs != null) w += RowH;   // (room for the source icon)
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

    bool _letterTitle;
    // (docked: the title centred in the part of the title bar right of the main window)
    int TitleLeftL => App.MainDocked ? (int)Math.Ceiling(_dockRect.Right / Zoom) : 0;

    protected override void Render(Graphics g) => _letterTitle = DrawGenFrameTitled(g, TitleText, App.Skin.GenLetters == null ? TitleWidthL() : 0, _closePressed, TitleLeftL);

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
    internal static Color ButtonText(GenColors c)
    {
        if (Contrast(c.ButtonText, c.HeadBg) >= 3) return c.ButtonText;
        foreach (var t in new[] { c.HeadText, Color.White, Color.Black })
            if (Contrast(t, c.HeadBg) >= 4.5) return t;
        return c.HeadText;
    }

    internal static double Contrast(Color a, Color b)
    {
        static double Lum(Color c)
        {
            static double Ch(int v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }
        double x = Lum(a), y = Lum(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    internal static Color Lighter(Color c, double f) =>
        Color.FromArgb(Math.Min(255, (int)(c.R * f) + 8), Math.Min(255, (int)(c.G * f) + 8), Math.Min(255, (int)(c.B * f) + 8));

    (int y, int h) Thumb(Rectangle r, int top, int visible, int count)
    {
        int h = Math.Min(r.Height, Math.Max(16 * S, r.Height * visible / Math.Max(1, count)));
        int y = r.Y + (int)((long)(r.Height - h) * top / Math.Max(1, count - visible));
        return (y, h);
    }

    int _thumbGrab;   // where on the thumb the mouse took hold of it

    // pressing on the thumb keeps the point held under the mouse; pressing beside it centres the thumb there
    void GrabThumb(Rectangle r, int y, int top, int visible, int count)
    {
        var (ty, th) = Thumb(r, top, visible, count);
        _thumbGrab = y >= ty && y < ty + th ? y - ty : th / 2;
    }

    int ThumbTop(Rectangle r, int y, int visible, int count)
    {
        if (count <= visible) return 0;
        var (_, th) = Thumb(r, 0, visible, count);
        float f = Math.Clamp((y - _thumbGrab - r.Y) / (float)Math.Max(1, r.Height - th), 0, 1);
        return (int)Math.Round(f * (count - visible));
    }

    void DrawScroll(Graphics g, Rectangle r, int top, int visible, int count)
    {
        var c = App.Skin.Gen;
        using var bg = new SolidBrush(c.ScrollBg);
        g.FillRectangle(bg, r);
        if (count <= visible) return;
        var (y, h) = Thumb(r, top, visible, count);
        var thumb = new Rectangle(r.X + 1 * S, y, r.Width - 2 * S, h);
        // skins that draw their thumb from pictures give it the track's colour: then it is drawn like a button
        bool plain = Contrast(c.ScrollFg, c.ScrollBg) < 1.4;
        using (var fg = new SolidBrush(plain ? c.HeadBg : c.ScrollFg)) g.FillRectangle(fg, thumb);
        if (plain) using (var p = new Pen(c.Divider)) g.DrawRectangle(p, thumb.X, thumb.Y, thumb.Width - 1, thumb.Height - 1);
    }

    string SortLabel() => (_key.Kind is ViewKind.Queue or ViewKind.Playlist or ViewKind.ShuffleMix ? "List order"
        : _key.Kind == ViewKind.YtSearch && _sort == SortBy.Default ? "Best match"
        : IsOnline(_key.Kind) && _sort == SortBy.Default ? "List order" : _sort switch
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

        if (!_letterTitle) TextRenderer.DrawText(g, TitleText, _titleFont, new Rectangle(App.MainDocked ? _dockRect.Right : 0, 0, ClientSize.Width - (App.MainDocked ? _dockRect.Right : 0), FrameT * s), App.Skin.Gen.WinText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        using var black = new SolidBrush(Black);
        using var selBg = new SolidBrush(SelBg);
        using var hover = new SolidBrush(TreeHover);

        // ---- sidebar header
        g.FillRectangle(black, _treeHead);
        if (RadioBox) TextRenderer.DrawText(g, "Radio", _bold, new Rectangle(_treeHead.X + 5 * s, _treeHead.Y + 5 * s, _treeHead.Width - 40 * s, 16 * s), C("#2ee6a8"), Flags);
        else if (YtBox) TextRenderer.DrawText(g, "YouTube Music", _bold, new Rectangle(_treeHead.X + 5 * s, _treeHead.Y + 5 * s, _treeHead.Width - (YtAccount.SignedIn ? 110 : 40) * s, 16 * s), C("#ff4b4b"), Flags);
        else TextRenderer.DrawText(g, "Local player", _bold, new Rectangle(_treeHead.X + 5 * s, _treeHead.Y + 5 * s, _treeHead.Width - 40 * s, 16 * s), Green, Flags);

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
                    // the service playing now is white, the other grey
                    TextRenderer.DrawText(g, it.Text, _bold, new Rectangle(row.X + 18 * s, row.Y, row.Width - 20 * s, row.Height), it.Root == PlayingSvc ? Color.White : Grey, Flags);
                    break;
                }
                case TK.Space: break;
                case TK.Group:
                    if (sel) g.FillRectangle(selBg, row);
                    else if (it.Key != null && i == _sideHover) g.FillRectangle(hover, row);
                    TextRenderer.DrawText(g, it.Text, _bold, new Rectangle(x, row.Y, row.Right - x - 2 * s, row.Height), sel ? Color.White : Green, Flags);
                    break;
                default:
                {
                    if (sel) g.FillRectangle(selBg, row);
                    else if (i == _sideHover) g.FillRectangle(hover, row);
                    bool other = it.Svc != null && it.Svc != PlayingSvc;
                    var col = sel ? Color.White : it.Kind == TK.Action ? Dim : i == _sideHover ? GreyHover : other ? Dim : Grey;
                    if (it.Node != null || it.Exp != null)
                    {
                        var ek = ExpKey(it);
                        bool open = ek != null && IsOpen(ek);
                        if (ek != null)
                            TextRenderer.DrawText(g, open ? "▾" : "▸", _font, new Rectangle(x - 3 * s, row.Y, 14 * s, row.Height), sel ? Color.White : Dim, ArrowFlags);
                        x += 12 * s;
                    }
                    TextRenderer.DrawText(g, it.Text, it.Hidden ? Strike() : _font, new Rectangle(x, row.Y, row.Right - x - 4 * s, row.Height), col, Flags);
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
        int tx = _titleRect.X;
        if (HeadSong is { } hs)
        {
            var cr = new Rectangle(_titleRect.X, _titleRect.Y, _titleRect.Height, _titleRect.Height);
            CoverThumbs.Draw(g, CoverThumbs.Get(hs), cr, C("#1a1d2e"));
            tx = cr.Right + 8 * s;
        }
        var tr = new Rectangle(tx, _titleRect.Y + 3 * s, _titleRect.Right - tx, 18 * s);
        TextRenderer.DrawText(g, _view.Title, _big, tr, HeadText, Flags);
        TextRenderer.DrawText(g, _view.Subtitle, _small, new Rectangle(tx, tr.Bottom + 1 * s, tr.Width, 14 * s), SubText, Flags);

        // ---- the list
        g.FillRectangle(black, _grid);
        var cols = ColumnX();
        var gen = App.Skin.Gen;
        using (var hb = new SolidBrush(gen.HeadBg)) g.FillRectangle(hb, _gridHeader);
        g.SetClip(new Rectangle(_gridHeader.X, _gridHeader.Y, _gridHeader.Width, _grid.Bottom - _gridHeader.Y));
        bool ownOrder = _key.Kind is ViewKind.Queue or ViewKind.Playlist or ViewKind.ShuffleMix;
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
                playing = _key.Kind == ViewKind.Queue ? Orig(i) == App.Pl.Current : current != null && string.Equals(t.Path, current, StringComparison.OrdinalIgnoreCase);
            }
            else gr = _view.Groups![i];
            var color = sel || playing ? Color.White : Green;
            foreach (var (def, x, w) in cols)
            {
                var text = t != null ? def.Song?.Invoke(this, t, i) ?? "" : def.Group?.Invoke(gr!) ?? "";
                var cell = new Rectangle(x, row.Y, w, row.Height);
                if (t != null && def.Id == "num")
                {
                    // Now playing and the Shuffle mix: where the song comes from, left of its cover
                    int cx = x;
                    if (ShowsSource)
                    {
                        var ir = new Rectangle(x + 3 * s, row.Y + 1 * s, RowH - 2 * s, RowH - 2 * s);
                        IconButtons.SourceGlyph(g, ir, SourceOf(t));
                        cx = ir.Right;
                    }
                    // Soranix's covers in the # column
                    var cr = new Rectangle(cx + 3 * s, row.Y + 1 * s, RowH - 2 * s, RowH - 2 * s);
                    CoverThumbs.Draw(g, CoverThumbs.Get(t), cr, C("#1a1d2e"));
                    cell = new Rectangle(cr.Right, row.Y, Math.Max(0, x + w - cr.Right), row.Height);
                }
                TextRenderer.DrawText(g, text, _font, Inset(cell, 5 * s), color, Flags | (def.Right ? TextFormatFlags.Right : 0));
            }
            if (i == _focus && _sink.Focused && !_treeFocused)
                using (var pen = new Pen(color) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot })
                    g.DrawRectangle(pen, row.X, row.Y, row.Width - 1, row.Height - 1);
        }
        if (_view.Count == 0)
        {
            string msg = App.S.LibraryFolders.Count == 0 && IsLibraryList ? "Add a music folder to see your songs here."
                : App.Library.Scanning && IsLibraryList ? "Looking for your music..."
                : _key.Kind == _loadingIn && _loading != null ? _loading
                : _key.Kind == ViewKind.ShuffleMix ? "No shuffle yet: click Shuffle mix in the list on the left (right-click it for what goes in)." 
                : _key.Kind == ViewKind.RadioFavs ? "No favorite stations yet: right-click a station → Add to favorite stations."
                : IsRadio(_key.Kind) ? (_ytBusy.Contains(DataKey(_key)) ? "Looking for stations..."
                    : _ytError.TryGetValue(DataKey(_key), out var rerr) ? "Could not reach Radio Browser: " + rerr + "  (F5 tries again)"
                    : _key.Kind == ViewKind.RadioSearch && _key.Arg.Length == 0 ? "Type a station name, a genre or a country in the search box above and press Enter."
                    : "No stations found.")
                : IsYt(_key.Kind) ? (_ytBusy.Contains(DataKey(_key)) ? (_key.Kind == ViewKind.YtSearch ? "Searching YouTube Music..." : "Getting it from YouTube Music...")
                    : _ytError.TryGetValue(DataKey(_key), out var err) ? "Could not reach YouTube Music: " + err + "  (F5 tries again)"
                    : _key.Kind == ViewKind.YtSearch && _key.Arg.Length == 0 ? "Type what to look for in the search box above and press Enter."
                    : _key.Kind == ViewKind.YtSearch ? "Nothing found on YouTube Music."
                    : _ytFilter != "all" && _yt.ContainsKey(_key) ? $"No {_ytFilter} here: click All."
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
            if (id == "ytdl")
            {
                DrawButton(g, r, "", _pressed == id);
                IconButtons.DownloadGlyph(g, r, _pressed == id, _view.Songs is { Count: > 0 } ? Color.White : Color.FromArgb(0x80, 0x80, 0x90));
                continue;
            }
            bool on = id == "yt:" + _ytFilter || id == "sec:" + DiscoverSection || id == "rad:" + _radioBy;
            DrawButton(g, r, label, _pressed == id || on, font: id is "rescan" or "ytrefresh" ? _bold : null);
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
            else if (_sideList.Contains(p) && SideAt(p) is var si && si >= 0)
            {
                // the row is selected (its list opens) before its menu shows
                var it = _side[si];
                if (it.Key is { } k && k != _key && it.Kind is TK.Item or TK.Group)
                {
                    if (k.Kind == ViewKind.YtSearch) OpenYtSearch();
                    else if (k.Kind == ViewKind.RadioSearch) OpenRadioSearch();
                    else Navigate(k);
                    Update();
                }
                ShowSideMenu(it, Cursor.Position);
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
        foreach (var (r, id, _) in _buttons)
            if (r.Contains(p)) { _pressed = id; Invalidate(r); return; }
        if (_split.Contains(p)) { _drag = Drag.Split; _dragStart = p; _dragColW = _treeCol.Width / S; return; }
        if (_gridScroll.Contains(p)) { _drag = Drag.GridScroll; GrabThumb(_gridScroll, p.Y, _top, VisibleRows, _view?.Count ?? 0); ScrollGridTo(p.Y); return; }
        if (_sideScroll.Contains(p)) { _drag = Drag.SideScroll; GrabThumb(_sideScroll, p.Y, _sideTop, SideVisible, _side.Count); ScrollSideTo(p.Y); return; }
        if (_sideList.Contains(p)) { ClickSide(p, e.Clicks >= 2); return; }
        if (_gridHeader.Contains(p))
        {
            int edge = ColEdgeAt(p.X);
            if (edge >= 0)
            {
                // from here on the widths are the ones shown
                var shown = ColumnX();
                _dragCols = shown.Select(c => (c.def, Math.Max(16, c.w / S))).ToList();
                SaveCols(_dragCols);
                if (e.Clicks >= 2) { AutoFit(edge); return; }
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

    string? _hoverBtn;   // the icon button under the mouse (drawn white)

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.Location;
        var hb = _buttons.FirstOrDefault(b => b.id == "ytdl" && b.r.Contains(p)).id;
        if (hb != _hoverBtn) { _hoverBtn = hb; Invalidate(); }
        switch (_drag)
        {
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
                if (_dragCols == null || _dragCol >= _dragCols.Count) break;
                var cols = Resized(_dragCols, _dragCol, _dragColW + (int)Math.Round((p.X - _dragStart.X) / (double)S));
                if (!cols.SequenceEqual(Cols())) { SaveCols(cols); Invalidate(); }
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
        if (hov >= 0 && (_side[hov].Kind is TK.Root or TK.Space || _side[hov].Kind == TK.Group && _side[hov].Key == null)) hov = -1;
        if (hov != _sideHover) { _sideHover = hov; Invalidate(); }
        Cursor = _drag is Drag.Split or Drag.ColResize || _split.Contains(p) || (_gridHeader.Contains(p) && ColEdgeAt(p.X) >= 0) ? Cursors.VSplit
            : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverBtn != null) { _hoverBtn = null; Invalidate(); }
        if (_sideHover >= 0) { _sideHover = -1; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var drag = _drag;
        _drag = Drag.None;
        if (drag is Drag.Split or Drag.ColResize) App.SaveLayout();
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
            case "help": ShowSearchHelp(); break;
            case "discmore": ShowDiscoverMore(PointToScreen(new Point(btn.X, btn.Bottom))); break;
            case "ytrefresh": YtRefreshPlaylists(); YtLoadArtists(); if (IsYt(_key.Kind)) YtLoad(_key, refresh: true); Flash("Getting your YouTube Music again..."); break;
            case "ytnewpl": YtNewPlaylist(); break;
            case "radrefresh":
                if (IsRadio(_key.Kind)) { YtLoad(_key, refresh: true); Flash("Getting the stations again..."); }
                break;
            case "radsearch": OpenRadioSearch(); break;
            case "radfavs": Navigate(new ViewKey(ViewKind.RadioFavs)); break;
            case "rad:name": SetRadioBy("name"); break;
            case "rad:tag": SetRadioBy("tag"); break;
            case "rad:country": SetRadioBy("country"); break;
            case "ytshuf": ShuffleMix.PlayAllYouTube(App); break;
            case "ytin": YtSignIn(); break;
            case "ytacct": ShowYtAccountMenu(PointToScreen(new Point(btn.X, btn.Bottom))); break;
            case "ytdisc": Navigate(new ViewKey(ViewKind.YtDiscover)); break;
            case var sec when sec.StartsWith("sec:"): Navigate(new ViewKey(ViewKind.YtDiscover, sec[4..]), push: false); break;
            case "search": _searchTimer.Stop(); DoSearch(); if (_search.Text.Length == 0) { _search.Focus(); } break;
            case "np": App.ToggleNowPlaying(); break;
            case "yt:all": SetYtFilter("all"); break;
            case "yt:songs": SetYtFilter("songs"); break;
            case "yt:videos": SetYtFilter("videos"); break;
            case "ytdl": YtDownloadTracks(SelectedOrAll(), whole: _sel.Count == 0); break;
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
        _top = ThumbTop(_gridScroll, y, VisibleRows, _view?.Count ?? 0);
        ClampScroll();
        Invalidate();
    }

    void ScrollSideTo(int y)
    {
        _sideTop = ThumbTop(_sideScroll, y, SideVisible, _side.Count);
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
        if (i >= 0) list.RemoveAt(i);
        else
        {
            list.Add(path);
            if (path == "ytartists" && App.S.YtArtists.Count == 0) YtLoadArtists();
            if (path.StartsWith("ytartist:")) YtLoadAlbums(path["ytartist:".Length..]);
        }
        BuildSide(); ClampScroll(); Invalidate();
    }

    void ClickSide(Point p, bool dbl)
    {
        int i = SideAt(p);
        if (i < 0) return;
        var it = _side[i];
        bool arrow = ExpKey(it) != null && p.X < _sideList.X + (6 + it.Level * 12 + 11) * S;
        ActivateSide(i, dbl, arrow);
    }

    void ActivateSide(int i, bool dbl = false, bool arrowClick = false)
    {
        var it = _side[i];
        switch (it.Kind)
        {
            case TK.Root: ToggleFold(it.Root!); return;
            case TK.Space: return;
            case TK.Group when it.Key == null: return;
            case TK.Action:
                if (it.Action == "addfolder") App.AddLibraryFolderDialog(this);
                else if (it.Action == "newpl") App.NewPlaylistWith(Array.Empty<Track>(), this);
                else if (it.Action == "ytin") YtSignIn();
                else if (it.Action == "ytout") YtSignOut();
                else if (it.Action == "ytartists") YtLoadArtists();
                else if (it.Action == "ytshuffle") ShuffleMix.PlayAllYouTube(App);
                return;
        }
        if (ExpKey(it) is { } ek && (arrowClick || dbl || it.Key == null))
        {
            ToggleExpand(ek);
            if (arrowClick || it.Key == null) return;
            if (dbl) { if (it.Key is { } ek2 && ek2 != _key) Navigate(ek2); return; }   // (a double-click opens or closes it, nothing plays)
        }
        if (it.Key is { Kind: ViewKind.ShuffleMix }) { ShuffleMix.Open(App); return; }   // (opens the mix, or makes one)
        if (it.Key is { Kind: ViewKind.YtSearch }) { OpenYtSearch(); return; }
        if (it.Key is { Kind: ViewKind.RadioSearch }) { OpenRadioSearch(); return; }
        if (it.Key is { } k)
        {
            Navigate(k);
            if (dbl && k.Kind is not (ViewKind.Queue or ViewKind.Folder) && _view?.Songs is { Count: > 0 } songs) App.PlayTracks(songs, 0);
        }
    }

    void ClickHeader(int col)
    {
        if (_key.Kind is ViewKind.Queue or ViewKind.Playlist or ViewKind.ShuffleMix) return;   // their own order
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
        // a YouTube Music song clicked is fetched at once: a double-click (or Play) then finds it ready
        if (_view?.Songs is { } songs && i < songs.Count && YtMusic.IdOf(songs[i].Path) is { } ytId)
            _ = YtMusic.AudioFile(ytId, CancellationToken.None).ContinueWith(_ => { }, TaskScheduler.Default);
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
            var ek = i >= 0 ? ExpKey(_side[i]) : null;
            bool open = ek != null && IsOpen(ek);
            switch (e.KeyCode)
            {
                case Keys.Up: MoveSide(-1); break;
                case Keys.Down: MoveSide(1); break;
                case Keys.PageUp: MoveSide(-SideVisible); break;
                case Keys.PageDown: MoveSide(SideVisible); break;
                case Keys.Home when !e.Alt: MoveSide(-_side.Count); break;
                case Keys.End when !e.Alt: MoveSide(_side.Count); break;
                case Keys.Right when ek != null && !open: ToggleExpand(ek); break;
                case Keys.Left when ek != null && open: ToggleExpand(ek); break;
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
                case Keys.A when e.Alt: if (Selected().FirstOrDefault() is { } ga && YtMusic.IsYouTube(ga.Path)) YtGoArtist(ga); else GoArtist(Selected().FirstOrDefault()); break;
                case Keys.A when !e.Control && !e.Shift && IsSongList: GoAlbum(Selected().FirstOrDefault()); break;
                case Keys.F when e.Control: _search.Focus(); _search.SelectAll(); break;
                case Keys.F5: if (IsOnline(_key.Kind)) YtLoad(_key, refresh: true); else App.RescanLibrary(); break;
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
        Flash(t.Count == 1 ? "Added 1 song to the Riffamp playlist" : $"Added {t.Count:N0} songs to the Riffamp playlist");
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

    /// <summary>The lists that mix sources show each song's source (a folder, YouTube, a radio).</summary>
    bool ShowsSource => _key.Kind is ViewKind.Queue or ViewKind.ShuffleMix;

    static IconButtons.Source SourceOf(Track t) => YtMusic.IsYouTube(t.Path) ? IconButtons.Source.YouTube
        : RadioBrowser.IsStation(t.Path) || SingleInstance.IsUrl(t.Path) ? IconButtons.Source.Radio : IconButtons.Source.Local;

    void GoAlbum(Track? t)
    {
        if (t == null) return;
        var a = LibraryViews.Albums(App.Library).Of(t);
        if (a != null) Navigate(new ViewKey(ViewKind.Album, a.Id));
    }

    /// <summary>A YouTube Music song's artist: their page in YouTube Music's part of the library.</summary>
    void YtGoArtist(Track t)
    {
        Flash("Finding the artist...");
        YtMusic.ArtistIdOf(t, CancellationToken.None).ContinueWith(task =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                if (task.IsFaulted || task.Result is not { } id) { Flash("YouTube Music has no artist page for " + t.Artist); return; }
                _ytNames[id] = t.Artist.Split(", ")[0].Trim();
                Navigate(new ViewKey(ViewKind.YtArtist, id));
            });
        }, TaskScheduler.Default);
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
            items.Add(Mi("Add to Riffamp playlist", () => Enqueue(tracks), "E", tracks.Count > 0));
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
            if (_key.Kind != ViewKind.Queue) items.Add(Mi("Add to Riffamp playlist", () => Enqueue(tracks), "E", any));
            items.Add(Sub("Add to My playlists", "M", MyPlaylistItems(tracks)));
            if (_key.Kind == ViewKind.Playlist)
            {
                var name = _key.Arg;
                var rows = SelRows();
                items.Add(Mi("Remove from this playlist", RemoveSelected, "Del", any));
                if (rows.Count == 1 && _rowMap == null)
                {
                    int r0 = rows[0];
                    items.Add(Mi("Move up", () => { MyPlaylists.Move(name, r0, r0 - 1); SelectOnly(r0 - 1); }, enabled: r0 > 0));
                    items.Add(Mi("Move down", () => { MyPlaylists.Move(name, r0, r0 + 1); SelectOnly(r0 + 1); }, enabled: r0 < _view.Count - 1));
                }
            }
            if (_key.Kind == ViewKind.Queue) items.Add(Mi("Remove from Now playing", RemoveSelected, "Del", any));
            var yts = tracks.Where(t => YtMusic.IsYouTube(t.Path)).ToList();
            if (yts.Count > 0)
            {
                items.Add(new ToolStripSeparator());
                if (_key.Kind == ViewKind.YtPlaylist) items.Add(Mi("Remove from this playlist", RemoveSelected, "Del", YtAccount.SignedIn));
                if (_key.Kind == ViewKind.YtLiked) items.Add(Mi("Remove from Liked music", RemoveSelected, "Del", YtAccount.SignedIn));
                else if (YtAccount.SignedIn) items.Add(Mi("Save to Liked music", () => YtLike(yts, true)));
                if (YtAccount.SignedIn)
                {
                    var pls = YtPlaylists(App.S).Where(p => !App.S.YtHidden.Contains(p.id) && !(_key.Kind == ViewKind.YtPlaylist && p.id == _key.Arg)).ToList();
                    var subs = pls.Select(p => (ToolStripItem)Mi(p.name, () => YtAddTo(p.id, p.name, yts))).ToList();
                    if (subs.Count == 0) subs.Add(new ToolStripMenuItem("No playlists") { Enabled = false });
                    items.Add(Sub("Add to YouTube Music playlist", "", subs.ToArray()));
                }
                items.Add(Mi(yts.Count > 1 ? $"Download {yts.Count:N0} as MP3" : "Download as MP3", () => YtDownloadTracks(yts)));
                if (yts.Count == 1) items.Add(Mi("Open on YouTube Music", () => App.OpenUrl(YtMusic.UrlOf(YtMusic.IdOf(yts[0].Path)!))));
            }
            var stations = tracks.Where(t => RadioBrowser.IsStation(t.Path)).ToList();
            if (stations.Count > 0)
            {
                items.Add(new ToolStripSeparator());
                bool allFavSt = stations.All(IsFavStation);
                items.Add(Mi(allFavSt ? "Remove from favorite stations" : "Add to favorite stations", () => RadioFav(stations, !allFavSt), _key.Kind == ViewKind.RadioFavs ? "Del" : ""));
                if (stations.Count == 1 && RadioBrowser.Find(stations[0].Path) is { Homepage.Length: > 0 } st)
                    items.Add(Mi("Open the station's website", () => App.OpenUrl(st.Homepage)));
                if (stations.Count == 1) items.Add(Mi("Copy the stream address", () => { App.CopyText(stations[0].Path); Flash("Copied"); }));
            }
            if (one != null && !SingleInstance.IsUrl(one.Path)) items.Add(Mi("Show in folder", () => App.ShowInFolder(one.Path)));
            // each song gets the menu of where it comes from: local songs the library's, YouTube Music
            // songs YouTube Music's, stations Radio's (a mixed selection gets each part)
            bool onlyOnline = any && tracks.All(t => SingleInstance.IsUrl(t.Path));
            if (!onlyOnline)
            {
                items.Add(new ToolStripSeparator());
                bool allFav = inLib.Count > 0 && inLib.All(t => t.Rating > 0);
                items.Add(Mi(allFav ? "Remove from Favorites" : "Add to Favorites", () => App.ToggleFavorite(inLib), "L", inLib.Count > 0));
                if (IsLibraryList) items.Add(Mi("Remove from library", RemoveSelected, "Del", inLib.Count > 0));
            }
            items.Add(new ToolStripSeparator());
            items.Add(Sub("Sleep timer", "T", App.SleepMenuItems()));
            items.Add(new ToolStripSeparator());
            bool oneYt = one != null && YtMusic.IsYouTube(one.Path), oneStation = one != null && RadioBrowser.IsStation(one.Path);
            if (oneYt)
                items.Add(Mi("Go to artist", () => YtGoArtist(one!), "Alt+A", one!.Artist.Length > 0));
            else if (!oneStation && !onlyOnline)
            {
                items.Add(Mi("Go to artist", () => GoArtist(one), "Alt+A", one != null && one.GroupArtist.Length > 0));
                items.Add(Mi("Go to album", () => GoAlbum(one), "A", one != null && LibraryViews.Albums(App.Library).Of(one) != null));
            }
            if (oneYt)
                items.Add(Mi("Add artist to Favorites", () => YtFollowArtists(new[] { one! }), enabled: YtAccount.SignedIn && one!.Artist.Length > 0));
            else if (tracks.Count > 1 && tracks.Any(t => YtMusic.IsYouTube(t.Path)))
                items.Add(Mi("Add all artists to Favorites", () => YtFollowArtists(tracks), enabled: YtAccount.SignedIn && tracks.Any(t => t.Artist.Length > 0)));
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
            m.Items.Add(Mi("Add to Riffamp playlist", () => Enqueue(MyPlaylists.Tracks(name, App.Library)), "E"));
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
                if (SkinMessage.Ask(App, this, "Playlist", $"Delete the playlist \"{name}\"? Its songs stay in the library.", "Delete"))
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
            m.Items.Add(Mi("Add to Riffamp playlist", () => Enqueue(Songs()), "E"));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Mi("Show in folder", () => App.ShowInFolder(path)));
            m.Items.Add(Mi("Rescan music folders", () => App.RescanLibrary(), "F5"));
            if (App.S.LibraryFolders.Any(r => string.Equals(r.TrimEnd('\\', '/'), path, StringComparison.OrdinalIgnoreCase)))
                m.Items.Add(Mi("Remove this music folder", () => { App.RemoveLibraryFolder(path); Navigate(new ViewKey(ViewKind.AllSongs)); }));
        }
        else if (it.Key is { Kind: ViewKind.ShuffleMix })
        {
            m.Dispose();
            ShuffleMix.ShowMenu(App, screen);
            return;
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
            else if (it.Root == "ytm")
            {
                m.Items.Add(new ToolStripSeparator());
                if (YtAccount.SignedIn)
                {
                    m.Items.Add(new ToolStripMenuItem("Account" + (YtAccount.Name.Length > 0 ? ": " + YtAccount.Name : "")) { Enabled = false });
                    m.Items.Add(Mi("Sign out" + (YtAccount.Name.Length > 0 ? $" ({YtAccount.Name})" : ""), YtSignOut));
                }
                else m.Items.Add(Mi("Sign in to YouTube Music", YtSignIn));
            }
        }
        else if (it.Action == "ytplaylists")
        {
            m.Items.Add(Mi("Open (all their songs)", () => Navigate(new ViewKey(ViewKind.YtAllPlaylists))));
            m.Items.Add(Mi("Play all", () => YtPlayAllPlaylists(false)));
            m.Items.Add(Mi("Shuffle play all", () => YtPlayAllPlaylists(true)));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Mi("New playlist...", YtNewPlaylist));
            m.Items.Add(new ToolStripMenuItem("Show hidden", null, (_, _) => { App.S.YtShowHidden = !App.S.YtShowHidden; BuildSide(); Invalidate(); }) { Checked = App.S.YtShowHidden });
            m.Items.Add(Mi("Get the list again", YtRefreshPlaylists));
        }
        else if (it.Action == "folders")
        {
            m.Items.Add(Mi("Open (all their songs)", () => Navigate(new ViewKey(ViewKind.Folder, ""))));
            m.Items.Add(Mi("Add folder...", () => App.AddLibraryFolderDialog(this)));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Mi("Rescan music folders", () => App.RescanLibrary(), "F5"));
        }
        else if (it.Exp == "ytartists")
        {
            m.Items.Add(Mi("Show all their songs", () => Navigate(new ViewKey(ViewKind.YtAllArtists))));
            m.Items.Add(Mi("Play all", () => YtPlayAll(new ViewKey(ViewKind.YtAllArtists), false, "Reading your artists' songs...")));
            m.Items.Add(Mi("Shuffle play all", () => YtPlayAll(new ViewKey(ViewKind.YtAllArtists), true, "Reading your artists' songs...")));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Mi(IsOpen("ytartists") ? "Close the list" : "Open the list", () => ToggleExpand("ytartists")));
            m.Items.Add(Mi("Get the list again", YtLoadArtists));
        }
        else if (it.Key is { Kind: ViewKind.YtArtist or ViewKind.YtAlbum } yak)
        {
            m.Items.Add(Mi("Open", () => Navigate(yak)));
            m.Items.Add(Mi("Play", () => { Navigate(yak); if (_yt.TryGetValue(yak, out var l) && l.Count > 0) App.PlayTracks(l, 0); }));
            if (yak.Kind == ViewKind.YtArtist)
                m.Items.Add(Mi(IsOpen("ytartist:" + yak.Arg) ? "Hide albums" : "Show albums", () => ToggleExpand("ytartist:" + yak.Arg)));
            m.Items.Add(new ToolStripSeparator());
            if (yak.Kind == ViewKind.YtArtist && YtArtists(App.S).Any(a => a.id == yak.Arg))
                m.Items.Add(Mi("Remove from favorites", () => YtUnfollowArtist(yak.Arg, it.Text)));
            m.Items.Add(Mi("Open on YouTube Music", () => App.OpenUrl("https://music.youtube.com/" + (yak.Kind == ViewKind.YtArtist ? "channel/" : "browse/") + yak.Arg)));
        }
        else if (it.Key is { Kind: ViewKind.YtPlaylist } ytk)
        {
            var id = ytk.Arg;
            List<Track> Songs() => _yt.TryGetValue(ytk, out var l) ? l : new();
            m.Items.Add(Mi("Open", () => Navigate(ytk)));
            m.Items.Add(Mi("Play", () => { Navigate(ytk); if (Songs().Count > 0) App.PlayTracks(Songs(), 0); }));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Mi("Rename playlist...", () => YtRenamePlaylist(id)));
            bool hidden = App.S.YtHidden.Contains(id);
            m.Items.Add(Mi(hidden ? "Unhide" : "Hide", () =>
            {
                if (hidden) App.S.YtHidden.Remove(id); else App.S.YtHidden.Add(id);
                BuildSide(); Invalidate();
                if (!hidden && !App.S.YtShowHidden) Flash("Hidden: right-click Playlists → Show hidden to see it again");
            }));
            m.Items.Add(new ToolStripMenuItem("Show hidden", null, (_, _) => { App.S.YtShowHidden = !App.S.YtShowHidden; BuildSide(); Invalidate(); }) { Checked = App.S.YtShowHidden });
            m.Items.Add(Mi("Open on YouTube Music", () => App.OpenUrl("https://music.youtube.com/playlist?list=" + id)));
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
        if (_key.Kind is ViewKind.Queue or ViewKind.Playlist or ViewKind.ShuffleMix)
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
            CoverThumbs.Loaded -= CoverCame;
            _coverTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
