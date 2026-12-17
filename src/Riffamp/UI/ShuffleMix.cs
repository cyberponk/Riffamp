using Riffamp.Core;
using Riffamp.Core.Library;
using Riffamp.Core.YouTube;

namespace Riffamp.UI;

/// <summary>
/// Our fork's "shuffle everything": your YouTube Music library (Liked music and your playlists) and
/// your local music, mixed in one random list.
/// - Library > "Shuffle mix" (below Now playing): a click opens the mix, or makes a new one and plays it.
///   Right-click it to tick what goes in (Liked music, each playlist, each music folder); the ticks are remembered.
/// - "Remember last shuffle": the mix stays the same after a restart (kept in shufflemix.m3u8); without it
///   each click on Shuffle mix makes a new one.
/// - Library > YouTube Music > "Shuffle all YouTube Music": Liked music and every playlist.
/// "Fewer switches" plays a few songs in a row from one source before the next. At most <see cref="Max"/>
/// songs, shared between the sources by their size.
/// </summary>
static class ShuffleMix
{
    const int Max = 2000;
    static bool _busy;
    static List<Track>? _mix;   // the Shuffle mix (null: not read from its file yet)

    static string MixFile => Path.Combine(AppPaths.DataDir, "shufflemix.m3u8");

    /// <summary>The Shuffle mix's songs: the last one made (after a restart only with "Remember last shuffle").</summary>
    public static IReadOnlyList<Track> Songs(App app)
    {
        if (_mix == null)
        {
            _mix = new();
            if (app.S.ShufRemember && File.Exists(MixFile))
                try { _mix = M3u.Load(MixFile).Select(it => app.Library.Find(it.Path) ?? Track.FromItem(it)).ToList(); } catch { }
        }
        return _mix;
    }

    public static int Count(App app) => Songs(app).Count;

    static void SaveMix()
    {
        if (_mix == null) return;
        try { M3u.Save(MixFile, _mix.Select(t => t.ToPlaylistItem())); } catch { }
    }

    /// <summary>A click on Shuffle mix: the remembered mix, else a new one (which plays).</summary>
    public static void Open(App app)
    {
        if (_busy || app.S.ShufRemember && Songs(app).Count > 0) app.LibWin.ShowMix();
        else PlayChecked(app);
    }

