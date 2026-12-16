using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Rinamp.Core.Library;
using YoutubeExplode;
using YoutubeExplode.Videos.Streams;

namespace Rinamp.Core.YouTube;

/// <summary>
/// YouTube Music without a browser: search through YouTube Music's own web API (the calls its web
/// page makes, no sign-in), and the song's audio through YoutubeExplode. A song is a Track whose path
/// is its music.youtube.com address, so the playlist, the library's lists, lyrics and menus treat it
/// like any other song. Only the search words and the song's id are sent, to YouTube.
/// </summary>
public static class YtMusic
{
    const string Api = "https://music.youtube.com/youtubei/v1/";
    const string ClientVersion = "1.20241211.01.00";
    const string Ua = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36";
    // YouTube Music's search filters
    const string SongsFilter = "EgWKAQIIAWoKEAkQBRAKEAMQBA%3D%3D";

    static readonly HttpClient Http = MakeClient();
    static readonly YoutubeClient Yt = new(Http);
    static readonly ConcurrentDictionary<string, Track> Known = new();
    static readonly ConcurrentDictionary<string, string> Thumbs = new();

    static HttpClient MakeClient()
    {
        var h = new HttpClient(new SkipRefusedStreams(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }))
        { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(Ua);
        return h;
    }

    /// <summary>
    /// YoutubeExplode checks each stream (its size, then its last 2 bytes) before it lists them, and one
    /// refused stream fails the whole list: a refused check is answered "not found", which leaves only
    /// that stream out. Real downloads are not touched.
    /// </summary>
    sealed class SkipRefusedStreams(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public static int Skipped;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var r = await base.SendAsync(req, ct);
            if (r.StatusCode == System.Net.HttpStatusCode.Forbidden && req.RequestUri is { } u &&
                u.Host.EndsWith(".googlevideo.com", StringComparison.OrdinalIgnoreCase) && IsCheck(req.Method, u.Query))
            {
                r.Dispose();
                Interlocked.Increment(ref Skipped);
                return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { RequestMessage = req, Content = new ByteArrayContent([]) };
            }
            return r;
        }

