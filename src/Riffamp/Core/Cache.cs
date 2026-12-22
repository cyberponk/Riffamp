namespace Riffamp.Core;

/// <summary>
/// Riffamp's cache: YouTube Music songs (<c>YouTube\*.aac</c>) and the WAVs made for WavPack, Musepack and
/// SNES music (<c>Decoded\*.wav</c>). Its folder and maximum size are set in Preferences → Cache; the least
/// recently played go first when it is full. Changing the folder moves what is there. A move left
/// unfinished (a song in use, Riffamp closed) goes on at the next start, and until then songs still in
/// the old folder are played from there.
/// Only Riffamp's own files are ever moved or deleted, so any folder can be chosen.
/// </summary>
public static class Cache
{
    public const int DefaultMaxMb = 1500;
    public static string DefaultDir => Path.Combine(AppPaths.DataDir, "Cache");

    static string? _dir;
    /// <summary>The cache folder now (new files go here).</summary>
    public static string Dir => _dir ??= Resolve(Settings.Load().CacheFolder);
    public static long MaxBytes { get; set; } = (long)DefaultMaxMb << 20;

    /// <summary>Old cache folders whose files are still being moved to <see cref="Dir"/>.</summary>
    static readonly List<string> Pending = new();
    static readonly object Gate = new();
    public static bool Moving { get; private set; }

    /// <summary>The subfolders and the kind of file each holds.</summary>
    static readonly (string sub, string pattern)[] Parts = { ("YouTube", "*.aac"), ("Decoded", "*.wav") };
    const string ArtistsPage = "yt-artists-page.json";

    public static string Resolve(string? folder) =>
        string.IsNullOrWhiteSpace(folder) ? DefaultDir : Path.GetFullPath(folder.Trim()).TrimEnd('\\', '/');

    public static bool IsDefault => Same(Dir, DefaultDir);
    static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    static bool Inside(string dir, string parent) => dir.StartsWith(parent.TrimEnd('\\', '/') + "\\", StringComparison.OrdinalIgnoreCase);

    public static string Sub(string sub) => Path.Combine(Dir, sub);
    public static string ArtistsPageFile => Path.Combine(Dir, ArtistsPage);

    /// <summary>The file in the cache: in its folder, or still in an old one being moved; else where it goes.</summary>
    public static string File(string sub, string name)
    {
        var path = Path.Combine(Dir, sub, name);
        if (System.IO.File.Exists(path)) return path;
        string[] old;
        lock (Pending) old = Pending.ToArray();
        foreach (var o in old)
        {
            var p = Path.Combine(o, sub, name);
            if (System.IO.File.Exists(p)) return p;
        }
        return path;
    }

    /// <summary>At start: the folder and size from the settings, and a move left unfinished goes on.</summary>
    public static void Init(Settings s)
    {
        _dir = Resolve(s.CacheFolder);
        MaxBytes = (long)Math.Clamp(s.CacheMaxMb, 100, 1_000_000) << 20;
        s.CacheMoveFrom.RemoveAll(o => Same(o, Dir) || !Directory.Exists(o));
        lock (Pending) { Pending.Clear(); Pending.AddRange(s.CacheMoveFrom); }
        if (Pending.Count > 0) _ = Task.Run(() => MovePending(s, null));
    }

    /// <summary>The files counted against the maximum (not ones being made).</summary>
    static List<FileInfo> Files(string dir)
    {
        var all = new List<FileInfo>();
        foreach (var (sub, pattern) in Parts)
        {
            try
            {
                var d = new DirectoryInfo(Path.Combine(dir, sub));
                if (d.Exists) all.AddRange(d.GetFiles(pattern).Where(f => !f.Name.Contains(".part") && !f.Name.StartsWith("in-")));
            }
            catch { }
        }
        return all;
    }

    public static (long bytes, int files) Usage()
    {
        var f = Files(Dir);
        return (f.Sum(x => x.Length), f.Count);
    }

    /// <summary>Keeps the cache under its maximum: the least recently played go first (a song in use stays).</summary>
    public static void Trim()
    {
        lock (Gate)
        {
            try
            {
                long total = 0;
                foreach (var f in Files(Dir).OrderByDescending(f => f.LastAccessTimeUtc))
                    if ((total += f.Length) > MaxBytes) try { f.Delete(); total -= f.Length; } catch { }
            }
            catch { }
        }
    }

    public static void TrimSoon() => Task.Run(Trim);

    /// <summary>Deletes every song in the cache (those in use stay). Returns how many were deleted.</summary>
    public static int Clear()
    {
        int n = 0;
        lock (Gate)
            foreach (var f in Files(Dir))
                try { f.Delete(); n++; } catch { }
        return n;
    }