    public static void ShowMenu(App app, Point screen)
    {
        var s = app.S;
        var m = new ContextMenuStrip();
        bool keep = false;   // a tick: the menu stays open
        m.Closing += (_, e) => { if (keep && e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true; keep = false; };
        ToolStripMenuItem Tick(string text, Func<bool> get, Action flip)
        {
            var i = new ToolStripMenuItem(text) { Checked = get() };
            i.Click += (_, _) => { keep = true; flip(); i.Checked = get(); };
            return i;
        }

        bool have = Songs(app).Count > 0;
        // (a click on Shuffle mix does the bold one: open the remembered mix, else make a new one)
        bool canOpen = have && s.ShufRemember;
        if (canOpen) m.Items.Add(new ToolStripMenuItem("Open shuffle mix", null, (_, _) => Open(app)) { Font = new Font(m.Font, FontStyle.Bold) });
        var fresh = new ToolStripMenuItem("New shuffle", null, (_, _) => PlayChecked(app)) { Enabled = !_busy };
        if (!canOpen) fresh.Font = new Font(m.Font, FontStyle.Bold);
        m.Items.Add(fresh);
        m.Items.Add(new ToolStripMenuItem("Play", null, (_, _) => app.PlayTracks(Songs(app), 0)) { Enabled = have && !_busy });
        m.Items.Add(Tick("Remember last shuffle", () => s.ShufRemember, () => { s.ShufRemember = !s.ShufRemember; if (s.ShufRemember) SaveMix(); }));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem("In the mix:") { Enabled = false });

        bool signedIn = YtAccount.SignedIn;
        m.Items.Add(Tick("YouTube Music: Liked music" + (signedIn ? "" : " (sign in first)"), () => s.ShufLiked, () => s.ShufLiked = !s.ShufLiked));
        var pls = LibraryWindow.YtPlaylists(s);
        var plMenu = new ToolStripMenuItem($"YouTube Music: playlists ({pls.Count(p => !s.ShufPlOff.Contains(p.id))} of {pls.Count})") { Enabled = pls.Count > 0 };
        if (pls.Count > 0)
        {
            var items = new List<ToolStripMenuItem>();
            void Recount() => plMenu.Text = $"YouTube Music: playlists ({pls.Count(p => !s.ShufPlOff.Contains(p.id))} of {pls.Count})";
            var all = new ToolStripMenuItem("All");
            all.Click += (_, _) => { keep = true; s.ShufPlOff.Clear(); foreach (var i in items) i.Checked = true; Recount(); };
            var none = new ToolStripMenuItem("None");
            none.Click += (_, _) => { keep = true; s.ShufPlOff = pls.Select(p => p.id).ToList(); foreach (var i in items) i.Checked = false; Recount(); };
            plMenu.DropDownItems.Add(all);
            plMenu.DropDownItems.Add(none);
            plMenu.DropDownItems.Add(new ToolStripSeparator());
            foreach (var (id, name) in pls)
            {
                var i = Tick(name, () => !s.ShufPlOff.Contains(id), () => { if (!s.ShufPlOff.Remove(id)) s.ShufPlOff.Add(id); });
                i.Click += (_, _) => Recount();
                items.Add(i);
                plMenu.DropDownItems.Add(i);
            }
            KeepOpen(plMenu.DropDown, () => true);
        }
        m.Items.Add(plMenu);

        m.Items.Add(Tick("Local music", () => s.ShufLocal, () => s.ShufLocal = !s.ShufLocal));
        var dirs = s.LibraryFolders.ToList();
        var dirMenu = new ToolStripMenuItem($"Local music: folders ({dirs.Count(d => !s.ShufDirOff.Contains(d))} of {dirs.Count})") { Enabled = dirs.Count > 0 };
        foreach (var d in dirs)
        {
            var i = Tick(d, () => !s.ShufDirOff.Contains(d), () => { if (!s.ShufDirOff.Remove(d)) s.ShufDirOff.Add(d); });
            i.Click += (_, _) => dirMenu.Text = $"Local music: folders ({dirs.Count(x => !s.ShufDirOff.Contains(x))} of {dirs.Count})";
            dirMenu.DropDownItems.Add(i);
        }
        if (dirs.Count > 0) KeepOpen(dirMenu.DropDown, () => true);
        m.Items.Add(dirMenu);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Tick("Fewer switches (3 to 6 songs in a row from one list)", () => s.ShufRuns, () => s.ShufRuns = !s.ShufRuns));

