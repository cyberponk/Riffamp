using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Riffamp.Core.Library;

public readonly record struct ScanStatus(string Phase, int Done, int Total, bool Finished = false);

/// <summary>
/// The local music library: the songs in the music folders, kept in library.dat. A scan only
/// reads the tags of files that are new or whose size or date changed (so a rescan of a large library takes seconds).
/// </summary>
public sealed partial class MusicLibrary
{
    readonly string _file;
    readonly SynchronizationContext? _ui;
    List<Track> _tracks = new();
    Dictionary<string, Track> _byPath = new(StringComparer.OrdinalIgnoreCase);
    CancellationTokenSource? _scanCts;
    bool _dirty;

    public MusicLibrary(string file)
    {
        _file = file;
        _ui = SynchronizationContext.Current;
    }

    public IReadOnlyList<Track> Tracks => _tracks;

    /// <summary>Goes up by one every time the song list or a song's stats change (views cache on it).</summary>
    public int Version { get; private set; }

    /// <summary>The folders of the last scan (kept with the library, so the list survives a lost settings file).</summary>
    public List<string> Roots { get; private set; } = new();

    /// <summary>Songs removed from the library by the user: rescans leave them out.</summary>
    public HashSet<string> Excluded { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    string MetaFile => Path.ChangeExtension(_file, ".meta.json");

    sealed class Meta
    {
        public List<string> Roots { get; set; } = new();
        public List<string> Excluded { get; set; } = new();
    }

    void LoadMeta()
    {
        try
        {
            if (!File.Exists(MetaFile)) return;
            var m = System.Text.Json.JsonSerializer.Deserialize<Meta>(File.ReadAllText(MetaFile));
            if (m == null) return;
            Roots = m.Roots ?? new();
            Excluded = new HashSet<string>(m.Excluded ?? new(), StringComparer.OrdinalIgnoreCase);
        }
        catch { }
    }

    void SaveMeta()
    {
        try
        {
            var tmp = MetaFile + ".tmp";
            File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(new Meta { Roots = Roots, Excluded = Excluded.ToList() },
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, MetaFile, true);
        }
        catch { }
    }

    /// <summary>The top folders the songs are in (for a library whose folder list was lost).</summary>
    public List<string> InferRoots()
    {
        var roots = new List<string>();
        foreach (var g in _tracks.GroupBy(t => Path.GetPathRoot(t.Dir) ?? "", StringComparer.OrdinalIgnoreCase))
        {
            string? common = null;
            foreach (var t in g)
            {
                if (common == null) { common = t.Dir.TrimEnd('\\', '/'); continue; }
                while (common.Length > 0 && !IsUnder(t.Dir, common))
                {
                    var up = Path.GetDirectoryName(common);
                    common = up == null || up == common ? "" : up.TrimEnd('\\', '/');
                }
                if (common.Length == 0) break;
            }
            roots.Add(string.IsNullOrEmpty(common) ? g.Key : common);
        }
        return roots;
    }

    /// <summary>Takes songs out of the library (the files stay on disk); rescans leave them out.</summary>
    public void Remove(IEnumerable<Track> tracks)
    {
        var set = new HashSet<Track>(tracks, ReferenceEqualityComparer.Instance);
        if (set.Count == 0) return;
        foreach (var t in set) Excluded.Add(t.Path);
        SetTracks(_tracks.Where(t => !set.Contains(t)).ToList());
        _dirty = true;
        SaveMeta();
        SaveIfDirty();
        Changed?.Invoke();
    }

    /// <summary>Lets removed songs come back at the next scan.</summary>
    public void ClearExcluded()
    {
        Excluded.Clear();
        SaveMeta();
    }

    /// <summary>A song's stats changed (favourite, play count): views refresh.</summary>
    public void Touch(bool notify = true)
    {
        _dirty = true;
        Version++;
        if (notify) Changed?.Invoke();
    }
    public bool Scanning => _scanCts != null;
    public ScanStatus LastStatus { get; private set; }
    public TimeSpan LoadTime { get; private set; }

    /// <summary>The song list changed (on the UI thread).</summary>
    public event Action? Changed;
    /// <summary>Scan progress (on the UI thread).</summary>
    public event Action<ScanStatus>? Progress;

    public void Load()
    {
        var sw = Stopwatch.StartNew();
        try { SetTracks(LibraryStore.Load(_file)); }
        catch { SetTracks(new List<Track>()); }   // a damaged file: the next scan rebuilds it
        LoadMeta();
        LoadTime = sw.Elapsed;
    }

    void SetTracks(List<Track> tracks)
    {
        _tracks = tracks;
        var d = new Dictionary<string, Track>(tracks.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var t in tracks) d[t.Path] = t;
        _byPath = d;
        Version++;
    }

    public Track? Find(string path) => _byPath.GetValueOrDefault(path);

    public void MarkPlayed(string path)
    {
        if (Find(path) is not { } t) return;
        t.PlayCount++;
        t.LastPlayed = DateTime.UtcNow.Ticks;
        _dirty = true;
        Version++;
    }

    /// <summary>Forgets play counts, last-played dates and ratings.</summary>
    public void ResetStats()
    {
        foreach (var t in _tracks) { t.PlayCount = 0; t.LastPlayed = 0; t.Rating = 0; }
        _dirty = true;
        Version++;
        Changed?.Invoke();
    }

    public void SaveIfDirty()
    {
        if (!_dirty || Scanning) return;
        try { LibraryStore.Save(_file, _tracks); _dirty = false; } catch { }
    }

    public void CancelScan() => _scanCts?.Cancel();

    /// <summary>Scans the music folders in the background. <paramref name="force"/>: read every file's tags again.</summary>
    public async Task ScanAsync(IReadOnlyList<string> roots, bool force = false)
    {
        if (_scanCts != null) return;
        var cts = _scanCts = new CancellationTokenSource();
        var old = _byPath;
        var oldTracks = _tracks;
        try
        {
            var excluded = new HashSet<string>(Excluded, StringComparer.OrdinalIgnoreCase);
            var result = await Task.Run(() => Scan(roots, old, oldTracks, force, excluded, cts.Token));
            if (result != null)
            {
                SetTracks(result);
                Roots = roots.ToList();
                SaveMeta();
                await Task.Run(() => LibraryStore.Save(_file, result));
                _dirty = false;
                Changed?.Invoke();
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _scanCts = null;
            Report(new ScanStatus("Done", _tracks.Count, _tracks.Count, true));
        }
    }

    void Report(ScanStatus s)
    {
        LastStatus = s;
        if (_ui != null) _ui.Post(_ => Progress?.Invoke(s), null);
        else Progress?.Invoke(s);
    }

    List<Track>? Scan(IReadOnlyList<string> roots, Dictionary<string, Track> old, List<Track> oldTracks, bool force, HashSet<string> excluded, CancellationToken ct)
    {
        var strings = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        string Intern(string s) => s.Length == 0 ? "" : strings.GetOrAdd(s, s);

        // 1. list the files (the directory listing already gives size and date: no extra disk access)
        var files = new List<FileInfo>();
        var offline = new List<string>();
        var opts = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) { offline.Add(root); continue; }
            foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", opts))
            {
                ct.ThrowIfCancellationRequested();
                if (!Playlist.IsAudio(f.Name) || excluded.Contains(f.FullName)) continue;
                files.Add(f);
                if (files.Count % 250 == 0) Report(new ScanStatus("Looking for music", files.Count, 0));
            }
        }

        // 2. keep what didn't change, read the rest
        var keep = new List<Track>(files.Count);
        var toRead = new List<(FileInfo file, Track? old)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            if (!seen.Add(f.FullName)) continue;   // a folder added twice
            old.TryGetValue(f.FullName, out var t);
            if (t != null && !force && t.Size == f.Length && t.MTime == f.LastWriteTimeUtc.Ticks) keep.Add(t);
            else toRead.Add((f, t));
        }

