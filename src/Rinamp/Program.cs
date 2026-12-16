using System.IO.Pipes;

namespace Rinamp;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // Debug helper: render the windows to PNG files and exit (Rinamp --render <dir> [files...])
        if (args.Length >= 2 && args[0] == "--render")
        {
            ApplicationConfiguration.Initialize();
            using var app = new App(args[2..], forRender: true);
            app.RenderToFiles(args[1]);
            return 0;
        }

        // Debug helper: scan folders into a library file and report timings (Rinamp --scan <library.dat> <folder>...)
        if (args.Length >= 3 && args[0] == "--scan")
        {
            ScanTest(args[1], args[2..]);
            return 0;
        }

        using var mutex = new Mutex(true, "Rinamp.SingleInstance.v1", out bool first);
        if (!first)
        {
            SingleInstance.Send(args);
            return 0;
        }

        ApplicationConfiguration.Initialize();
        using (var app = new App(args))
        {
            SingleInstance.Listen(app.OnRemoteArgs);
            Application.Run(app.Main);
        }
        return 0;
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

/// <summary>A second Rinamp started with files hands them to the running one and exits.</summary>
static class SingleInstance
{
    const string PipeName = "Rinamp.Pipe.v1";
    public const string ShowCommand = "\u0001show";

    public static void Send(string[] args)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            c.Connect(2000);
            using var w = new StreamWriter(c);
            if (args.Length == 0) w.WriteLine(ShowCommand);
            foreach (var a in args) w.WriteLine(IsUrl(a) ? a : Path.GetFullPath(a));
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
        }) { IsBackground = true, Name = "Rinamp pipe" };
        t.Start();
    }

    public static bool IsUrl(string s) =>
        s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
}
