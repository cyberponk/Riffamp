using System.Text.Json;

namespace Rinamp.Core;

public static class AppPaths
{
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rinamp");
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

/// <summary>Everything Rinamp remembers between runs. Window positions are in screen pixels.</summary>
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
    public double MainZoom { get; set; }      // 0 = follow Scale; else free zoom from the grip
    public double EqZoom { get; set; }
    public bool TimeRemaining { get; set; }
    public bool OnTop { get; set; }
    public int VisMode { get; set; }
    public int Current { get; set; } = -1;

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
