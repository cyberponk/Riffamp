namespace Rinamp.Core.Library;

public enum ViewKind { AllSongs, Albums, Artists, Genres, Years, RecentlyAdded, MostPlayed, Folder, Album, Artist, Genre, Year, Search, Queue }

/// <summary>What the library window shows. Arg: the folder, album key, artist, genre, year or search text.</summary>
public readonly record struct ViewKey(ViewKind Kind, string Arg = "");

/// <summary>A row of a grouped view (an album, an artist, a genre, a year).</summary>
public sealed class GroupRow
{
    public required string Name { get; init; }
    public string Sub { get; init; } = "";       // albums: artist; artists: number of albums
    public int Year { get; init; }
    public int Count { get; init; }
    public long DurationMs { get; init; }
    public required ViewKey Open { get; init; }
}

public enum SortBy { Default, Title, Artist, Album, Time, Year, Genre, Plays, Added, Number }

/// <summary>One view's content: songs or groups.</summary>
public sealed class ViewResult
{
    public required ViewKey Key { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; set; } = "";
    public List<Track>? Songs { get; init; }
    public List<GroupRow>? Groups { get; init; }
    public int Count => Songs?.Count ?? Groups?.Count ?? 0;
}

public static class LibraryViews
{
    public const string AlbumSep = "\u001F";   // album key: album + sep + album artist

    public static string AlbumKey(Track t) => t.Album + AlbumSep + t.GroupArtist;

    public static string Unknown(string s, string what) => s.Length > 0 ? s : $"(no {what})";

    public static ViewResult Build(MusicLibrary lib, ViewKey key, IReadOnlyList<Track> queue, SortBy sort = SortBy.Default, bool desc = false)
    {
        var all = lib.Tracks;
        switch (key.Kind)
        {
            case ViewKind.AllSongs:
                return Songs(key, "All songs", all.ToList(), sort, desc, ByArtistAlbum);
            case ViewKind.RecentlyAdded:
                return Songs(key, "Recently added", all.OrderByDescending(t => t.Added).Take(500).ToList(), sort, desc, null);
            case ViewKind.MostPlayed:
                return Songs(key, "Most played", all.Where(t => t.PlayCount > 0).OrderByDescending(t => t.PlayCount).ThenByDescending(t => t.LastPlayed).Take(500).ToList(), sort, desc, null);
            case ViewKind.Queue:
                return Songs(key, "Now playing", queue.ToList(), SortBy.Default, false, null);
            case ViewKind.Folder:
            {
                var root = key.Arg.TrimEnd('\\', '/');
                var list = all.Where(t => IsUnder(t.Dir, root)).ToList();
                return Songs(key, Path.GetFileName(root) is { Length: > 0 } n ? n : root, list, sort, desc, ByPath);
            }
            case ViewKind.Album:
                return Songs(key, key.Arg.Split(AlbumSep)[0] is { Length: > 0 } a ? a : "(no album)",
                    all.Where(t => AlbumKey(t) == key.Arg).ToList(), sort, desc, ByDiscTrack);
            case ViewKind.Artist:
                return Songs(key, Unknown(key.Arg, "artist"),
                    all.Where(t => t.Artist == key.Arg || t.AlbumArtist == key.Arg).ToList(), sort, desc, ByAlbumTrack);
            case ViewKind.Genre:
                return Songs(key, Unknown(key.Arg, "genre"), all.Where(t => t.Genre == key.Arg).ToList(), sort, desc, ByArtistAlbum);
            case ViewKind.Year:
            {
                int y = int.TryParse(key.Arg, out var v) ? v : 0;
                return Songs(key, y > 0 ? y.ToString() : "(no year)", all.Where(t => t.Year == y).ToList(), sort, desc, ByArtistAlbum);
            }
            case ViewKind.Search:
                return Songs(key, $"Search: {key.Arg}", Search(all, key.Arg), sort, desc, ByArtistAlbum);

            case ViewKind.Albums:
                return Groups(key, "Albums", all.GroupBy(AlbumKey).Select(g =>
                {
                    var f = g.First();
                    return new GroupRow
                    {
                        Name = Unknown(f.Album, "album"), Sub = f.GroupArtist, Year = g.Max(t => t.Year),
                        Count = g.Count(), DurationMs = g.Sum(t => (long)t.DurationMs), Open = new ViewKey(ViewKind.Album, g.Key),
                    };
                }), sort, desc);
            case ViewKind.Artists:
            {
                var rows = all.GroupBy(t => t.GroupArtist).Select(g => new GroupRow
                {
                    Name = Unknown(g.Key, "artist"), Sub = $"{g.Select(t => t.Album).Distinct().Count()} albums",
                    Count = g.Count(), DurationMs = g.Sum(t => (long)t.DurationMs), Open = new ViewKey(ViewKind.Artist, g.Key),
                });
                return Groups(key, "Artists", rows, sort, desc);
            }
            case ViewKind.Genres:
                return Groups(key, "Genres", all.GroupBy(t => t.Genre).Select(g => new GroupRow
                {
                    Name = Unknown(g.Key, "genre"), Count = g.Count(), DurationMs = g.Sum(t => (long)t.DurationMs),
                    Open = new ViewKey(ViewKind.Genre, g.Key),
                }), sort, desc);
            case ViewKind.Years:
                return Groups(key, "Years", all.GroupBy(t => t.Year).OrderByDescending(g => g.Key).Select(g => new GroupRow
                {
                    Name = g.Key > 0 ? g.Key.ToString() : "(no year)", Year = g.Key, Count = g.Count(),
                    DurationMs = g.Sum(t => (long)t.DurationMs), Open = new ViewKey(ViewKind.Year, g.Key.ToString()),
                }), sort == SortBy.Default ? SortBy.Year : sort, sort == SortBy.Default || desc);
        }
        return Songs(key, "", new List<Track>(), sort, desc, null);
    }

