using System.Diagnostics;
using Rinamp.Core;
using Rinamp.Core.Audio;
using Rinamp.UI;
using Timer = System.Windows.Forms.Timer;

namespace Rinamp;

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
    public PlaylistWindow PlWin { get; }
    public int Scale { get; private set; }

    readonly Skin _baseSkin;
    readonly TagLoader _tags = new();
    readonly Timer? _timer;
    readonly bool _forRender;
    int _failStreak, _ticks;
    string? _error;
    long _errorUntil;

    public App(string[] args, bool forRender = false)
    {
        _forRender = forRender;
        AppPaths.Ensure();
        S = Settings.Load();
        _baseSkin = Skin.LoadDefault();
        Skin = _baseSkin;
        if (S.Skin != null && (File.Exists(S.Skin) || Directory.Exists(S.Skin)))
        {
            try { Skin = Skin.Load(S.Skin, _baseSkin); } catch { S.Skin = null; }
        }
        Scale = S.Scale is >= 1 and <= 4 ? S.Scale : AutoScale();

        Engine.Volume = S.Volume;
        Engine.Balance = S.Balance;
        Engine.Eq.Enabled = S.EqOn;
        Engine.Eq.Preamp = S.Preamp;
        for (int i = 0; i < 10; i++) Engine.Eq.SetBand(i, S.Bands[i]);

        Main = new MainWindow(this);
        EqWin = new EqWindow(this);
        PlWin = new PlaylistWindow(this);
        Windows.Register(Main, isMain: true);
        Windows.Register(EqWin);
        Windows.Register(PlWin);
        EqWin.Owner = Main;
        PlWin.Owner = Main;
        PlaceWindows();
        SetTopMost(S.OnTop);

        if (File.Exists(AppPaths.PlaylistFile))
        {
            try { Pl.Add(M3u.Load(AppPaths.PlaylistFile)); } catch { }
            Pl.Current = S.Current;
            _tags.Enqueue(Pl.Items);
        }

        Engine.Ended += OnEnded;
        if (forRender)
        {
            if (args.Length > 0) { Pl.Clear(); Pl.Add(Playlist.Expand(args)); }
            return;
        }

        Main.Shown += (_, _) =>
        {
            if (S.EqVisible) EqWin.Show();
            if (S.PlVisible) PlWin.Show();
            Main.Activate();
            Main.TrackChanged();
            if (args.Length > 0) AddPaths(args, replace: true, play: true);
        };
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
        int s = Scale;
        var main = new Point(S.MainX, S.MainY);
        if (S.MainX == int.MinValue || !OnScreen(main))
            main = new Point(wa.Left + (wa.Width - 275 * s) / 2, wa.Top + Math.Max(0, (wa.Height - (232 + PlWin.LH) * s) / 2));
        Main.Location = main;
        var eq = new Point(S.EqX, S.EqY);
        EqWin.Location = S.EqX == int.MinValue || !OnScreen(eq) ? new Point(main.X, main.Y + 116 * s) : eq;
        var pl = new Point(S.PlX, S.PlY);
        PlWin.Location = S.PlX == int.MinValue || !OnScreen(pl) ? new Point(main.X, main.Y + 232 * s) : pl;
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
                if (d > 1 && !it.IsUrl) return (int)(new FileInfo(it.Path).Length * 8 / 1000 / d);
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
            if (it == null) return $"Rinamp {Version}";
            int idx = Pl.Items.IndexOf(it) + 1;
            var d = it.Duration ?? (Engine.IsOpen && it == Pl.CurrentItem ? Engine.Duration : (TimeSpan?)null);
            string dur = d is { } t && t > TimeSpan.Zero ? $" ({(int)t.TotalMinutes}:{t.Seconds:00})" : "";
            return $"{idx}. {it.Display}{dur}";
        }
    }

    void ShowError(string text)
    {
        _error = text;
        _errorUntil = Environment.TickCount64 + 4000;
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
        if (_tags.TakeDirty()) { PlWin.Invalidate(); Main.Invalidate(); }
        bool playing = Engine.State == PlayState.Playing;
        if (playing && ++_ticks % 15 == 0 && PlWin.Visible) PlWin.InvalidateFooter();
        // fast while the analyzer moves, slow (title scroll, pause blink) otherwise
        int want = playing || moving ? 33 : 200;
        if (_timer!.Interval != want) _timer.Interval = want;
    }

    // ---------------------------------------------------------------- playback

    public void PlayIndex(int i)
    {
        if (i < 0 || i >= Pl.Count) return;
        var it = Pl.Items[i];
        Pl.CurrentItem = it;
        if (!it.TagsLoaded) TagReader.Fill(it);
        try
        {
            Engine.Open(it.Path);
            Engine.Play();
            _failStreak = 0;
            _error = null;
        }
        catch (Exception ex)
        {
            Engine.Close();
            ShowError($"Can't play {Path.GetFileName(it.Path)}: {ex.Message}");
            if (++_failStreak < Math.Min(Pl.Count, 20))
            {
                int next = Pl.NextIndex(S.Shuffle, S.Repeat);
                if (next >= 0) Main.BeginInvoke(() => PlayIndex(next));
            }
            else _failStreak = 0;
        }
        Main.TrackChanged();
        PlWin.EnsureVisible(i);
        PlWin.Invalidate();
        KickTimer();
    }

    void OnEnded()
    {
        int next = Pl.NextIndex(S.Shuffle, S.Repeat);
        if (next >= 0) PlayIndex(next);
        else { Engine.Close(); Main.Invalidate(); PlWin.Invalidate(); }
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
        Engine.Stop();
        Main.Invalidate();
        PlWin.InvalidateFooter();
    }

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
            PlWin.EnsureVisible(idx);
            PlWin.Invalidate();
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

    public void ToggleShuffle() { S.Shuffle = !S.Shuffle; Main.Invalidate(); }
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

    public void ToggleEq()
    {
        if (EqWin.Visible) EqWin.Hide(); else EqWin.Show();
        S.EqVisible = EqWin.Visible;
        Main.Invalidate();
    }

    public void TogglePl()
    {
        if (PlWin.Visible) PlWin.Hide(); else PlWin.Show();
        S.PlVisible = PlWin.Visible;
        Main.Invalidate();
    }

    void SetTopMost(bool on)
    {
        S.OnTop = on;
        foreach (var w in Windows.Windows) w.TopMost = on;
    }

    public void SetScale(int n)
    {
        if (n == Scale) return;
        int old = Scale;
        Scale = n;
        S.Scale = n;
        Windows.Rescale(old, n);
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
            MessageBox.Show(Main, $"This skin can't be loaded:\n{ex.Message}", "Rinamp", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    static IEnumerable<string> ListSkins()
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
            catch (Exception ex) { MessageBox.Show(Main, ex.Message, "Rinamp", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        });
    }

    public void ShowInFolder(int i)
    {
        if (i < 0 || i >= Pl.Count) return;
        var p = Pl.Items[i].Path;
        if (File.Exists(p)) Process.Start("explorer.exe", $"/select,\"{p}\"");
    }

    public void RemoveMissing()
    {
        Pl.Items.RemoveAll(it => !it.IsUrl && !File.Exists(it.Path));
        if (Pl.CurrentItem != null && !Pl.Items.Contains(Pl.CurrentItem)) Pl.CurrentItem = null;
        Pl.RaiseChanged();
    }

    /// <summary>Files sent by a second Rinamp (opened from Explorer, for example). Called on the pipe thread.</summary>
    public void OnRemoteArgs(string[] lines)
    {
        Main.BeginInvoke(() =>
        {
            if (Main.WindowState == FormWindowState.Minimized) Main.WindowState = FormWindowState.Normal;
            Main.Activate();
            var files = lines.Where(l => l != SingleInstance.ShowCommand).ToArray();
            if (files.Length > 0) AddPaths(files, replace: true, play: true);
        });
    }

    // ---------------------------------------------------------------- keys and menus

    public bool HandleKey(KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Z when !e.Control && !e.Alt: Prev(); return true;
            case Keys.X when !e.Control && !e.Alt: Play(); return true;
            case Keys.C when !e.Control && !e.Alt: Pause(); return true;
            case Keys.V when !e.Control && !e.Alt: Stop(); return true;
            case Keys.B when !e.Control && !e.Alt: Next(); return true;
            case Keys.L when !e.Control && !e.Alt:
                if (e.Shift) OpenFolderDialog(true); else OpenFilesDialog(true);
                return true;
            case Keys.Left: SeekBy(-5); return true;
            case Keys.Right: SeekBy(5); return true;
            case Keys.Up: SetVolume(Engine.Volume + 0.04f); return true;
            case Keys.Down: SetVolume(Engine.Volume - 0.04f); return true;
            case Keys.S when !e.Control && !e.Alt: ToggleShuffle(); return true;
            case Keys.R when !e.Control && !e.Alt: ToggleRepeat(); return true;
            case Keys.G when e.Alt: ToggleEq(); return true;
            case Keys.E when e.Alt: TogglePl(); return true;
            case Keys.D when e.Control: SetScale(Scale == 1 ? 2 : 1); return true;
            case Keys.T when e.Control: SetTopMost(!S.OnTop); return true;
        }
        return false;
    }

    static ToolStripMenuItem Item(string text, Action onClick, bool check = false, string? keys = null)
    {
        var i = new ToolStripMenuItem(text, null, (_, _) => onClick()) { Checked = check };
        if (keys != null) i.ShortcutKeyDisplayString = keys;
        return i;
    }

    public void ShowMainMenu(Control owner, Point screen)
    {
        var m = new ContextMenuStrip();
        m.Items.Add(Item("Play file...", () => OpenFilesDialog(true), keys: "L"));
        m.Items.Add(Item("Play folder...", () => OpenFolderDialog(true), keys: "Shift+L"));
        m.Items.Add(new ToolStripSeparator());

        var playback = new ToolStripMenuItem("Playback");
        playback.DropDownItems.Add(Item("Previous", Prev, keys: "Z"));
        playback.DropDownItems.Add(Item("Play", Play, keys: "X"));
        playback.DropDownItems.Add(Item("Pause", Pause, keys: "C"));
        playback.DropDownItems.Add(Item("Stop", Stop, keys: "V"));
        playback.DropDownItems.Add(Item("Next", Next, keys: "B"));
        playback.DropDownItems.Add(new ToolStripSeparator());
        playback.DropDownItems.Add(Item("Shuffle", ToggleShuffle, S.Shuffle, "S"));
        playback.DropDownItems.Add(Item("Repeat", ToggleRepeat, S.Repeat, "R"));
        m.Items.Add(playback);

        var skins = new ToolStripMenuItem("Skins");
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
        m.Items.Add(skins);

        var size = new ToolStripMenuItem("Size");
        for (int n = 1; n <= 3; n++)
        {
            int k = n;
            size.DropDownItems.Add(Item(n == 1 ? "Normal" : n == 2 ? "Double" : "Triple", () => SetScale(k), Scale == k, n == 2 ? "Ctrl+D" : null));
        }
        m.Items.Add(size);
        m.Items.Add(Item("Always on top", () => SetTopMost(!S.OnTop), S.OnTop, "Ctrl+T"));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Item("Equalizer", ToggleEq, EqWin.Visible, "Alt+G"));
        m.Items.Add(Item("Playlist editor", TogglePl, PlWin.Visible, "Alt+E"));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Item("About Rinamp", ShowAbout));
        m.Items.Add(Item("Exit", () => Main.Close()));
        m.Closed += (_, _) => owner.BeginInvoke(m.Dispose);
        m.Show(screen);
    }

    public void ShowAbout() =>
        MessageBox.Show(Main,
            $"Rinamp {Version}\nA lightweight music player for classic skins.\n\n" +
            "Audio: NAudio (MIT), NVorbis (MIT). Tags: TagLib# (LGPL).\n" +
            "Built-in skins: Classic, by Ted Steen and fdeox (MIT).",
            "About Rinamp", MessageBoxButtons.OK, MessageBoxIcon.Information);

    // ---------------------------------------------------------------- saving

    void SaveAll()
    {
        if (_forRender) return;
        if (Main.WindowState == FormWindowState.Normal)
        {
            S.MainX = Main.Left; S.MainY = Main.Top;
            S.EqX = EqWin.Left; S.EqY = EqWin.Top;
            S.PlX = PlWin.Left; S.PlY = PlWin.Top;
        }
        S.EqVisible = EqWin.Visible;
        S.PlVisible = PlWin.Visible;
        S.PlW = PlWin.LW; S.PlH = PlWin.LH;
        S.Current = Pl.Current;
        S.VisMode = Main.VisMode;
        S.Save();
        try { M3u.Save(AppPaths.PlaylistFile, Pl.Items); } catch { }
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
        Save(Main, "main.png");
        Save(EqWin, "eq.png");
        Save(PlWin, "playlist.png");
    }

    public void Dispose()
    {
        _timer?.Dispose();
        Engine.Dispose();
        _tags.Dispose();
        if (Skin != _baseSkin) Skin.Dispose();
        _baseSkin.Dispose();
    }
}
