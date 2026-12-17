using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RiffampSetup;

/// <summary>
/// Riffamp-Setup.exe: installs Riffamp for the current user. Uninstall.exe (the same program built
/// without a payload): removes it. Switches: /S (silent), /D=folder (install folder).
/// </summary>
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool silent = args.Any(a => a.Equals("/S", StringComparison.OrdinalIgnoreCase));
        string dirArg = args.FirstOrDefault(a => a.StartsWith("/D=", StringComparison.OrdinalIgnoreCase))?.Substring(3).Trim('"');
        try
        {
            if (Setup.HasPayload)
            {
                if (silent) { Setup.Install(dirArg ?? Setup.DefaultDir(), desktop: false, (_, _) => { }); return 0; }
                Application.Run(new InstallForm(dirArg ?? Setup.DefaultDir()));
                return 0;
            }
            return Uninstall(args, silent);
        }
        catch (Exception e)
        {
            if (!silent) Note.Show("Riffamp Setup", e.Message);
            return 1;
        }
    }

    /// <summary>
    /// Uninstall.exe cannot delete itself: from the install folder it starts a copy of itself in
    /// %TEMP% (/FROM folder), which does the work and is deleted a moment after it ends.
    /// </summary>
    static int Uninstall(string[] args, bool silent)
    {
        string self = Application.ExecutablePath;
        int i = Array.FindIndex(args, a => a.Equals("/FROM", StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= args.Length)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "Riffamp-Uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
            File.Copy(self, tmp);
            Process.Start(new ProcessStartInfo(tmp, $"/FROM \"{Path.GetDirectoryName(self)}\"" + (silent ? " /S" : "")) { UseShellExecute = false });
            return 0;
        }
        string dir = args[i + 1];
        try
        {
            if (!Setup.IsInstalledIn(dir)) throw new InvalidOperationException($"Riffamp is not installed in {dir}.");
            if (silent) Setup.Uninstall(dir, deleteData: false, _ => { });
            else Application.Run(new UninstallForm(dir));
            return 0;
        }
        finally
        {
            // this copy in %TEMP% goes once it has ended
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 3 127.0.0.1 >nul & del /f /q \"{self}\"")
                { CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, UseShellExecute = false });
        }
    }
}

/// <summary>What installing and uninstalling do.</summary>
static class Setup
{
    const string Files = "install-files.txt";   // what Setup put in the folder: the only files uninstalling deletes
    static Assembly Me => typeof(Setup).Assembly;

    public static string Version
    {
        get { var v = Me.GetName().Version; return $"{v.Major}.{v.Minor}.{v.Build}"; }
    }

    public static bool HasPayload => Me.GetManifestResourceNames().Any(n => n.StartsWith("payload-"));