    /// <summary>Every word typed must appear in the song's title, artist, album, genre or file name.</summary>
    public static List<Track> Search(IReadOnlyList<Track> all, string text)
    {
        var words = text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return new List<Track>();
        var list = new List<Track>();
        foreach (var t in all)
        {
            var s = t.SearchText;
            bool ok = true;
            foreach (var w in words) if (!s.Contains(w, StringComparison.Ordinal)) { ok = false; break; }
            if (ok) list.Add(t);
        }
        return list;
    }

    static readonly StringComparer Cmp = StringComparer.CurrentCultureIgnoreCase;

    static int ByArtistAlbum(Track a, Track b)
    {
        int c = Cmp.Compare(a.GroupArtist, b.GroupArtist);
        if (c == 0) c = Cmp.Compare(a.Album, b.Album);
        return c != 0 ? c : ByDiscTrack(a, b);
    }

    static int ByAlbumTrack(Track a, Track b)
    {
        int c = a.Year.CompareTo(b.Year);
        if (c == 0) c = Cmp.Compare(a.Album, b.Album);
        return c != 0 ? c : ByDiscTrack(a, b);
    }

    static int ByDiscTrack(Track a, Track b)
    {
        int c = a.Disc.CompareTo(b.Disc);
        if (c == 0) c = a.TrackNo.CompareTo(b.TrackNo);
        return c != 0 ? c : ByPath(a, b);
    }

    static int ByPath(Track a, Track b)
    {
        int c = string.Compare(a.Dir, b.Dir, StringComparison.OrdinalIgnoreCase);
        return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
    }

    static ViewResult Songs(ViewKey key, string title, List<Track> list, SortBy sort, bool desc, Comparison<Track>? natural)
    {
        Comparison<Track>? cmp = sort switch
        {
            SortBy.Title => (a, b) => Cmp.Compare(a.Title, b.Title),
            SortBy.Artist => (a, b) => { int c = Cmp.Compare(a.Artist, b.Artist); return c != 0 ? c : ByArtistAlbum(a, b); },
            SortBy.Album => (a, b) => { int c = Cmp.Compare(a.Album, b.Album); return c != 0 ? c : ByDiscTrack(a, b); },
            SortBy.Time => (a, b) => a.DurationMs.CompareTo(b.DurationMs),
            SortBy.Year => (a, b) => { int c = a.Year.CompareTo(b.Year); return c != 0 ? c : ByArtistAlbum(a, b); },
            SortBy.Genre => (a, b) => { int c = Cmp.Compare(a.Genre, b.Genre); return c != 0 ? c : ByArtistAlbum(a, b); },
            SortBy.Plays => (a, b) => a.PlayCount.CompareTo(b.PlayCount),
            SortBy.Added => (a, b) => a.Added.CompareTo(b.Added),
            SortBy.Number => (a, b) => ByDiscTrack(a, b),
            _ => natural,
        };
        if (cmp != null)
        {
            // a stable sort, so equal rows keep their order
            var idx = new Dictionary<Track, int>(list.Count, ReferenceEqualityComparer.Instance);
            for (int i = 0; i < list.Count; i++) idx[list[i]] = i;
            list.Sort((a, b) => { int c = cmp(a, b); return c != 0 ? c : idx[a].CompareTo(idx[b]); });
        }
        if (desc) list.Reverse();
        var r = new ViewResult { Key = key, Title = title, Songs = list };
        r.Subtitle = $"{list.Count:N0} songs · {FormatLong(list.Sum(t => (long)t.DurationMs))}";
        return r;
    }

