using Rinamp.Core;
using Rinamp.Core.Library;
using Rinamp.Core.YouTube;

namespace Rinamp.UI;

/// <summary>
/// Our fork's "shuffle everything": your YouTube Music library (Liked music and your playlists) and
/// your local music, mixed in one random list.
/// - Right-click the Shuffle button: tick what goes in (Liked music, each playlist, each music folder),
///   then "Play shuffled mix". The ticks are remembered.
/// - Library > YouTube Music > "Shuffle all YouTube Music": Liked music and every playlist.
/// "Fewer switches" plays a few songs in a row from one source before the next. At most <see cref="Max"/>
/// songs, shared between the sources by their size.
/// </summary>
static class ShuffleMix
{
    const int Max = 2000;
    static bool _busy;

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

        m.Items.Add(new ToolStripMenuItem("Play shuffled mix", null, (_, _) => PlayChecked(app)) { Font = new Font(m.Font, FontStyle.Bold) });
        m.Items.Add(new ToolStripMenuItem("Shuffle this list", null, (_, _) => app.ToggleShuffle()) { Checked = s.Shuffle, ShortcutKeyDisplayString = "S" });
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
        m.Items.Add(Tick("Fewer switches (a few songs in a row from each)", () => s.ShufRuns, () => s.ShufRuns = !s.ShufRuns));

        m.Closed += (_, _) => { app.Main.BeginInvoke(m.Dispose); app.SaveLayout(); };
        m.Show(screen);
    }

    static void KeepOpen(ToolStripDropDown d, Func<bool> when) =>
        d.Closing += (_, e) => { if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && when()) e.Cancel = true; };

    static void PlayChecked(App app)
    {
        var s = app.S;
        var pls = LibraryWindow.YtPlaylists(s).Where(p => !s.ShufPlOff.Contains(p.id)).Select(p => p.id).ToList();
        Play(app, s.ShufLiked, pls, s.ShufLocal, s.ShufDirOff.ToList(), s.ShufRuns, "Shuffled mix");
    }

    /// <summary>Library > YouTube Music > Shuffle all YouTube Music.</summary>
    public static void PlayAllYouTube(App app) =>
        Play(app, true, LibraryWindow.YtPlaylists(app.S).Select(p => p.id).ToList(), false, new(), false, "Shuffle all YouTube Music");

    static void Play(App app, bool liked, List<string> playlists, bool local, List<string> dirOff, bool runs, string title)
    {
        if (_busy) { app.ShowNote("Already gathering songs...", 2000); return; }
        _busy = true;
        var ui = app.Main;
        // Now playing shows at once, saying what is being read
        app.LibWin.SetQueueLoading("Loading...");
        void Say(string t) => ui.BeginInvoke(() => { app.ShowNote(t, 4000); app.LibWin.SetQueueLoading("Loading... " + t); });
        void Done() => ui.BeginInvoke(() => app.LibWin.SetQueueLoading(null));
        // the local songs now, on this thread (the library belongs to it)
        var localSongs = !local ? new List<Track>() : app.Library.Tracks
            .Where(t => !dirOff.Any(d => t.Dir.StartsWith(d.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))).ToList();
        _ = Task.Run(async () =>
        {
            try
            {
                var lists = new List<List<Track>>();
                if ((liked || playlists.Count > 0) && !YtAccount.SignedIn) Say("YouTube Music: not signed in, left out");
                else if (liked || playlists.Count > 0)
                {
                    var yt = new List<Track>();
                    if (liked)
                    {
                        Say("Reading Liked music...");
                        try { yt.AddRange(await YtMusic.Liked(CancellationToken.None)); } catch (Exception ex) { Say("Liked music: " + ex.Message); }
                    }
                    int done = 0;
                    using var three = new SemaphoreSlim(3);
                    await Task.WhenAll(playlists.Select(async id =>
                    {
                        await three.WaitAsync();
                        try
                        {
                            var l = await YtMusic.Playlist(id, CancellationToken.None);
                            lock (yt) yt.AddRange(l);
                        }
                        catch { }
                        finally { three.Release(); Say($"Reading your YouTube Music playlists: {Interlocked.Increment(ref done)} / {playlists.Count}"); }
                    }));
                    lists.Add(yt);
                }
                if (local) lists.Add(localSongs);
                int total = lists.Sum(l => l.Count);
                var mix = Order(lists, runs);
                ui.BeginInvoke(() =>
                {
                    app.LibWin.SetQueueLoading(null);
                    if (mix.Count == 0) { app.ShowNote("Nothing to shuffle: sign in to YouTube Music or add a music folder (right-click Shuffle)", 4000); return; }
                    app.PlayTracks(mix, 0);
                    // the mix shows in the library, as the list playing
                    if (!app.LibWin.Visible) app.ToggleLibrary();
                    app.LibWin.ShowView(new ViewKey(ViewKind.Queue));
                    app.ShowNote($"{title}: {mix.Count:N0} songs" + (total > mix.Count ? $" (a random {Max:N0} of {total:N0})" : ""), 4000);
                });
            }
            catch (Exception ex) { Say("Could not gather songs: " + ex.Message); Done(); }
            finally { _busy = false; }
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
