using System.Text;

namespace Riffamp.Core;

public sealed class PlaylistItem
{
    public PlaylistItem(string path) => Path = path;
    public string Path { get; }
    public string? Title { get; set; }          // "Artist - Title" from tags or #EXTINF
    public TimeSpan? Duration { get; set; }
    public int Bitrate { get; set; }            // kbps, 0 = unknown
    public bool TagsLoaded { get; set; }
    public bool Selected { get; set; }

    public bool IsUrl => SingleInstance.IsUrl(Path);
    public string Display => !string.IsNullOrWhiteSpace(Title) ? Title!
        : IsUrl ? Path : System.IO.Path.GetFileNameWithoutExtension(Path);
}

public sealed class Playlist
{
    public static readonly string[] AudioExtensions =
        { ".mp3", ".m4a", ".aac", ".mp4", ".flac", ".ogg", ".oga", ".wav", ".wma", ".aif", ".aiff", ".mp2",
          ".ape", ".wv", ".mpc", ".mp+", ".mpp", ".spc" };
    public static readonly string[] PlaylistExtensions = { ".m3u", ".m3u8" };

    public List<PlaylistItem> Items { get; } = new();
    public PlaylistItem? CurrentItem { get; set; }
    public event Action? Changed;

    readonly List<PlaylistItem> _bag = new();         // shuffle: songs not played yet in this round
    readonly Stack<PlaylistItem> _history = new();    // shuffle: for "previous"
    readonly Random _rng = new();

    public int Count => Items.Count;
    public int Current
    {
        get => CurrentItem == null ? -1 : Items.IndexOf(CurrentItem);
        set => CurrentItem = value >= 0 && value < Items.Count ? Items[value] : null;
    }

    public void RaiseChanged() => Changed?.Invoke();

