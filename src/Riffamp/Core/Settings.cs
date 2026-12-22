using System.Text.Json;

namespace Riffamp.Core;

public static class AppPaths
{
    /// <summary>
    /// %APPDATA%\Riffamp; the folder in RIFFAMP_DATA (a separate Riffamp: tests); or, in the portable
    /// version (portable.txt next to Riffamp.exe), the Data folder next to it.
    /// </summary>
    public static string DataDir { get; } = Environment.GetEnvironmentVariable("RIFFAMP_DATA") is { Length: > 0 } d
        ? Path.GetFullPath(d)
        : PortableDataDir ?? MovedFromOldName(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Riffamp"));

    /// <summary>The portable version keeps everything in Data next to Riffamp.exe (nothing in %APPDATA%).</summary>
    public static bool Portable => PortableDataDir != null;
    static string? PortableDataDir => File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt"))
        ? Path.Combine(AppContext.BaseDirectory, "Data") : null;

    /// <summary>
    /// Riffamp was called Newamp (v0.0.1) and Rinamp before that: the data folder (settings, library,
    /// playlists, sign-in, caches) of the old name moves to the new one the first time, so nothing is lost.
    /// </summary>
    static string MovedFromOldName(string dir)
    {
        try
        {
            foreach (var name in new[] { "Newamp", "Rinamp" })
            {
                var old = Path.Combine(Path.GetDirectoryName(dir)!, name);
                if (!Directory.Exists(dir) && Directory.Exists(old)) Directory.Move(old, dir);
            }
        }
        catch { /* in use or not allowed: a fresh folder then */ }
        return dir;
    }

    /// <summary>Tells apart the single-instance mutex and pipe of a Riffamp with its own data folder.</summary>
    public static string InstanceTag { get; } = Environment.GetEnvironmentVariable("RIFFAMP_DATA") is { Length: > 0 } || Portable
        ? "." + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(DataDir.ToLowerInvariant())))[..12]
        : "";
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string PlaylistFile => Path.Combine(DataDir, "playlist.m3u8");
    public static string LibraryFile => Path.Combine(DataDir, "library.dat");
    public static string UserSkins => Path.Combine(DataDir, "Skins");
    public static string BundledSkins => Path.Combine(AppContext.BaseDirectory, "Skins");

    public static void Ensure()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(UserSkins);
    }
}

/// <summary>Everything Riffamp remembers between runs. Window positions are in screen pixels.</summary>
public sealed class Settings
{
    public int MainX { get; set; } = int.MinValue;
    public int MainY { get; set; } = int.MinValue;
    public bool EqVisible { get; set; } = true;
    public int EqX { get; set; } = int.MinValue;
    public int EqY { get; set; } = int.MinValue;
    public bool LibVisible { get; set; } = true;
    public int LibX { get; set; } = int.MinValue;
    public int LibY { get; set; } = int.MinValue;
    public int LibW { get; set; } = 550;
    public int LibH { get; set; } = 300;
    public string LibView { get; set; } = "AllSongs";
    public string? LibViewArg { get; set; }
    public List<string> LibraryFolders { get; set; } = new();
    public int LibSplit { get; set; } = 190;                       // sidebar width, skin pixels
    public Dictionary<string, string> LibColumns { get; set; } = new();   // column set → "id:width,..." in order
    public Dictionary<string, string> LibSort { get; set; } = new();      // column set → "Sort" or "Sort desc"
    public List<string> LibFolded { get; set; } = new();          // folded roots: "lf", "ytm"
    public List<string> LibExpanded { get; set; } = new();        // open folders in the sidebar
    // Now Playing window (cover art, lyrics)
    public bool NpVisible { get; set; }
    public int NpX { get; set; } = int.MinValue;
    public int NpY { get; set; } = int.MinValue;
    public int NpW { get; set; } = 330;
    public int NpH { get; set; } = 480;
    public bool NpCover { get; set; } = true;
    public bool NpLyrics { get; set; } = true;
    public bool NpVideo { get; set; }
    /// <summary>Signed out of YouTube Music: the next sign-in starts without the old Google cookies.</summary>
    public bool YtForget { get; set; }
    /// <summary>Your YouTube Music playlists, "id\tname", so the library lists them at once.</summary>
    public List<string> YtPlaylists { get; set; } = new();
    /// <summary>YouTube Music playlists hidden from the library tree (their ids), and whether they show anyway.</summary>
    public List<string> YtHidden { get; set; } = new();
    public List<string> YtArtists { get; set; } = new();
    public List<Core.Radio.RadioStation> RadioFavs { get; set; } = new();
    public string DownloadFolder { get; set; } = "";
    // the Shuffle mix (Library > right-click Shuffle mix): what goes in
    public bool ShufLiked { get; set; } = true;
    public bool ShufLocal { get; set; } = true;
    public bool ShufRuns { get; set; }
    public bool ShufRemember { get; set; }                     // the mix stays the same after a restart
    public List<string> ShufPlOff { get; set; } = new();      // YouTube Music playlists left out
    public List<string> ShufDirOff { get; set; } = new();     // local music folders left out                // where the last download went          // subscribed artists, "id\tname", for the tree
    public bool YtShowHidden { get; set; }
    public bool VideoVisible { get; set; }
    public int VideoX { get; set; } = int.MinValue;
    public int VideoY { get; set; } = int.MinValue;
    public int VideoW { get; set; } = 480;
    public int VideoH { get; set; } = 300;
    public int LyricsOffsetMs { get; set; }                         // + shows the lyrics later
    public int PrefsX { get; set; } = int.MinValue;
    public int PrefsY { get; set; } = int.MinValue;
    public int PrefsW { get; set; }
    public int PrefsH { get; set; }