    // RIFFAMP_SETUP_SANDBOX (tests): shortcuts, the uninstall entry and the data folders go under that folder instead
    static string Sandbox => Environment.GetEnvironmentVariable("RIFFAMP_SETUP_SANDBOX") is { Length: > 0 } s ? s : null;
    static string UninstallKey => Sandbox != null ? @"Software\Riffamp-SetupTest\Uninstall\Riffamp" : @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Riffamp";
    static string StartMenu => Sandbox != null ? Path.Combine(Sandbox, "Programs") : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    static string Desktop => Sandbox != null ? Path.Combine(Sandbox, "Desktop") : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string[] DataDirs => new[]
    {
        Path.Combine(Sandbox != null ? Path.Combine(Sandbox, "Roaming") : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Riffamp"),
        Path.Combine(Sandbox != null ? Path.Combine(Sandbox, "Local") : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Riffamp"),
    };

    /// <summary>Where it is installed already, else %LOCALAPPDATA%\Programs\Riffamp.</summary>
    public static string DefaultDir()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
            if (k?.GetValue("InstallLocation") is string d && d.Length > 0) return d;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Riffamp");
    }

    /// <summary>A folder picked by the user: its own Riffamp folder, unless it is one already.</summary>
    public static string FolderFor(string picked) =>
        IsInstalledIn(picked) || !Directory.Exists(picked) || !Directory.EnumerateFileSystemEntries(picked).Any()
            ? picked : Path.Combine(picked, "Riffamp");

    public static bool IsInstalledIn(string dir) => File.Exists(Path.Combine(dir, Files));

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

    /// <summary>This computer's platform (the payload to install): win-x64 or win-arm64; null when neither.</summary>
    public static string Platform()
    {
        if (Environment.GetEnvironmentVariable("RIFFAMP_SETUP_ARCH") is { Length: > 0 } forced) return forced;
        try
        {
            if (IsWow64Process2(Process.GetCurrentProcess().Handle, out _, out ushort native))
                return native switch { 0xAA64 => "win-arm64", 0x8664 => "win-x64", _ => null };
        }
        catch (EntryPointNotFoundException) { }   // before Windows 10 1709
        return Environment.Is64BitOperatingSystem ? "win-x64" : null;
    }

    public static void Install(string dir, bool desktop, Action<int, string> progress)
    {
        string platform = Platform() ?? throw new PlatformNotSupportedException("Riffamp needs 64-bit Windows (x64 or ARM64).");
        using var payload = Me.GetManifestResourceStream($"payload-sc-{platform}.zip")
            ?? throw new PlatformNotSupportedException($"This setup has no Riffamp for {platform}.");
        dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(dir);

        progress(0, "Closing Riffamp...");
        CloseRunning(dir);
        RemoveFiles(dir);

        var files = new List<string>();
        long bytes = 0;
        using (var zip = new ZipArchive(payload, ZipArchiveMode.Read))
        {
            var entries = zip.Entries.Where(e => e.Name.Length > 0).ToList();
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                string target = Path.GetFullPath(Path.Combine(dir, e.FullName));
                if (!target.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                e.ExtractToFile(target, true);
                files.Add(e.FullName.Replace('/', '\\'));
                bytes += e.Length;
                if (i % 8 == 0) progress(5 + i * 90 / entries.Count, "Copying " + e.FullName);
            }
        }
        using (var u = Me.GetManifestResourceStream("Uninstall.exe"))
        using (var f = File.Create(Path.Combine(dir, "Uninstall.exe")))
        {
            u.CopyTo(f);
            bytes += f.Length;
        }
        files.Add("Uninstall.exe");
        File.WriteAllLines(Path.Combine(dir, Files), files, Encoding.UTF8);

        progress(96, "Creating shortcuts...");
        string exe = Path.Combine(dir, "Riffamp.exe");
        Shortcut(Path.Combine(StartMenu, "Riffamp.lnk"), exe, dir);
        if (desktop) Shortcut(Path.Combine(Desktop, "Riffamp.lnk"), exe, dir);

        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", "Riffamp");
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", "Riffamp");
            k.SetValue("DisplayIcon", $"\"{exe}\",0");
            k.SetValue("InstallLocation", dir);
            k.SetValue("UninstallString", $"\"{Path.Combine(dir, "Uninstall.exe")}\"");
            k.SetValue("QuietUninstallString", $"\"{Path.Combine(dir, "Uninstall.exe")}\" /S");
            k.SetValue("URLInfoAbout", "https://github.com/cyberponk/Riffamp");
            k.SetValue("EstimatedSize", (int)(bytes / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        progress(100, "Riffamp is installed.");
    }

    public static void Uninstall(string dir, bool deleteData, Action<string> progress)
    {
        progress("Closing Riffamp...");
        CloseRunning(dir);
        string exe = Path.Combine(dir, "Riffamp.exe");
        // Explorer's "Play in Riffamp" menus, when they belong to this copy (not in tests: they are the user's)
        if (Sandbox == null && File.Exists(exe))
            using (var p = Process.Start(new ProcessStartInfo(exe, "--unregister") { UseShellExecute = false }))
                p?.WaitForExit(15000);

        progress("Removing files...");
        RemoveFiles(dir);
        TryDeleteEmpty(dir);
        foreach (var lnk in new[] { Path.Combine(StartMenu, "Riffamp.lnk"), Path.Combine(Desktop, "Riffamp.lnk") })
            if (File.Exists(lnk) && ShortcutTarget(lnk)?.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase) == true) File.Delete(lnk);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        if (deleteData)
        {
            progress("Removing settings and library...");
            foreach (var d in DataDirs) if (Directory.Exists(d)) Directory.Delete(d, true);
        }
        progress("Riffamp is removed.");
    }

    /// <summary>Deletes what an earlier install put in the folder (and nothing else).</summary>
    static void RemoveFiles(string dir)
    {
        string list = Path.Combine(dir, Files);
        if (!File.Exists(list)) return;
        var subdirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rel in File.ReadAllLines(list))
        {
            if (rel.Length == 0 || rel.Contains("..") || Path.IsPathRooted(rel)) continue;
            string f = Path.Combine(dir, rel);
            if (File.Exists(f)) File.Delete(f);
            for (var d = Path.GetDirectoryName(f); d != null && d.Length > dir.Length; d = Path.GetDirectoryName(d)) subdirs.Add(d);
        }
        File.Delete(list);
        foreach (var d in subdirs.OrderByDescending(d => d.Length)) TryDeleteEmpty(d);
    }

    static void TryDeleteEmpty(string d)
    {
        try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch (IOException) { }
    }

    // ---- running copies ----

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static string PathOf(Process p)
    {
        var h = OpenProcess(0x1000, false, p.Id);   // PROCESS_QUERY_LIMITED_INFORMATION: works across 32/64-bit and ARM64
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int n = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    static List<Process> RunningIn(string dir) =>
        Process.GetProcessesByName("Riffamp").Concat(Process.GetProcessesByName("Riffamp.App"))
            .Where(p => PathOf(p)?.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase) == true).ToList();

    /// <summary>A Riffamp running from the folder is asked to save and close (/EXIT), as for an update.</summary>
    static void CloseRunning(string dir)
    {
        var running = RunningIn(dir);
        if (running.Count == 0) return;
        string exe = Path.Combine(dir, "Riffamp.exe");
        if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe, "/EXIT") { UseShellExecute = false });
        foreach (var p in running) p.WaitForExit(15000);
        if (RunningIn(dir).Count > 0) throw new InvalidOperationException("Riffamp is still running. Close it, then try again.");
    }

    // ---- shortcuts (WScript.Shell) ----

    static void Shortcut(string lnk, string target, string dir)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnk));
        var t = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(t), sc = null;
        try
        {
            sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            var st = sc.GetType();
            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { dir });
            st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
            st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "Riffamp music player" });
            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }
        finally
        {
            if (sc != null) Marshal.FinalReleaseComObject(sc);
            Marshal.FinalReleaseComObject(shell);
        }
    }

    static string ShortcutTarget(string lnk)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(t), sc = null;
        try
        {
            sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            return sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null) as string;
        }
        catch { return null; }
        finally
        {
            if (sc != null) Marshal.FinalReleaseComObject(sc);
            Marshal.FinalReleaseComObject(shell);
        }
    }

    public static void Launch(string dir) =>
        Process.Start(new ProcessStartInfo(Path.Combine(dir, "Riffamp.exe")) { WorkingDirectory = dir, UseShellExecute = true });
}