        static bool IsCheck(HttpMethod m, string query)
        {
            if (m == HttpMethod.Head) return true;
            var rg = Regex.Match(query, @"[?&]range=(\d+)-(\d+)");
            return m == HttpMethod.Get && rg.Success && long.Parse(rg.Groups[2].Value) - long.Parse(rg.Groups[1].Value) < 4;
        }
    }

    /// <summary>Streams left out because YouTube refused them (for the debug log).</summary>
    public static int SkippedStreams => SkipRefusedStreams.Skipped;

    public static string UrlOf(string videoId) => "https://music.youtube.com/watch?v=" + videoId;

    static readonly Regex IdRe = new(@"(?:[?&]v=|youtu\.be/|/shorts/|/embed/)([A-Za-z0-9_-]{11})", RegexOptions.Compiled);

    /// <summary>The video id of a YouTube / YouTube Music address, or null for anything else.</summary>
    public static string? IdOf(string? path)
    {
        if (path == null || !path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
        if (!path.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) && !path.Contains("youtu.be", StringComparison.OrdinalIgnoreCase)) return null;
        var m = IdRe.Match(path);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static bool IsYouTube(string? path) => IdOf(path) != null;

    /// <summary>What a search told about this song (title, artist, album, length), if it came from one.</summary>
    public static Track? Find(string path) => IdOf(path) is { } id && Known.TryGetValue(id, out var t) ? t : null;

    /// <summary>The song's picture: the album cover from YouTube Music, else the video's.</summary>
    public static string CoverUrl(string videoId, int size = 544) =>
        Thumbs.TryGetValue(videoId, out var t) ? Regex.Replace(t, @"=w\d+-h\d+", $"=w{size}-h{size}")
        : $"https://i.ytimg.com/vi/{videoId}/maxresdefault.jpg";

    /// <summary>The song's picture (album cover), downloaded; null when YouTube can't be reached.</summary>
    public static byte[]? CoverBytes(string videoId)
    {
        try { return Http.GetByteArrayAsync(CoverUrl(videoId)).GetAwaiter().GetResult(); }
        catch
        {
            try { return Http.GetByteArrayAsync($"https://i.ytimg.com/vi/{videoId}/mqdefault.jpg").GetAwaiter().GetResult(); }
            catch { return null; }
        }
    }

    /// <summary>
    /// Title, artist and length of a song known only by its address (opened from a link, or from a
    /// playlist saved earlier): asked from YouTube. "Artist - Topic" channels are YouTube Music's own
    /// uploads; elsewhere a title like "Artist - Song (Official Video)" is split.
    /// </summary>
    public static async Task<Track?> Describe(string videoId, CancellationToken ct)
    {
        if (Known.TryGetValue(videoId, out var known)) return known;
        var v = await Yt.Videos.GetAsync(videoId, ct);
        string channel = v.Author.ChannelTitle, title = v.Title, artist = channel;
        if (channel.EndsWith(" - Topic", StringComparison.Ordinal)) artist = channel[..^8];
        else if (title.IndexOf(" - ", StringComparison.Ordinal) is var dash and > 0)
        {
            artist = title[..dash].Trim();
            title = title[(dash + 3)..].Trim();
        }
        title = Regex.Replace(title, @"\s*[\(\[](official|lyric|audio|video|visualizer|hd|4k|remaster)[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase).Trim();
        var t = new Track
        {
            Dir = "",
            Name = UrlOf(videoId),
            Title = title,
            Artist = artist,
            DurationMs = (int)(v.Duration?.TotalMilliseconds ?? 0),
        };
        Known[videoId] = t;
        return t;
    }

    // ---------------------------------------------------------------- search

    /// <summary>Songs on YouTube Music for these words.</summary>
    public static async Task<List<Track>> SearchSongs(string query, CancellationToken ct)
    {
        var body = new
        {
            context = new { client = new { clientName = "WEB_REMIX", clientVersion = ClientVersion, hl = "en", gl = "US" } },
            query,
            @params = Uri.UnescapeDataString(SongsFilter),
        };
        using var doc = await Post("search", body, ct);
        var list = new List<Track>();
        foreach (var r in Renderers(doc.RootElement))
            if (SongOf(r) is { } t) list.Add(t);
        return list;
    }

    static async Task<JsonDocument> Post(string endpoint, object body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, Api + endpoint + "?prettyPrint=false")
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("Origin", "https://music.youtube.com");
        req.Headers.Referrer = new Uri("https://music.youtube.com/");
        using var r = await Http.SendAsync(req, ct);
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"YouTube Music answered {(int)r.StatusCode}");
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Every list row (musicResponsiveListItemRenderer) in an answer.</summary>
    static IEnumerable<JsonElement> Renderers(JsonElement e)
    {
        var stack = new Stack<JsonElement>();
        stack.Push(e);
        while (stack.Count > 0)
        {
            var x = stack.Pop();
            if (x.ValueKind == JsonValueKind.Object)
            {
                if (x.TryGetProperty("musicResponsiveListItemRenderer", out var r)) { yield return r; continue; }
                foreach (var p in x.EnumerateObject()) if (p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) stack.Push(p.Value);
            }
            else if (x.ValueKind == JsonValueKind.Array)
                for (int i = x.GetArrayLength() - 1; i >= 0; i--) stack.Push(x[i]);
        }
    }

    /// <summary>A song row: title in the first column; artists · album · length in the second.</summary>
    static Track? SongOf(JsonElement r)
    {
        string? id = r.TryGetProperty("playlistItemData", out var pd) && pd.TryGetProperty("videoId", out var v) ? v.GetString() : null;
        if (id == null || !r.TryGetProperty("flexColumns", out var cols) || cols.GetArrayLength() < 2) return null;
        var title = string.Concat(Runs(cols[0]).Select(x => x.text));
        var artists = new List<string>();
        string album = "";
        int ms = 0;
        foreach (var (text, page) in Runs(cols[1]))
        {
            if (page == "MUSIC_PAGE_TYPE_ARTIST" || page == "MUSIC_PAGE_TYPE_USER_CHANNEL") artists.Add(text);
            else if (page == "MUSIC_PAGE_TYPE_ALBUM") album = text;
            else if (Regex.IsMatch(text, @"^\d+(:\d\d)+$")) ms = (int)ParseTime(text).TotalMilliseconds;
        }
        // rows without links: "Artist • Album • 3:45" as plain text
        if (artists.Count == 0)
        {
            var parts = string.Concat(Runs(cols[1]).Select(x => x.text)).Split(" • ");
            if (parts.Length > 0 && !Regex.IsMatch(parts[0], @"^\d")) artists.Add(parts[0]);
        }
        string thumb = "";
        if (r.TryGetProperty("thumbnail", out var th) && th.TryGetProperty("musicThumbnailRenderer", out var mt) &&
            mt.TryGetProperty("thumbnail", out var t2) && t2.TryGetProperty("thumbnails", out var arr) && arr.GetArrayLength() > 0)
            thumb = arr[arr.GetArrayLength() - 1].GetProperty("url").GetString() ?? "";
        var track = new Track
        {
            Dir = "",
            Name = UrlOf(id),
            Title = title,
            Artist = string.Join(", ", artists),
            Album = album,
            DurationMs = ms,
        };
        Known[id] = track;
        if (thumb.Length > 0) Thumbs[id] = thumb;
        return track;
    }

    static IEnumerable<(string text, string? page)> Runs(JsonElement col)
    {
        if (!col.TryGetProperty("musicResponsiveListItemFlexColumnRenderer", out var c) || !c.TryGetProperty("text", out var t) || !t.TryGetProperty("runs", out var runs)) yield break;
        foreach (var run in runs.EnumerateArray())
        {
            var text = run.TryGetProperty("text", out var tx) ? tx.GetString() ?? "" : "";
            string? page = null;
            if (run.TryGetProperty("navigationEndpoint", out var ne) && ne.TryGetProperty("browseEndpoint", out var be) &&
                be.TryGetProperty("browseEndpointContextSupportedConfigs", out var cfg) && cfg.TryGetProperty("browseEndpointContextMusicConfig", out var mc) &&
                mc.TryGetProperty("pageType", out var pt))
                page = pt.GetString();
            yield return (text, page);
        }
    }

    static TimeSpan ParseTime(string s)
    {
        double sec = 0;
        foreach (var p in s.Split(':')) sec = sec * 60 + int.Parse(p);
        return TimeSpan.FromSeconds(sec);
    }

    // ---------------------------------------------------------------- playing

    static readonly ConcurrentDictionary<string, (Task<StreamManifest> task, DateTime until)> Manifests = new();

    /// <summary>
    /// The song's list of streams, asked once and shared by the sound and the video views (YouTube
    /// refuses some requests when several come at once); asked again after a few hours or when an
    /// address was refused.
    /// </summary>
    static Task<StreamManifest> Manifest(string videoId, bool fresh)
    {
        lock (Manifests)
        {
            if (!fresh && Manifests.TryGetValue(videoId, out var m) && m.until > DateTime.UtcNow && !m.task.IsFaulted) return m.task;
            var task = FetchManifest(videoId);
            Manifests[videoId] = (task, DateTime.UtcNow.AddHours(4));
            return task;
        }
    }

    static async Task<StreamManifest> FetchManifest(string videoId)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return await Yt.Videos.Streams.GetManifestAsync(videoId); }
            catch (Exception ex) when (attempt < 4 && ex is HttpRequestException or YoutubeExplode.Exceptions.YoutubeExplodeException
                                       && ex is not YoutubeExplode.Exceptions.VideoUnavailableException)
            {
                // YouTube now and then refuses a request or sends a page YoutubeExplode can't read: ask again
                await Task.Delay(400 * attempt);
            }
        }
    }

    /// <summary>
    /// An address of the song's picture without sound (H.264 in MP4, at most 720p), for the video
    /// views: Rinamp plays the sound itself and keeps the picture in step. Valid for a few hours.
    /// </summary>
    public static async Task<string> VideoUrl(string videoId, bool fresh, CancellationToken ct)
    {
        var manifest = await Manifest(videoId, fresh).WaitAsync(ct);
        var only = manifest.GetVideoOnlyStreams().Where(s => s.Container == Container.Mp4 && s.VideoCodec.StartsWith("avc1"))
            .OrderBy(s => s.VideoQuality.MaxHeight > 720 ? 1 : 0).ThenByDescending(s => s.VideoQuality.MaxHeight).ThenByDescending(s => s.Bitrate.BitsPerSecond);
        string url = only.FirstOrDefault()?.Url
            ?? manifest.GetMuxedStreams().OrderByDescending(s => s.VideoQuality.MaxHeight).FirstOrDefault()?.Url
            ?? throw new InvalidOperationException("YouTube has no video for this song");
        return url;
    }

    public static string CacheDir => Path.Combine(AppPaths.DataDir, "Cache", "YouTube");
    const long CacheMax = 500L << 20;
    static readonly ConcurrentDictionary<string, Task<string>> Fetching = new();

    /// <summary>
    /// The song's audio as a file in Rinamp's cache (AAC in MP4, about 1 MB a minute), downloaded first
    /// if needed: YouTube's address can't be played as it streams, but a whole song downloads in well
    /// under a second. The cache keeps the newest 500 MB.
    /// Saved as plain AAC (see <see cref="Fmp4"/>).
    /// </summary>
    public static string CachedFile(string videoId) => Path.Combine(CacheDir, videoId + ".aac");

    public static Task<string> AudioFile(string videoId, CancellationToken ct)
    {
        var file = CachedFile(videoId);
        if (File.Exists(file))
        {
            try { File.SetLastAccessTimeUtc(file, DateTime.UtcNow); } catch { }
            return Task.FromResult(file);
        }
        return Fetching.GetOrAdd(videoId, _ => Download(videoId, file).ContinueWith(t => { Fetching.TryRemove(videoId, out var _); return t; }).Unwrap());
    }

    static async Task<string> Download(string videoId, string file)
    {
        Directory.CreateDirectory(CacheDir);
        var part = file + ".part";
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                var manifest = await Manifest(videoId, fresh: attempt > 1);
                var pick = manifest.GetAudioOnlyStreams().Where(a => a.Container == Container.Mp4).OrderByDescending(a => a.Bitrate.BitsPerSecond).FirstOrDefault()
                    ?? throw new InvalidOperationException("YouTube gave no audio this player can play for this song");
                using var ms = new MemoryStream((int)Math.Min(pick.Size.Bytes + 1024, 256L << 20));
                await Yt.Videos.Streams.CopyToAsync(pick, ms);
                var aac = Fmp4.ToAdts(ms.GetBuffer().AsSpan(0, (int)ms.Length));
                await File.WriteAllBytesAsync(part, aac);
                File.Move(part, file, true);
                break;
            }
            catch (HttpRequestException ex) when (attempt < 3 && ex.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                await Task.Delay(300 * attempt);   // YouTube now and then refuses an address it just gave: ask again
            }
        }
        _ = Task.Run(Prune);
        return file;
    }

    static void Prune()
    {
        try
        {
            var files = new DirectoryInfo(CacheDir).GetFiles("*.aac").OrderByDescending(f => f.LastAccessTimeUtc).ToList();
            long total = 0;
            foreach (var f in files)
                if ((total += f.Length) > CacheMax) f.Delete();
        }
        catch { }
    }
}
