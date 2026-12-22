using System.IO.Pipes;

namespace Riffamp;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // Numbers and dates look and parse the same whatever the Windows region (all threads).
        // InvariantGlobalization would do this too, but it crashes WinForms when the keyboard language changes.
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.CurrentUICulture = inv;
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = inv;

        // The uninstaller: takes Riffamp out of Explorer's menus (Riffamp --unregister; only when they point at this copy)
        if (args.Length == 1 && args[0] == "--unregister")
        {
            try { if (UI.FileTypes.IsRegistered()) UI.FileTypes.Unregister(Core.Playlist.AudioExtensions.Concat(Core.Playlist.PlaylistExtensions)); } catch { }
            return 0;
        }

        // Debug helper: render the windows to PNG files and exit (Riffamp --render <dir> [files...])
        if (args.Length >= 2 && args[0] == "--render")
        {
            ApplicationConfiguration.Initialize();
            using var app = new App(args[2..], forRender: true);
            app.RenderToFiles(args[1]);
            return 0;
        }

        // Debug helper: scan folders into a library file and report timings (Riffamp --scan <library.dat> <folder>...)
        if (args.Length >= 3 && args[0] == "--scan")
        {
            ScanTest(args[1], args[2..]);
            return 0;
        }

        // Debug helper: register the Explorer integration under a scratch key, check it, remove it (Riffamp --test-filetypes <log>)
        if (args.Length >= 2 && args[0] == "--test-filetypes")
        {
            TestFileTypes(args[1]);
            return 0;
        }

        // Debug helper: cache moves and size limit in a scratch data folder (RIFFAMP_DATA) (Riffamp --test-cache <log> <other folder>)
        if (args.Length >= 3 && args[0] == "--test-cache")
        {
            DecoderTest.TestCache(args[1], args[2]);
            return 0;
        }

        // Debug helper: checks of the playback options without touching the user's settings (Riffamp --selftest <log> <song>)
        if (args.Length >= 3 && args[0] == "--selftest")
        {
            ApplicationConfiguration.Initialize();
            SelfTest(args[1], args[2]);
            return 0;
        }

        // Debug helper: YouTube Music search, audio address and reading it (Riffamp --yt <log> <words>)
        if (args.Length >= 3 && args[0] == "--yt")
        {
            YtTest(args[1], string.Join(' ', args[2..]));
            return 0;
        }

        // Debug helper: decodes each file given (APE, WavPack, Musepack, SPC) and reports (Riffamp --decoders <log> files...)
        // Debug helper: Radio Browser lists, and a few seconds read from stations (Riffamp --radio <log> <shelf|name:..|tag:..|country:..>)
        if (args.Length >= 3 && args[0] == "--radio")
        {
            DecoderTest.RadioTest(args[1], args[2]);
            return 0;
        }

        if (args.Length >= 3 && args[0] == "--decoders")
        {
            using var log = new StreamWriter(args[1]) { AutoFlush = true };
            foreach (var f in args[2..])
            {
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    if (f.EndsWith(".mkape")) { DecoderTest.MakeApe(f[..^6] + ".wav", f[..^6] + ".ape"); log.WriteLine($"made {f[..^6]}.ape"); continue; }
                    var it = new Core.PlaylistItem(f);
                    Core.TagReader.Fill(it);
                    log.WriteLine($"{Path.GetFileName(f)}: title '{it.Title}' length {it.Duration}");
                    string play = Core.Audio.Decoders.NeedsDecoding(f) ? Core.Audio.Decoders.DecodedFile(f).GetAwaiter().GetResult() : f;
                    using NAudio.Wave.WaveStream r = Core.Audio.Decoders.IsApe(f) ? new Core.Audio.ApeReader(f) : new NAudio.Wave.WaveFileReader(play);
                    var buf = new byte[r.WaveFormat.AverageBytesPerSecond];
                    long total = 0; int n; double peak = 0;
                    while ((n = r.Read(buf, 0, buf.Length)) > 0) { total += n; if (r.WaveFormat.BitsPerSample == 16) for (int i = 0; i + 1 < n; i += 2) peak = Math.Max(peak, Math.Abs((short)(buf[i] | buf[i + 1] << 8)) / 32768.0); }
                    r.Position = r.Length / 2;
                    int afterSeek = r.Read(buf, 0, buf.Length);
                    log.WriteLine($"  {r.WaveFormat} {r.TotalTime:mm\\:ss\\.f}, read {total:N0} bytes (peak {peak:0.00}), after seek {afterSeek:N0}, {sw.ElapsedMilliseconds} ms");
                }
                catch (Exception ex) { log.WriteLine($"{Path.GetFileName(f)}: FAILED {ex.GetType().Name}: {ex.Message}"); }
            }
            return 0;
        }

        // Debug helper: the YouTube Music sign-in window for 15 s, nothing kept (Riffamp --ytsignin)
        if (args.Length >= 1 && args[0] == "--ytsignin")
        {
            ApplicationConfiguration.Initialize();
            using var app = new App(Array.Empty<string>(), forRender: true);
            var w = new UI.YtSignInWindow(app, fresh: false);
            var t = new System.Windows.Forms.Timer { Interval = 15000 };
            t.Tick += (_, _) => { t.Stop(); w.Close(); };
            w.FormClosed += (_, _) => Application.ExitThread();
            w.Show();
            t.Start();
            Application.Run();
            return 0;
        }

        using var mutex = new Mutex(true, "Riffamp.SingleInstance.v1" + Core.AppPaths.InstanceTag, out bool first);
        if (args.Any(SingleInstance.IsExit))
        {
            if (!first) SingleInstance.Send(args);
            return 0;
        }
        if (!first && !Core.Settings.Load().AllowMultiple)
        {
            SingleInstance.Send(args);
            return 0;
        }

        ApplicationConfiguration.Initialize();
        using (var app = new App(args))
        {
            if (first) SingleInstance.Listen(app.OnRemoteArgs);
            Application.Run(app.Main);
        }
        return 0;
    }

    static void YtTest(string logFile, string words)
    {
        using var log = new StreamWriter(logFile) { AutoFlush = true };
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (words.StartsWith("stream:"))
            {
                // a song's audio and video address, the way Riffamp fetches them (yt-dlp, then YoutubeExplode)
                var vid = words[7..];
                Core.YouTube.YtMusic.Diag = m => log.WriteLine("  diag: " + m);
                var f = Core.YouTube.YtMusic.AudioFile(vid, default).GetAwaiter().GetResult();
                log.WriteLine($"audio via {Core.YouTube.YtMusic.LastWay}: {new FileInfo(f).Length:N0} bytes in {sw.ElapsedMilliseconds} ms");
                using (var r = new NAudio.Wave.MediaFoundationReader(f)) log.WriteLine($"  plays: {r.WaveFormat}, {r.TotalTime}");
                sw.Restart();
                var v = Core.YouTube.YtMusic.VideoUrl(vid, false, default).GetAwaiter().GetResult();
                log.WriteLine($"video in {sw.ElapsedMilliseconds} ms: {v[..Math.Min(60, v.Length)]}...");
                return;
            }
            if (words.StartsWith("artist:"))
            {
                // read only: the artist page's subscribe button, signed in
                Core.YouTube.YtAccount.Load();
                var (sub, unsub, raw) = Core.YouTube.YtMusic.SubscribeState(words[7..], default).GetAwaiter().GetResult();
                log.WriteLine($"signed in: {Core.YouTube.YtAccount.SignedIn}; subscribed: {sub?.ToString() ?? "?"}; unsubscribe request: {(unsub == null ? "none" : System.Text.Json.JsonSerializer.Serialize(unsub))}");
                log.WriteLine(raw.Length > 3000 ? raw[..3000] : raw);
                return;
            }
            if (words == "discover")
            {
                var d = Core.YouTube.YtMusic.Discover(default).GetAwaiter().GetResult();
                log.WriteLine($"discover: {d.Count} songs in {sw.ElapsedMilliseconds} ms");
                foreach (var t in d.Take(8)) log.WriteLine($"  {t.Path} | {t.Title} | {t.Artist} | {t.Album} | {t.DurationMs / 1000}s");
                return;
            }
            if (words == "home")
            {
                Core.YouTube.YtMusic.Diag = m => log.WriteLine("  diag: " + m);
                var home = Core.YouTube.YtMusic.Home(default).GetAwaiter().GetResult();
                log.WriteLine($"home: {home.Count} sections in {sw.ElapsedMilliseconds} ms");
                foreach (var h in home)
                {
                    var songs = Core.YouTube.YtMusic.ShelfSongs(h, default).GetAwaiter().GetResult();
                    log.WriteLine($"  {h.Title}: {h.Songs.Count} songs, {h.Lists.Count} lists -> {songs.Count} songs; first: {songs.FirstOrDefault()?.Title}");
                }
                var big = home.SelectMany(h => h.Lists).FirstOrDefault(l => l.StartsWith("VL"));
                if (big != null)
                {
                    var all = Core.YouTube.YtMusic.Playlist(big[2..], default).GetAwaiter().GetResult();
                    log.WriteLine($"playlist {big}: {all.Count} songs (paging)");
                }
                return;
            }
            if (words.StartsWith("kinds:"))
            {
                var q = words[6..];
                foreach (var kind in new[] { "all", "songs", "videos" })
                {
                    var l = Core.YouTube.YtMusic.Search(q, kind, default).GetAwaiter().GetResult();
                    log.WriteLine($"{kind}: {l.Count}, videos {l.Count(t => Core.YouTube.YtMusic.IsVideo(t.Path))}");
                    foreach (var t in l.Take(4)) log.WriteLine($"  {t.Title} | {t.Artist} | video={Core.YouTube.YtMusic.IsVideo(t.Path)}");
                }
                var aid = Core.YouTube.YtMusic.FindArtist(q, default).GetAwaiter().GetResult();
                log.WriteLine($"artist id {aid}");
                if (aid != null)
                {
                    var songs = Core.YouTube.YtMusic.ArtistSongs(aid, default).GetAwaiter().GetResult();
                    log.WriteLine($"artist songs: {songs.Count}");
                    foreach (var t in songs.Take(3)) log.WriteLine($"  {t.Title} | {t.Artist} | {t.Album}");
                    var albums = Core.YouTube.YtMusic.ArtistAlbums(aid, default).GetAwaiter().GetResult();
                    log.WriteLine($"albums: {albums.Count}");
                    foreach (var a in albums.Take(4)) log.WriteLine($"  {a.id} | {a.name} | {a.sub}");
                    if (albums.Count > 0)
                    {
                        var al = Core.YouTube.YtMusic.AlbumSongs(albums[0].id, default).GetAwaiter().GetResult();
                        log.WriteLine($"album songs: {al.Count}");
                        foreach (var t in al.Take(3)) log.WriteLine($"  {t.Title} | {t.Artist} | {t.Album} | {Core.YouTube.YtMusic.CoverUrl(Core.YouTube.YtMusic.IdOf(t.Path)!)}");
                        var dl = Environment.GetEnvironmentVariable("RIFFAMP_DL_DIR");
                        if (dl != null && al.Count > 0)
                        {
                            Core.YouTube.YtDownload.FolderOverride = dl;
                            sw.Restart();
                            var f = Core.YouTube.YtDownload.Save(al[0], default).GetAwaiter().GetResult();
                            using var tf = TagLib.File.Create(f);
                            log.WriteLine($"downloaded {f} {new FileInfo(f).Length} bytes in {sw.ElapsedMilliseconds} ms; tags {tf.Tag.FirstPerformer} - {tf.Tag.Title} [{tf.Tag.Album}] pics {tf.Tag.Pictures.Length}; {tf.Properties.AudioBitrate} kbps {tf.Properties.Duration}");
                        }
                    }
                }
                return;
            }
            var list = Core.YouTube.YtMusic.SearchSongs(words, default).GetAwaiter().GetResult();
            log.WriteLine($"search: {list.Count} songs in {sw.ElapsedMilliseconds} ms");
            foreach (var t in list.Take(5)) log.WriteLine($"  {t.Path} | {t.Title} | {t.Artist} | {t.Album} | {t.DurationMs / 1000}s | {Core.YouTube.YtMusic.CoverUrl(Core.YouTube.YtMusic.IdOf(t.Path)!)}");
            if (list.Count == 0) return;
            var id = Core.YouTube.YtMusic.IdOf(list[0].Path)!;
            sw.Restart();
            var vurl = Core.YouTube.YtMusic.VideoUrl(id, false, default).GetAwaiter().GetResult();
            log.WriteLine($"video url in {sw.ElapsedMilliseconds} ms ({Core.YouTube.YtMusic.SkippedStreams} refused streams left out): {vurl[..Math.Min(80, vurl.Length)]}...");
            using (var hc = new HttpClient())
            {
                var req = new HttpRequestMessage(HttpMethod.Get, vurl);
                req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 65535);
                var resp = hc.Send(req);
                log.WriteLine($"video stream answers {(int)resp.StatusCode} {resp.Content.Headers.ContentType}");
            }
            sw.Restart();
            var file = Core.YouTube.YtMusic.AudioFile(id, default).GetAwaiter().GetResult();
            log.WriteLine($"file {file} {new FileInfo(file).Length} bytes in {sw.ElapsedMilliseconds} ms");
            using (var r = new NAudio.Wave.MediaFoundationReader(file))
            {
                var buf = new byte[r.WaveFormat.AverageBytesPerSecond];
                int n = r.Read(buf, 0, buf.Length);
                r.CurrentTime = TimeSpan.FromSeconds(120);
                int n2 = r.Read(buf, 0, buf.Length);
                log.WriteLine($"plays: {r.WaveFormat} {r.TotalTime} read {n}, after seek {n2}");
            }
            var other = Environment.GetEnvironmentVariable("RIFFAMP_YT_OTHER");
            if (other != null)
                using (var r = new NAudio.Wave.MediaFoundationReader(other))
                {
                    var buf = new byte[r.WaveFormat.AverageBytesPerSecond];
                    log.WriteLine($"other file reads {r.Read(buf, 0, buf.Length)}");
                }
            sw.Restart();
            Core.YouTube.YtMusic.AudioFile(id, default).GetAwaiter().GetResult();
            log.WriteLine($"second time {sw.ElapsedMilliseconds} ms");
        }
        catch (Exception ex) { log.WriteLine("FAILED: " + ex); }
    }

    static void SelfTest(string logFile, string song)
    {
        using var log = new StreamWriter(logFile) { AutoFlush = true };
        void Check(string what, bool ok, string detail = "") => log.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? ": " + detail : "")}");
        void Pump(int ms) { var end = Environment.TickCount64 + ms; while (Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(10); } }

        var f = new Core.TitleFormat.Fields("Song", "", "Album", "", 2020, "", 7, @"C:\m\07 Song.mp3");
        Check("format without artist drops the dash", Core.TitleFormat.Apply("[%artist% - ]%title%", f) == "Song", Core.TitleFormat.Apply("[%artist% - ]%title%", f));
        Check("format fields", Core.TitleFormat.Apply("%tracknumber%. %title% (%album%, %year%)", f) == "07. Song (Album, 2020)", Core.TitleFormat.Apply("%tracknumber%. %title% (%album%, %year%)", f));
        Check("empty format falls back to file name", Core.TitleFormat.Apply("[%artist%]", f) == "07 Song");

        var rg = new Core.ReplayGain(-6, 0.5, -3, 0.9);
        Check("RG off", rg.Factor(0, 0, 0, true) == 1f);
        Check("RG track -6 dB", Math.Abs(rg.Factor(1, 0, 0, true) - 0.501f) < 0.01f, rg.Factor(1, 0, 0, true).ToString("0.000"));
        Check("RG album -3 dB", Math.Abs(rg.Factor(2, 0, 0, true) - 0.708f) < 0.01f, rg.Factor(2, 0, 0, true).ToString("0.000"));
        Check("RG no-clip limits +12 dB on peak 0.5 to 2.0", Math.Abs(rg.Factor(1, 0, 18, true) - 2f) < 0.01f, rg.Factor(1, 0, 18, true).ToString("0.000"));
        var none = Core.ReplayGain.Read(song);
        Check("RG untagged file uses the default", Math.Abs(none.Factor(1, -6, 0, true) - 0.501f) < 0.01f, $"track={none.Track}");

        // what WinForms does on WM_INPUTLANGCHANGE: look up the keyboard language by number (0x0416 = pt-BR)
        string lang; try { lang = System.Globalization.CultureInfo.GetCultureInfo(0x0416).Name; } catch (Exception ex) { lang = ex.GetType().Name; }
        Check("keyboard language can change", lang == "pt-BR", lang);
        Check("numbers do not follow the Windows region", 1.5.ToString() == "1.5" && Task.Run(() => 1.5.ToString()).Result == "1.5");

        var devs = Core.Audio.AudioEngine.Devices();
        Check("output devices listed", devs.Count >= 1, string.Join(" | ", devs.Select(d => $"{d.id}:{d.name}")));

        using (var form = new Form { ShowInTaskbar = false, Opacity = 0 })
        {
            form.Show();
            using var eng = new Core.Audio.AudioEngine { Volume = 0.05f, BufferMs = 300 };
            eng.Open(song);
            eng.Play();
            Pump(400);
            Check("playing", eng.State == Core.Audio.PlayState.Playing && eng.Position > TimeSpan.Zero, eng.Position.ToString());
            eng.StartFade(500);
            Pump(150);
            Check("fading, not yet done", eng.Fading && !eng.FadeDone);
            Pump(800);
            Check("fade done after its length", eng.FadeDone);
            eng.Stop();
            Check("stop clears the fade", !eng.Fading && !eng.FadeDone && eng.State == Core.Audio.PlayState.Stopped);
            eng.DeviceNumber = devs.Count > 1 ? devs[1].id : -1;
            eng.BufferMs = 600;
            eng.Open(song); eng.Play(); Pump(300);
            Check("plays on device " + eng.DeviceNumber + " with a 600 ms buffer", eng.State == Core.Audio.PlayState.Playing && eng.Position > TimeSpan.Zero, eng.Position.ToString());
            eng.Close();
        }

        using (var keys = new UI.GlobalKeys(_ => { }))
        {
            var failed = keys.Apply(media: true, ctrlAlt: true);
            Check("global keys registered", failed.Count == 0, failed.Count == 0 ? "all 13" : "held elsewhere: " + string.Join(", ", failed));
        }
    }

    static void TestFileTypes(string logFile)
    {
        using var log = new StreamWriter(logFile) { AutoFlush = true };
        const string root = @"Software\RiffampTest";
        UI.FileTypes.ClassesRoot = root + @"\Classes";
        var hk = Microsoft.Win32.Registry.CurrentUser;
        try
        {
            log.WriteLine($"before: registered={UI.FileTypes.IsRegistered()}");
            UI.FileTypes.Register(new[] { ".mp3", ".flac" });
            log.WriteLine($"after register: registered={UI.FileTypes.IsRegistered()}");
            void Dump(string path)
            {
                using var k = hk.OpenSubKey(path);
                if (k == null) { log.WriteLine($"  {path}: (missing)"); return; }
                foreach (var n in k.GetValueNames()) log.WriteLine($"  {path} [{(n.Length == 0 ? "(default)" : n)}] = {k.GetValue(n) switch { byte[] b => $"bytes[{b.Length}]", var v => v }}");
                foreach (var sub in k.GetSubKeyNames()) Dump(path + "\\" + sub);
            }
            Dump(root);
            UI.FileTypes.Unregister(new[] { ".mp3", ".flac" });
            log.WriteLine($"after unregister: registered={UI.FileTypes.IsRegistered()}");
            Dump(root);
        }
        catch (Exception ex) { log.WriteLine("ERROR " + ex); }
        finally { hk.DeleteSubKeyTree(root, false); log.WriteLine($"scratch key removed: {hk.OpenSubKey(root) == null}"); }
    }

    static void ScanTest(string file, string[] roots)
    {
        var log = new StreamWriter(file + ".log") { AutoFlush = true };
        var lib = new Core.Library.MusicLibrary(file);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        lib.Load();
        log.WriteLine($"load: {lib.Tracks.Count} songs in {lib.LoadTime.TotalMilliseconds:N0} ms");
        lib.Progress += s => { if (s.Finished) log.WriteLine($"{s.Phase} {s.Done}/{s.Total}"); };
        sw.Restart();
        lib.ScanAsync(roots).GetAwaiter().GetResult();
        log.WriteLine($"scan: {lib.Tracks.Count} songs in {sw.Elapsed.TotalSeconds:N1} s, file {new FileInfo(file).Length / 1024} KB");
        GC.Collect();
        log.WriteLine($"managed heap after load+scan: {GC.GetTotalMemory(true) / 1024 / 1024} MB");
        var lib2 = new Core.Library.MusicLibrary(file);
        lib2.Load();
        log.WriteLine($"reload: {lib2.Tracks.Count} songs in {lib2.LoadTime.TotalMilliseconds:N0} ms");
        foreach (var t in lib2.Tracks.Where(t => t.Album.Length > 0).Take(5))
            log.WriteLine($"  {t.Display} | {t.Album} | {t.Year} | {t.Duration:m\\:ss} | {t.Bitrate} kbps | cover {t.HasCover}");
        log.WriteLine($"no tags (title from file name): {lib2.Tracks.Count(t => t.Artist.Length == 0)}");
    }
}