    static ViewResult Groups(ViewKey key, string title, IEnumerable<GroupRow> rows, SortBy sort, bool desc)
    {
        var list = rows.ToList();
        Comparison<GroupRow> cmp = sort switch
        {
            SortBy.Artist => (a, b) => { int c = Cmp.Compare(a.Sub, b.Sub); return c != 0 ? c : Cmp.Compare(a.Name, b.Name); },
            SortBy.Year => (a, b) => { int c = a.Year.CompareTo(b.Year); return c != 0 ? c : Cmp.Compare(a.Name, b.Name); },
            SortBy.Number => (a, b) => a.Count.CompareTo(b.Count),
            SortBy.Time => (a, b) => a.DurationMs.CompareTo(b.DurationMs),
            _ => (a, b) => Cmp.Compare(a.Name, b.Name),
        };
        list.Sort(cmp);
        if (desc) list.Reverse();
        return new ViewResult { Key = key, Title = title, Groups = list, Subtitle = $"{list.Count:N0} {title.ToLowerInvariant()}" };
    }

    public static bool IsUnder(string dir, string root) =>
        dir.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
        (dir.Length == root.Length || dir[root.Length] is '\\' or '/');

    public static string FormatLong(long ms)
    {
        var t = TimeSpan.FromMilliseconds(ms);
        return t.TotalDays >= 1 ? $"{(int)t.TotalDays} d {t.Hours} h" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{t.Minutes} min";
    }

    public static string FormatTime(int ms)
    {
        var t = TimeSpan.FromMilliseconds(ms);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }
}

/// <summary>The music folders and the folders inside them that hold songs (for the sidebar).</summary>
public sealed class FolderTree
{
    public sealed class Node
    {
        public required string Path { get; init; }
        public required string Name { get; init; }
        public List<Node> Children { get; } = new();
        public int Count { get; set; }
    }

    public List<Node> Roots { get; } = new();

    public static FolderTree Build(IReadOnlyList<string> roots, IReadOnlyList<Track> tracks)
    {
        var tree = new FolderTree();
        foreach (var r in roots)
        {
            var root = r.TrimEnd('\\', '/');
            var rootNode = new Node { Path = root, Name = System.IO.Path.GetFileName(root) is { Length: > 0 } n ? n : root };
            var nodes = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase) { [root] = rootNode };
            foreach (var t in tracks)
            {
                if (!LibraryViews.IsUnder(t.Dir, root)) continue;
                rootNode.Count++;
                // walk down from the root to the song's folder, making the nodes on the way
                var parent = rootNode;
                int pos = root.Length;
                while (pos < t.Dir.Length)
                {
                    int next = t.Dir.IndexOfAny(new[] { '\\', '/' }, pos + 1);
                    if (next < 0) next = t.Dir.Length;
                    var path = t.Dir[..next];
                    if (!nodes.TryGetValue(path, out var node))
                    {
                        node = new Node { Path = path, Name = t.Dir[(pos + 1)..next] };
                        nodes[path] = node;
                        parent.Children.Add(node);
                    }
                    node.Count++;
                    parent = node;
                    pos = next;
                }
            }
            SortRec(rootNode);
            tree.Roots.Add(rootNode);
        }
        return tree;
    }

    static void SortRec(Node n)
    {
        n.Children.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        foreach (var c in n.Children) SortRec(c);
    }
}
