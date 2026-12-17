namespace Riffamp.Core.Library;

/// <summary>
/// Your own playlists (Soranix's "My playlists"), each a .m3u8 file in %APPDATA%\Riffamp\Playlists,
/// so other players can open them too.
/// </summary>
public static class MyPlaylists
{
    public static string Dir => Path.Combine(AppPaths.DataDir, "Playlists");

    static string FileOf(string name) => Path.Combine(Dir, name + ".m3u8");

    public static event Action? Changed;

    public static List<string> Names()
    {
        if (!Directory.Exists(Dir)) return new();
        return Directory.EnumerateFiles(Dir, "*.m3u8")
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static bool Exists(string name) => File.Exists(FileOf(name));

    /// <summary>A name Windows accepts as a file name.</summary>
    public static string CleanName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
        name = name.Trim().TrimEnd('.');
        return name.Length == 0 ? "Playlist" : name;
    }

    public static List<PlaylistItem> Load(string name)
    {
        try { return File.Exists(FileOf(name)) ? M3u.Load(FileOf(name)) : new(); }
        catch { return new(); }
    }

    static void Save(string name, IEnumerable<PlaylistItem> items)
    {
        Directory.CreateDirectory(Dir);
        M3u.Save(FileOf(name), items);
        Changed?.Invoke();
    }

    /// <summary>The playlist's songs as tracks: the library's own where it has them.</summary>
    public static List<Track> Tracks(string name, MusicLibrary lib) =>
        Load(name).Select(it => lib.Find(it.Path) ?? Track.FromItem(it)).ToList();

    public static void Create(string name, IEnumerable<Track> tracks) => Save(name, tracks.Select(t => t.ToPlaylistItem()));

    public static void Add(string name, IEnumerable<Track> tracks)
    {
        var items = Load(name);
        var have = new HashSet<string>(items.Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
        items.AddRange(tracks.Where(t => have.Add(t.Path)).Select(t => t.ToPlaylistItem()));
        Save(name, items);
    }

    public static void RemoveAt(string name, IEnumerable<int> rows)
    {
        var items = Load(name);
        foreach (var i in rows.Where(i => i >= 0 && i < items.Count).OrderByDescending(i => i)) items.RemoveAt(i);
        Save(name, items);
    }

    public static void Move(string name, int from, int to)
    {
        var items = Load(name);
        if (from < 0 || from >= items.Count || to < 0 || to >= items.Count) return;
        var it = items[from];
        items.RemoveAt(from);
        items.Insert(to, it);
        Save(name, items);
    }

    public static bool Rename(string name, string newName)
    {
        newName = CleanName(newName);
        if (newName == name || Exists(newName)) return false;
        File.Move(FileOf(name), FileOf(newName));
        Changed?.Invoke();
        return true;
    }

    public static void Delete(string name)
    {
        try { File.Delete(FileOf(name)); } catch { }
        Changed?.Invoke();
    }
}
