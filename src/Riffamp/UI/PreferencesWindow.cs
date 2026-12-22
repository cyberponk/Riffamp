using Riffamp.Core;
using Riffamp.Core.Audio;

namespace Riffamp.UI;

/// <summary>
/// Preferences (Ctrl+P), Riffamp's: pages in a tree on the left. Every change is
/// applied at once; the settings are saved when the window closes.
/// </summary>
public sealed class PreferencesWindow : Form
{
    readonly App _app;
    readonly TreeView _tree = new() { Dock = DockStyle.Left, Width = 170, HideSelection = false, FullRowSelect = true, ShowLines = false };
    readonly Panel _page = new() { Dock = DockStyle.Fill, Padding = new Padding(14, 10, 14, 10), AutoScroll = true };
    readonly Dictionary<string, Action<FlowLayoutPanel>> _pages = new();
    Settings S => _app.S;

    public PreferencesWindow(App app, string? page = null)
    {
        _app = app;
        Text = "Riffamp Preferences";
        Icon = SkinForm.AppIcon;
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(700, 500);
        MinimumSize = new Size(600, 420);
        ShowInTaskbar = false;
        KeyPreview = true;

        var close = new Button { Text = "Close", AutoSize = true, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
        close.Click += (_, _) => Close();
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 44 };
        bottom.Controls.Add(close);
        bottom.Layout += (_, _) => close.Location = new Point(bottom.ClientSize.Width - close.Width - 12, (bottom.ClientSize.Height - close.Height) / 2);
        CancelButton = close;

        Controls.Add(_page);
        Controls.Add(new Panel { Dock = DockStyle.Left, Width = 1, BackColor = SystemColors.ControlDark });
        Controls.Add(_tree);
        Controls.Add(bottom);

        _pages["General"] = General;
        _pages["Playback"] = Playback;
        _pages["Titles"] = Titles;
        _pages["Visualization"] = Visualization;
        _pages["Library"] = Library;
        _pages["Cache"] = CachePage;
        _pages["File types"] = FileTypesPage;
        _pages["Global hotkeys"] = Hotkeys;
        _pages["Skins"] = Skins;
        foreach (var name in _pages.Keys) _tree.Nodes.Add(name, name);
        _tree.AfterSelect += (_, e) => ShowPage(e.Node!.Name);
        _tree.SelectedNode = _tree.Nodes[page != null && _pages.ContainsKey(page) ? page : "General"];
    }