        m.Closed += (_, _) => { app.Main.BeginInvoke(m.Dispose); app.SaveLayout(); };
        m.Show(screen);
    }

    static void KeepOpen(ToolStripDropDown d, Func<bool> when) =>
        d.Closing += (_, e) => { if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && when()) e.Cancel = true; };

    static void PlayChecked(App app)
    {
        var s = app.S;
        var pls = LibraryWindow.YtPlaylists(s).Where(p => !s.ShufPlOff.Contains(p.id)).Select(p => p.id).ToList();
        Play(app, s.ShufLiked, pls, s.ShufLocal, s.ShufDirOff.ToList(), s.ShufRuns, "Shuffle mix", mix: true);
    }

    /// <summary>Library > YouTube Music > Shuffle all YouTube Music.</summary>
    public static void PlayAllYouTube(App app) =>
        Play(app, true, LibraryWindow.YtPlaylists(app.S).Select(p => p.id).ToList(), false, new(), false, "Shuffle all YouTube Music", mix: false);

    /// <summary>
    /// Gathers the songs and plays as they come: the first source read starts playing at once, and
    /// each one after is mixed at random into the songs still to come. <paramref name="mix"/>: it is the
    /// Shuffle mix (its list shows, and is kept); else Now playing shows.
    /// </summary>
    static void Play(App app, bool liked, List<string> playlists, bool local, List<string> dirOff, bool runs, string title, bool mix)
    {
        if (_busy) { app.ShowNote("Already gathering songs...", 2000); return; }
        _busy = true;
        var ui = app.Main;
        var where = mix ? ViewKind.ShuffleMix : ViewKind.Queue;
        if (mix) { _mix = new(); app.LibWin.MixChanged(); }
        // the list shows at once, saying what is being read
        app.LibWin.SetLoading("Loading...", where);
        bool started = false;
        int count = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Say(string t) => ui.BeginInvoke(() => { app.ShowNote(t, 4000); if (!started) app.LibWin.SetLoading("Loading... " + t, where); });

        // on the window's thread: one source's songs, into the mix
        void Feed(List<Track> l, int cap)
        {
            var fresh = Shuffled(l.Where(t => seen.Add(t.Path)).ToList()).Take(cap).ToList();
            if (fresh.Count == 0) return;
            count += fresh.Count;
            if (!started)
            {
                started = true;
                app.LibWin.SetLoading(null, where);
                app.PlayTracks(fresh, 0);
                if (!app.LibWin.Visible) app.ToggleLibrary();
                app.LibWin.ShowView(new ViewKey(where));
            }
            else app.MixIntoQueue(fresh, runs);
            if (mix) { _mix = app.QueueTracks().ToList(); app.LibWin.MixChanged(); }
        }

        // the local songs now, on this thread (the library belongs to it): they can start at once
        if (local)
            Feed(app.Library.Tracks.Where(t => !dirOff.Any(d => t.Dir.StartsWith(d.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))).ToList(), Max);

        _ = Task.Run(async () =>
        {
            try
            {
                if ((liked || playlists.Count > 0) && !YtAccount.SignedIn) Say("YouTube Music: not signed in, left out");
                else if (liked || playlists.Count > 0)
                {
                    if (liked)
                    {
                        Say("Reading Liked music...");
                        try { var l = await YtMusic.Liked(CancellationToken.None); ui.BeginInvoke(() => Feed(l, int.MaxValue)); }
                        catch (Exception ex) { Say("Liked music: " + ex.Message); }
                    }
                    int done = 0;
                    using var three = new SemaphoreSlim(3);
                    await Task.WhenAll(playlists.Select(async id =>
                    {
                        await three.WaitAsync();
                        try
                        {
                            var l = await YtMusic.Playlist(id, CancellationToken.None);
                            ui.BeginInvoke(() => Feed(l, int.MaxValue));
                        }
                        catch { }
                        finally { three.Release(); Say($"Reading your YouTube Music playlists: {Interlocked.Increment(ref done)} / {playlists.Count}"); }
                    }));
                }
            }
            catch (Exception ex) { Say("Could not gather songs: " + ex.Message); }
            finally
            {
                ui.BeginInvoke(() =>
                {
                    _busy = false;
                    app.LibWin.SetLoading(null, where);
                    if (mix) { SaveMix(); app.LibWin.MixChanged(); }
                    if (!started) app.ShowNote("Nothing to shuffle: sign in to YouTube Music or add a music folder (right-click Shuffle mix)", 4000);
                    else app.ShowNote($"{title}: {count:N0} songs", 4000);
                });
            }
        });
    }

    /// <summary>All mixed at random, or (fewer switches) runs of 3 to 6 songs from one source at a time.</summary>
    static List<Track> Order(List<List<Track>> lists, bool runs)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var clean = lists.Select(l => Shuffled(l.Where(t => seen.Add(t.Path)).ToList())).ToList();
        int total = clean.Sum(l => l.Count);
        // the cap is shared by size, so a big local library doesn't crowd YouTube Music out
        var take = clean.Select(l => total > Max ? l.Take(Math.Max(1, (int)Math.Round(Max * (double)l.Count / total))).ToList() : l)
            .Where(l => l.Count > 0).ToList();
        if (!runs) return Shuffled(take.SelectMany(l => l).ToList()).Take(Max).ToList();
        var outList = new List<Track>();
        while (take.Any(l => l.Count > 0))
        {
            var left = take.Where(l => l.Count > 0).ToList();
            double r = Random.Shared.NextDouble() * left.Sum(l => l.Count);
            var pick = left[0];
            foreach (var l in left) { if ((r -= l.Count) < 0) { pick = l; break; } }
            int n = Math.Min(pick.Count, 3 + Random.Shared.Next(4));
            outList.AddRange(pick.Take(n));
            pick.RemoveRange(0, n);
        }
        return outList.Take(Max).ToList();
    }

    static List<Track> Shuffled(List<Track> l)
    {
        Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(l));
        return l;
    }
}
