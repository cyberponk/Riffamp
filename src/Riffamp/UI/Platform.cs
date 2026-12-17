using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Riffamp.UI;

/// <summary>
/// System-wide keys: the keyboard's media keys, and Riffamp's global hotkeys (Ctrl+Alt+...),
/// which work while another program has the focus.
/// </summary>
public sealed class GlobalKeys : NativeWindow, IDisposable
{
    const int WM_HOTKEY = 0x0312;
    const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public enum Act { PlayPause, Play, Pause, Stop, Next, Prev, VolUp, VolDown, Fwd, Back }

    /// <summary>The media keys.</summary>
    public static readonly (Keys key, Act act, string label)[] Media =
    {
        (Keys.MediaPlayPause, Act.PlayPause, "Play/Pause"),
        (Keys.MediaStop, Act.Stop, "Stop"),
        (Keys.MediaNextTrack, Act.Next, "Next track"),
        (Keys.MediaPreviousTrack, Act.Prev, "Previous track"),
    };

    /// <summary>Riffamp's default global hotkeys (all with Ctrl+Alt).</summary>
    public static readonly (Keys key, Act act, string label)[] CtrlAlt =
    {
        (Keys.Home, Act.Play, "Play"),
        (Keys.Insert, Act.Pause, "Pause"),
        (Keys.End, Act.Stop, "Stop"),
        (Keys.PageDown, Act.Next, "Next track"),
        (Keys.PageUp, Act.Prev, "Previous track"),
        (Keys.Up, Act.VolUp, "Volume up"),
        (Keys.Down, Act.VolDown, "Volume down"),
        (Keys.Right, Act.Fwd, "Forward 5 seconds"),
        (Keys.Left, Act.Back, "Back 5 seconds"),
    };

    /// <summary>A key's usual name (Keys.PageDown prints as "Next", the same value).</summary>
    public static string KeyName(Keys k) => k switch
    {
        Keys.PageDown => "Page Down",
        Keys.PageUp => "Page Up",
        _ => k.ToString(),
    };

    readonly Action<Act> _onKey;
    readonly Dictionary<int, Act> _ids = new();
    int _next = 1;

    public GlobalKeys(Action<Act> onKey)
    {
        _onKey = onKey;
        CreateHandle(new CreateParams { Caption = "Riffamp keys", Parent = new IntPtr(-3) });   // message-only window
    }

    /// <summary>Registers the chosen groups. Returns the keys another program already holds.</summary>
    public List<string> Apply(bool media, bool ctrlAlt)
    {
        Clear();
        var failed = new List<string>();
        if (media)
            foreach (var (k, a, label) in Media)
                if (!Add(0, k, a)) failed.Add(label + " key");
        if (ctrlAlt)
            foreach (var (k, a, label) in CtrlAlt)
                if (!Add(MOD_CONTROL | MOD_ALT, k, a)) failed.Add("Ctrl+Alt+" + KeyName(k));
        return failed;
    }

    bool Add(uint mods, Keys key, Act act)
    {
        int id = _next++;
        if (!RegisterHotKey(Handle, id, mods | MOD_NOREPEAT, (uint)key)) return false;
        _ids[id] = act;
        return true;
    }

    void Clear()
    {
        foreach (var id in _ids.Keys) UnregisterHotKey(Handle, id);
        _ids.Clear();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && _ids.TryGetValue((int)m.WParam, out var act)) { _onKey(act); return; }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Clear();
        DestroyHandle();
    }
}

/// <summary>
/// Explorer integration, for the current user only (HKCU, no admin rights): Riffamp in "Open with"
/// for audio files, and "Play in Riffamp" / "Enqueue in Riffamp" on files and folders. Windows lets
/// the user, not programs, pick the default player, so this never takes over a file type.
/// </summary>
public static class FileTypes
{
    public const string ProgId = "Riffamp.AudioFile";
    public static string ClassesRoot { get; set; } = @"Software\Classes";

    /// <summary>Riffamp.exe, the starter that finds .NET (the player itself is Riffamp.App.exe).</summary>
    static string Exe => Path.Combine(AppContext.BaseDirectory, "Riffamp.exe") is var starter && File.Exists(starter)
        ? starter : Environment.ProcessPath ?? Application.ExecutablePath;

    public static bool IsRegistered()
    {
        using var k = Registry.CurrentUser.OpenSubKey($@"{ClassesRoot}\{ProgId}\shell\open\command");
        return k?.GetValue(null) is string cmd && cmd.Contains(Exe, StringComparison.OrdinalIgnoreCase);
    }

