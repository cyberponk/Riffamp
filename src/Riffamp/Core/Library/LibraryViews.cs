using System.Text.RegularExpressions;

namespace Riffamp.Core.Library;

public enum ViewKind
{
    AllSongs, Albums, Artists, Genres, Years, RecentlyAdded, MostPlayed, RecentlyPlayed, Favorites,
    Folder, Album, Artist, Genre, Year, Search, Queue, Playlist, YtSearch, YtDiscover, YtLiked, YtPlaylist, YtArtist, YtAlbum, YtAllPlaylists, YtAllArtists,
    RadioSearch, RadioShelf, RadioFavs, ShuffleMix,
}

/// <summary>What the library window shows. Arg: the folder, album id, artist, genre, year, search text or playlist name.</summary>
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

public enum SortBy { Default, Title, Artist, Album, Time, Year, Genre, Plays, Added, Number, Bitrate, File, AlbumArtist, LastPlayed }

/// <summary>One view's content: songs or groups.</summary>
public sealed class ViewResult
{
    public required ViewKey Key { get; init; }
    public required string Title { get; set; }
    public string Subtitle { get; set; } = "";
    public List<Track>? Songs { get; init; }
    public List<GroupRow>? Groups { get; init; }
    public int Count => Songs?.Count ?? Groups?.Count ?? 0;
}

