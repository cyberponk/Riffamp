using System.Diagnostics;
using Riffamp.Core;
using Riffamp.Core.Audio;
using Riffamp.Core.Library;
using Riffamp.UI;
using Timer = System.Windows.Forms.Timer;

namespace Riffamp;

/// <summary>Owns the player, the playlist, the skin and the windows; every command goes through here.</summary>
public sealed class App : IDisposable
{
    public const string Version = "0.1.0";

    public Settings S { get; }
    public AudioEngine Engine { get; } = new();
    public Playlist Pl { get; } = new();
    public Skin Skin { get; private set; }
    public WindowManager Windows { get; } = new();
    public MainWindow Main { get; }
    public EqWindow EqWin { get; }
    public LibraryWindow LibWin { get; }
    public NowPlayingWindow NpWin { get; }
    public VideoWindow VideoWin { get; }
    public MusicLibrary Library { get; }
    public int Scale { get; private set; }

    readonly Skin _baseSkin;
    readonly TagLoader _tags = new();
    readonly Timer? _timer;
    readonly bool _forRender;
    int _failStreak;
    bool _fadeStop, _stopAfterCurrent, _sleepEnd;
    int _upNextStart, _upNextEnd;
    DateTime _sleepAt;
    Timer? _sleepTimer;
    ReplayGain _rg = ReplayGain.None;
    PreferencesWindow? _prefs;
    GlobalKeys? _keys;
    (bool media, bool ctrlAlt) _keysOn;
    NotifyIcon? _tray;
    readonly List<FileSystemWatcher> _watchers = new();
    string _watchKey = "";
    Timer? _watchDelay;

    /// <summary>Global hotkeys another program already holds.</summary>
    public List<string> HotkeyFailures { get; private set; } = new();
    string? _error;
    long _errorUntil;

    public App(string[] args, bool forRender = false)
    {
        _forRender = forRender;
        AppPaths.Ensure();
        if (!forRender) UI.FileTypes.ReplaceOldName(Playlist.AudioExtensions);
        S = Settings.Load();
        if (!forRender) Core.Cache.Init(S);
        _baseSkin = Skin.LoadDefault();
        Skin = _baseSkin;
        if (S.Skin != null && (File.Exists(S.Skin) || Directory.Exists(S.Skin)))
        {
            try { Skin = Skin.Load(S.Skin, _baseSkin); } catch { S.Skin = null; }
        }
        Scale = S.Scale is >= 1 and <= 4 ? S.Scale : AutoScale();

        TitleFormat.Current = S.TitleFormat;
        Engine.DeviceNumber = S.OutputDevice;
        Engine.BufferMs = S.BufferMs;
        Engine.Volume = S.Volume;
        Engine.Balance = S.Balance;
        Engine.Eq.Enabled = S.EqOn;
        Engine.Eq.Preamp = S.Preamp;
        for (int i = 0; i < 10; i++) Engine.Eq.SetBand(i, S.Bands[i]);

        Library = new MusicLibrary(AppPaths.LibraryFile);
        if (!forRender || args.Length == 0) Library.Load();
        // the folder list was lost (an old settings file) while the library still has its songs: take it back
        if (S.LibraryFolders.Count == 0 && Library.Tracks.Count > 0)
            S.LibraryFolders = Library.Roots.Count > 0 ? Library.Roots.ToList() : Library.InferRoots();
        if (File.Exists(AppPaths.PlaylistFile))
        {
            try { Pl.Add(M3u.Load(AppPaths.PlaylistFile)); } catch { }
            Pl.Current = S.Current;
            _tags.Enqueue(Pl.Items);
        }

        Main = new MainWindow(this);
        EqWin = new EqWindow(this);
        Core.YouTube.YtAccount.Load();
        Core.Radio.RadioBrowser.Remember(S.RadioFavs);
        Core.YouTube.YtMusic.ArtistsDump = () => Core.Cache.ArtistsPageFile;
        Core.YouTube.YtMusic.Diag = m => LogError("youtube: " + m);   // (pages of subscribed artists: for problems seen only signed in)
        LibWin = new LibraryWindow(this);
        NpWin = new NowPlayingWindow(this);
        VideoWin = new VideoWindow(this);
        Windows.SnapDistance = S.SnapWindows ? S.SnapDistance : 0;
        Windows.Register(Main, isMain: true);
        Windows.Register(EqWin);
        Windows.Register(LibWin);
        Windows.Register(NpWin);
        Windows.Register(VideoWin);
        // (no owners: an owned window always stays above its owner, and the main window is to be on top;
        // KeepMainOnTop does it instead)
        foreach (var w in OwnedByMain) { var ww = w; w.Activated += (_, _) => BeginKeepMainOnTop(ww); }
        Main.Activated += (_, _) => BeginKeepMainOnTop(Main);
        if (S.MainZoom > 0) Main.SetZoom(S.MainZoom);
        if (S.EqZoom > 0) EqWin.SetZoom(S.EqZoom);
        PlaceWindows();
        SetTopMost(S.OnTop);

        Engine.Ended += OnEnded;
        if (forRender)
        {
            if (args.Length > 0) { Pl.Clear(); Pl.Add(Playlist.Expand(args)); }
            return;
        }

        Main.Shown += (_, _) =>
        {
            if (S.EqVisible) EqWin.Show();
            if (S.LibVisible) LibWin.Show();
            if (S.NpVisible) NpWin.Show();
            if (S.VideoVisible) { PlaceVideo(); VideoWin.Show(); }
            ApplySettings();
            if (S.MainDocked && LibWin.Visible) DockMain(); else S.MainDocked = false;
            if (Environment.GetEnvironmentVariable("RIFFAMP_TEST_DOCK") == "pl")
            {
                // debug: the PL button twice, 3 s apart (the library hides, then shows docked again)
                var t = new Timer { Interval = 3000 };
                int n = 0;
                t.Tick += (_, _) => { LibWin.BeginInvoke(ToggleLibrary); if (++n == 2) t.Dispose(); };
                t.Start();
            }
            if (Environment.GetEnvironmentVariable("RIFFAMP_TEST_DOCK") == "cycle")
            {
                // debug: docks or undocks every 3 s, three times (to check both ways)
                var t = new Timer { Interval = 3000 };
                int n = 0;
                t.Tick += (_, _) => { if (MainDocked) LibWin.BeginInvoke(UndockMain); else LibWin.BeginInvoke(DockMain); if (++n == 3) t.Dispose(); };
                t.Start();
            }
            TopWindow.Activate();
            Main.TrackChanged();
            if (args.Length > 0) OpenArgs(args);
            else if (S.ResumeOnStart && Pl.Current >= 0)
            {
                PlayIndex(Pl.Current, countPlay: false, startAt: S.ResumeSeconds > 1 ? TimeSpan.FromSeconds(S.ResumeSeconds) : null);
            }
            if (S.LibScanOnStart && S.LibraryFolders.Count > 0) RescanLibrary();
            LibWin.YtStartup();
        };
        Main.Resize += (_, _) => OnTopWindowResize(Main);
        LibWin.Resize += (_, _) => OnTopWindowResize(LibWin);
        LibWin.Activated += (_, _) => { if (MainDocked) Main.Invalidate(); };
        LibWin.Deactivate += (_, _) => { if (MainDocked) Main.Invalidate(); };
        Windows.DragStarted += OnWindowDragStarted;
        Windows.Dragging += OnWindowDragging;
        Windows.Dropped += OnWindowDropped;
        Main.FormClosing += (_, _) => SaveAll();

        _timer = new Timer { Interval = 200 };
        _timer.Tick += OnTick;
        _timer.Start();
    }