    public static void Register(IEnumerable<string> extensions)
    {
        string exe = Exe;
        using (var p = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\{ProgId}"))
        {
            p.SetValue(null, "Audio file (Riffamp)");
            using (var i = p.CreateSubKey("DefaultIcon")) i.SetValue(null, $"\"{exe}\",0");
            using (var s = p.CreateSubKey("shell")) s.SetValue(null, "open");
            Verb(p, "open", "&Play in Riffamp", $"\"{exe}\" \"%1\"");
            Verb(p, "enqueue", "&Enqueue in Riffamp", $"\"{exe}\" /ADD \"%1\"");
        }
        foreach (var ext in extensions)
        {
            using var k = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\{ext}\OpenWithProgids");
            k.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
            // the verbs also on the file type's own menu, whatever program opens it
            using var sfa = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\SystemFileAssociations\{ext}\shell");
            Verb(sfa, "Riffamp.play", "Play in Riffamp", $"\"{exe}\" \"%1\"", parentIsShell: true);
            Verb(sfa, "Riffamp.enqueue", "Enqueue in Riffamp", $"\"{exe}\" /ADD \"%1\"", parentIsShell: true);
        }
        using (var d = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\Directory\shell"))
        {
            Verb(d, "Riffamp.play", "Play in Riffamp", $"\"{exe}\" \"%1\"", parentIsShell: true);
            Verb(d, "Riffamp.enqueue", "Enqueue in Riffamp", $"\"{exe}\" /ADD \"%1\"", parentIsShell: true);
        }
        Notify();
    }

    public static void Unregister(IEnumerable<string> extensions)
    {
        var cu = Registry.CurrentUser;
        cu.DeleteSubKeyTree($@"{ClassesRoot}\{ProgId}", false);
        foreach (var ext in extensions)
        {
            using (var k = cu.OpenSubKey($@"{ClassesRoot}\{ext}\OpenWithProgids", true)) k?.DeleteValue(ProgId, false);
            cu.DeleteSubKeyTree($@"{ClassesRoot}\SystemFileAssociations\{ext}\shell\Riffamp.play", false);
            cu.DeleteSubKeyTree($@"{ClassesRoot}\SystemFileAssociations\{ext}\shell\Riffamp.enqueue", false);
        }
        cu.DeleteSubKeyTree($@"{ClassesRoot}\Directory\shell\Riffamp.play", false);
        cu.DeleteSubKeyTree($@"{ClassesRoot}\Directory\shell\Riffamp.enqueue", false);
        Notify();
    }

    /// <summary>
    /// Riffamp was called Newamp (v0.0.1) and Rinamp before: if an old name is in Explorer's menus, its
    /// entries are taken out and Riffamp's put in for the same file types.
    /// </summary>
    public static void ReplaceOldName(IEnumerable<string> known)
    {
        foreach (var old in new[] { "Newamp", "Rinamp" }) ReplaceName(old, known);
    }

    static void ReplaceName(string Old, IEnumerable<string> known)
    {
        try
        {
            var cu = Registry.CurrentUser;
            using (var probe = cu.OpenSubKey($@"{ClassesRoot}\{Old}.AudioFile")) if (probe == null) return;
            var exts = new List<string>();
            foreach (var ext in known)
            {
                using var k = cu.OpenSubKey($@"{ClassesRoot}\{ext}\OpenWithProgids", true);
                if (k?.GetValueNames().Contains($"{Old}.AudioFile") != true) continue;
                exts.Add(ext);
                k.DeleteValue($"{Old}.AudioFile", false);
                cu.DeleteSubKeyTree($@"{ClassesRoot}\SystemFileAssociations\{ext}\shell\{Old}.play", false);
                cu.DeleteSubKeyTree($@"{ClassesRoot}\SystemFileAssociations\{ext}\shell\{Old}.enqueue", false);
            }
            cu.DeleteSubKeyTree($@"{ClassesRoot}\{Old}.AudioFile", false);
            cu.DeleteSubKeyTree($@"{ClassesRoot}\Directory\shell\{Old}.play", false);
            cu.DeleteSubKeyTree($@"{ClassesRoot}\Directory\shell\{Old}.enqueue", false);
            if (exts.Count > 0) Register(exts); else Notify();
        }
        catch { }
    }

    static void Verb(RegistryKey parent, string name, string label, string command, bool parentIsShell = false)
    {
        using var v = parent.CreateSubKey(parentIsShell ? name : $@"shell\{name}");
        v.SetValue(parentIsShell ? "MUIVerb" : null!, label);
        if (parentIsShell) v.SetValue("Icon", $"\"{Exe}\",0");
        using var c = v.CreateSubKey("command");
        c.SetValue(null, command);
    }

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr a, IntPtr b);
    static void Notify() => SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);   // SHCNE_ASSOCCHANGED
}