/// <summary>A second Riffamp started with files hands them to the running one and exits.</summary>
static class SingleInstance
{
    static readonly string PipeName = "Riffamp.Pipe.v1" + Core.AppPaths.InstanceTag;
    public const string ShowCommand = "\u0001show";

    public static void Send(string[] args)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            c.Connect(2000);
            using var w = new StreamWriter(c);
            if (args.Length == 0) w.WriteLine(ShowCommand);
            foreach (var a in args) w.WriteLine(IsUrl(a) || IsSwitch(a) ? a : Path.GetFullPath(a));
        }
        catch { /* the first instance is closing: nothing to do */ }
    }

    public static void Listen(Action<string[]> onArgs)
    {
        var t = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    s.WaitForConnection();
                    using var r = new StreamReader(s);
                    var lines = new List<string>();
                    while (r.ReadLine() is { } l) if (l.Length > 0) lines.Add(l);
                    onArgs(lines.ToArray());
                }
                catch { Thread.Sleep(500); }
            }
        }) { IsBackground = true, Name = "Riffamp pipe" };
        t.Start();
    }

    /// <summary>"/ADD" (Riffamp's switch): enqueue the files instead of playing them.</summary>
    public static bool IsSwitch(string s) => s.Equals("/ADD", StringComparison.OrdinalIgnoreCase) || IsExit(s);

    /// <summary>/EXIT: the running Riffamp saves everything and closes (run.cmd uses it before an update).</summary>
    public static bool IsExit(string s) => s.Equals("/EXIT", StringComparison.OrdinalIgnoreCase);

    public static bool IsUrl(string s) =>
        s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
}

