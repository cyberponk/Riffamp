using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Riffamp.Core.Library;

namespace Riffamp.Core;

public sealed record LyricLine(int Ms, string Text);

/// <summary>A song's lyrics: timed lines (synced), plain text, or "instrumental".</summary>
public sealed class LyricsResult
{
    public List<LyricLine> Lines { get; init; } = new();   // timed lines; empty for plain lyrics
    public string? Plain { get; init; }
    public bool Instrumental { get; init; }
    public string Source { get; init; } = "";               // shown under the lyrics
    public bool Synced => Lines.Count > 0;
}

/// <summary>One LRCLIB entry, for the Search list.</summary>
public sealed record LyricsCandidate(long Id, string Title, string Artist, string Album, double Duration, bool Synced, bool Instrumental)
{
    public override string ToString() =>
        $"{Artist} - {Title}" + (Album.Length > 0 ? $"  ({Album})" : "") + $"  {(int)Duration / 60}:{(int)Duration % 60:00}" +
        (Instrumental ? "  instrumental" : Synced ? "  synced" : "  text");
}

/// <summary>
/// Lyrics as Soranix finds them: the song's own first (an .lrc file next to it, or lyrics in its
/// tags), then LRCLIB (lrclib.net, a free, open lyrics database): the exact song, else a search
/// ranked by length. Only title, artist, album and length are sent. Answers are kept on disk, so a
/// song is asked for once; a pick made with Search always wins.
/// </summary>
public static class Lyrics
{
    const string Api = "https://lrclib.net/api/";
    static readonly HttpClient Http = MakeClient();
    static string CacheDir => Path.Combine(AppPaths.DataDir, "Lyrics");

    static HttpClient MakeClient()
    {
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Riffamp/0.1");
        return h;
    }

    // ---------------------------------------------------------------- LRC

    static readonly Regex Stamp = new(@"\[(\d+):(\d+(?:[.:]\d+)?)\]", RegexOptions.Compiled);

    public static bool LooksTimed(string text) => Stamp.IsMatch(text);

    public static List<LyricLine> ParseLrc(string text)
    {
        var lines = new List<LyricLine>();
        foreach (var raw in text.Split('\n'))
        {
            var ms = Stamp.Matches(raw);
            if (ms.Count == 0) continue;
            var words = Regex.Replace(raw, @"\[[^\]]*\]", "").Replace("\r", "").Trim();
            words = Regex.Replace(words, @"<\d+:\d+(?:\.\d+)?>", "");   // word timings (enhanced LRC): not shown
            foreach (Match m in ms)
            {
                double sec = double.Parse(m.Groups[2].Value.Replace(':', '.'), System.Globalization.CultureInfo.InvariantCulture);
                lines.Add(new LyricLine((int)Math.Round((int.Parse(m.Groups[1].Value) * 60 + sec) * 1000), words));
            }
        }
        lines.Sort((a, b) => a.Ms.CompareTo(b.Ms));
        return lines;
    }

