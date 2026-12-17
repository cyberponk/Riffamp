using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RiffampLauncher;

/// <summary>
/// Starts Riffamp.App.exe with a .NET runtime it can use. Where it looks, in order: DOTNET_ROOT,
/// the folders listed in dotnet.path next to this file, Riffamp's own copy in %LOCALAPPDATA%\Riffamp\dotnet,
/// the system-wide .NET. When none has the version needed, it asks once, then downloads the official
/// runtime zips from Microsoft into Riffamp's own folder (no administrator rights, nothing system-wide).
/// </summary>
static class Program
{
    const string AppExe = "Riffamp.App.exe";
    const string Feed = "https://builds.dotnet.microsoft.com/dotnet";

    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        string app = Path.Combine(dir, AppExe);
        if (!File.Exists(app))
        {
            MessageBox.Show($"{AppExe} is missing from {dir}.\n\nPlease reinstall Riffamp.", "Riffamp", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        int major = NeededMajor(Path.Combine(dir, "Riffamp.App.runtimeconfig.json"));

        string root = Candidates(dir).FirstOrDefault(r => Has(r, major));
        if (root == null)
        {
            // only the very first start of a Riffamp that only asks to close needs nothing
            if (args.Any(a => a.Equals("/EXIT", StringComparison.OrdinalIgnoreCase))) return 0;
            string target = OwnRuntimeDir();
            var answer = MessageBox.Show(
                $"Riffamp needs the .NET {major} Desktop Runtime, which is not on this computer yet.\n\n" +
                $"Download it now from Microsoft (about 75 MB) and set it up for Riffamp?\n\n" +
                $"It goes in {target}. Nothing is installed system-wide and no administrator rights are needed.",
                "Riffamp", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return 1;
            using (var f = new InstallForm(major, target))
            {
                Application.Run(f);
                if (f.Error != null)
                {
                    MessageBox.Show("The .NET runtime could not be set up:\n\n" + f.Error.Message, "Riffamp", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }
            if (!Has(target, major))
            {
                MessageBox.Show("The downloaded runtime is not complete. Please start Riffamp again.", "Riffamp", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            root = target;
        }

        var psi = new ProcessStartInfo(app, string.Join(" ", args.Select(Quote)))
        {
            UseShellExecute = false,
            WorkingDirectory = dir,
        };
        psi.EnvironmentVariables["DOTNET_ROOT"] = root;
        try { Process.Start(psi); }
        catch (Exception e)
        {
            MessageBox.Show("Riffamp could not start:\n\n" + e.Message, "Riffamp", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        return 0;
    }

    /// <summary>The runtime's major version the player was built for (runtimeconfig.json), 10 by default.</summary>
    static int NeededMajor(string runtimeConfig)
    {
        try
        {
            var m = Regex.Match(File.ReadAllText(runtimeConfig), "\"version\"\\s*:\\s*\"(\\d+)\\.");
            if (m.Success) return int.Parse(m.Groups[1].Value);
        }
        catch { }
        return 10;
    }

    static string OwnRuntimeDir() =>
        Environment.GetEnvironmentVariable("RIFFAMP_RUNTIME") is { Length: > 0 } d ? Path.GetFullPath(d)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Riffamp", "dotnet");

    static IEnumerable<string> Candidates(string dir)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } env) yield return env;
        var list = Path.Combine(dir, "dotnet.path");
        if (File.Exists(list))
            foreach (var line in File.ReadAllLines(list))
                if (line.Trim().Length > 0 && !line.TrimStart().StartsWith("#")) yield return line.Trim();
        yield return OwnRuntimeDir();
        string global = null;
        try
        {
            using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)
                .OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64");
            global = k?.GetValue("InstallLocation") as string;
        }
        catch { }
        if (!string.IsNullOrEmpty(global)) yield return global;
        yield return Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
    }

    /// <summary>A .NET folder with the host and both runtimes the player needs.</summary>
    static bool Has(string root, int major)
    {
        try
        {
            if (!Directory.Exists(Path.Combine(root, "host", "fxr"))) return false;
            bool Fw(string name)
            {
                var d = Path.Combine(root, "shared", name);
                return Directory.Exists(d) && Directory.GetDirectories(d, major + ".*").Length > 0;
            }
            return Fw("Microsoft.NETCore.App") && Fw("Microsoft.WindowsDesktop.App");
        }
        catch { return false; }
    }

    static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
        var sb = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in a)
        {
            if (c == '\\') { slashes++; continue; }
            sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
            slashes = 0;
            sb.Append(c);
        }
        sb.Append('\\', slashes * 2).Append('"');
        return sb.ToString();
    }

    /// <summary>Downloads and unpacks the runtime, showing how far it got.</summary>
    sealed class InstallForm : Form
    {
        readonly int _major;
        readonly string _target;
        readonly Label _label;
        readonly ProgressBar _bar;
        public Exception Error { get; private set; }

        public InstallForm(int major, string target)
        {
            _major = major; _target = target;
            Text = "Riffamp";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(420, 96);
            Font = SystemFonts.MessageBoxFont;
            _label = new Label { Left = 16, Top = 16, Width = 388, Height = 22, Text = "Getting ready..." };
            _bar = new ProgressBar { Left = 16, Top = 46, Width = 388, Height = 20, Maximum = 1000 };
            Controls.Add(_label);
            Controls.Add(_bar);
            Shown += async (_, _) =>
            {
                try { await Install(); }
                catch (Exception e) { Error = e; }
                Close();
            };
            FormClosing += (_, e) => { if (_busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        }

        bool _busy = true;

        async Task Install()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var tmp = Path.Combine(Path.GetTempPath(), "Riffamp-runtime-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            try
            {
                using var wc = new WebClient();
                wc.Headers[HttpRequestHeader.UserAgent] = "Riffamp";
                _label.Text = "Looking for the latest .NET " + _major + "...";
                string ver = (await wc.DownloadStringTaskAsync($"{Feed}/WindowsDesktop/{_major}.0/latest.version")).Trim().Split('\n').Last().Trim();
                if (!Regex.IsMatch(ver, @"^\d+\.\d+\.\d+")) throw new Exception("Unexpected version from Microsoft: " + ver);

                var parts = new[]
                {
                    ($"{Feed}/Runtime/{ver}/dotnet-runtime-{ver}-win-x64.zip", ".NET Runtime " + ver),
                    ($"{Feed}/WindowsDesktop/{ver}/windowsdesktop-runtime-{ver}-win-x64.zip", ".NET Desktop Runtime " + ver),
                };
                var zips = new List<string>();
                for (int i = 0; i < parts.Length; i++)
                {
                    var (url, name) = parts[i];
                    var file = Path.Combine(tmp, i + ".zip");
                    int part = i;
                    DownloadProgressChangedEventHandler h = (_, e) =>
                    {
                        _label.Text = $"Downloading {name}: {e.BytesReceived / 1048576.0:0.0} of {Math.Max(e.TotalBytesToReceive, 1) / 1048576.0:0.0} MB";
                        _bar.Value = (int)((part + e.BytesReceived / (double)Math.Max(e.TotalBytesToReceive, 1)) * 450);
                    };
                    wc.DownloadProgressChanged += h;
                    await wc.DownloadFileTaskAsync(new Uri(url), file);
                    wc.DownloadProgressChanged -= h;
                    zips.Add(file);
                }

                _label.Text = "Unpacking...";
                _bar.Value = 900;
                var staging = _target + ".new";
                await Task.Run(() =>
                {
                    if (Directory.Exists(staging)) Directory.Delete(staging, true);
                    Directory.CreateDirectory(staging);
                    foreach (var z in zips) Extract(z, staging);
                    // swap in only once everything is there, so a half-done copy is never used
                    if (Directory.Exists(_target)) Directory.Delete(_target, true);
                    Directory.CreateDirectory(Path.GetDirectoryName(_target));
                    Directory.Move(staging, _target);
                });
                _bar.Value = 1000;
                _label.Text = "Done. Starting Riffamp...";
            }
            finally
            {
                _busy = false;
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        static void Extract(string zip, string dest)
        {
            var root = Path.GetFullPath(dest + Path.DirectorySeparatorChar);
            using var a = ZipFile.OpenRead(zip);
            foreach (var e in a.Entries)
            {
                var path = Path.GetFullPath(Path.Combine(dest, e.FullName));
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;   // never outside the folder
                if (e.FullName.EndsWith("/")) { Directory.CreateDirectory(path); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                e.ExtractToFile(path, true);
            }
        }
    }
}