    /// <summary>
    /// Makes <paramref name="folder"/> (empty: the default) the cache folder and moves the cache there, in the
    /// background. Returns why it can't (nothing changes then), or null.
    /// </summary>
    public static string? MoveTo(Settings s, string? folder, IProgress<string>? progress)
    {
        var target = Resolve(folder);
        if (Same(target, Dir)) return null;
        if (Moving) return "The cache is still being moved. Try again when that is done.";
        if (Inside(target, Dir)) return "The new folder is inside the cache folder. Choose one outside it.";
        try
        {
            Directory.CreateDirectory(target);
            var test = Path.Combine(target, ".riffamp-test");
            System.IO.File.WriteAllText(test, "");
            System.IO.File.Delete(test);
        }
        catch (Exception ex) { return "Riffamp can't write to that folder: " + ex.Message; }

        var old = Dir;
        lock (Gate) _dir = target;
        s.CacheFolder = Same(target, DefaultDir) ? "" : target;
        s.CacheMoveFrom.RemoveAll(o => Same(o, target));
        if (!s.CacheMoveFrom.Any(o => Same(o, old))) s.CacheMoveFrom.Add(old);
        lock (Pending) { Pending.Clear(); Pending.AddRange(s.CacheMoveFrom); }
        s.Save();
        _ = Task.Run(() => MovePending(s, progress));
        return null;
    }

    static void MovePending(Settings s, IProgress<string>? progress)
    {
        lock (Gate)
        {
            if (Moving) return;
            Moving = true;
        }
        int moved = 0, failed = 0;
        string? firstError = null;
        try
        {
            string[] olds;
            lock (Pending) olds = Pending.ToArray();
            var work = olds.SelectMany(o => Files(o).Select(f => (old: o, f))).ToList();
            var dest = Dir;
            int total = work.Count, done = 0;
            foreach (var (old, f) in work)
            {
                progress?.Report($"Moving the cache: {++done} of {total} files...");
                try
                {
                    var sub = f.Directory!.Name;
                    var target = Path.Combine(dest, sub, f.Name);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (!System.IO.File.Exists(target)) MoveFile(f, target);
                    else f.Delete();   // there already (moved before): the old copy goes
                    moved++;
                }
                catch (Exception ex) { failed++; firstError ??= ex.Message; }
            }
            foreach (var old in olds)
            {
                var page = Path.Combine(old, ArtistsPage);
                try
                {
                    if (System.IO.File.Exists(page))
                    {
                        if (!System.IO.File.Exists(Path.Combine(dest, ArtistsPage))) System.IO.File.Move(page, Path.Combine(dest, ArtistsPage));
                        else System.IO.File.Delete(page);
                    }
                }
                catch { }
                // leftovers of unfinished downloads and decodes; then the folders, if nothing else is in them
                foreach (var (sub, _) in Parts)
                {
                    var d = Path.Combine(old, sub);
                    try
                    {
                        if (!Directory.Exists(d)) continue;
                        foreach (var p in Directory.GetFiles(d).Where(p => p.Contains(".part") || Path.GetFileName(p).StartsWith("in-")))
                            try { System.IO.File.Delete(p); } catch { }
                        Directory.Delete(d);
                    }
                    catch { }
                }
                try { Directory.Delete(old); } catch { }
                if (Files(old).Count == 0)
                {
                    lock (Pending) Pending.RemoveAll(o => Same(o, old));
                    s.CacheMoveFrom.RemoveAll(o => Same(o, old));
                }
            }
            s.Save();
        }
        catch (Exception ex) { failed++; firstError ??= ex.Message; }
        finally { Moving = false; }
        progress?.Report(failed == 0
            ? $"Moved {moved} files."
            : $"Moved {moved} files. {failed} could not be moved yet ({firstError}); Riffamp tries again at its next start.");
        Trim();
    }

    /// <summary>
    /// Moves one file. On another drive: copied first, then the original deleted (a song in use is copied,
    /// and its original goes at the next start).
    /// </summary>
    static void MoveFile(FileInfo f, string target)
    {
        var played = f.LastAccessTimeUtc;   // (a move to another drive sets it to now: the cache's order would be lost)
        try
        {
            System.IO.File.Move(f.FullName, target);
            try { System.IO.File.SetLastAccessTimeUtc(target, played); } catch { }
            return;
        }
        catch (IOException) when (!System.IO.File.Exists(target)) { /* in use: copy */ }
        var temp = target + ".moving";
        f.CopyTo(temp, overwrite: true);
        System.IO.File.Move(temp, target, overwrite: true);
        try { System.IO.File.SetLastAccessTimeUtc(target, played); } catch { }
        f.Delete();   // in use: throws, so it is tried again at the next start (the copy is already in place)
    }
}