/// <summary>For --decoders: makes an APE file from a WAV with Monkey's Audio's own library.</summary>
static class DecoderTest
{
    const string Dll = "MACDll64.dll";
    [System.Runtime.InteropServices.DllImport(Dll)] static extern IntPtr c_APECompress_Create(out int err);
    [System.Runtime.InteropServices.DllImport(Dll, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int c_APECompress_StartW(IntPtr h, string file, byte[] wfx, long maxBytes, int level, IntPtr header, long headerBytes);
    [System.Runtime.InteropServices.DllImport(Dll)] static extern long c_APECompress_AddData(IntPtr h, byte[] data, int bytes);
    [System.Runtime.InteropServices.DllImport(Dll)] static extern int c_APECompress_Finish(IntPtr h, IntPtr term, long termBytes, long wavTermBytes);
    [System.Runtime.InteropServices.DllImport(Dll)] static extern void c_APECompress_Destroy(IntPtr h);

    public static void MakeApe(string wav, string ape)
    {
        System.Runtime.InteropServices.NativeLibrary.Load(Path.Combine(Core.Audio.Decoders.Dir, Dll));
        using var r = new NAudio.Wave.WaveFileReader(wav);
        var f = r.WaveFormat;
        var wfx = new byte[18];
        BitConverter.GetBytes((short)1).CopyTo(wfx, 0); BitConverter.GetBytes((short)f.Channels).CopyTo(wfx, 2);
        BitConverter.GetBytes(f.SampleRate).CopyTo(wfx, 4); BitConverter.GetBytes(f.AverageBytesPerSecond).CopyTo(wfx, 8);
        BitConverter.GetBytes((short)f.BlockAlign).CopyTo(wfx, 12); BitConverter.GetBytes((short)f.BitsPerSample).CopyTo(wfx, 14);
        var h = c_APECompress_Create(out int err);
        if (h == IntPtr.Zero) throw new Exception("create " + err);
        try
        {
            int rc = c_APECompress_StartW(h, ape, wfx, -1, 2000, IntPtr.Zero, -1);
            if (rc != 0) throw new Exception("start " + rc);
            var buf = new byte[f.AverageBytesPerSecond];
            int n;
            while ((n = r.Read(buf, 0, buf.Length)) > 0) c_APECompress_AddData(h, buf, n);
            rc = c_APECompress_Finish(h, IntPtr.Zero, 0, 0);
            if (rc != 0) throw new Exception("finish " + rc);
        }
        finally { c_APECompress_Destroy(h); }
    }

    internal static void RadioTest(string log, string what)
    {
        using var w = new StreamWriter(log) { AutoFlush = true };
        try
        {
            var ct = CancellationToken.None;
            var list = what.Contains(':')
                ? Core.Radio.RadioBrowser.Search(what[(what.IndexOf(':') + 1)..], what[..what.IndexOf(':')], ct).GetAwaiter().GetResult()
                : Core.Radio.RadioBrowser.Shelf(what, ct).GetAwaiter().GetResult();
            w.WriteLine($"{list.Count} stations");
            foreach (var t in list.Take(12)) w.WriteLine($"  {t.Title} | {t.Artist} | {t.Album} | {t.Path}");
            int ok = 0;
            foreach (var t in list.Take(6))
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    using var r = Core.Audio.AudioEngine.OpenReader(t.Path);
                    var buf = new byte[r.WaveFormat.AverageBytesPerSecond];
                    long got = 0;
                    for (int i = 0; i < 3; i++) { int n = r.Read(buf, 0, buf.Length); if (n <= 0) break; got += n; }
                    w.WriteLine($"  OK {t.Title}: {r.WaveFormat}, len {r.TotalTime}, read {got / (double)r.WaveFormat.AverageBytesPerSecond:0.0}s in {sw.ElapsedMilliseconds} ms");
                    ok++;
                }
                catch (Exception ex) { w.WriteLine($"  FAIL {t.Title} ({t.Album}) after {sw.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message}"); }
            }
            w.WriteLine($"{ok} of {Math.Min(6, list.Count)} opened");
        }
        catch (Exception ex) { w.WriteLine("ERROR " + ex); }
    }