    static int AutoScale()
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        int byDpi = (int)Math.Round(g.DpiX / 96.0);
        int byScreen = (Screen.PrimaryScreen?.Bounds.Height ?? 1080) >= 1400 ? 2 : 1;
        return Math.Clamp(Math.Max(byDpi, byScreen), 1, 4);
    }

    void PlaceWindows()
    {
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        var main = new Point(S.MainX, S.MainY);
        if (S.MainX == int.MinValue || !OnScreen(main))
            main = new Point(wa.Left + (wa.Width - Main.Width) / 2, wa.Top + Math.Max(0, (wa.Height - Main.Height - EqWin.Height - LibWin.Height) / 2));
        Main.Location = main;
        var eq = new Point(S.EqX, S.EqY);
        EqWin.Location = S.EqX == int.MinValue || !OnScreen(eq) ? new Point(main.X, main.Y + Main.Height) : eq;
        var lib = new Point(S.LibX, S.LibY);
        LibWin.Location = S.LibX == int.MinValue || !OnScreen(lib) ? new Point(main.X, main.Y + Main.Height + EqWin.Height) : lib;
        PlaceNowPlaying();
    }

    static bool OnScreen(Point p) => Screen.AllScreens.Any(sc => sc.WorkingArea.Contains(new Point(p.X + 20, p.Y + 5)));

    // ---------------------------------------------------------------- state for the windows

    public int CurrentKbps
    {
        get
        {
            var it = Pl.CurrentItem;
            if (it == null) return 0;
            if (it.Bitrate > 0) return it.Bitrate;
            try
            {
                var d = Engine.Duration.TotalSeconds;
                var file = Core.YouTube.YtMusic.IdOf(it.Path) is { } yt ? Core.YouTube.YtMusic.CachedFile(yt) : it.IsUrl ? null : it.Path;
                if (d > 1 && file != null && File.Exists(file)) return (int)(new FileInfo(file).Length * 8 / 1000 / d);
            }
            catch { }
            return 0;
        }
    }

    public string TitleText
    {
        get
        {
            if (_error != null && Environment.TickCount64 < _errorUntil) return _error;
            var it = Pl.CurrentItem ?? (Pl.Count > 0 ? Pl.Items[0] : null);
            if (it == null) return $"Riffamp {Version}";
            int idx = Pl.Items.IndexOf(it) + 1;
            var d = it.Duration ?? (Engine.IsOpen && it == Pl.CurrentItem ? Engine.Duration : (TimeSpan?)null);
            string dur = d is { } t && t > TimeSpan.Zero ? $" ({(int)t.TotalMinutes}:{t.Seconds:00})" : "";
            return $"{idx}. {it.Display}{dur}";
        }
    }

    /// <summary>Notes a problem in errors.log in Riffamp's data folder (kept under 256 KB).</summary>
    public static void LogError(string text)
    {
        try
        {
            var f = Path.Combine(AppPaths.DataDir, "errors.log");
            if (File.Exists(f) && new FileInfo(f).Length > 256 * 1024) File.Delete(f);
            File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
        }
        catch { }
    }

    void ShowError(string text) => ShowNote(text, 4000);

    /// <summary>A message in the main window's song title for a while.</summary>
    public void ShowNote(string text, int ms)
    {
        _error = text;
        _errorUntil = Environment.TickCount64 + ms;
        Main.TrackChanged();
    }

    // ---------------------------------------------------------------- timer

    public void KickTimer()
    {
        if (_timer == null) return;
        _timer.Interval = 33;
    }

    void OnTick(object? sender, EventArgs e)
    {
        bool moving = Main.Tick();
        if (_tags.TakeDirty()) { LibWin.Invalidate(); Main.Invalidate(); }
        if (_fadeStop && Engine.FadeDone) { _fadeStop = false; StopNow(); }
        bool playing = Engine.State == PlayState.Playing;
        UpdateWindowTitles();
        // fast while the analyzer moves, slow (title scroll, pause blink) otherwise
        int want = playing || moving ? 33 : 200;
        if (_timer!.Interval != want) _timer.Interval = want;
    }

    // ---------------------------------------------------------------- taskbar title

    string? _taskTitle;
    long _taskTitleSince;

    /// <summary>
    /// The taskbar button (the main window's, or the library's with the main window docked in it) shows
    /// "Artist - Title" while a song is playing or paused; scrolled when Preferences → General asks for it.
    /// </summary>
    void UpdateWindowTitles()
    {
        var song = Engine.State != PlayState.Stopped && Pl.CurrentItem is { } it ? it.Display : null;
        if (song != _taskTitle) { _taskTitle = song; _taskTitleSince = Environment.TickCount64; }
        var title = song;
        if (song != null && S.TaskbarScrollTitle)
        {
            var loop = song + "  ***  ";
            int at = (int)((Environment.TickCount64 - _taskTitleSince) / 250 % loop.Length);
            title = loop[at..] + loop[..at];
        }
        SetText(Main, MainDocked ? "Riffamp" : title ?? "Riffamp");
        SetText(LibWin, MainDocked ? title ?? "Riffamp Library" : "Riffamp Library");
        static void SetText(Form f, string t) { if (f.Text != t) f.Text = t; }
    }

    // ---------------------------------------------------------------- playback

    int _playSeq;

    /// <summary>
    /// Plays song <paramref name="i"/> of the playlist, from <paramref name="startAt"/> if given. A YouTube
    /// Music song is fetched first (into Riffamp's cache, under a second), so it starts a moment later.
    /// </summary>
    public void PlayIndex(int i, bool countPlay = true, TimeSpan? startAt = null)
    {
        if (i < 0 || i >= Pl.Count) return;
        var it = Pl.Items[i];
        Pl.CurrentItem = it;
        _fadeStop = false;
        if (i >= _upNextEnd || i < _upNextStart) _upNextEnd = _upNextStart = 0;   // played past the Up Next songs
        if (!it.TagsLoaded) TagReader.Fill(it);
        _rg = it.IsUrl || S.ReplayGainMode == 0 ? ReplayGain.None : ReplayGain.Read(it.Path);
        Engine.Gain = GainFactor();
        int seq = ++_playSeq;
        PrefetchNext();
        if (Core.YouTube.YtMusic.IdOf(it.Path) is { } ytId)
        {
            Engine.Close();
            bool firstTime = !File.Exists(Core.YouTube.YtDlp.Exe);
            ShowNote(firstTime ? "Getting yt-dlp for YouTube songs (once, 24 MB)..." : "Loading from YouTube Music...", firstTime ? 90000 : 15000);
            if (Core.YouTube.YtMusic.Find(it.Path) == null) DescribeYt(it, ytId);
            Core.YouTube.YtMusic.AudioFile(ytId, CancellationToken.None).ContinueWith(t =>
            {
                if (Main.IsDisposed) return;
                Main.BeginInvoke(() =>
                {
                    if (seq != _playSeq) return;                  // another song was asked for meanwhile
                    if (t.IsFaulted) PlayFailed(it, t.Exception!.GetBaseException());
                    else StartPlaying(it, t.Result, startAt, i);
                });
            }, TaskScheduler.Default);
        }
        else if (Core.Audio.Decoders.NeedsDecoding(it.Path))
        {
            // WavPack, Musepack, SNES music: decoded once into a WAV (a second or two), then played
            Engine.Close();
            ShowNote("Decoding...", 15000);
            Task.Run(() => Core.Audio.Decoders.DecodedFile(it.Path)).ContinueWith(t =>
            {
                if (Main.IsDisposed) return;
                Main.BeginInvoke(() =>
                {
                    if (seq != _playSeq) return;
                    if (t.IsFaulted) PlayFailed(it, t.Exception!.GetBaseException());
                    else { ShowNote("", 1); StartPlaying(it, t.Result, startAt, i); }
                });
            }, TaskScheduler.Default);
        }
        else if (it.IsUrl)
        {
            // an internet station answers in a second or several: opened on the side, then played
            Engine.Close();
            ShowNote(Core.Radio.RadioBrowser.IsStation(it.Path) ? "Tuning in..." : "Connecting...", 20000);
            if (countPlay) { Core.Radio.RadioBrowser.CountClick(it.Path); _reconnects = 0; }
            Task.Run(() => Core.Audio.AudioEngine.OpenReader(it.Path)).ContinueWith(t =>
            {
                if (Main.IsDisposed) { if (!t.IsFaulted) t.Result.Dispose(); return; }
                Main.BeginInvoke(() =>
                {
                    if (seq != _playSeq) { if (!t.IsFaulted) t.Result.Dispose(); return; }
                    if (t.IsFaulted) PlayFailed(it, t.Exception!.GetBaseException());
                    else { ShowNote("", 1); StartPlaying(it, it.Path, null, i, t.Result); }
                });
            }, TaskScheduler.Default);
        }
        else StartPlaying(it, it.Path, startAt, i);
        if (countPlay) Library.MarkPlayed(it.Path);
        UpdateTrayText();
        Main.TrackChanged();
        LibWin.Invalidate();
        KickTimer();
    }

    /// <summary>
    /// The next YouTube Music songs are fetched while this one loads and plays, so they start at once:
    /// with Shuffle, the next one (picked ahead); otherwise the next two.
    /// </summary>
    void PrefetchNext()
    {
        var ahead = new List<int>();
        int n = Pl.PeekNext(S.Shuffle, S.Repeat);
        if (n >= 0) ahead.Add(n);
        if (!S.Shuffle && n >= 0 && n + 1 < Pl.Count) ahead.Add(n + 1);
        foreach (var i in ahead)
            if (i != Pl.Current && Core.YouTube.YtMusic.IdOf(Pl.Items[i].Path) is { } id)
                _ = Core.YouTube.YtMusic.AudioFile(id, CancellationToken.None).ContinueWith(_ => { }, TaskScheduler.Default);
    }

    void StartPlaying(PlaylistItem it, string file, TimeSpan? startAt, int index, NAudio.Wave.WaveStream? opened = null)
    {
        try
        {
            Engine.Open(file, opened);
            _streamStarted = Environment.TickCount64;
            if (startAt is { } at && at > TimeSpan.Zero) Engine.Seek(at);
            Engine.Play();
            _failStreak = 0;
            _error = null;
            Main.TrackChanged();
        }
        catch (Exception ex) { PlayFailed(it, ex); return; }

    }

    /// <summary>A YouTube song known only by its address: its title, artist and length, asked from YouTube.</summary>
    void DescribeYt(PlaylistItem it, string id) =>
        Core.YouTube.YtMusic.Describe(id, CancellationToken.None).ContinueWith(t =>
        {
            if (t.IsFaulted || t.Result is not { } tr || Main.IsDisposed) return;
            Main.BeginInvoke(() =>
            {
                var fresh = tr.ToPlaylistItem();
                if (string.IsNullOrWhiteSpace(it.Title) || it.Title == it.Path) it.Title = fresh.Title;
                it.Duration ??= fresh.Duration;
                Main.TrackChanged();
                LibWin.Invalidate();
                if (it == Pl.CurrentItem) NpWin.Reload();
            });
        }, TaskScheduler.Default);

    // ---- a station that drops after playing a while is tuned in again (Soranix: after 10 s of play)
    long _streamStarted;
    int _reconnects;

    bool Reconnect()
    {
        if (Pl.CurrentItem is not { IsUrl: true } cur || Core.YouTube.YtMusic.IsYouTube(cur.Path)) return false;
        bool playedAWhile = _streamStarted != 0 && Environment.TickCount64 - _streamStarted >= 10_000;
        if (playedAWhile) _reconnects = 0;
        else if (_reconnects == 0) return false;           // it never really played: not a drop
        if (++_reconnects > 5) { _reconnects = 0; return false; }
        _streamStarted = 0;
        ShowNote("Station dropped: tuning in again...", 8000);
        int i = Pl.Current;
        Main.BeginInvoke(async () => { await Task.Delay(Math.Min(_reconnects, 3) * 1000); if (Pl.Current == i) PlayIndex(i, countPlay: false); });
        return true;
    }

    void PlayFailed(PlaylistItem it, Exception ex)
    {
        if (it == Pl.CurrentItem && Reconnect()) return;
        Engine.Close();
        LogError($"can't play {it.Path}: {ex}");
        ShowError($"Can't play {(it.IsUrl ? it.Display : Path.GetFileName(it.Path))}: {ex.Message}");
        if (++_failStreak < Math.Min(Pl.Count, 20))
        {
            int next = Pl.NextIndex(S.Shuffle, S.Repeat);
            if (next >= 0) Main.BeginInvoke(() => PlayIndex(next));
        }
        else _failStreak = 0;
    }

    float GainFactor() => _rg.Factor(S.ReplayGainMode, S.ReplayGainDefaultDb, S.ReplayGainPreampDb, S.ReplayGainNoClip);

    void OnEnded()
    {
        if (_sleepEnd)
        {
            _sleepEnd = false;
            Engine.Close();
            Main.TrackChanged();
            ShowError("SLEEP TIMER: GOOD NIGHT");
            return;
        }
        if (_stopAfterCurrent || S.ManualAdvance)
        {
            // stop here; Play goes on with the next song (manual advance) or this one again (stop after current)
            int nextIdx = _stopAfterCurrent ? Pl.Current : Pl.NextIndex(S.Shuffle, S.Repeat);
            _stopAfterCurrent = false;
            Engine.Close();
            if (nextIdx >= 0) Pl.Current = nextIdx;
            Main.TrackChanged();
            LibWin.Invalidate();
            return;
        }
        if (Reconnect()) return;
        int next = Pl.NextIndex(S.Shuffle, S.Repeat);
        if (next >= 0) PlayIndex(next);
        else { Engine.Close(); Main.Invalidate(); LibWin.Invalidate(); }
    }

    public void Play()
    {
        if (Pl.Count == 0) { OpenFilesDialog(replace: true); return; }
        if (Engine.State == PlayState.Paused) { Engine.Play(); Main.Invalidate(); return; }
        int c = Pl.Current;
        PlayIndex(c < 0 ? 0 : c);
    }

    public void Pause()
    {
        if (Engine.State == PlayState.Playing) Engine.Pause();
        else if (Engine.State == PlayState.Paused) Engine.Play();
        Main.Invalidate();
        KickTimer();
    }

    public void Stop()
    {
        if (S.FadeOnStop && !_fadeStop && Engine.State == PlayState.Playing) StopWithFade();
        else StopNow();
    }

    void StopNow()
    {
        _fadeStop = false;
        Engine.Stop();
        Main.Invalidate();
        LibWin.Invalidate();
    }

    /// <summary>Shift+V: fade out, then stop.</summary>
    public void StopWithFade()
    {
        if (Engine.State != PlayState.Playing || _fadeStop) { StopNow(); return; }
        Engine.StartFade(S.FadeOutMs);
        _fadeStop = true;
        KickTimer();
    }

    /// <summary>Ctrl+V: stop when this song ends.</summary>
    public void ToggleStopAfterCurrent() => _stopAfterCurrent = !_stopAfterCurrent;

    public void StartOfList() => Step(Pl.Count > 0 ? 0 : -1);
    public void EndOfList() => Step(Pl.Count - 1);
    public void JumpTracks(int delta) { if (Pl.Count > 0) Step(Math.Clamp(Math.Max(0, Pl.Current) + delta, 0, Pl.Count - 1)); }

    public void JumpToTime()
    {
        if (Engine.State == PlayState.Stopped) return;
        if (Dialogs.AskTime(Main, Engine.Position, Engine.Duration) is { } t) { Engine.Seek(t); Main.Invalidate(); }
    }

    public void JumpToFile()
    {
        if (Pl.Count == 0) return;
        int i = Dialogs.JumpToFile(Main, Pl.Items, Pl.Current);
        if (i >= 0) PlayIndex(i);
    }

    /// <summary>Opens a web address in the default browser.</summary>
    bool _downloading;

    /// <summary>
    /// Soranix's Download: asks where (one song: Save as, the last folder first; several: a folder, and a
    /// whole list goes into a folder named after it), then saves the YouTube Music songs as MP3s one by one.
    /// <paramref name="say"/> shows progress in the window that asked.
    /// </summary>
    public void DownloadSongs(IWin32Window owner, IReadOnlyList<Track> tracks, string? listName, Action<string> say)
    {
        var list = tracks.Where(t => Core.YouTube.YtMusic.IsYouTube(t.Path)).ToList();
        if (list.Count == 0) { say("Only YouTube Music songs can be downloaded"); return; }
        if (_downloading) { say("Already downloading: wait for it to finish"); return; }
        var start = S.DownloadFolder is { Length: > 0 } f && Directory.Exists(f) ? f : Core.YouTube.YtDownload.Folder;
        var targets = new List<string>();
        if (list.Count == 1)
        {
            using var d = new SaveFileDialog
            {
                Title = "Download as MP3", Filter = "MP3 audio (*.mp3)|*.mp3", DefaultExt = "mp3", AddExtension = true,
                InitialDirectory = start, FileName = Core.YouTube.YtDownload.FileName(list[0]), OverwritePrompt = true,
            };
            Directory.CreateDirectory(start);
            if (d.ShowDialog(owner) != DialogResult.OK) return;
            targets.Add(d.FileName);
            S.DownloadFolder = Path.GetDirectoryName(d.FileName) ?? start;
        }
        else
        {
            using var d = new FolderBrowserDialog
            {
                Description = listName != null ? $"Download {list.Count:N0} songs as MP3: choose a folder (a folder \"{listName}\" is made in it)" : $"Download {list.Count:N0} songs as MP3 into this folder",
                UseDescriptionForTitle = true, InitialDirectory = start, ShowNewFolderButton = true,
            };
            Directory.CreateDirectory(start);
            if (d.ShowDialog(owner) != DialogResult.OK) return;
            S.DownloadFolder = d.SelectedPath;
            var dir = d.SelectedPath;
            if (listName != null)
            {
                var safe = string.Concat(listName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
                if (safe.Length > 0) dir = Path.Combine(dir, safe);
            }
            targets.AddRange(list.Select(t => Path.Combine(dir, Core.YouTube.YtDownload.FileName(t))));
        }
        _downloading = true;
        var ui = Main;
        _ = Task.Run(async () =>
        {
            int ok = 0, failed = 0;
            for (int i = 0; i < list.Count; i++)
            {
                int n = i;
                ui.BeginInvoke(() => say(list.Count == 1 ? "Downloading..." : $"Downloading {n + 1:N0} of {list.Count:N0}: {list[n].Title}"));
                try { await Core.YouTube.YtDownload.Save(list[i], targets[i], overwrite: list.Count == 1, CancellationToken.None); ok++; }
                catch (Exception ex) { failed++; LogError("download " + list[i].Path + ": " + ex); }
            }
            ui.BeginInvoke(() =>
            {
                _downloading = false;
                var where = Path.GetDirectoryName(targets[0]);
                say(failed == 0 ? (ok == 1 ? $"Saved {Path.GetFileName(targets[0])}" : $"Saved {ok:N0} songs in {where}")
                    : $"Saved {ok:N0}, {failed:N0} failed (see errors.log)");
            });
        });
    }

    public void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { ShowError("Could not open the browser: " + ex.Message); }
    }

    public void OpenUrlDialog()
    {
        if (Dialogs.AskUrl(Main) is { } url) AddPaths(new[] { url }, replace: true, play: true);
    }

    public void ToggleTimeDisplay() { S.TimeRemaining = !S.TimeRemaining; Main.Invalidate(); }
    public void ToggleEasyMove() => S.EasyMove = !S.EasyMove;

    public void Next() => Step(Pl.NextIndex(S.Shuffle, wrap: true));
    public void Prev() => Step(Pl.PrevIndex(S.Shuffle));

    void Step(int idx)
    {
        if (idx < 0) return;
        if (Engine.State == PlayState.Stopped)
        {
            Engine.Close();
            Pl.Current = idx;
            Main.TrackChanged();
            LibWin.Invalidate();
        }
        else PlayIndex(idx);
    }

    public void SeekFraction(float f)
    {
        Engine.Seek(TimeSpan.FromSeconds(Engine.Duration.TotalSeconds * f));
        Main.Invalidate();
    }

    public void SeekBy(double seconds)
    {
        Engine.Seek(Engine.Position + TimeSpan.FromSeconds(seconds));
        Main.Invalidate();
    }

    public void SetVolume(float v)
    {
        Engine.Volume = v;
        S.Volume = Engine.Volume;
        Main.Invalidate();
    }

    public void SetBalance(float b)
    {
        Engine.Balance = b;
        S.Balance = Engine.Balance;
        Main.Invalidate();
    }

    public void ToggleShuffle() { S.Shuffle = !S.Shuffle; if (Pl.CurrentItem != null) PrefetchNext(); Main.Invalidate(); }
    public void ToggleRepeat() { S.Repeat = !S.Repeat; Main.Invalidate(); }

    // ---------------------------------------------------------------- equalizer

    /// <summary>Slider 0 is the preamp, 1..10 the bands.</summary>
    public void SetEq(int slider, float db)
    {
        if (slider == 0) { Engine.Eq.Preamp = db; S.Preamp = Engine.Eq.Preamp; }
        else { Engine.Eq.SetBand(slider - 1, db); S.Bands[slider - 1] = Engine.Eq.GetBand(slider - 1); }
        EqWin.Invalidate();
    }

    public void SetEqEnabled(bool on)
    {
        Engine.Eq.Enabled = on;
        S.EqOn = on;
        EqWin.Invalidate();
    }

    public void ApplyEqPreset(float[] bands)
    {
        for (int i = 0; i < 10; i++) SetEq(i + 1, bands[i]);
        SetEqEnabled(true);
    }

    // ---------------------------------------------------------------- windows

    /// <summary>
    /// A window's button: a window open but behind another program's comes to the front (instead of
    /// closing); else it opens or closes. True when it was only brought to the front.
    /// </summary>
    bool RaisedInstead(SkinForm w)
    {
        if (!w.Visible || !Obscured(w)) return false;
        if (w.WindowState == FormWindowState.Minimized) w.WindowState = FormWindowState.Normal;
        Z.SetWindowPos(w.Handle, IntPtr.Zero, 0, 0, 0, 0, Z.NoMove | Z.NoSize);
        KeepMainOnTop(w);
        return true;
    }

    /// <summary>Covered by another program's window at its middle.</summary>
    static bool Obscured(Form w)
    {
        var c = w.PointToScreen(new Point(w.ClientSize.Width / 2, w.ClientSize.Height / 2));
        var h = Z.WindowFromPoint(c);
        if (h == IntPtr.Zero) return false;
        Z.GetWindowThreadProcessId(h, out uint pid);
        return pid != (uint)Environment.ProcessId;
    }

    /// <summary>Shown or brought back: in front, under the main window.</summary>
    void Raise(SkinForm w)
    {
        Z.SetWindowPos(w.Handle, IntPtr.Zero, 0, 0, 0, 0, Z.NoMove | Z.NoSize | Z.NoActivate);
        KeepMainOnTop(w);
    }

    public void ToggleEq()
    {
        if (RaisedInstead(EqWin)) return;
        if (EqWin.Visible) EqWin.Hide(); else { EqWin.Show(); Raise(EqWin); }
        S.EqVisible = EqWin.Visible;
        Main.Invalidate();
    }

    public void ToggleLibrary()
    {
        if (!MainDocked && RaisedInstead(LibWin)) return;
        bool wasDocked = MainDocked;
        if (LibWin.Visible && MainDocked) UndockMain(keepPlace: true);   // (the main window must not go with it: it stays where it is)
        if (LibWin.Visible) { LibWin.Hide(); S.DockOnLibShow = wasDocked; }
        else
        {
            LibWin.Show();
            Raise(LibWin);
            if (S.DockOnLibShow) { S.DockOnLibShow = false; DockMain(); }   // (docked when it was hidden: docked again)
        }
        S.LibVisible = LibWin.Visible;
        Main.Invalidate();
    }

    /// <summary>The Now Playing window (cover art, lyrics): its saved place, else beside the library.</summary>
    void PlaceNowPlaying()
    {
        var np = new Point(S.NpX, S.NpY);
        if (S.NpX != int.MinValue && OnScreen(np)) { NpWin.Location = np; return; }
        var wa = Screen.FromControl(LibWin).WorkingArea;
        int x = LibWin.Right;
        if (x + NpWin.Width > wa.Right) x = Math.Max(wa.Left, LibWin.Left - NpWin.Width);
        NpWin.Location = new Point(x, Math.Min(LibWin.Top, Math.Max(wa.Top, wa.Bottom - NpWin.Height)));
    }

    public void ToggleNowPlaying()
    {
        if (RaisedInstead(NpWin)) return;
        if (NpWin.Visible) NpWin.Hide();
        else
        {
            if (S.NpX == int.MinValue) PlaceNowPlaying();
            NpWin.Show();
            Raise(NpWin);
        }
        S.NpVisible = NpWin.Visible;
        SaveLayout();
    }

    /// <summary>The video window: its saved place, else above the Now Playing window or beside the main one.</summary>
    void PlaceVideo()
    {
        var at = new Point(S.VideoX, S.VideoY);
        if (S.VideoX != int.MinValue && OnScreen(at)) { VideoWin.Location = at; return; }
        var wa = Screen.FromControl(Main).WorkingArea;
        int x = TopWindow.Right, y = TopWindow.Top;
        if (x + VideoWin.Width > wa.Right) x = Math.Max(wa.Left, TopWindow.Left - VideoWin.Width);
        VideoWin.Location = new Point(x, Math.Clamp(y, wa.Top, Math.Max(wa.Top, wa.Bottom - VideoWin.Height)));
    }

    public void ToggleVideo()
    {
        if (RaisedInstead(VideoWin)) return;
        if (VideoWin.Visible) VideoWin.Hide();
        else
        {
            PlaceVideo();
            VideoWin.Show();
            Raise(VideoWin);
            if (Core.YouTube.YtMusic.IdOf(Pl.CurrentItem?.Path) == null) ShowNote("THE VIDEO SHOWS FOR YOUTUBE MUSIC SONGS", 3000);
        }
        S.VideoVisible = VideoWin.Visible;
        SaveLayout();
    }

    /// <summary>The library's Now Playing button: shows the window (or brings it forward).</summary>
    public void ShowNowPlaying()
    {
        if (!NpWin.Visible) ToggleNowPlaying(); else NpWin.Activate();
    }

    void SetTopMost(bool on)
    {
        S.OnTop = on;
        foreach (var w in Windows.Windows) if (w.TopLevel && w.TopMost != on) w.TopMost = on;
        if (_prefs != null) _prefs.TopMost = on;
    }

    /// <summary>1..4, or 0 to follow the screen. Also undoes the windows' own zoom.</summary>
    public void SetScale(int n)
    {
        int target = n == 0 ? AutoScale() : Math.Clamp(n, 1, 4);
        int old = Scale;
        S.Scale = n;
        S.MainZoom = S.EqZoom = 0;
        Scale = target;
        Windows.Rescale(old, target);
    }

    // ---------------------------------------------------------------- preferences

    public void ShowPreferences(string? page = null)
    {
        if (_prefs is { IsDisposed: false })
        {
            if (page != null) _prefs.SelectPage(page);
            _prefs.Activate();
            return;
        }
        _prefs = new PreferencesWindow(this, page) { TopMost = S.OnTop };
        _prefs.FormClosed += (_, _) => _prefs = null;
        _prefs.Show();
    }

    /// <summary>Puts the settings into effect (called after every change in Preferences).</summary>
    public void ApplySettings()
    {
        TitleFormat.Current = S.TitleFormat;
        Windows.SnapDistance = S.SnapWindows ? Math.Max(1, S.SnapDistance) : 0;
        SetTopMost(S.OnTop);
        Engine.Gain = GainFactor();
        if (Engine.DeviceNumber != S.OutputDevice || Engine.BufferMs != S.BufferMs)
        {
            Engine.DeviceNumber = S.OutputDevice;
            Engine.BufferMs = S.BufferMs;
            RestartOutput();
        }
        Main.ApplyVisSettings();
        if (!_forRender)
        {
            ApplyTaskbar();
            ApplyHotkeys();
            ApplyWatch();
        }
        foreach (var w in Windows.Windows) w.Invalidate();
    }

    /// <summary>A new device or buffer: open the song again where it was.</summary>
    void RestartOutput()
    {
        if (!Engine.IsOpen || Pl.CurrentItem == null) return;
        var state = Engine.State;
        var pos = Engine.Position;
        if (state == PlayState.Stopped) { Engine.Close(); return; }
        PlayIndex(Pl.Current, countPlay: false);
        Engine.Seek(pos);
        if (state == PlayState.Paused) Engine.Pause();
    }

    /// <summary>The playlist's titles again, after the title format changed.</summary>
    public void RetitlePlaylist()
    {
        var reread = new List<PlaylistItem>();
        foreach (var it in Pl.Items)
        {
            if (Library.Find(it.Path) is { } t) it.Title = t.ToPlaylistItem().Title;
            else if (!it.IsUrl) { it.TagsLoaded = false; reread.Add(it); }
        }
        _tags.Enqueue(reread);
        Pl.RaiseChanged();
        Main.TrackChanged();
    }

    public void ResetPlayCounts() => Library.ResetStats();

    // ---------------------------------------------------------------- the main window inside the library

    /// <summary>The main window sits inside the library, left of its splitter, above its tree.</summary>
    public bool MainDocked { get; private set; }

    /// <summary>The window that stands for the app (taskbar, minimize, tray): the library while the main window is inside it.</summary>
    public Form TopWindow => MainDocked ? LibWin : Main;

    DockHint? _hint;

    bool NearDock(out Rectangle target)
    {
        target = Rectangle.Empty;
        if (MainDocked || !LibWin.Visible || !Main.TopLevel) return false;
        target = LibWin.DockTargetScreen;
        int reach = 40 * Scale;
        return Math.Abs(Main.Left - target.Left) <= reach && Math.Abs(Main.Top - target.Top) <= reach;
    }

    SkinForm[] OwnedByMain => new SkinForm[] { EqWin, LibWin, NpWin, VideoWin };

    static class Z
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        public const uint NoSize = 0x1, NoMove = 0x2, NoActivate = 0x10;
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point p);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    }

    bool _keepQueued;
    void BeginKeepMainOnTop(Form? active = null)
    {
        if (_keepQueued || !Main.IsHandleCreated) return;
        _keepQueued = true;
        Main.BeginInvoke(() => { _keepQueued = false; KeepMainOnTop(active ?? Form.ActiveForm); });
    }

    /// <summary>
    /// Riffamp's windows come forward together (as owned windows did), the main window (the library
    /// while it is docked in it) on top and <paramref name="active"/> just under it; none takes the focus.
    /// </summary>
    void KeepMainOnTop(Form? active = null)
    {
        var top = TopWindow;
        if (!top.Visible || top.WindowState == FormWindowState.Minimized) return;
        var order = OwnedByMain.Where(w => w != top && w != active && w.Visible && w.TopLevel).Cast<Form>().ToList();
        if (active != null && active != top && active.Visible && active.TopLevel) order.Add(active);
        order.Add(top);
        foreach (var w in order) Z.SetWindowPos(w.Handle, IntPtr.Zero, 0, 0, 0, 0, Z.NoMove | Z.NoSize | Z.NoActivate);
    }

    List<SkinForm>? _hiddenByMinimize;

    // the windows used to go and come back with the main window as its owned windows: now done here
    void OnTopWindowResize(Form f)
    {
        if (f != TopWindow) return;
        if (f.WindowState == FormWindowState.Minimized)
        {
            if (S.TaskbarMode == 1) { HideToTray(); return; }
            _hiddenByMinimize ??= OwnedByMain.Where(w => w != f && w.Visible && w.TopLevel).ToList();
            foreach (var w in _hiddenByMinimize) w.Hide();
        }
        else if (_hiddenByMinimize != null)
        {
            foreach (var w in _hiddenByMinimize) w.Show();
            _hiddenByMinimize = null;
            BeginKeepMainOnTop();
        }
    }

    // the main window dragged: above the others
    void OnWindowDragStarted(SkinForm f)
    {
        if (f != Main || MainDocked) return;
        Main.BringToFront();
    }

    // dragging the main window to the library's top-left corner shows where it would go, and the main
    // window lets it be seen through
    void OnWindowDragging(SkinForm f)
    {
        if (f != Main) return;
        bool near = NearDock(out var t);
        if (near) { _hint ??= new DockHint(); _hint.ShowAt(t); } else _hint?.Hide();
        double want = near ? 0.6 : 1.0;
        if (Main.Opacity != want) Main.Opacity = want;
        _hint?.BringToFront();
    }

    void OnWindowDropped(SkinForm f)
    {
        if (f != Main) return;
        bool dock = _hint is { Visible: true } && NearDock(out _);
        _hint?.Hide();
        if (Main.Opacity != 1.0) Main.Opacity = 1.0;
        if (dock) DockMain();
        else BeginKeepMainOnTop();
    }

    public void DockMain()
    {
        if (MainDocked) return;
        if (!LibWin.Visible) { LibWin.Show(); S.LibVisible = true; }
        if (Main.WindowState != FormWindowState.Normal) Main.WindowState = FormWindowState.Normal;
        RecordLayout();   // (where it was, to go back there)
        MainDocked = true;
        // the library becomes the window the others belong to and the one on the taskbar
        Main.ShowInTaskbar = false;
        Main.Cursor = Cursors.Default;   // (its own: else it shows the library's, the splitter's arrows)
        Main.TopLevel = false;
        LibWin.Controls.Add(Main);
        ApplyTaskbar();
        Main.Show();
        Main.BringToFront();
        LibWin.Relayout();
        FitDockedMain();
        SaveLayout();
    }

    /// <summary>Docked: the main window as wide as the library's sidebar, at its top.</summary>
    public void FitDockedMain()
    {
        if (!MainDocked) return;
        var r = LibWin.DockRect;
        if (r.Width <= 0) return;
        Main.SetZoomFree(r.Width / (double)Main.LW);
        Main.Location = r.Location;
        Main.Invalidate();
    }

    public void UndockMain() => UndockMain(keepPlace: false);

    /// <summary><paramref name="keepPlace"/>: it stays where it is on the screen (PL hides the library under it).</summary>
    public void UndockMain(bool keepPlace)
    {
        if (!MainDocked) return;
        var lib = LibWin.Bounds;
        var here = LibWin.PointToScreen(Main.Location);
        var shown = new SkinForm[] { EqWin, LibWin, NpWin, VideoWin }.Where(w => w.Visible).ToList();
        LibWin.Controls.Remove(Main);
        MainDocked = false;
        Main.TopLevel = true;
        Main.SetZoom(S.MainZoom);
        // back where it was before, else just above the library
        var at = new Point(S.MainX, S.MainY);
        if (S.MainX == int.MinValue || !OnScreen(at) || lib.IntersectsWith(new Rectangle(at, Main.Size)))
        {
            var wa = Screen.FromRectangle(lib).WorkingArea;
            at = new Point(lib.Left, Math.Max(wa.Top, lib.Top - Main.Height));
        }
        Main.Location = keepPlace && OnScreen(here) ? here : at;
        LibWin.ShowInTaskbar = false;
        ApplyTaskbar();
        Main.Show();
        SetTopMost(S.OnTop);
        LibWin.Relayout();
        // the windows that were open stay open and in sight
        foreach (var w in shown) { if (!w.Visible) w.Show(); w.BringToFront(); }
        Main.Activate();
        KeepMainOnTop();
        SaveLayout();
    }

    // ---------------------------------------------------------------- taskbar, tray, hotkeys, folder watching

    void ApplyTaskbar()
    {
        bool taskbar = S.TaskbarMode != 1, tray = S.TaskbarMode != 0;
        if (TopWindow.ShowInTaskbar != taskbar) TopWindow.ShowInTaskbar = taskbar;
        if (tray && _tray == null)
        {
            var m = new ContextMenuStrip();
            m.Items.Add(Item("Show Riffamp", ShowFromTray));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Item("Previous", Prev));
            m.Items.Add(Item("Play", Play));
            m.Items.Add(Item("Pause", Pause));
            m.Items.Add(Item("Stop", Stop));
            m.Items.Add(Item("Next", Next));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Item("Preferences...", () => ShowPreferences()));
            m.Items.Add(Item("Exit", () => Main.Close()));
            _tray = new NotifyIcon { Icon = SkinForm.AppIcon, ContextMenuStrip = m, Visible = true };
            _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };
            UpdateTrayText();
        }
        else if (!tray && _tray != null)
        {
            _tray.Visible = false;
            _tray.ContextMenuStrip?.Dispose();
            _tray.Dispose();
            _tray = null;
            if (!Main.Visible) ShowFromTray();
        }
    }

    void UpdateTrayText()
    {
        if (_tray == null) return;
        var t = Pl.CurrentItem?.Display is { } d ? $"{d} - Riffamp" : "Riffamp";
        _tray.Text = t.Length > 127 ? t[..124] + "..." : t;
    }

    void HideToTray()
    {
        foreach (var w in Windows.Windows) w.Hide();
    }

    void ShowFromTray()
    {
        if (MainDocked) LibWin.Show();
        Main.Show();
        if (TopWindow.WindowState == FormWindowState.Minimized) TopWindow.WindowState = FormWindowState.Normal;
        if (S.EqVisible) EqWin.Show();
        if (S.LibVisible) LibWin.Show();
        TopWindow.Activate();
    }

    void ApplyHotkeys()
    {
        var want = (S.MediaKeys, S.GlobalHotkeys);
        if (_keys != null && want == _keysOn) return;
        _keys ??= new GlobalKeys(OnGlobalKey);
        HotkeyFailures = _keys.Apply(S.MediaKeys, S.GlobalHotkeys);
        _keysOn = want;
    }

    void OnGlobalKey(GlobalKeys.Act a)
    {
        switch (a)
        {
            case GlobalKeys.Act.PlayPause: if (Engine.State == PlayState.Stopped) Play(); else Pause(); break;
            case GlobalKeys.Act.Play: Play(); break;
            case GlobalKeys.Act.Pause: Pause(); break;
            case GlobalKeys.Act.Stop: Stop(); break;
            case GlobalKeys.Act.Next: Next(); break;
            case GlobalKeys.Act.Prev: Prev(); break;
            case GlobalKeys.Act.VolUp: SetVolume(Engine.Volume + S.VolumeStep / 100f); break;
            case GlobalKeys.Act.VolDown: SetVolume(Engine.Volume - S.VolumeStep / 100f); break;
            case GlobalKeys.Act.Fwd: SeekBy(S.SeekStep); break;
            case GlobalKeys.Act.Back: SeekBy(-S.SeekStep); break;
        }
    }

    /// <summary>Watches the music folders; changes start a rescan a few seconds after things calm down.</summary>
    void ApplyWatch()
    {
        var key = S.LibWatch ? string.Join("|", S.LibraryFolders) : "";
        if (key == _watchKey) return;
        _watchKey = key;
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
        if (!S.LibWatch) return;
        if (_watchDelay == null)
        {
            _watchDelay = new Timer { Interval = 4000 };
            _watchDelay.Tick += (_, _) =>
            {
                if (Library.Scanning) return;   // try again at the next tick
                _watchDelay.Stop();
                RescanLibrary();
            };
        }
        foreach (var dir in S.LibraryFolders)
        {
            try
            {
                var w = new FileSystemWatcher(dir)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                };
                FileSystemEventHandler h = (_, e) => OnFolderChange(e.FullPath);
                w.Created += h; w.Changed += h; w.Deleted += h;
                w.Renamed += (_, e) => OnFolderChange(e.FullPath);
                w.Error += (_, _) => OnFolderChange("");
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch { /* folder offline or not watchable (some network drives): rescans still work */ }
        }
    }

    void OnFolderChange(string path)
    {
        // only audio files and folders matter (folder renames/deletes have no extension)
        var ext = Path.GetExtension(path);
        if (path.Length > 0 && ext.Length > 0 && !Playlist.IsAudio(path)) return;
        Main.BeginInvoke(() => { _watchDelay!.Stop(); _watchDelay.Start(); });
    }

    public void LoadSkin(string? path)
    {
        try
        {
            var ns = path == null ? _baseSkin : Skin.Load(path, _baseSkin);
            var old = Skin;
            Skin = ns;
            S.Skin = path;
            if (old != _baseSkin && old != ns) old.Dispose();
            foreach (var w in Windows.Windows) w.Invalidate();
        }
        catch (Exception ex)
        {
            UI.SkinMessage.Tell(this, Main, "Skin", $"This skin can't be loaded:\n{ex.Message}");
        }
    }

    public static IEnumerable<string> ListSkins()
    {
        foreach (var dir in new[] { AppPaths.BundledSkins, AppPaths.UserSkins })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir, "*.wsz").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                if (!(dir == AppPaths.BundledSkins && Path.GetFileName(f).Equals("Classic.wsz", StringComparison.OrdinalIgnoreCase)))
                    yield return f;
            foreach (var d in Directory.EnumerateDirectories(dir))
                if (File.Exists(Path.Combine(d, "main.bmp"))) yield return d;
        }
    }

    // ---------------------------------------------------------------- files

    public async void AddPaths(IEnumerable<string> paths, bool replace, bool play, int insertAt = -1)
    {
        var list = paths.ToArray();
        var items = await Task.Run(() => Playlist.Expand(list));
        if (items.Count == 0) return;
        if (replace)
        {
            Engine.Close();
            Pl.Clear();
            insertAt = -1;
        }
        Pl.Add(items, insertAt);
        _tags.Enqueue(items);
        if (play) PlayIndex(Pl.Items.IndexOf(items[0]));
        Main.Invalidate();
    }

    string AudioFilter => "Audio files|" + string.Join(';', Playlist.AudioExtensions.Concat(Playlist.PlaylistExtensions).Select(e => "*" + e)) + "|All files|*.*";

    public void OpenFilesDialog(bool replace)
    {
        using var d = new OpenFileDialog { Multiselect = true, Title = replace ? "Play files" : "Add files", Filter = AudioFilter };
        if (d.ShowDialog(Main) == DialogResult.OK) AddPaths(d.FileNames, replace, play: replace);
    }

    public void OpenFolderDialog(bool replace)
    {
        using var d = new FolderBrowserDialog { Description = replace ? "Play a folder" : "Add a folder", UseDescriptionForTitle = true };
        if (d.ShowDialog(Main) == DialogResult.OK) AddPaths(new[] { d.SelectedPath }, replace, play: replace);
    }

    public void FillAddMenu(ToolStripItemCollection items)
    {
        items.Add("Add files...", null, (_, _) => OpenFilesDialog(false));
        items.Add("Add folder...", null, (_, _) => OpenFolderDialog(false));
    }

    public void FillListMenu(ToolStripItemCollection items)
    {
        items.Add("New playlist", null, (_, _) => { Engine.Close(); Pl.Clear(); Main.TrackChanged(); });
        items.Add("Open playlist...", null, (_, _) =>
        {
            using var d = new OpenFileDialog { Title = "Open playlist", Filter = "Playlists|*.m3u;*.m3u8|All files|*.*" };
            if (d.ShowDialog(Main) == DialogResult.OK) AddPaths(new[] { d.FileName }, replace: true, play: false);
        });
        items.Add("Save playlist...", null, (_, _) =>
        {
            using var d = new SaveFileDialog { Title = "Save playlist", Filter = "Playlist (UTF-8)|*.m3u8|Playlist|*.m3u", DefaultExt = "m3u8" };
            if (d.ShowDialog(Main) != DialogResult.OK) return;
            try { M3u.Save(d.FileName, Pl.Items); }
            catch (Exception ex) { UI.SkinMessage.Tell(this, Main, "Riffamp", ex.Message); }
        });
    }

    public void ShowInFolder(string p)
    {
        if (Directory.Exists(p)) { Process.Start("explorer.exe", $"\"{p}\""); return; }
        if (File.Exists(p)) Process.Start("explorer.exe", $"/select,\"{p}\"");
    }

    public void RemoveMissing()
    {
        Pl.Items.RemoveAll(it => !it.IsUrl && !File.Exists(it.Path));
        if (Pl.CurrentItem != null && !Pl.Items.Contains(Pl.CurrentItem)) Pl.CurrentItem = null;
        Pl.RaiseChanged();
    }

    /// <summary>Files sent by a second Riffamp (opened from Explorer, for example). Called on the pipe thread.</summary>
    public void OnRemoteArgs(string[] lines)
    {
        Main.BeginInvoke(() =>
        {
            var files = lines.Where(l => l != SingleInstance.ShowCommand).ToArray();
            if (files.Any(SingleInstance.IsExit)) { Main.Close(); return; }
            bool enqueue = files.Length > 0 && SingleInstance.IsSwitch(files[0]);
            if (!enqueue)
            {
                if (!Main.Visible) ShowFromTray();
                if (TopWindow.WindowState == FormWindowState.Minimized) TopWindow.WindowState = FormWindowState.Normal;
                TopWindow.Activate();
            }
            OpenArgs(files);
        });
    }

    /// <summary>Files from the command line: play them, or with /ADD first, add them to the end.</summary>
    void OpenArgs(string[] args)
    {
        bool enqueue = args.Length > 0 && SingleInstance.IsSwitch(args[0]);
        var files = args.Where(a => !SingleInstance.IsSwitch(a)).ToArray();
        if (files.Length == 0) return;
        if (enqueue) AddPaths(files, replace: false, play: Pl.Count == 0);
        else AddPaths(files, replace: true, play: true);
    }

    // ---------------------------------------------------------------- library

    /// <summary>The play queue (the playlist) as library tracks, for the library's Now playing view.</summary>
    public IReadOnlyList<Track> QueueTracks() => Pl.Items.Select(it => Library.Find(it.Path) ?? Track.FromItem(it)).ToList();

    /// <summary>Replaces the queue with <paramref name="tracks"/> and plays the one at <paramref name="start"/>.</summary>
    public void PlayTracks(IReadOnlyList<Track> tracks, int start)
    {
        if (tracks.Count == 0) return;
        Engine.Close();
        Pl.Clear();
        Pl.Add(tracks.Select(t => t.ToPlaylistItem()).ToList());
        PlayIndex(Math.Clamp(start, 0, Pl.Count - 1));
    }

    /// <summary>Mixes songs at random into the songs still to come (a shuffled mix that is still being gathered).</summary>
    public void MixIntoQueue(IReadOnlyList<Track> tracks, bool runs)
    {
        if (tracks.Count == 0) return;
        if (Pl.Count == 0) { Enqueue(tracks); return; }
        Pl.MixIn(tracks.Select(t => t.ToPlaylistItem()).ToList(), Pl.Current + 1, runs);
        Main.Invalidate();
    }

    public void Enqueue(IReadOnlyList<Track> tracks)
    {
        if (tracks.Count == 0) return;
        bool start = Pl.Count == 0;
        Pl.Add(tracks.Select(t => t.ToPlaylistItem()).ToList());
        if (start) PlayIndex(0); else Main.Invalidate();
    }

    /// <summary>
    /// Soranix's "Add to queue": the songs play after this one, in the order they were added
    /// (after songs queued before them), then the list goes on.
    /// </summary>
    public void AddToQueue(IReadOnlyList<Track> tracks)
    {
        if (tracks.Count == 0) return;
        if (Pl.Count == 0) { Enqueue(tracks); return; }
        int at = Math.Max(Pl.Current + 1, _upNextEnd);
        if (_upNextEnd == 0) _upNextStart = at;
        Pl.Add(tracks.Select(t => t.ToPlaylistItem()).ToList(), Math.Min(at, Pl.Count));
        _upNextEnd = at + tracks.Count;
        Main.Invalidate();
    }

    // ---------------------------------------------------------------- sleep timer (Soranix)

    public void SetSleep(int minutes, bool endOfSong = false)
    {
        _sleepTimer?.Stop();
        _sleepAt = default;
        _sleepEnd = endOfSong;
        if (minutes > 0)
        {
            _sleepAt = DateTime.Now.AddMinutes(minutes);
            _sleepTimer ??= new Timer { Interval = 1000 };
            _sleepTimer.Tick -= OnSleepTick;
            _sleepTimer.Tick += OnSleepTick;
            _sleepTimer.Start();
        }
    }

    void OnSleepTick(object? s, EventArgs e)
    {
        if (_sleepAt == default || DateTime.Now < _sleepAt) return;
        _sleepTimer!.Stop();
        _sleepAt = default;
        if (Engine.State == PlayState.Playing) Pause();
        ShowError("SLEEP TIMER: GOOD NIGHT");
    }

    public ToolStripItem[] SleepMenuItems()
    {
        int left = _sleepAt == default ? 0 : (int)Math.Ceiling((_sleepAt - DateTime.Now).TotalMinutes);
        var list = new List<ToolStripItem>();
        foreach (var m in new[] { 5, 15, 30, 45, 60, 90 })
        {
            int k = m;
            list.Add(Item(m == 90 ? "1 hour 30" : m + " minutes", () => SetSleep(k), _sleepAt != default && left <= k && left > k - (k <= 5 ? 5 : k <= 15 ? 10 : 15)));
        }
        list.Add(Item("End of this song", () => SetSleep(0, endOfSong: true), _sleepEnd));
        list.Add(new ToolStripSeparator());
        var off = Item(_sleepAt != default ? $"Turn off ({left} min left)" : "Turn off", () => SetSleep(0));
        off.Enabled = _sleepAt != default || _sleepEnd;
        list.Add(off);
        return list.ToArray();
    }

    // ---------------------------------------------------------------- library song actions

    public void ToggleFavorite(IReadOnlyList<Track> tracks)
    {
        var lib = tracks.Where(t => Library.Find(t.Path) == t).ToList();
        if (lib.Count == 0) return;
        bool on = !lib.All(t => t.Rating > 0);
        foreach (var t in lib) t.Rating = (byte)(on ? 5 : 0);
        Library.Touch();
    }

    /// <summary>Takes songs out of the library; the files stay where they are.</summary>
    public void RemoveFromLibrary(IReadOnlyList<Track> tracks) => Library.Remove(tracks.Where(t => Library.Find(t.Path) == t));

    public void CopyText(string text)
    {
        try { Clipboard.SetText(text); } catch { }
    }

    public void NewPlaylistWith(IReadOnlyList<Track> tracks, IWin32Window? owner = null)
    {
        var name = Dialogs.AskText(owner ?? LibWin, "New playlist", "Name of the new playlist:", "My playlist");
        if (name == null) return;
        name = MyPlaylists.CleanName(name);
        int n = 2;
        var baseName = name;
        while (MyPlaylists.Exists(name)) name = $"{baseName} ({n++})";
        MyPlaylists.Create(name, tracks);
    }

    public void RemoveFromQueue(IEnumerable<int> rows)
    {
        var set = rows.Where(i => i >= 0 && i < Pl.Count).OrderByDescending(i => i).ToList();
        if (set.Count == 0) return;
        foreach (var i in set)
        {
            if (Pl.Items[i] == Pl.CurrentItem) { Engine.Close(); Pl.CurrentItem = null; }
            Pl.Items.RemoveAt(i);
        }
        Pl.RaiseChanged();
        Main.TrackChanged();
    }

    public void ClearQueue()
    {
        Engine.Close();
        Pl.Clear();
        Main.TrackChanged();
    }

    public void SaveQueueDialog()
    {
        using var d = new SaveFileDialog { Title = "Save playlist", Filter = "Playlist (UTF-8)|*.m3u8|Playlist|*.m3u", DefaultExt = "m3u8" };
        if (d.ShowDialog(LibWin) != DialogResult.OK) return;
        try { M3u.Save(d.FileName, Pl.Items); }
        catch (Exception ex) { UI.SkinMessage.Tell(this, LibWin, "Riffamp", ex.Message); }
    }

    public void AddLibraryFolderDialog(IWin32Window? owner = null)
    {
        using var d = new FolderBrowserDialog { Description = "Add a music folder to the library", UseDescriptionForTitle = true };
        if (d.ShowDialog(owner ?? (LibWin.Visible ? LibWin : Main)) == DialogResult.OK) AddLibraryFolder(d.SelectedPath);
    }

    public void AddLibraryFolder(string path)
    {
        path = Path.GetFullPath(path).TrimEnd('\\', '/');
        if (path.Length == 2 && path[1] == ':') path += "\\";
        var norm = path.TrimEnd('\\');
        // already covered by a folder in the list
        if (S.LibraryFolders.Any(r => LibraryViews.IsUnder(norm, r.TrimEnd('\\')))) { LibWin.ShowView(new ViewKey(ViewKind.Folder, norm)); return; }
        // the new folder holds folders already in the list: it replaces them
        S.LibraryFolders.RemoveAll(r => LibraryViews.IsUnder(r.TrimEnd('\\'), norm));
        S.LibraryFolders.Add(path);
        S.Save();
        LibWin.FolderAdded(norm);
        RescanLibrary();
    }

    public void RemoveLibraryFolder(string root)
    {
        S.LibraryFolders.RemoveAll(r => string.Equals(r.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase));
        S.Save();
        LibWin.InvalidateTree();
        RescanLibrary();
    }

    public async void RescanLibrary(bool force = false)
    {
        if (Library.Scanning) { Library.CancelScan(); while (Library.Scanning) await Task.Delay(50); }
        try { await Library.ScanAsync(S.LibraryFolders.ToList(), force); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ShowError($"Library scan failed: {ex.Message}"); }
        LibWin.Invalidate();
        // a scan leaves tag-reader garbage behind: give it back once, not on every allocation
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    // ---------------------------------------------------------------- keys and menus

    public bool HandleKey(KeyEventArgs e)
    {
        bool none = !e.Control && !e.Alt && !e.Shift, ctrl = e.Control && !e.Alt && !e.Shift;
        switch (e.KeyCode)
        {
            case Keys.Z when none: Prev(); return true;
            case Keys.Z when ctrl: StartOfList(); return true;
            case Keys.X when none: Play(); return true;
            case Keys.C when none: Pause(); return true;
            case Keys.V when none: Stop(); return true;
            case Keys.V when e.Shift && !e.Control && !e.Alt: StopWithFade(); return true;
            case Keys.V when ctrl: ToggleStopAfterCurrent(); return true;
            case Keys.B when none: Next(); return true;
            case Keys.B when ctrl: EndOfList(); return true;
            case Keys.L when ctrl: OpenUrlDialog(); return true;
            case Keys.L when !e.Control && !e.Alt:
                if (e.Shift) OpenFolderDialog(true); else OpenFilesDialog(true);
                return true;
            case Keys.J when none: JumpToFile(); return true;
            case Keys.J when ctrl: JumpToTime(); return true;
            case Keys.NumPad1 when none: JumpTracks(-10); return true;
            case Keys.NumPad3 when none: JumpTracks(10); return true;
            case Keys.Left when !e.Alt: SeekBy(-S.SeekStep); return true;
            case Keys.Right when !e.Alt: SeekBy(S.SeekStep); return true;
            case Keys.Up when !e.Alt: SetVolume(Engine.Volume + S.VolumeStep / 100f); return true;
            case Keys.Down when !e.Alt: SetVolume(Engine.Volume - S.VolumeStep / 100f); return true;
            case Keys.S when none: ToggleShuffle(); return true;
            case Keys.R when none: ToggleRepeat(); return true;
            case Keys.G when e.Alt: ToggleEq(); return true;
            case Keys.E when e.Alt: ToggleLibrary(); return true;
            case Keys.N when e.Alt: ToggleNowPlaying(); return true;
            case Keys.V when e.Alt: ToggleVideo(); return true;
            case Keys.P when ctrl: ShowPreferences(); return true;
            case Keys.T when ctrl: ToggleTimeDisplay(); return true;
            case Keys.A when ctrl: SetTopMost(!S.OnTop); return true;
            case Keys.E when ctrl: ToggleEasyMove(); return true;
            case Keys.D when ctrl: SetScale(Scale == 1 ? 2 : 1); return true;
        }
        return false;
    }

    static ToolStripMenuItem Item(string text, Action onClick, bool check = false, string? keys = null)
    {
        var i = new ToolStripMenuItem(text, null, (_, _) => onClick()) { Checked = check };
        if (keys != null) i.ShortcutKeyDisplayString = keys;
        return i;
    }

    static ToolStripMenuItem Sub(string text, params ToolStripItem[] items)
    {
        var m = new ToolStripMenuItem(text);
        m.DropDownItems.AddRange(items);
        return m;
    }

    ToolStripMenuItem SkinsMenu()
    {
        var skins = new ToolStripMenuItem("Skins");
        skins.DropDownItems.Add(Item("Skin settings...", () => ShowPreferences("Skins"), keys: "Alt+S"));
        skins.DropDownItems.Add(new ToolStripSeparator());
        skins.DropDownItems.Add(Item("Classic (built in)", () => LoadSkin(null), Skin == _baseSkin));
        foreach (var path in ListSkins())
        {
            var p = path;
            skins.DropDownItems.Add(Item(Path.GetFileNameWithoutExtension(p), () => LoadSkin(p),
                string.Equals(Skin.Path, p, StringComparison.OrdinalIgnoreCase)));
        }
        skins.DropDownItems.Add(new ToolStripSeparator());
        skins.DropDownItems.Add(Item("Load skin...", () =>
        {
            using var d = new OpenFileDialog { Title = "Load skin", Filter = "Classic skins|*.wsz;*.zip" };
            if (d.ShowDialog(Main) == DialogResult.OK) LoadSkin(d.FileName);
        }));
        skins.DropDownItems.Add(Item("Open skins folder", () => Process.Start("explorer.exe", $"\"{AppPaths.UserSkins}\"")));
        return skins;
    }

    void SetVis(Action change)
    {
        change();
        Main.ApplyVisSettings();
    }

    /// <summary>The visualizer's options (right-click on it, or Main menu → Visualization).</summary>
    public void FillVisMenu(ToolStripItemCollection items)
    {
        string[] speeds = { "Slowest", "Slow", "Moderate", "Fast", "Fastest" };
        items.Add(Item("Spectrum analyzer", () => SetVis(() => S.VisMode = 0), S.VisMode == 0));
        items.Add(Item("Oscilloscope", () => SetVis(() => S.VisMode = 1), S.VisMode == 1));
        items.Add(Item("Off", () => SetVis(() => S.VisMode = 2), S.VisMode == 2));
        items.Add(new ToolStripSeparator());
        items.Add(Sub("Analyzer colours",
            Item("Normal", () => SetVis(() => S.VisStyle = 0), S.VisStyle == 0),
            Item("Fire", () => SetVis(() => S.VisStyle = 1), S.VisStyle == 1),
            Item("Line", () => SetVis(() => S.VisStyle = 2), S.VisStyle == 2)));
        items.Add(Sub("Bands",
            Item("Thick", () => SetVis(() => S.VisThinBands = false), !S.VisThinBands),
            Item("Thin", () => SetVis(() => S.VisThinBands = true), S.VisThinBands)));
        items.Add(Item("Show peaks", () => SetVis(() => S.VisPeaks = !S.VisPeaks), S.VisPeaks));
        items.Add(Sub("Bars fall", speeds.Select((n, i) => (ToolStripItem)Item(n, () => SetVis(() => S.VisFalloff = i), S.VisFalloff == i)).ToArray()));
        items.Add(Sub("Peaks fall", speeds.Select((n, i) => (ToolStripItem)Item(n, () => SetVis(() => S.VisPeakFalloff = i), S.VisPeakFalloff == i)).ToArray()));
        items.Add(Sub("Oscilloscope style",
            Item("Dots", () => SetVis(() => S.VisOscStyle = 0), S.VisOscStyle == 0),
            Item("Lines", () => SetVis(() => S.VisOscStyle = 1), S.VisOscStyle == 1),
            Item("Solid", () => SetVis(() => S.VisOscStyle = 2), S.VisOscStyle == 2)));
        items.Add(new ToolStripSeparator());
        items.Add(Item("Visualization options...", () => ShowPreferences("Visualization")));
    }

    public void ShowVisMenu(Control owner, Point screen)
    {
        var m = new ContextMenuStrip();
        FillVisMenu(m.Items);
        m.Closed += (_, _) => owner.BeginInvoke(m.Dispose);
        m.Show(screen);
    }

    /// <summary>Riffamp's main menu.</summary>
    public void ShowMainMenu(Control owner, Point screen)
    {
        var m = new ContextMenuStrip();
        m.Items.Add(Item("About Riffamp...", ShowAbout));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Sub("Play",
            Item("File...", () => OpenFilesDialog(true), keys: "L"),
            Item("URL...", OpenUrlDialog, keys: "Ctrl+L"),
            Item("Folder...", () => OpenFolderDialog(true), keys: "Shift+L")));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Item("Library", ToggleLibrary, LibWin.Visible, "Alt+E"));
        // (after the menu has closed: the main window gets a new window, which the open menu belongs to)
        if (MainDocked) m.Items.Add(Item("Undock main window", () => LibWin.BeginInvoke(UndockMain)));
        else if (LibWin.Visible) m.Items.Add(Item("Dock main window in the library", () => LibWin.BeginInvoke(DockMain)));
        m.Items.Add(Item("Equalizer", ToggleEq, EqWin.Visible, "Alt+G"));
        m.Items.Add(Item("Now Playing", ToggleNowPlaying, NpWin.Visible, "Alt+N"));
        m.Items.Add(Item("Video", ToggleVideo, VideoWin.Visible, "Alt+V"));
        m.Items.Add(new ToolStripSeparator());

        var size = Sub("Size",
            Item("Automatic", () => SetScale(0), S.Scale == 0 && S.MainZoom == 0),
            Item("Normal", () => SetScale(1), S.Scale == 1 && S.MainZoom == 0),
            Item("Double", () => SetScale(2), S.Scale == 2 && S.MainZoom == 0, "Ctrl+D"),
            Item("Triple", () => SetScale(3), S.Scale == 3 && S.MainZoom == 0));
        m.Items.Add(Sub("Options",
            Item("Preferences...", () => ShowPreferences(), keys: "Ctrl+P"),
            Item("Cache folder and size...", () => ShowPreferences("Cache")),
            SkinsMenu(),
            new ToolStripSeparator(),
            Item("Time elapsed", () => { if (S.TimeRemaining) ToggleTimeDisplay(); }, !S.TimeRemaining, "Ctrl+T toggles"),
            Item("Time remaining", () => { if (!S.TimeRemaining) ToggleTimeDisplay(); }, S.TimeRemaining, "Ctrl+T toggles"),
            new ToolStripSeparator(),
            Item("Always on top", () => SetTopMost(!S.OnTop), S.OnTop, "Ctrl+A"),
            size,
            Item("EasyMove", ToggleEasyMove, S.EasyMove, "Ctrl+E"),
            new ToolStripSeparator(),
            Item("Repeat", ToggleRepeat, S.Repeat, "R"),
            Item("Shuffle", ToggleShuffle, S.Shuffle, "S"),
            Item("Manual playlist advance", () => S.ManualAdvance = !S.ManualAdvance, S.ManualAdvance)));

        m.Items.Add(Sub("Playback",
            Item("Previous", Prev, keys: "Z"),
            Item("Play", Play, keys: "X"),
            Item("Pause", Pause, keys: "C"),
            Item("Stop", Stop, keys: "V"),
            Item("Next", Next, keys: "B"),
            new ToolStripSeparator(),
            Item("Stop with fadeout", StopWithFade, keys: "Shift+V"),
            Item("Stop after current", ToggleStopAfterCurrent, _stopAfterCurrent, "Ctrl+V"),
            Item($"Back {S.SeekStep} seconds", () => SeekBy(-S.SeekStep), keys: "Left"),
            Item($"Forward {S.SeekStep} seconds", () => SeekBy(S.SeekStep), keys: "Right"),
            Item("Start of list", StartOfList, keys: "Ctrl+Z"),
            Item("End of list", EndOfList, keys: "Ctrl+B"),
            Item("10 tracks back", () => JumpTracks(-10), keys: "Num 1"),
            Item("10 tracks forward", () => JumpTracks(10), keys: "Num 3"),
            new ToolStripSeparator(),
            Item("Jump to time...", JumpToTime, keys: "Ctrl+J"),
            Item("Jump to file...", JumpToFile, keys: "J")));

        var vis = new ToolStripMenuItem("Visualization");
        FillVisMenu(vis.DropDownItems);
        m.Items.Add(vis);
        m.Items.Add(SkinsMenu());
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Item("Exit", () => Main.Close(), keys: "Alt+F4"));
        m.Closed += (_, _) => owner.BeginInvoke(m.Dispose);
        m.Show(screen);
    }

    public void ShowAbout() =>
        UI.SkinMessage.Tell(this, Main, "About Riffamp",
            $"Riffamp {Version}\nA lightweight music player for classic skins.\n\n" +
            "Audio: NAudio (MIT), NVorbis (MIT). Tags: TagLib# (LGPL).\n" +
            "Built-in skins: Classic, by Ted Steen and fdeox (MIT).");

    // ---------------------------------------------------------------- saving

    void RecordLayout()
    {
        if (Main.WindowState == FormWindowState.Normal)
        {
            if (!MainDocked) { S.MainX = Main.Left; S.MainY = Main.Top; }
            S.EqX = EqWin.Left; S.EqY = EqWin.Top;
            S.LibX = LibWin.Left; S.LibY = LibWin.Top;
            if (NpWin.Visible) { S.NpX = NpWin.Left; S.NpY = NpWin.Top; }
            if (VideoWin.Visible) { S.VideoX = VideoWin.Left; S.VideoY = VideoWin.Top; }
        }
        S.VideoVisible = VideoWin.Visible;
        S.VideoW = VideoWin.LW; S.VideoH = VideoWin.LH;
        S.NpVisible = NpWin.Visible;
        S.NpW = NpWin.LW; S.NpH = NpWin.LH;
        S.EqVisible = EqWin.Visible;
        S.LibVisible = LibWin.Visible;
        S.LibW = LibWin.LW; S.LibH = LibWin.LH;
        if (!MainDocked) S.MainZoom = Main.CustomZoom;
        S.EqZoom = EqWin.CustomZoom;
        S.MainDocked = MainDocked;
    }

    /// <summary>After a window was moved or resized, a splitter or a column dragged: the layout is kept at once.</summary>
    public void SaveLayout()
    {
        if (_forRender) return;
        RecordLayout();
        try { S.Save(); } catch { }
    }

    void SaveAll()
    {
        if (_forRender) return;
        RecordLayout();
        S.Current = Pl.Current;
        S.ResumeSeconds = Engine.State != PlayState.Stopped ? Engine.Position.TotalSeconds : 0;
        S.VisMode = Main.VisMode;
        S.Save();
        try { M3u.Save(AppPaths.PlaylistFile, Pl.Items); } catch { }
        Library.CancelScan();
        Library.SaveIfDirty();
    }

    /// <summary>Debug: draws every window to PNG files in <paramref name="dir"/>.</summary>
    public void RenderToFiles(string dir)
    {
        Directory.CreateDirectory(dir);
        Scale = 2;
        foreach (var w in Windows.Windows) w.Rescale();
        if (Pl.Count > 0) foreach (var it in Pl.Items) if (!it.TagsLoaded) TagReader.Fill(it);
        if (Pl.Count > 0 && Pl.Current < 0) Pl.Current = 0;
        if (Pl.CurrentItem is { IsUrl: false } cur && File.Exists(cur.Path))
        {
            try { Engine.Open(cur.Path); } catch { }
        }
        ApplyEqPreset(EqWindow.Presets[3].bands);
        void Save(SkinForm f, string name) { using var b = f.Snapshot(); b.Save(Path.Combine(dir, name), System.Drawing.Imaging.ImageFormat.Png); }
        void WithCovers(SkinForm f, string name)
        {
            f.Snapshot().Dispose();   // asks for the covers on screen
            var until = DateTime.UtcNow.AddSeconds(20);
            while (UI.CoverThumbs.Busy && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(50); }
            Save(f, name);
        }
        Save(Main, "main.png");
        Save(EqWin, "eq.png");
        Save(LibWin, "library.png");
        using (var box = UI.SkinMessage.Snap(this, "Favorite artists", "Remove Galinha Pintadinha from your favorite artists?\n\nThis unsubscribes from them on YouTube Music.", "Remove", "Cancel"))
            box.Save(Path.Combine(dir, "message.png"), System.Drawing.Imaging.ImageFormat.Png);
        if (Environment.GetEnvironmentVariable("RIFFAMP_RENDER_YT") is { Length: > 0 } ytq)
        {
            if (ytq.StartsWith("radio:"))
            {
                // radio:<shelf id>
                _ = LibWin.Handle;
                LibWin.ShowView(new ViewKey(ViewKind.RadioShelf, ytq[6..]));
                var until = DateTime.UtcNow.AddSeconds(60);
                while (LibWin.YtLoading && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(50); }
            }
            else if (ytq == "discover")
            {
                _ = LibWin.Handle;   // (answers come back through it)
                if (int.TryParse(Environment.GetEnvironmentVariable("RIFFAMP_RENDER_W"), out var rw)) LibWin.SetLogicalSize(rw, 400);
                LibWin.ShowView(new ViewKey(ViewKind.YtDiscover));
                var until = DateTime.UtcNow.AddSeconds(60);
                while (LibWin.YtLoading && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(50); }
            }
            else LibWin.ShowYtResults(ytq, Task.Run(() => Core.YouTube.YtMusic.SearchSongs(ytq, CancellationToken.None)).Result);
            WithCovers(LibWin, "library-yt.png");
        }
        LibWin.ShowView(new ViewKey(ViewKind.Albums));
        Save(LibWin, "library-albums.png");
        // Now playing with songs from each source (their icons)
        if (Library.Tracks.Count > 0)
        {
            var mix = Library.Tracks.Take(2).Select(t => t.ToPlaylistItem()).ToList();
            mix.Add(new PlaylistItem("https://music.youtube.com/watch?v=dQw4w9WgXcQ") { Title = "YouTube song" });
            mix.Add(new PlaylistItem("http://stream.example/radio") { Title = "A radio station" });
            Pl.Add(mix);
            LibWin.ShowView(new ViewKey(ViewKind.Queue));
            Save(LibWin, "library-queue.png");
        }
        LibWin.SetLogicalSize(640, 500);
        LibWin.ShowView(new ViewKey(ViewKind.AllSongs));
        WithCovers(LibWin, "library-tall.png");
        NpWin.LoadForRender(60_000);
        Save(NpWin, "nowplaying.png");
        using (var prefs = new PreferencesWindow(this) { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, 0) })
        {
            prefs.Show();
            Application.DoEvents();
            foreach (var page in new[] { "General", "Playback", "Titles", "Visualization", "Library", "Cache", "File types", "Global hotkeys", "Skins" })
            {
                prefs.SelectPage(page);
                Application.DoEvents();
                using var bmp = new Bitmap(prefs.Width, prefs.Height);
                prefs.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                bmp.Save(Path.Combine(dir, "prefs-" + page.Replace(' ', '-').ToLowerInvariant() + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        Main.SetZoom(2.5);
        Save(Main, "main-zoom2.5.png");
        Main.Rescale();
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _watchDelay?.Dispose();
        foreach (var w in _watchers) w.Dispose();
        _keys?.Dispose();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        Engine.Dispose();
        _tags.Dispose();
        if (Skin != _baseSkin) Skin.Dispose();
        _baseSkin.Dispose();
    }
}