    public static bool IsAudio(string path) =>
        AudioExtensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    public static bool IsPlaylist(string path) =>
        PlaylistExtensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Turns files, folders (recursive) and .m3u files into playlist items. Runs off the UI thread.</summary>
    public static List<PlaylistItem> Expand(IEnumerable<string> paths)
    {
        var list = new List<PlaylistItem>();
        foreach (var p in paths)
        {
            try
            {
                if (SingleInstance.IsUrl(p)) list.Add(new PlaylistItem(p));
                else if (Directory.Exists(p))
                {
                    var files = Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories)
                        .Where(IsAudio).OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
                    list.AddRange(files.Select(f => new PlaylistItem(f)));
                }
                else if (IsPlaylist(p)) list.AddRange(M3u.Load(p));
                else if (File.Exists(p)) list.Add(new PlaylistItem(p));
            }
            catch { /* unreadable folder: skip it */ }
        }
        return list;
    }

    public void Add(IEnumerable<PlaylistItem> items, int insertAt = -1)
    {
        if (insertAt < 0 || insertAt > Items.Count) Items.AddRange(items);
        else Items.InsertRange(insertAt, items);
        RaiseChanged();
    }

    /// <summary>
    /// Mixes <paramref name="items"/> at random into the songs after <paramref name="from"/> (both keep their
    /// own order); with <paramref name="runs"/>, 3 to 6 of them at a time.
    /// </summary>
    public void MixIn(List<PlaylistItem> items, int from, bool runs)
    {
        from = Math.Clamp(from, 0, Items.Count);
        var tail = Items.GetRange(from, Items.Count - from);
        var merged = new List<PlaylistItem>(tail.Count + items.Count);
        int a = 0, b = 0;
        while (a < tail.Count || b < items.Count)
        {
            int leftA = tail.Count - a, leftB = items.Count - b;
            bool fromNew = leftA == 0 || leftB > 0 && Random.Shared.Next(leftA + leftB) < leftB;
            int n = runs ? 3 + Random.Shared.Next(4) : 1;
            if (fromNew) { n = Math.Min(n, leftB); merged.AddRange(items.GetRange(b, n)); b += n; }
            else { n = Math.Min(n, leftA); merged.AddRange(tail.GetRange(a, n)); a += n; }
        }
        Items.RemoveRange(from, Items.Count - from);
        Items.AddRange(merged);
        RaiseChanged();
    }

    public void Clear()
    {
        Items.Clear();
        CurrentItem = null;
        _bag.Clear(); _history.Clear(); _planned = null;
        RaiseChanged();
    }

    public void RemoveSelected()
    {
        Items.RemoveAll(i => i.Selected);
        if (CurrentItem != null && !Items.Contains(CurrentItem)) CurrentItem = null;
        RaiseChanged();
    }

    public void Crop()
    {
        Items.RemoveAll(i => !i.Selected);
        if (CurrentItem != null && !Items.Contains(CurrentItem)) CurrentItem = null;
        RaiseChanged();
    }

    public void SelectAll(bool on) { foreach (var i in Items) i.Selected = on; RaiseChanged(); }
    public void InvertSelection() { foreach (var i in Items) i.Selected = !i.Selected; RaiseChanged(); }

    public void Sort(Comparison<PlaylistItem> cmp) { Items.Sort(cmp); RaiseChanged(); }
    public void Reverse() { Items.Reverse(); RaiseChanged(); }
    public void Randomize()
    {
        for (int i = Items.Count - 1; i > 0; i--)
        {
            int j = _rng.Next(i + 1);
            (Items[i], Items[j]) = (Items[j], Items[i]);
        }
        RaiseChanged();
    }

    /// <summary>The next song's index, or -1 at the end of the list. <paramref name="wrap"/>: start over at the end.</summary>
    PlaylistItem? _planned;   // shuffle: the next song, picked ahead (so it can be fetched while this one plays)

    /// <summary>The song that will come next, without moving on (shuffle: picked now and kept for <see cref="NextIndex"/>).</summary>
    public int PeekNext(bool shuffle, bool wrap)
    {
        if (Items.Count == 0) return -1;
        if (!shuffle) { int c = Current; return c + 1 < Items.Count ? c + 1 : wrap ? 0 : -1; }
        if (_planned == null || !Items.Contains(_planned) || _planned == CurrentItem)
        {
            _planned = null;
            _bag.RemoveAll(i => !Items.Contains(i) || i == CurrentItem);
            if (_bag.Count == 0)
            {
                if (!wrap && _history.Count > 0) return -1;
                _bag.AddRange(Items.Where(i => i != CurrentItem || Items.Count == 1));
            }
            _planned = _bag[_rng.Next(_bag.Count)];
            _bag.Remove(_planned);
        }
        return Items.IndexOf(_planned);
    }

    public int NextIndex(bool shuffle, bool wrap)
    {
        if (Items.Count == 0) return -1;
        if (shuffle && _planned != null && Items.Contains(_planned) && _planned != CurrentItem)
        {
            var p = _planned;
            _planned = null;
            if (CurrentItem != null) _history.Push(CurrentItem);
            return Items.IndexOf(p);
        }
        _planned = null;
        if (shuffle)
        {
            _bag.RemoveAll(i => !Items.Contains(i) || i == CurrentItem);
            if (_bag.Count == 0)
            {
                if (!wrap && _history.Count > 0) return -1;
                _bag.AddRange(Items.Where(i => i != CurrentItem || Items.Count == 1));
            }
            var pick = _bag[_rng.Next(_bag.Count)];
            _bag.Remove(pick);
            if (CurrentItem != null) _history.Push(CurrentItem);
            return Items.IndexOf(pick);
        }
        int c = Current;
        if (c + 1 < Items.Count) return c + 1;
        return wrap ? 0 : -1;
    }

    public int PrevIndex(bool shuffle)
    {
        if (Items.Count == 0) return -1;
        if (shuffle)
        {
            while (_history.Count > 0)
            {
                var h = _history.Pop();
                int idx = Items.IndexOf(h);
                if (idx >= 0) return idx;
            }
        }
        int c = Current;
        return c > 0 ? c - 1 : Items.Count - 1;
    }

    public TimeSpan TotalDuration(bool selectedOnly)
    {
        long ticks = 0;
        foreach (var i in Items)
            if ((!selectedOnly || i.Selected) && i.Duration is { } d) ticks += d.Ticks;
        return TimeSpan.FromTicks(ticks);
    }
}

public static class M3u
{
    public static List<PlaylistItem> Load(string file)
    {
        var list = new List<PlaylistItem>();
        var dir = Path.GetDirectoryName(Path.GetFullPath(file)) ?? "";
        string? title = null; TimeSpan? dur = null;
        foreach (var raw in File.ReadAllLines(file))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                var body = line[8..];
                int comma = body.IndexOf(',');
                if (comma >= 0)
                {
                    if (int.TryParse(body[..comma].Trim(), out var secs) && secs > 0) dur = TimeSpan.FromSeconds(secs);
                    title = body[(comma + 1)..].Trim();
                }
                continue;
            }
            if (line.StartsWith('#')) continue;
            string path = SingleInstance.IsUrl(line) ? line : Path.GetFullPath(Path.Combine(dir, line));
            var item = new PlaylistItem(path) { Title = string.IsNullOrEmpty(title) ? null : title, Duration = dur };
            item.TagsLoaded = item.Title != null && dur != null;
            list.Add(item);
            title = null; dur = null;
        }
        return list;
    }

    public static void Save(string file, IEnumerable<PlaylistItem> items)
    {
        var sb = new StringBuilder("#EXTM3U\n");
        foreach (var i in items)
        {
            if (i.Title != null || i.Duration != null)
                sb.Append("#EXTINF:").Append(i.Duration is { } d ? (int)d.TotalSeconds : -1).Append(',').Append(i.Title ?? i.Display).Append('\n');
            sb.Append(i.Path).Append('\n');
        }
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
        File.Move(tmp, file, true);
    }
}
