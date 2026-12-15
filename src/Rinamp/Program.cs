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