        // songs in a folder that can't be reached now (network drive offline) are kept as they are
        foreach (var t in oldTracks)
            if (offline.Any(r => IsUnder(t.Dir, r)) && seen.Add(t.Path)) keep.Add(t);

        var read = new Track[toRead.Count];
        int done = 0;
        Parallel.For(0, toRead.Count, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, i =>
        {
            read[i] = ReadTrack(toRead[i].file, toRead[i].old, Intern);
            int d = Interlocked.Increment(ref done);
            if (d % 25 == 0 || d == toRead.Count) Report(new ScanStatus("Reading tags", d, toRead.Count));
        });

        var all = keep.Concat(read).ToList();
        all.Sort((a, b) =>
        {
            int c = string.Compare(a.Dir, b.Dir, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });
        return all;
    }

    static bool IsUnder(string dir, string root) =>
        dir.StartsWith(root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) &&
        (dir.Length == root.TrimEnd('\\', '/').Length || dir[root.TrimEnd('\\', '/').Length] is '\\' or '/');

    [GeneratedRegex(@"^\d{1,3}[\s.\-_]+")]
    private static partial Regex LeadingTrackNo();

    static Track ReadTrack(FileInfo f, Track? old, Func<string, string> intern)
    {
        var t = new Track { Dir = intern(f.DirectoryName ?? ""), Name = f.Name };
        t.Size = f.Length;
        t.MTime = f.LastWriteTimeUtc.Ticks;
        t.Added = old?.Added ?? DateTime.UtcNow.Ticks;
        t.PlayCount = old?.PlayCount ?? 0;
        t.LastPlayed = old?.LastPlayed ?? 0;
        t.Rating = old?.Rating ?? 0;
        try
        {
            using var tf = TagLib.File.Create(f.FullName, null, TagLib.ReadStyle.Average | TagLib.ReadStyle.PictureLazy);
            var tag = tf.Tag;
            t.Title = (tag.Title ?? "").Trim();
            t.Artist = intern((tag.FirstPerformer ?? "").Trim());
            t.AlbumArtist = intern((tag.FirstAlbumArtist ?? "").Trim());
            t.Album = intern((tag.Album ?? "").Trim());
            t.Genre = intern((tag.FirstGenre ?? "").Trim());
            t.Year = (int)Math.Min(tag.Year, 9999);
            t.TrackNo = (int)Math.Min(tag.Track, 9999);
            t.Disc = (int)Math.Min(tag.Disc, 999);
            t.HasCover = tag.Pictures is { Length: > 0 };
            if (tf.Properties is { } p)
            {
                t.DurationMs = (int)Math.Min(p.Duration.TotalMilliseconds, int.MaxValue);
                t.Bitrate = p.AudioBitrate;
                t.SampleRate = p.AudioSampleRate;
                t.Channels = (byte)Math.Clamp(p.AudioChannels, 0, 255);
            }
        }
        catch { /* no tags or not readable: names from the file name below */ }
        if (f.Extension.Equals(".spc", StringComparison.OrdinalIgnoreCase) && Audio.Spc.Read(f.FullName) is { } spc)
        {
            // SNES music: its ID666 tag (the game is the album)
            t.Title = spc.Title; t.Artist = intern(spc.Artist); t.Album = intern(spc.Game); t.Genre = intern("Game");
            t.DurationMs = spc.LengthMs + spc.FadeMs; t.SampleRate = 32000; t.Channels = 2;
        }

        if (t.Title.Length == 0)
        {
            // "Artist - Title.mp3" or "07 Title.mp3", guessed from file names
            var name = LeadingTrackNo().Replace(Path.GetFileNameWithoutExtension(f.Name), "");
            if (!name.Contains(' ') && name.Contains('_')) name = name.Replace('_', ' ');   // "Artist_-_Title"
            int dash = name.IndexOf(" - ", StringComparison.Ordinal);
            if (dash > 0 && t.Artist.Length == 0) { t.Artist = intern(name[..dash].Trim()); t.Title = name[(dash + 3)..].Trim(); }
            else t.Title = name.Trim().Length > 0 ? name.Trim() : Path.GetFileNameWithoutExtension(f.Name);
        }
        return t;
    }
}