    public static void TestCache(string logFile, string other)
    {
        using var log = new StreamWriter(logFile) { AutoFlush = true };
        void Ok(bool c, string what) => log.WriteLine((c ? "ok   " : "FAIL ") + what);
        var s = new Core.Settings { CacheMaxMb = 10000 };
        Core.Cache.Init(s);
        var home = Core.Cache.Dir;
        log.WriteLine("default " + home);
        Directory.CreateDirectory(Path.Combine(home, "YouTube"));
        Directory.CreateDirectory(Path.Combine(home, "Decoded"));
        var t0 = DateTime.UtcNow.AddHours(-10);
        for (int i = 0; i < 5; i++)
        {
            var f = Path.Combine(home, "YouTube", $"song{i}.aac");
            File.WriteAllBytes(f, new byte[30 << 20]);
            File.SetLastAccessTimeUtc(f, t0.AddMinutes(i));
        }
        File.WriteAllBytes(Path.Combine(home, "Decoded", "abc.wav"), new byte[15 << 20]);
        File.WriteAllBytes(Path.Combine(home, "YouTube", "x.aac.part"), new byte[10]);
        File.WriteAllText(Path.Combine(home, "yt-artists-page.json"), "{}");
        File.WriteAllText(Path.Combine(home, "notes.txt"), "not ours");
        var (b, n) = Core.Cache.Usage();
        Ok(n == 6, $"usage {n} files {b >> 20} MB");

        // a song in use: copied, its original stays until the next start
        var held = new FileStream(Path.Combine(home, "YouTube", "song4.aac"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var msgs = new List<string>();
        var why = Core.Cache.MoveTo(s, other, new SyncProgress(msgs.Add));
        Ok(why == null, "move accepted " + why);
        Ok(Core.Cache.Dir == Path.GetFullPath(other).TrimEnd('\\'), "dir now " + Core.Cache.Dir);
        Ok(Core.Cache.File("YouTube", "song0.aac").Length > 0, "lookup during move " + Core.Cache.File("YouTube", "song0.aac"));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while ((Core.Cache.Moving || msgs.Count == 0 || msgs[^1].StartsWith("Moving")) && sw.ElapsedMilliseconds < 60000) Thread.Sleep(50);
        log.WriteLine("last message: " + msgs.LastOrDefault());
        Ok(s.CacheFolder == Core.Cache.Dir, "setting " + s.CacheFolder);
        Ok(s.CacheMoveFrom.Count == 1, "old folder pending (song in use): " + string.Join(";", s.CacheMoveFrom));
        Ok(File.Exists(Path.Combine(other, "YouTube", "song4.aac")) && File.Exists(Path.Combine(home, "YouTube", "song4.aac")), "song in use copied, original kept");
        Ok(Enumerable.Range(0, 4).All(i => File.Exists(Path.Combine(other, "YouTube", $"song{i}.aac")) && !File.Exists(Path.Combine(home, "YouTube", $"song{i}.aac"))), "others moved");
        Ok(File.Exists(Path.Combine(other, "Decoded", "abc.wav")), "decoded moved");
        Ok(File.Exists(Path.Combine(other, "yt-artists-page.json")), "artists page moved");
        Ok(File.Exists(Path.Combine(home, "notes.txt")), "other files left alone");
        Ok(!File.Exists(Path.Combine(home, "YouTube", "x.aac.part")), "unfinished download removed");
        var a0 = File.GetLastAccessTimeUtc(Path.Combine(other, "YouTube", "song0.aac"));
        Ok(Math.Abs((a0 - t0).TotalSeconds) < 5, "last played time kept " + a0.ToString("o"));
        log.WriteLine($"   song4: new {File.Exists(Path.Combine(other, "YouTube", "song4.aac"))} old {File.Exists(Path.Combine(home, "YouTube", "song4.aac"))}; new folder: " + string.Join(",", Directory.GetFiles(Path.Combine(other, "YouTube")).Select(Path.GetFileName)));
        held.Dispose();

        // the next start finishes it
        msgs.Clear();
        Core.Cache.Init(s);
        sw.Restart();
        while ((Core.Cache.Moving || s.CacheMoveFrom.Count > 0) && sw.ElapsedMilliseconds < 30000) Thread.Sleep(50);
        Ok(s.CacheMoveFrom.Count == 0 && !File.Exists(Path.Combine(home, "YouTube", "song4.aac")), "finished at the next start");
        Ok(Directory.Exists(home) && !Directory.Exists(Path.Combine(home, "YouTube")), "old folder emptied, kept for notes.txt");

        // refusals
        Ok(Core.Cache.MoveTo(s, Path.Combine(other, "YouTube"), null) != null, "inside the cache refused");

        // size limit: 100 MB keeps the 3 most recent (song4, song3, song2 = 90 MB) and the newest decoded? (oldest go)
        File.SetLastAccessTimeUtc(Path.Combine(other, "Decoded", "abc.wav"), t0.AddMinutes(-5));
        foreach (var f in Directory.GetFiles(Path.Combine(other, "YouTube"))) log.WriteLine($"   {Path.GetFileName(f)} {File.GetLastAccessTimeUtc(f):o}");
        Core.Cache.MaxBytes = 100L << 20;
        Core.Cache.Trim();
        var left = Directory.GetFiles(Path.Combine(other, "YouTube")).Select(Path.GetFileName).OrderBy(x => x).ToList();
        Ok(string.Join(",", left) == "song2.aac,song3.aac,song4.aac" && !File.Exists(Path.Combine(other, "Decoded", "abc.wav")), "trimmed to " + string.Join(",", left) + $" ({Core.Cache.Usage().bytes >> 20} MB)");

        // back to the default
        msgs.Clear();
        Ok(Core.Cache.MoveTo(s, null, new SyncProgress(msgs.Add)) == null, "back to default accepted");
        sw.Restart();
        while ((Core.Cache.Moving || msgs.Count == 0 || msgs[^1].StartsWith("Moving")) && sw.ElapsedMilliseconds < 60000) Thread.Sleep(50);
        Ok(s.CacheFolder == "" && Core.Cache.IsDefault && s.CacheMoveFrom.Count == 0, "default again: " + msgs.LastOrDefault());
        Ok(File.Exists(Path.Combine(home, "YouTube", "song3.aac")) && !Directory.Exists(other), "moved back, other folder removed");
        Ok(Core.Cache.Clear() == 3 && Core.Cache.Usage().files == 0, "emptied");
    }

    sealed class SyncProgress(Action<string> a) : IProgress<string> { public void Report(string v) { lock (a) a(v); } }
}