    public void SelectPage(string name)
    {
        if (_pages.ContainsKey(name)) _tree.SelectedNode = _tree.Nodes[name];
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // where it was last time, if that's still on a screen
        if (S.PrefsW > 0 && S.PrefsX != int.MinValue)
        {
            var r = new Rectangle(S.PrefsX, S.PrefsY, S.PrefsW, S.PrefsH);
            if (Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(r)))
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = r;
            }
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        S.PrefsX = b.X; S.PrefsY = b.Y; S.PrefsW = b.Width; S.PrefsH = b.Height;
        S.Save();
    }

    void ShowPage(string name)
    {
        _page.SuspendLayout();
        foreach (Control c in _page.Controls) c.Dispose();
        _page.Controls.Clear();
        var flow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(_page.Padding.Left, _page.Padding.Top),
        };
        flow.Controls.Add(new Label { Text = name, Font = new Font(Font.FontFamily, 13f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 10) });
        _pages[name](flow);
        _page.Controls.Add(flow);
        _page.ResumeLayout();
    }

    // ---------------------------------------------------------------- building blocks

    static void Heading(FlowLayoutPanel f, string text) =>
        f.Controls.Add(new Label { Text = text, Font = new Font(f.Font, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 12, 0, 4) });

    static void Note(FlowLayoutPanel f, string text) =>
        f.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(470, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(0, 2, 0, 6) });

    CheckBox Check(FlowLayoutPanel f, string text, bool value, Action<bool> set)
    {
        var c = new CheckBox { Text = text, Checked = value, AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
        c.CheckedChanged += (_, _) => { set(c.Checked); _app.ApplySettings(); };
        f.Controls.Add(c);
        return c;
    }

    ComboBox Choice(FlowLayoutPanel f, string label, string[] items, int index, Action<int> set, int width = 220)
    {
        var row = Row(f, label);
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width };
        c.Items.AddRange(items);
        c.SelectedIndex = Math.Clamp(index, 0, items.Length - 1);
        c.SelectedIndexChanged += (_, _) => { set(c.SelectedIndex); _app.ApplySettings(); };
        row.Controls.Add(c);
        return c;
    }

    NumericUpDown Number(FlowLayoutPanel f, string label, decimal min, decimal max, decimal value, Action<decimal> set,
        string unit = "", int decimals = 0, decimal step = 1)
    {
        var row = Row(f, label);
        var n = new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = decimals, Increment = step, Width = 80 };
        n.Value = Math.Clamp(value, min, max);
        n.ValueChanged += (_, _) => { set(n.Value); _app.ApplySettings(); };
        row.Controls.Add(n);
        if (unit.Length > 0) row.Controls.Add(new Label { Text = unit, AutoSize = true, Margin = new Padding(4, 6, 0, 0) });
        return n;
    }

    static FlowLayoutPanel Row(FlowLayoutPanel f, string label)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        if (label.Length > 0) row.Controls.Add(new Label { Text = label, AutoSize = false, Width = 190, Height = 26, TextAlign = ContentAlignment.MiddleLeft });
        f.Controls.Add(row);
        return row;
    }

    static Button Btn(Control parent, string text, Action click)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 4, 8, 4) };
        b.Click += (_, _) => click();
        parent.Controls.Add(b);
        return b;
    }

    // ---------------------------------------------------------------- pages

    void General(FlowLayoutPanel f)
    {
        Heading(f, "Window");
        Choice(f, "Show Riffamp in", new[] { "Taskbar", "Notification area (tray) only", "Taskbar and notification area" },
            S.TaskbarMode, v => S.TaskbarMode = v, 260);
        Check(f, "Scroll the song's name on the taskbar button, to see all of a long one", S.TaskbarScrollTitle, v => S.TaskbarScrollTitle = v);
        Note(f, "While a song plays, its taskbar button shows \"Artist - Title\".");
        Check(f, "Always on top", S.OnTop, v => S.OnTop = v);
        Choice(f, "Window size", new[] { "Automatic (from the screen)", "Normal (1×)", "Double (2×)", "Triple (3×)", "Quadruple (4×)" },
            S.Scale, v => _app.SetScale(v == 0 ? 0 : v), 260);
        Note(f, "The main and equalizer windows can also be zoomed freely by dragging their bottom-right corner.");
        Check(f, "EasyMove: drag the main window from anywhere, not only its title bar", S.EasyMove, v => S.EasyMove = v);
        Check(f, "Snap windows to each other and to the screen edges", S.SnapWindows, v => S.SnapWindows = v);
        Number(f, "Snap distance", 1, 50, S.SnapDistance, v => S.SnapDistance = (int)v, "pixels");

        Heading(f, "Starting");
        Check(f, "Allow more than one Riffamp at a time", S.AllowMultiple, v => S.AllowMultiple = v);
        Note(f, "When off, opening files while Riffamp runs sends them to the open Riffamp.");
    }

    void Playback(FlowLayoutPanel f)
    {
        Heading(f, "Output");
        var devs = AudioEngine.Devices();
        int di = Math.Max(0, devs.FindIndex(d => d.id == S.OutputDevice));
        Choice(f, "Output device", devs.Select(d => d.name).ToArray(), di, i => S.OutputDevice = devs[i].id, 300);
        Number(f, "Buffer length", 60, 2000, S.BufferMs, v => S.BufferMs = (int)v, "ms", step: 20);
        Note(f, "A larger buffer gives fewer dropouts but reacts later. A device or buffer change restarts the song where it was.");

        Heading(f, "Stopping and moving on");
        Number(f, "Fade-out length", 100, 10000, S.FadeOutMs, v => S.FadeOutMs = (int)v, "ms", step: 100);
        Check(f, "Always fade out when stopping (otherwise only with Shift+V)", S.FadeOnStop, v => S.FadeOnStop = v);
        Check(f, "Manual playlist advance: stop after every song", S.ManualAdvance, v => S.ManualAdvance = v);
        Check(f, "Resume the last song where it was when Riffamp starts", S.ResumeOnStart, v => S.ResumeOnStart = v);

        Heading(f, "ReplayGain (same loudness for every song)");
        Choice(f, "ReplayGain", new[] { "Off", "Track gain", "Album gain" }, S.ReplayGainMode, v => S.ReplayGainMode = v);
        Number(f, "Songs without ReplayGain", -20, 12, (decimal)S.ReplayGainDefaultDb, v => S.ReplayGainDefaultDb = (float)v, "dB", 1, 0.5m);
        Number(f, "Preamp", -20, 12, (decimal)S.ReplayGainPreampDb, v => S.ReplayGainPreampDb = (float)v, "dB", 1, 0.5m);
        Check(f, "Lower the gain when it would clip (uses the peak tags)", S.ReplayGainNoClip, v => S.ReplayGainNoClip = v);

        Heading(f, "Keys and mouse");
        Number(f, "Seek step (Left/Right)", 1, 60, S.SeekStep, v => S.SeekStep = (int)v, "seconds");
        Number(f, "Volume step (Up/Down, wheel)", 1, 20, S.VolumeStep, v => S.VolumeStep = (int)v, "%");
    }

    void Titles(FlowLayoutPanel f)
    {
        Heading(f, "Song titles");
        var row = Row(f, "Format");
        var box = new ComboBox { Width = 300, DropDownStyle = ComboBoxStyle.DropDown };
        box.Items.AddRange(TitleFormat.Examples);
        box.Text = S.TitleFormat;
        row.Controls.Add(box);
        var preview = new Label { AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
        f.Controls.Add(preview);
        void Update()
        {
            var sample = new TitleFormat.Fields("Lossless Drift", "Test Band", "Night Signals", "", 2024, "Electronic", 3, @"C:\Music\03 Lossless Drift.flac");
            preview.Text = "Example: " + TitleFormat.Apply(box.Text, sample);
        }
        box.TextChanged += (_, _) => Update();
        Btn(f, "Apply to the playlist", () => { S.TitleFormat = box.Text.Trim().Length > 0 ? box.Text.Trim() : TitleFormat.Default; _app.ApplySettings(); _app.RetitlePlaylist(); });
        Update();
        Note(f, "Fields: %artist% %title% %album% %albumartist% %year% %genre% %tracknumber% %filename% %folder%.\n" +
                "Text in [brackets] only shows when a field inside has a value, so \"[%artist% - ]%title%\" leaves out the dash when there is no artist.");

        Heading(f, "Main window");
        Check(f, "Scroll long titles", S.ScrollTitle, v => S.ScrollTitle = v);
        Check(f, "Show the time remaining instead of the time played (Ctrl+T)", S.TimeRemaining, v => S.TimeRemaining = v);
    }

    void Visualization(FlowLayoutPanel f)
    {
        Choice(f, "Show", new[] { "Spectrum analyzer", "Oscilloscope", "Nothing" }, S.VisMode, v => S.VisMode = v);
        Note(f, "Click the visualizer to switch, right-click it for these options.");
        Heading(f, "Spectrum analyzer");
        Choice(f, "Colours", new[] { "Normal", "Fire", "Line" }, S.VisStyle, v => S.VisStyle = v);
        Choice(f, "Bands", new[] { "Thick (19)", "Thin (75)" }, S.VisThinBands ? 1 : 0, v => S.VisThinBands = v == 1);
        Check(f, "Show peaks", S.VisPeaks, v => S.VisPeaks = v);
        string[] speeds = { "Slowest", "Slow", "Moderate", "Fast", "Fastest" };
        Choice(f, "Bars fall", speeds, S.VisFalloff, v => S.VisFalloff = v);
        Choice(f, "Peaks fall", speeds, S.VisPeakFalloff, v => S.VisPeakFalloff = v);
        Heading(f, "Oscilloscope");
        Choice(f, "Style", new[] { "Dots", "Lines", "Solid" }, S.VisOscStyle, v => S.VisOscStyle = v);
    }

    void Library(FlowLayoutPanel f)
    {
        Heading(f, "Music folders");
        var list = new ListBox { Width = 470, Height = 120, IntegralHeight = false };
        void Fill() { list.Items.Clear(); foreach (var d in S.LibraryFolders) list.Items.Add(d); }
        Fill();
        f.Controls.Add(list);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        f.Controls.Add(row);
        Btn(row, "Add folder...", () => { _app.AddLibraryFolderDialog(this); Fill(); });
        Btn(row, "Remove", () =>
        {
            if (list.SelectedItem is string d) { _app.RemoveLibraryFolder(d); Fill(); }
        });
        Btn(row, "Rescan now", () => _app.RescanLibrary());
        Btn(row, "Read all tags again", () => _app.RescanLibrary(force: true));

        Heading(f, "Keeping it up to date");
        Check(f, "Look for new and changed songs when Riffamp starts", S.LibScanOnStart, v => S.LibScanOnStart = v);
        Check(f, "Watch the music folders while Riffamp runs", S.LibWatch, v => S.LibWatch = v);
        Note(f, "Only new and changed files are read again (by size and date), so a rescan of a large library takes seconds.");

        Heading(f, "Statistics");
        var stats = new Label { AutoSize = true };
        f.Controls.Add(stats);
        void Stats() => stats.Text = $"{_app.Library.Tracks.Count:N0} songs. Stored in {Core.AppPaths.LibraryFile}";
        Stats();
        Btn(f, $"Bring back removed songs ({_app.Library.Excluded.Count:N0})", () => { _app.Library.ClearExcluded(); _app.RescanLibrary(); });
        Btn(f, "Reset play counts and favorites", () =>
        {
            if (MessageBox.Show(this, "Forget how often every song was played?", "Riffamp", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            _app.ResetPlayCounts();
        });
    }

    void CachePage(FlowLayoutPanel f)
    {
        Note(f, "Songs from YouTube Music, and the WAVs made for WavPack, Musepack and SNES music, are kept here so they " +
                "play again at once. When the cache is full, the songs played longest ago go first.");

        Heading(f, "Folder");
        var box = new TextBox { Width = 470, ReadOnly = true, Text = Cache.Dir };
        f.Controls.Add(box);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        f.Controls.Add(row);
        var status = new Label { AutoSize = true, MaximumSize = new Size(470, 0), Margin = new Padding(0, 2, 0, 6), Visible = Cache.Moving };
        if (Cache.Moving) status.Text = "Moving the cache...";
        Label usage = null!;
        void Usage()
        {
            var (bytes, files) = Cache.Usage();
            usage.Text = $"Using {bytes / 1048576.0:N0} MB in {files:N0} song{(files == 1 ? "" : "s")}.";
        }
        var progress = new Progress<string>(m =>
        {
            if (status.IsDisposed) return;
            status.Text = m;
            status.Visible = true;
            if (!Cache.Moving) Usage();
        });
        void MoveTo(string? folder)
        {
            if (Cache.Resolve(folder).Equals(Cache.Dir, StringComparison.OrdinalIgnoreCase)) return;
            if (Cache.MoveTo(S, folder, progress) is { } why) { SkinMessage.Tell(_app, this, "Cache", why); return; }
            box.Text = Cache.Dir;
            status.Text = "Moving the cache...";
            status.Visible = true;
        }
        Btn(row, "Change folder...", () =>
        {
            using var d = new FolderBrowserDialog
            {
                Description = "Where Riffamp keeps its cache", UseDescriptionForTitle = true,
                InitialDirectory = Directory.Exists(Cache.Dir) ? Cache.Dir : AppPaths.DataDir, ShowNewFolderButton = true,
            };
            if (d.ShowDialog(this) == DialogResult.OK) MoveTo(d.SelectedPath);
        });
        Btn(row, "Use the default", () => MoveTo(null));
        Btn(row, "Open folder", () =>
        {
            Directory.CreateDirectory(Cache.Dir);
            System.Diagnostics.Process.Start("explorer.exe", $"\"{Cache.Dir}\"");
        });
        f.Controls.Add(status);
        Note(f, "Changing the folder moves the cache there. The default is " + Cache.DefaultDir + ".");

        Heading(f, "Size");
        Number(f, "Maximum size", 100, 1_000_000, S.CacheMaxMb, v =>
        {
            S.CacheMaxMb = (int)v;
            Cache.MaxBytes = (long)S.CacheMaxMb << 20;
            Task.Run(Cache.Trim).ContinueWith(_ => { if (!usage.IsDisposed) usage.BeginInvoke(Usage); }, TaskScheduler.Default);
        }, "MB", step: 100);
        usage = new Label { AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
        f.Controls.Add(usage);
        Usage();
        Btn(f, "Empty the cache", () =>
        {
            if (!SkinMessage.Ask(_app, this, "Cache", "Delete every song in the cache? They are downloaded or decoded again when played.", "Delete")) return;
            Cache.Clear();
            Usage();
        });
        Note(f, "A song that is playing stays until it is no longer in use.");
    }

    void FileTypesPage(FlowLayoutPanel f)
    {
        Note(f, "Adds Riffamp to Explorer for your user account: \"Open with\" for audio files, and \"Play in Riffamp\" and " +
                "\"Enqueue in Riffamp\" on audio files and folders. To make Riffamp the default player afterwards, use " +
                "Open with → Choose another app in Explorer, or Windows Settings → Default apps (Windows only lets you choose that).");
        var exts = Playlist.AudioExtensions.Concat(Playlist.PlaylistExtensions).ToArray();
        var list = new CheckedListBox { Width = 470, Height = 160, CheckOnClick = true, MultiColumn = true, ColumnWidth = 90, IntegralHeight = false };
        foreach (var e in exts) list.Items.Add(e, true);
        f.Controls.Add(list);
        var status = new Label { AutoSize = true, Margin = new Padding(0, 6, 0, 6) };
        void Status() => status.Text = FileTypes.IsRegistered() ? "Riffamp is in Explorer's menus." : "Riffamp is not in Explorer's menus.";
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        f.Controls.Add(row);
        Btn(row, "Add to Explorer", () =>
        {
            try { FileTypes.Register(list.CheckedItems.Cast<string>()); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Riffamp", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            Status();
        });
        Btn(row, "Remove from Explorer", () =>
        {
            try { FileTypes.Unregister(exts); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Riffamp", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            Status();
        });
        f.Controls.Add(status);
        Status();
    }

    void Hotkeys(FlowLayoutPanel f)
    {
        Note(f, "These keys work while another program has the focus.");
        Check(f, "Use the keyboard's media keys (Play/Pause, Stop, Next, Previous)", S.MediaKeys, v => S.MediaKeys = v);
        Check(f, "Use Riffamp's global hotkeys:", S.GlobalHotkeys, v => S.GlobalHotkeys = v);
        var grid = new ListView { View = View.Details, Width = 470, Height = 210, HeaderStyle = ColumnHeaderStyle.Nonclickable, FullRowSelect = true };
        grid.Columns.Add("Keys", 170);
        grid.Columns.Add("Action", 270);
        foreach (var (k, _, label) in GlobalKeys.CtrlAlt) grid.Items.Add(new ListViewItem(new[] { "Ctrl+Alt+" + GlobalKeys.KeyName(k), label }));
        f.Controls.Add(grid);
        var failed = _app.HotkeyFailures;
        if (failed.Count > 0) Note(f, "Held by another program, so not available: " + string.Join(", ", failed) + ".");

        Heading(f, "Keys in Riffamp's windows");
        Note(f, "Z previous · X play · C pause · V stop · B next · Shift+V stop with fade-out · Ctrl+V stop after this song\n" +
                "L open files · Shift+L open folder · Ctrl+L open URL · J jump to a song · Ctrl+J jump to a time\n" +
                "Left/Right seek · Up/Down volume · Ctrl+Z / Ctrl+B start / end of the list · Num 1 / Num 3 ten songs back / forward\n" +
                "S shuffle · R repeat · Alt+G equalizer · Alt+E library · Ctrl+P preferences · Ctrl+T time remaining · Ctrl+A always on top · Ctrl+E EasyMove · Ctrl+D double size");
    }

    void Skins(FlowLayoutPanel f)
    {
        var list = new ListBox { Width = 470, Height = 220, IntegralHeight = false };
        var skins = new List<string?> { null };
        list.Items.Add("Classic (built in)");
        foreach (var p in App.ListSkins()) { skins.Add(p); list.Items.Add(Path.GetFileNameWithoutExtension(p.TrimEnd('\\'))); }
        int cur = skins.FindIndex(p => p == null ? _app.S.Skin == null : string.Equals(p, _app.S.Skin, StringComparison.OrdinalIgnoreCase));
        list.SelectedIndex = Math.Max(0, cur);
        list.SelectedIndexChanged += (_, _) => { if (list.SelectedIndex >= 0) _app.LoadSkin(skins[list.SelectedIndex]); };
        f.Controls.Add(list);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        f.Controls.Add(row);
        Btn(row, "Load skin file...", () =>
        {
            using var d = new OpenFileDialog { Title = "Load skin", Filter = "Classic skins|*.wsz;*.zip" };
            if (d.ShowDialog(this) == DialogResult.OK) _app.LoadSkin(d.FileName);
        });
        Btn(row, "Open skins folder", () => System.Diagnostics.Process.Start("explorer.exe", $"\"{AppPaths.UserSkins}\""));
        Note(f, "Classic skins (.wsz) work. Put them in the skins folder to see them here.");
    }
}