    public float Volume { get; set; } = 0.8f;
    public float Balance { get; set; }
    public bool Shuffle { get; set; }
    public bool Repeat { get; set; }

    public bool EqOn { get; set; }
    public bool EqAuto { get; set; }
    public float Preamp { get; set; }
    public float[] Bands { get; set; } = new float[10];

    public string? Skin { get; set; }
    public int Scale { get; set; }            // 0 = follow the screen's DPI
    public bool MainDocked { get; set; }
    public bool DockOnLibShow { get; set; }   // the library was hidden while the main window was docked in it: dock again when it shows      // the main window sits inside the library, above its tree
    public double MainZoom { get; set; }      // 0 = follow Scale; else free zoom from the grip
    public double EqZoom { get; set; }
    public bool TimeRemaining { get; set; }
    public bool OnTop { get; set; }
    public int VisMode { get; set; }
    public int Current { get; set; } = -1;
    public double ResumeSeconds { get; set; }

    // ---- Preferences: General
    public int TaskbarMode { get; set; }          // 0 taskbar, 1 tray only, 2 taskbar and tray
    public bool TaskbarScrollTitle { get; set; }  // the song's name scrolls on the taskbar button
    public bool AllowMultiple { get; set; }
    public bool SnapWindows { get; set; } = true;
    public int SnapDistance { get; set; } = 10;
    public bool EasyMove { get; set; } = true;

    // ---- Playback
    public int OutputDevice { get; set; } = -1;   // -1 = Windows default (wave mapper)
    public int BufferMs { get; set; } = 240;
    public int FadeOutMs { get; set; } = 1500;
    public bool FadeOnStop { get; set; }
    public bool ManualAdvance { get; set; }
    public bool ResumeOnStart { get; set; }
    public int ReplayGainMode { get; set; }       // 0 off, 1 track, 2 album
    public float ReplayGainDefaultDb { get; set; } = 0f;   // for songs without ReplayGain tags
    public float ReplayGainPreampDb { get; set; } = 0f;
    public bool ReplayGainNoClip { get; set; } = true;
    public int SeekStep { get; set; } = 5;        // seconds
    public int VolumeStep { get; set; } = 4;      // percent

    // ---- Titles
    public string TitleFormat { get; set; } = Core.TitleFormat.Default;
    public bool ScrollTitle { get; set; } = true;

    // ---- Visualization
    public int VisStyle { get; set; }             // 0 normal, 1 fire, 2 line
    public bool VisThinBands { get; set; }
    public bool VisPeaks { get; set; } = true;
    public int VisFalloff { get; set; } = 2;      // 0 slowest .. 4 fastest
    public int VisPeakFalloff { get; set; } = 2;
    public int VisOscStyle { get; set; } = 1;     // 0 dots, 1 lines, 2 solid

    // ---- Library
    public bool LibScanOnStart { get; set; } = true;
    public bool LibWatch { get; set; } = true;

    // ---- Cache (YouTube Music songs, decoded songs)
    public string CacheFolder { get; set; } = "";                 // "" = Cache in the data folder
    public int CacheMaxMb { get; set; } = Cache.DefaultMaxMb;
    public List<string> CacheMoveFrom { get; set; } = new();      // old cache folders still being moved

    // ---- Hotkeys
    public bool MediaKeys { get; set; } = true;
    public bool GlobalHotkeys { get; set; }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(AppPaths.SettingsFile), Json) ?? new();
                if (s.Bands is not { Length: 10 }) s.Bands = new float[10];
                s.LibraryFolders ??= new();
                s.LibColumns ??= new(); s.LibSort ??= new(); s.LibFolded ??= new(); s.LibExpanded ??= new(); s.ShufPlOff ??= new(); s.ShufDirOff ??= new(); s.CacheMoveFrom ??= new();
                return s;
            }
        }
        catch { /* a broken file: start fresh */ }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            AppPaths.Ensure();
            var tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, AppPaths.SettingsFile, true);
        }
        catch { }
    }
}