/// <summary>
/// Albums from tags as people really have them (Soranix's lfAlbums):
/// - no album tag: the folder's one tagged album when most of its songs have it, else the folder's name
/// - "Album (Disc 2)", or a folder "CD2" inside the album's: one album, in disc order
/// - the same name twice ("Greatest Hits"): told apart by album artist; without one by the songs'
///   artist when a folder's songs all have the same one, else by folder
/// </summary>
public sealed partial class AlbumIndex
{
    public sealed class Album
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public string By { get; set; } = "";
        public List<Track> Tracks { get; } = new();
        public int Year => Tracks.Count == 0 ? 0 : Tracks.Max(t => t.Year);
    }

    public List<Album> Albums { get; } = new();
    readonly Dictionary<Track, Album> _of = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<Track, int> _disc = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<string, Album> _byId = new(StringComparer.Ordinal);

    public Album? Of(Track t) => _of.GetValueOrDefault(t);
    public Album? Find(string id) => _byId.GetValueOrDefault(id);
    /// <summary>The disc, from the tag, the album name ("(Disc 2)") or the folder ("CD2").</summary>
    public int Disc(Track t) => _disc.TryGetValue(t, out var d) ? d : t.Disc;

    [GeneratedRegex(@"^(?:cd|dis[ck])\s*[-_.]?\s*(\d{1,2})(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex DiscDir();
    [GeneratedRegex(@"\s*(?:[(\[]\s*(?:cd|dis[ck])\s*(\d{1,2})\s*[)\]]|[-,:]\s*(?:cd|dis[ck])\s*(\d{1,2}))\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex DiscName();
    [GeneratedRegex(@"\s*[,;]\s*|\s+(?:feat|ft|featuring)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ArtistSplit();

    static string Key(string s) => string.Join(' ', s.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    /// <summary>"Queen feat. David Bowie", "Queen, David Bowie" → "queen".</summary>
    public static string MainArtist(string s) => Key(ArtistSplit().Split(s)[0]);

    public AlbumIndex(IReadOnlyList<Track> tracks)
    {
        // songs by folder (a "CD2" folder counts as its parent)
        var dirs = new Dictionary<string, (string folder, List<(Track t, string name, int disc)> songs)>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tracks)
        {
            var parts = t.Dir.Split('\\', '/', StringSplitOptions.RemoveEmptyEntries).ToList();
            Match? cd = parts.Count > 1 ? DiscDir().Match(parts[^1]) : null;
            if (cd is { Success: true }) parts.RemoveAt(parts.Count - 1); else cd = null;
            var dir = string.Join('/', parts);
            var tag = t.Album.Trim();
            var m = DiscName().Match(tag);
            bool named = m.Success && m.Index > 0;
            var name = named ? tag[..m.Index] : tag;
            int disc = t.Disc > 0 ? t.Disc : named ? int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : cd != null ? int.Parse(cd.Groups[1].Value) : 0;
            if (!dirs.TryGetValue(dir, out var d))
            {
                var folder = parts.Count > 0 && !(parts[^1].Length == 2 && parts[^1][1] == ':') ? parts[^1] : "";
                dirs[dir] = d = (folder, new());
            }
            d.songs.Add((t, name, disc));
            if (disc != t.Disc) _disc[t] = disc;
        }

        foreach (var (dir, (folder, songs)) in dirs)
        {
            var tagged = songs.Where(s => s.name.Length > 0).ToList();
            bool one = tagged.Select(s => Key(s.name)).Distinct().Count() == 1 && tagged.Count * 2 > songs.Count;
            var here = new Dictionary<string, (string name, List<(Track t, string name, int disc)> songs)>();
            foreach (var s in songs)
            {
                var name = s.name.Length > 0 ? s.name : one ? tagged[0].name : folder;
                var k = Key(name);
                if (!here.TryGetValue(k, out var a)) here[k] = a = (name, new());
                a.songs.Add(s);
            }
            foreach (var (k, a) in here)
            {
                var owners = a.songs.Where(s => s.t.AlbumArtist.Length > 0).Select(s => s.t.AlbumArtist).DistinctBy(MainArtist).ToList();
                var artists = a.songs.Where(s => s.t.Artist.Length > 0).Select(s => MainArtist(s.t.Artist)).Distinct().ToList();
                foreach (var s in a.songs)
                {
                    // a song without an album artist goes with the folder's only one
                    var by = s.t.AlbumArtist.Length > 0 ? s.t.AlbumArtist : owners.Count == 1 ? owners[0] : "";
                    var who = by.Length > 0 ? MainArtist(by) : artists.Count == 1 ? artists[0] : "";
                    var id = k.Length > 0 ? k + "|" + (who.Length > 0 ? who : dir.ToLowerInvariant()) : "";
                    if (!_byId.TryGetValue(id, out var g))
                    {
                        _byId[id] = g = new Album { Id = id, Name = a.name };
                        Albums.Add(g);
                    }
                    if (by.Length > 0 && g.By.Length == 0) g.By = by;
                    g.Tracks.Add(s.t);
                    _of[s.t] = g;
                }
            }
        }
        foreach (var g in Albums)
        {
            if (g.By.Length == 0)
            {
                var who = g.Tracks.Where(t => t.Artist.Length > 0).GroupBy(t => MainArtist(t.Artist)).ToList();
                g.By = who.Count > 1 ? "Various Artists" : who.Count == 1 ? who[0].First().Artist : "";
            }
            g.Tracks.Sort(TrackCmp);
        }
    }

    int TrackCmp(Track a, Track b)
    {
        int c = Math.Max(1, Disc(a)).CompareTo(Math.Max(1, Disc(b)));
        if (c == 0) c = (a.TrackNo > 0 ? a.TrackNo : 9999).CompareTo(b.TrackNo > 0 ? b.TrackNo : 9999);
        if (c == 0) c = string.Compare(a.Dir, b.Dir, StringComparison.OrdinalIgnoreCase);
        return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The order of songs inside their albums: albums by name, then disc and track.</summary>
    public Dictionary<Track, int> Positions()
    {
        var pos = new Dictionary<Track, int>(_of.Count, ReferenceEqualityComparer.Instance);
        int n = 0;
        foreach (var g in Albums.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.By, StringComparer.CurrentCultureIgnoreCase))
            foreach (var t in g.Tracks) pos[t] = n++;
        return pos;
    }
}

/// <summary>
/// Search commands, as in Soranix: artist:"Name" album:"Name" track:"Name" (or song:, title:)
/// year:1994 year:1990-1999. Other words must all appear somewhere in the song.
/// </summary>
public static partial class SearchCommands
{
    [GeneratedRegex(@"(^|\s)(artist|album|track|song|title|year):(?:\s*[""“”]([^""“”]*)[""“”]?|([^\s""“”]+))", RegexOptions.IgnoreCase)]
    private static partial Regex Cmd();

    public sealed record Command(string Name, string Value, bool Exact);

    public static (List<Command> cmds, string rest) Parse(string q)
    {
        var cmds = new List<Command>();
        var rest = Cmd().Replace(q, m =>
        {
            var v = (m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value).Trim();
            var n = m.Groups[2].Value.ToLowerInvariant();
            if (n is "song" or "title") n = "track";
            if (v.Length == 0) return m.Groups[1].Value;
            if (n == "year" && Years(v) == null) return m.Value;
            cmds.Add(new Command(n, v, m.Groups[3].Success));
            return m.Groups[1].Value;
        });
        return (cmds, string.Join(' ', rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
    }

    static (int from, int to)? Years(string v)
    {
        var m = Regex.Match(v, @"^(\d{4})(?:\s*-\s*(\d{4}))?$");
        if (!m.Success) return null;
        int a = int.Parse(m.Groups[1].Value), b = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : a;
        return (Math.Min(a, b), Math.Max(a, b));
    }

    static string Plain(string s)
    {
        var d = s.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return " " + string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)) + " ";
    }

    static bool Has(string text, string v) => Plain(text).Contains(Plain(v), StringComparison.Ordinal);

    public static bool Matches(Track t, Command c) => c.Name switch
    {
        "artist" => c.Exact
            ? Plain(t.Artist) == Plain(c.Value) || Plain(t.AlbumArtist) == Plain(c.Value) || ArtistsOf(t).Any(a => Plain(a) == Plain(c.Value))
            : Has(t.Artist, c.Value) || Has(t.AlbumArtist, c.Value),
        "album" => Has(t.Album, c.Value),
        "track" => Has(t.Title, c.Value),
        "year" => Years(c.Value) is { } y && t.Year >= y.from && t.Year <= y.to,
        _ => true,
    };

    static IEnumerable<string> ArtistsOf(Track t) => Regex.Split(t.Artist, @"\s*[,&;]\s*|\s+(?:feat\.?|ft\.?)\s+", RegexOptions.IgnoreCase);

    public const string Help =
        "Search commands:\n" +
        "  artist:\"Name\"   songs by that artist\n" +
        "  album:\"Name\"    songs on that album\n" +
        "  track:\"Name\"    songs with that title (also song: or title:)\n" +
        "  year:1994  or  year:1990-1999\n" +
        "Other words must all appear in the song (title, artist, album, genre or file name).";
}

public static class LibraryViews
{
    static AlbumIndex? _albums;
    static MusicLibrary? _albumsLib;
    static int _albumsVersion = -1;

    /// <summary>The library's albums, worked out again only when the library changed.</summary>
    public static AlbumIndex Albums(MusicLibrary lib)
    {
        if (_albums == null || _albumsLib != lib || _albumsVersion != lib.Version)
        {
            _albums = new AlbumIndex(lib.Tracks);
            _albumsLib = lib;
            _albumsVersion = lib.Version;
        }
        return _albums;
    }

    public static string Unknown(string s, string what) => s.Length > 0 ? s : $"(no {what})";

    /// <summary><paramref name="list"/>: the songs of the queue or of the playlist that is open.</summary>
    public static ViewResult Build(MusicLibrary lib, ViewKey key, IReadOnlyList<Track> list, SortBy sort = SortBy.Default, bool desc = false)
    {
        var all = lib.Tracks;
        var ai = Albums(lib);
        Comparison<Track> byArtistAlbum = ByArtistAlbum(ai);
        switch (key.Kind)
        {
            case ViewKind.AllSongs:
                return Songs(key, "All songs", all.ToList(), sort, desc, byArtistAlbum, ai);
            case ViewKind.RecentlyAdded:
                return Songs(key, "Recently added", all.OrderByDescending(t => t.Added).Take(500).ToList(), sort, desc, null, ai);
            case ViewKind.MostPlayed:
                return Songs(key, "Most played", all.Where(t => t.PlayCount > 0).OrderByDescending(t => t.PlayCount).ThenByDescending(t => t.LastPlayed).Take(500).ToList(), sort, desc, null, ai);
            case ViewKind.RecentlyPlayed:
                return Songs(key, "Recently played", all.Where(t => t.LastPlayed > 0).OrderByDescending(t => t.LastPlayed).Take(500).ToList(), sort, desc, null, ai);
            case ViewKind.Favorites:
                return Songs(key, "Favorites", all.Where(t => t.Rating > 0).ToList(), sort, desc, byArtistAlbum, ai);
            case ViewKind.Queue:
                return Songs(key, "Now playing", list.ToList(), SortBy.Default, false, null, ai);
            case ViewKind.ShuffleMix:
                return Songs(key, "Shuffle mix", list.ToList(), SortBy.Default, false, null, ai);
            case ViewKind.Playlist:
                return Songs(key, key.Arg, list.ToList(), sort, desc, null, ai);
            case ViewKind.YtSearch:
                return Songs(key, key.Arg.Length > 0 ? $"YouTube Music: {key.Arg}" : "Search YouTube Music", list.ToList(), sort, desc, null, ai);
            case ViewKind.YtDiscover:
                return Songs(key, "Discover new music", list.ToList(), sort, desc, null, ai);
            case ViewKind.YtLiked:
                return Songs(key, "Liked music", list.ToList(), sort, desc, null, ai);
            case ViewKind.YtPlaylist:
                return Songs(key, "Playlist", list.ToList(), sort, desc, null, ai);
            case ViewKind.YtArtist:
                return Songs(key, "Artist", list.ToList(), sort, desc, null, ai);
            case ViewKind.YtAlbum:
                return Songs(key, "Album", list.ToList(), sort, desc, null, ai);
            case ViewKind.YtAllPlaylists:
                return Songs(key, "All my playlists", list.ToList(), sort, desc, null, ai);
            case ViewKind.YtAllArtists:
                return Songs(key, "All my artists", list.ToList(), sort, desc, null, ai);
            case ViewKind.RadioSearch:
                return Songs(key, key.Arg.Length > 0 ? $"Radio: {key.Arg}" : "Search radio", list.ToList(), sort, desc, null, ai);
            case ViewKind.RadioShelf:
                return Songs(key, Radio.RadioBrowser.Shelves.FirstOrDefault(x => x.id == key.Arg).name ?? "Radio", list.ToList(), sort, desc, null, ai);
            case ViewKind.RadioFavs:
                return Songs(key, "Favorite stations", list.ToList(), sort, desc, null, ai);
            case ViewKind.Folder:
            {
                var root = key.Arg.TrimEnd('\\', '/');
                if (root.Length == 0)   // the Folders group: every music folder's songs
                    return Songs(key, "All folders", all.ToList(), sort, desc, ByPath, ai);
                var songs = all.Where(t => IsUnder(t.Dir, root)).ToList();
                return Songs(key, Path.GetFileName(root) is { Length: > 0 } n ? n : root, songs, sort, desc, ByPath, ai);
            }
            case ViewKind.Album:
            {
                var a = ai.Find(key.Arg);
                var r = Songs(key, a == null ? "(no album)" : Unknown(a.Name, "album"), a?.Tracks.ToList() ?? new(), sort, desc, null, ai);
                if (a != null && a.By.Length > 0) r.Subtitle = a.By + " · " + r.Subtitle;
                return r;
            }
            case ViewKind.Artist:
            {
                var who = AlbumIndex.MainArtist(key.Arg);
                return Songs(key, Unknown(key.Arg, "artist"),
                    all.Where(t => AlbumIndex.MainArtist(t.Artist) == who || AlbumIndex.MainArtist(t.AlbumArtist) == who).ToList(),
                    sort, desc, ByYearAlbum(ai), ai);
            }
            case ViewKind.Genre:
                return Songs(key, Unknown(key.Arg, "genre"), all.Where(t => t.Genre == key.Arg).ToList(), sort, desc, byArtistAlbum, ai);
            case ViewKind.Year:
            {
                int y = int.TryParse(key.Arg, out var v) ? v : 0;
                return Songs(key, y > 0 ? y.ToString() : "(no year)", all.Where(t => t.Year == y).ToList(), sort, desc, byArtistAlbum, ai);
            }
            case ViewKind.Search:
                return Songs(key, $"Search: {key.Arg}", Search(all, key.Arg), sort, desc, byArtistAlbum, ai);

            case ViewKind.Albums:
                return Groups(key, "Albums", ai.Albums.Select(a => new GroupRow
                {
                    Name = Unknown(a.Name, "album"), Sub = a.By, Year = a.Year, Count = a.Tracks.Count,
                    DurationMs = a.Tracks.Sum(t => (long)t.DurationMs), Open = new ViewKey(ViewKind.Album, a.Id),
                }), sort, desc);
            case ViewKind.Artists:
            {
                var rows = all.GroupBy(t => AlbumIndex.MainArtist(t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist)).Select(g =>
                {
                    var name = g.GroupBy(t => t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist).OrderByDescending(x => x.Count()).First().Key;
                    return new GroupRow
                    {
                        Name = Unknown(name, "artist"), Sub = $"{g.Select(t => ai.Of(t)).Distinct().Count()} albums",
                        Count = g.Count(), DurationMs = g.Sum(t => (long)t.DurationMs), Open = new ViewKey(ViewKind.Artist, name),
                    };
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
                return Groups(key, "Years", all.GroupBy(t => t.Year).Select(g => new GroupRow
                {
                    Name = g.Key > 0 ? g.Key.ToString() : "(no year)", Year = g.Key, Count = g.Count(),
                    DurationMs = g.Sum(t => (long)t.DurationMs), Open = new ViewKey(ViewKind.Year, g.Key.ToString()),
                }), sort == SortBy.Default ? SortBy.Year : sort, sort == SortBy.Default || desc);
        }
        return Songs(key, "", new List<Track>(), sort, desc, null, ai);
    }

    /// <summary>Search commands (artist:, album:, track:, year:) plus words that must all appear.</summary>
    public static List<Track> Search(IReadOnlyList<Track> all, string text)
    {
        var (cmds, rest) = SearchCommands.Parse(text);
        var words = rest.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 && cmds.Count == 0) return new List<Track>();
        var list = new List<Track>();
        foreach (var t in all)
        {
            var s = t.SearchText;
            bool ok = true;
            foreach (var w in words) if (!s.Contains(w, StringComparison.Ordinal)) { ok = false; break; }
            if (ok) foreach (var c in cmds) if (!SearchCommands.Matches(t, c)) { ok = false; break; }
            if (ok) list.Add(t);
        }
        return list;
    }

    static readonly StringComparer Cmp = StringComparer.CurrentCultureIgnoreCase;

    // by artist or album: each album's songs together, in disc and track order (as on its own page)
    static Comparison<Track> ByArtistAlbum(AlbumIndex ai)
    {
        var pos = ai.Positions();
        return (a, b) =>
        {
            int c = Cmp.Compare(GroupArtist(ai, a), GroupArtist(ai, b));
            return c != 0 ? c : pos.GetValueOrDefault(a).CompareTo(pos.GetValueOrDefault(b));
        };
    }

    static Comparison<Track> ByYearAlbum(AlbumIndex ai)
    {
        var pos = ai.Positions();
        return (a, b) =>
        {
            int c = (ai.Of(a)?.Year ?? a.Year).CompareTo(ai.Of(b)?.Year ?? b.Year);
            return c != 0 ? c : pos.GetValueOrDefault(a).CompareTo(pos.GetValueOrDefault(b));
        };
    }

    static string GroupArtist(AlbumIndex ai, Track t) => ai.Of(t)?.By is { Length: > 0 } by ? by : t.GroupArtist;

    public static int ByPath(Track a, Track b)
    {
        int c = string.Compare(a.Dir, b.Dir, StringComparison.OrdinalIgnoreCase);
        return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
    }

    static ViewResult Songs(ViewKey key, string title, List<Track> list, SortBy sort, bool desc, Comparison<Track>? natural, AlbumIndex ai)
    {
        Comparison<Track>? inAlbum = null;
        Comparison<Track> InAlbum()
        {
            if (inAlbum != null) return inAlbum;
            var pos = ai.Positions();
            return inAlbum = (a, b) => pos.GetValueOrDefault(a).CompareTo(pos.GetValueOrDefault(b));
        }
        Comparison<Track>? cmp = sort switch
        {
            SortBy.Title => (a, b) => Cmp.Compare(a.Title, b.Title),
            SortBy.Artist => (a, b) => { int c = Cmp.Compare(a.Artist, b.Artist); return c != 0 ? c : InAlbum()(a, b); },
            SortBy.AlbumArtist => (a, b) => { int c = Cmp.Compare(GroupArtist(ai, a), GroupArtist(ai, b)); return c != 0 ? c : InAlbum()(a, b); },
            SortBy.Album => InAlbum(),
            SortBy.Time => (a, b) => a.DurationMs.CompareTo(b.DurationMs),
            SortBy.Year => (a, b) => { int c = a.Year.CompareTo(b.Year); return c != 0 ? c : InAlbum()(a, b); },
            SortBy.Genre => (a, b) => { int c = Cmp.Compare(a.Genre, b.Genre); return c != 0 ? c : InAlbum()(a, b); },
            SortBy.Plays => (a, b) => a.PlayCount.CompareTo(b.PlayCount),
            SortBy.Added => (a, b) => a.Added.CompareTo(b.Added),
            SortBy.LastPlayed => (a, b) => a.LastPlayed.CompareTo(b.LastPlayed),
            SortBy.Bitrate => (a, b) => a.Bitrate.CompareTo(b.Bitrate),
            SortBy.File => ByPath,
            SortBy.Number => (a, b) => { int c = ai.Disc(a).CompareTo(ai.Disc(b)); return c != 0 ? c : a.TrackNo.CompareTo(b.TrackNo); },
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
            _ => (a, b) => { int c = Cmp.Compare(a.Name, b.Name); return c != 0 ? c : Cmp.Compare(a.Sub, b.Sub); },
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