    /// <summary>Title without "- Remastered 2011", "(feat. X)" and the like, as Soranix searches.</summary>
    public static string CleanTitle(string t)
    {
        t = Regex.Replace(t, @"\s*[-–]\s*(\d{4}\s*)?(remaster|remastered|live|mono|stereo|radio edit|single version|edit)\b.*$", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\s*[\(\[](feat|ft|with)\.?\s[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
        return t.Trim();
    }

    // ---------------------------------------------------------------- finding

    public static async Task<LyricsResult?> Find(Track t, CancellationToken ct)
    {
        if (Local(t) is { } own) return own;
        if (t.Title.Length == 0) return null;
        var key = Key(t);
        if (ReadPick(key) is { } pickId && await GetById(pickId, ct) is { } picked) return ToResult(picked, "lrclib.net (your pick)");
        var cached = ReadCache(key);
        if (cached.found) return cached.json is { } c ? ToResult(c, "lrclib.net") : null;

        JsonElement? best = null;
        int sec = t.DurationMs / 1000;
        var exact = await GetJson(Api + "get?" + Query(("track_name", t.Title), ("artist_name", t.Artist), ("album_name", t.Album), ("duration", sec.ToString())), ct, notFoundIsNull: true);
        if (exact is { } e && HasText(e)) best = e;
        if (best == null)
        {
            var list = await GetJson(Api + "search?" + Query(("track_name", CleanTitle(t.Title)), ("artist_name", t.Artist)), ct);
            if (list is { ValueKind: JsonValueKind.Array } arr)
            {
                // closest in length, timed lyrics first; within 8 s of the song
                best = arr.EnumerateArray().Where(HasText)
                    .OrderBy(x => Math.Abs(Num(x, "duration") - sec)).ThenBy(x => Str(x, "syncedLyrics").Length > 0 ? 0 : 1)
                    .Where(x => sec <= 0 || Math.Abs(Num(x, "duration") - sec) < 8)
                    .Select(x => (JsonElement?)x).FirstOrDefault();
            }
        }
        WriteCache(key, best);
        return best is { } b ? ToResult(b, "lrclib.net") : null;
    }

    /// <summary>For the Search button: LRCLIB entries for any words.</summary>
    public static async Task<List<LyricsCandidate>> Search(string words, CancellationToken ct)
    {
        var res = new List<LyricsCandidate>();
        var list = await GetJson(Api + "search?" + Query(("q", words)), ct);
        if (list is not { ValueKind: JsonValueKind.Array } arr) return res;
        foreach (var x in arr.EnumerateArray().Where(HasText))
            res.Add(new LyricsCandidate((long)Num(x, "id"), Str(x, "trackName"), Str(x, "artistName"), Str(x, "albumName"), Num(x, "duration"),
                Str(x, "syncedLyrics").Length > 0, x.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True));
        return res;
    }

    /// <summary>The lyrics picked with Search are used for this song from now on.</summary>
    public static void Pick(Track t, long? id)
    {
        var f = Path.Combine(CacheDir, Hash(Key(t)) + ".pick");
        try
        {
            Directory.CreateDirectory(CacheDir);
            if (id is { } v) File.WriteAllText(f, v.ToString()); else File.Delete(f);
        }
        catch { }
    }

    /// <summary>Lyrics that came with the song: an .lrc next to it, or in its tags.</summary>
    static LyricsResult? Local(Track t)
    {
        if (SingleInstance.IsUrl(t.Path)) return null;
        try
        {
            var lrc = Path.ChangeExtension(t.Path, ".lrc");
            if (File.Exists(lrc))
            {
                var text = File.ReadAllText(lrc);
                return LooksTimed(text) ? new LyricsResult { Lines = ParseLrc(text), Source = "local .lrc" }
                    : new LyricsResult { Plain = text.Trim(), Source = "local .lrc" };
            }
            using var f = TagLib.File.Create(t.Path, null, TagLib.ReadStyle.PictureLazy);
            var tag = f.Tag.Lyrics;
            if (!string.IsNullOrWhiteSpace(tag))
                return LooksTimed(tag) ? new LyricsResult { Lines = ParseLrc(tag), Source = "the song's tags" }
                    : new LyricsResult { Plain = tag.Trim(), Source = "the song's tags" };
        }
        catch { }
        return null;
    }

    static LyricsResult ToResult(JsonElement j, string source)
    {
        if (j.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True)
            return new LyricsResult { Instrumental = true, Source = source };
        var synced = Str(j, "syncedLyrics");
        if (synced.Length > 0) return new LyricsResult { Lines = ParseLrc(synced), Plain = Str(j, "plainLyrics"), Source = source };
        return new LyricsResult { Plain = Str(j, "plainLyrics").Trim(), Source = source };
    }

    static async Task<JsonElement?> GetById(long id, CancellationToken ct)
    {
        var key = "id:" + id;
        var c = ReadCache(key);
        if (c.found && c.json != null) return c.json;
        var j = await GetJson(Api + "get/" + id, ct, notFoundIsNull: true);
        if (j != null) WriteCache(key, j);
        return j;
    }

    static async Task<JsonElement?> GetJson(string url, CancellationToken ct, bool notFoundIsNull = false)
    {
        for (int attempt = 0; ; attempt++)
        {
            using var r = await Http.GetAsync(url, ct);
            // busy ("too many requests"): once more after the wait it asks for (at most 5 s)
            if (r.StatusCode == HttpStatusCode.TooManyRequests && attempt == 0)
            {
                var wait = r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2);
                await Task.Delay(wait > TimeSpan.FromSeconds(5) ? TimeSpan.FromSeconds(5) : wait, ct);
                continue;
            }
            if (r.StatusCode == HttpStatusCode.NotFound && notFoundIsNull) return null;
            if (!r.IsSuccessStatusCode) throw new HttpRequestException($"lyrics service error {(int)r.StatusCode}");
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
            return doc.RootElement.Clone();
        }
    }

    static bool HasText(JsonElement x) =>
        Str(x, "syncedLyrics").Length > 0 || Str(x, "plainLyrics").Length > 0 ||
        x.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True;

    static string Str(JsonElement x, string name) => x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static double Num(JsonElement x, string name) => x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    static string Query(params (string k, string v)[] q) =>
        string.Join("&", q.Where(p => p.v.Length > 0).Select(p => p.k + "=" + Uri.EscapeDataString(p.v)));

    // ---------------------------------------------------------------- cache

    static string Key(Track t) => $"{t.Artist}|{t.Title}|{t.Album}|{t.DurationMs / 1000}".ToLowerInvariant();
    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..20];

    static long? ReadPick(string key)
    {
        try { var f = Path.Combine(CacheDir, Hash(key) + ".pick"); return File.Exists(f) && long.TryParse(File.ReadAllText(f), out var id) ? id : null; }
        catch { return null; }
    }

    /// <summary>found: asked before; json null = nothing was found then (asked again after a week).</summary>
    static (bool found, JsonElement? json) ReadCache(string key)
    {
        try
        {
            var f = Path.Combine(CacheDir, Hash(key) + ".json");
            if (!File.Exists(f)) return (false, null);
            var text = File.ReadAllText(f);
            if (text == "null") return DateTime.UtcNow - File.GetLastWriteTimeUtc(f) < TimeSpan.FromDays(7) ? (true, null) : (false, null);
            using var doc = JsonDocument.Parse(text);
            return (true, doc.RootElement.Clone());
        }
        catch { return (false, null); }
    }

    static void WriteCache(string key, JsonElement? j)
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            File.WriteAllText(Path.Combine(CacheDir, Hash(key) + ".json"), j is { } v ? v.GetRawText() : "null");
        }
        catch { }
    }
}
