using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Riffamp.Core.Library;
using YoutubeExplode;
using YoutubeExplode.Videos.Streams;

namespace Riffamp.Core.YouTube;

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
        var h = new HttpClient(new SkipRefusedStreams(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5), UseCookies = false }))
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
            var r = await base.SendAsync(req, ct).ConfigureAwait(false);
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

    /// <summary>A small picture of the song (120 px), for lists.</summary>
    public static byte[]? ThumbBytes(string videoId)
    {
        try
        {
            var url = Thumbs.ContainsKey(videoId) ? CoverUrl(videoId, 120) : $"https://i.ytimg.com/vi/{videoId}/default.jpg";
            return Http.GetByteArrayAsync(url).GetAwaiter().GetResult();
        }
        catch { return null; }
    }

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
    public static Task<List<Track>> SearchSongs(string query, CancellationToken ct) => Search(query, "songs", ct);

    const string VideosFilter = "EgWKAQIQAWoKEAkQChAFEAMQBA%3D%3D";

    /// <summary>Search, as YouTube Music's own buttons: "all" (songs and videos), "songs" or "videos".</summary>
    public static async Task<List<Track>> Search(string query, string kind, CancellationToken ct)
    {
        var body = new Dictionary<string, object> { ["query"] = query };
        if (kind == "songs") body["params"] = Uri.UnescapeDataString(SongsFilter);
        else if (kind == "videos") body["params"] = Uri.UnescapeDataString(VideosFilter);
        using var doc = await Post("search", body, ct);
        var list = new List<Track>();
        var seen = new HashSet<string>();
        foreach (var r in Renderers(doc.RootElement))
            if (SongOf(r) is { } t && seen.Add(t.Path))
            {
                if (kind == "videos" && IdOf(t.Path) is { } vid) Types.TryAdd(vid, "MUSIC_VIDEO_TYPE_OMV");
                if (kind == "songs" && IdOf(t.Path) is { } sid) Types.TryAdd(sid, "MUSIC_VIDEO_TYPE_ATV");
                list.Add(t);
            }
        return list;
    }

    /// <summary>A request to YouTube Music's web API, signed in when Riffamp is.</summary>
    static async Task<JsonDocument> Post(string endpoint, Dictionary<string, object> body, CancellationToken ct)
    {
        body["context"] = new { client = new { clientName = "WEB_REMIX", clientVersion = ClientVersion, hl = "en", gl = "US" } };
        // a "more" part: its token goes in the address too (older lists only read it there)
        var more = body.TryGetValue("continuation", out var c) && c is string tok
            ? $"&ctoken={Uri.EscapeDataString(tok)}&continuation={Uri.EscapeDataString(tok)}&type=next" : "";
        using var req = new HttpRequestMessage(HttpMethod.Post, Api + endpoint + "?prettyPrint=false" + more)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("Origin", "https://music.youtube.com");
        req.Headers.Referrer = new Uri("https://music.youtube.com/");
        YtAccount.Sign(req);
        using var r = await Http.SendAsync(req, ct);
        YtAccount.Renew(r);
        if (r.StatusCode is System.Net.HttpStatusCode.Unauthorized && YtAccount.SignedIn)
            throw new HttpRequestException("YouTube Music no longer knows this sign-in: sign in again");
        if (!r.IsSuccessStatusCode)
        {
            // YouTube says why in error.message: kept in the error (and so in errors.log)
            string why = "";
            try
            {
                using var e = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
                if (e.RootElement.TryGetProperty("error", out var er) && er.TryGetProperty("message", out var m)) why = ": " + m.GetString();
            }
            catch { }
            throw new HttpRequestException($"YouTube Music answered {(int)r.StatusCode}{why}", null, r.StatusCode);
        }
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Every value named <paramref name="key"/> in an answer (not looking inside the ones found).</summary>
    static List<JsonElement> Walk(JsonElement e, string key)
    {
        var found = new List<JsonElement>();
        void Go(JsonElement x)
        {
            if (x.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in x.EnumerateObject())
                {
                    if (p.NameEquals(key)) found.Add(p.Value);
                    else if (p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) Go(p.Value);
                }
            }
            else if (x.ValueKind == JsonValueKind.Array)
                foreach (var i in x.EnumerateArray()) Go(i);
        }
        Go(e);
        return found;
    }

    static string Text(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty("runs", out var runs) ? string.Concat(runs.EnumerateArray().Select(r => r.TryGetProperty("text", out var t) ? t.GetString() : ""))
        : e.ValueKind == JsonValueKind.Object && e.TryGetProperty("simpleText", out var st) ? st.GetString() ?? "" : "";

    // ---------------------------------------------------------------- signed in: your music

    /// <summary>A list's own songs (a playlist page also carries suggestions underneath, which aren't in it).</summary>
    static List<JsonElement> OwnParts(JsonElement root)
    {
        var own = new[] { "musicPlaylistShelfRenderer", "musicPlaylistShelfContinuation", "appendContinuationItemsAction" }.SelectMany(k => Walk(root, k)).ToList();
        return own.Count > 0 ? own : new[] { "musicShelfRenderer", "musicShelfContinuation" }.SelectMany(k => Walk(root, k)).ToList();
    }

    static string? NextToken(IEnumerable<JsonElement> parts)
    {
        foreach (var p in parts)
        {
            foreach (var c in Walk(p, "continuationItemRenderer"))
                if (c.TryGetProperty("continuationEndpoint", out var ce) && ce.TryGetProperty("continuationCommand", out var cc) && cc.TryGetProperty("token", out var tok))
                    return tok.GetString();
            foreach (var n in Walk(p, "nextContinuationData"))
                if (n.TryGetProperty("continuation", out var tok)) return tok.GetString();
        }
        return null;
    }

    /// <summary>All songs of a page (a playlist, Liked music), following its "more" parts, up to <paramref name="max"/>.</summary>
    static async Task<List<Track>> BrowseAll(string browseId, int max, CancellationToken ct)
    {
        var playlist = browseId.StartsWith("VL") ? browseId[2..] : null;
        var list = new List<Track>();
        var seen = new HashSet<string>();
        var body = new Dictionary<string, object> { ["browseId"] = browseId };
        for (int page = 0; page < 100 && list.Count < max; page++)
        {
            using var doc = await Post("browse", body, ct);
            var parts = OwnParts(doc.RootElement);
            _browsingPlaylist = playlist;
            try
            {
                foreach (var part in parts)
                    foreach (var r in Renderers(part))
                        if (SongOf(r) is { } t && seen.Add(t.Path)) list.Add(t);
            }
            finally { _browsingPlaylist = null; }
            var next = NextToken(parts);
            if (next == null) break;
            body = new Dictionary<string, object> { ["continuation"] = next };
        }
        return list;
    }

    public static Task<List<Track>> Liked(CancellationToken ct) => BrowseAll("VLLM", 5000, ct);

    public static Task<List<Track>> Playlist(string id, CancellationToken ct) => BrowseAll("VL" + id, 5000, ct);

    /// <summary>Your playlists in YouTube Music's library: (id, name).</summary>
    public static async Task<List<(string id, string name)>> Playlists(CancellationToken ct)
    {
        var list = new List<(string, string)>();
        var body = new Dictionary<string, object> { ["browseId"] = "FEmusic_liked_playlists" };
        for (int page = 0; page < 20; page++)
        {
            using var doc = await Post("browse", body, ct);
            foreach (var r in Walk(doc.RootElement, "musicTwoRowItemRenderer"))
            {
                var id = r.TryGetProperty("navigationEndpoint", out var ne) && ne.TryGetProperty("browseEndpoint", out var be) && be.TryGetProperty("browseId", out var b) ? b.GetString() ?? "" : "";
                if (!id.StartsWith("VL") || id is "VLLM" or "VLSE") continue;
                var name = r.TryGetProperty("title", out var t) ? Text(t) : "";
                if (name.Length > 0 && !list.Any(x => x.Item1 == id[2..])) list.Add((id[2..], name));
            }
            var next = NextToken(Walk(doc.RootElement, "gridRenderer").Concat(Walk(doc.RootElement, "gridContinuation")).Concat(Walk(doc.RootElement, "appendContinuationItemsAction")));
            if (next == null) break;
            body = new Dictionary<string, object> { ["continuation"] = next };
        }
        return list;
    }

    /// <summary>Takes songs out of one of your playlists (each by its entry in it, as the website does).</summary>
    public static async Task RemoveFromPlaylist(string playlistId, IEnumerable<string> paths, CancellationToken ct)
    {
        var actions = new List<object>();
        foreach (var p in paths)
            if (IdOf(p) is { } id && SetIds.TryGetValue(playlistId + " " + id, out var setId))
                actions.Add(new { action = "ACTION_REMOVE_VIDEO", setVideoId = setId, removedVideoId = id });
        if (actions.Count == 0) throw new InvalidOperationException("these songs aren't known in that playlist: open it again (F5)");
        using var doc = await Post("browse/edit_playlist", new Dictionary<string, object> { ["playlistId"] = playlistId, ["actions"] = actions }, ct);
        CheckStatus(doc);
    }

    public static async Task AddToPlaylist(string playlistId, IEnumerable<string> paths, CancellationToken ct)
    {
        var actions = paths.Select(IdOf).Where(i => i != null)
            .Select(i => (object)new { action = "ACTION_ADD_VIDEO", addedVideoId = i, dedupeOption = "DEDUPE_OPTION_SKIP" }).ToList();
        if (actions.Count == 0) return;
        using var doc = await Post("browse/edit_playlist", new Dictionary<string, object> { ["playlistId"] = playlistId, ["actions"] = actions }, ct);
        CheckStatus(doc);
    }

    public static async Task RenamePlaylist(string playlistId, string name, CancellationToken ct)
    {
        var actions = new List<object> { new { action = "ACTION_SET_PLAYLIST_NAME", playlistName = name } };
        using var doc = await Post("browse/edit_playlist", new Dictionary<string, object> { ["playlistId"] = playlistId, ["actions"] = actions }, ct);
        CheckStatus(doc);
    }

    static void CheckStatus(JsonDocument doc)
    {
        if (doc.RootElement.TryGetProperty("status", out var st) && st.GetString() is { } s && s != "STATUS_SUCCEEDED")
            throw new InvalidOperationException("YouTube Music said " + s.Replace("STATUS_", "").ToLowerInvariant());
    }

    /// <summary>Saves songs to Liked music, or takes them out.</summary>
    public static async Task Like(IEnumerable<string> paths, bool like, CancellationToken ct)
    {
        foreach (var p in paths)
            if (IdOf(p) is { } id)
            {
                using var _ = await Post(like ? "like/like" : "like/removelike", new Dictionary<string, object> { ["target"] = new { videoId = id } }, ct);
            }
    }

    /// <summary>
    /// The artist page's subscribe button: whether you are subscribed, and the exact request its
    /// "Unsubscribe" sends (null when the page has none). Also the button's JSON, for checking.
    /// </summary>
    public static async Task<(bool? subscribed, Dictionary<string, object>? unsubscribe, string raw)> SubscribeState(string channelId, CancellationToken ct)
    {
        var (sub, _, unsub, raw) = await ButtonOf(channelId, ct);
        return (sub, unsub, raw);
    }

    // (an artist's music page and the channel you subscribe to can have different ids: the button knows the channel's)
    static async Task<(bool? subscribed, Dictionary<string, object>? subscribe, Dictionary<string, object>? unsubscribe, string raw)> ButtonOf(string channelId, CancellationToken ct)
    {
        using var doc = await Post("browse", new Dictionary<string, object> { ["browseId"] = channelId }, ct);
        var btn = Walk(doc.RootElement, "subscribeButtonRenderer").FirstOrDefault();
        if (btn.ValueKind != JsonValueKind.Object) return (null, null, null, "");
        bool? subscribed = btn.TryGetProperty("subscribed", out var b) && b.ValueKind is JsonValueKind.True or JsonValueKind.False ? b.GetBoolean() : null;
        Dictionary<string, object>? Body(string name)
        {
            var ep = Walk(btn, name).FirstOrDefault();
            if (ep.ValueKind != JsonValueKind.Object || !ep.TryGetProperty("channelIds", out var ids)) return null;
            var body = new Dictionary<string, object> { ["channelIds"] = ids.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() };
            if (ep.TryGetProperty("params", out var pa) && pa.GetString() is { Length: > 0 } ps) body["params"] = ps;
            return body;
        }
        return (subscribed, Body("subscribeEndpoint"), Body("unsubscribeEndpoint"), btn.GetRawText());
    }

    /// <summary>Subscribes to an artist (their channel) on YouTube Music, or ends it.</summary>
    public static async Task Subscribe(string channelId, bool subscribe, CancellationToken ct)
    {
        var body = new Dictionary<string, object> { ["channelIds"] = new[] { channelId } };
        // the way the artist's page does it: its button knows the request (and the channel's own id)
        try
        {
            var (now, sub, unsub, _) = await ButtonOf(channelId, ct);
            Diag?.Invoke($"{(subscribe ? "subscribe" : "unsubscribe")} {channelId}: the artist page says subscribed={now?.ToString() ?? "?"}, request {((subscribe ? sub : unsub) != null ? "found" : "not found")}");
            if (!subscribe && now == false) throw new NotSubscribedException();
            if ((subscribe ? sub : unsub) is { } found) body = found;
        }
        catch (Exception e) when (e is not NotSubscribedException && !ct.IsCancellationRequested) { Diag?.Invoke("artist page: " + e.Message); }
        using var doc = await Post(subscribe ? "subscription/subscribe" : "subscription/unsubscribe", body, ct);
        CheckStatus(doc);
        // the answer says how the subscribe button now stands: it must be the way we asked
        var states = Walk(doc.RootElement, "updateSubscribeButtonAction")
            .Select(a => a.TryGetProperty("subscribed", out var b) && b.ValueKind is JsonValueKind.True or JsonValueKind.False ? b.GetBoolean() : (bool?)null)
            .Where(b => b != null).ToList();
        Diag?.Invoke($"{(subscribe ? "subscribe" : "unsubscribe")} {channelId}: " + (states.Count > 0 ? "subscribed=" + states[0] : "answer without a button state"));
        if (states.Count > 0 && states[0] != subscribe)
            throw new InvalidOperationException(subscribe ? "YouTube Music did not take the subscription" : "YouTube Music kept the subscription");
    }

    static readonly ConcurrentDictionary<string, string> ArtistIds = new();   // song id -> its first artist's channel id

    /// <summary>A song's (first) artist: its channel id, as the song's row linked it, else the first artist a search finds.</summary>
    public static async Task<string?> ArtistIdOf(Track t, CancellationToken ct)
    {
        if (IdOf(t.Path) is { } id && ArtistIds.TryGetValue(id, out var aid)) return aid;
        var name = t.Artist.Split(", ")[0].Trim();
        return name.Length > 0 ? await FindArtist(name, ct) : null;
    }

    /// <summary>Notes on what YouTube Music answered (written to errors.log by the app), for problems seen only signed in.</summary>
    public static Action<string>? Diag;

    /// <summary>The artists you subscribed to: (channel id, name), every page of them.</summary>
    public static async Task<List<(string id, string name)>> Subscriptions(CancellationToken ct)
    {
        var list = new List<(string id, string name)>();
        var seen = new HashSet<string>();
        // the library's two artist lists: Subscriptions, and Artists (those of the songs you saved)
        foreach (var corpus in new[] { "FEmusic_library_corpus_artists", "FEmusic_library_corpus_track_artists" })
        {
        // (the web page's Subscriptions button sends these params: without them only the first few come)
        var body = corpus.Contains("track") ? new Dictionary<string, object> { ["browseId"] = corpus }
            : new Dictionary<string, object> { ["browseId"] = corpus, ["params"] = "ggMCCAU=" };
        int pages = 0;
        for (; pages < 60; pages++)
        {
            using var doc = await Post("browse", body, ct);
            if (pages == 0 && ArtistsDump != null && corpus.EndsWith("_artists") && !corpus.Contains("track")) try { File.WriteAllText(ArtistsDump, doc.RootElement.GetRawText()); } catch { }
            int before = list.Count;
            // rows (a list) or covers (a grid): each links to the artist's page
            foreach (var r in Walk(doc.RootElement, "musicResponsiveListItemRenderer").Concat(Walk(doc.RootElement, "musicTwoRowItemRenderer")))
            {
                var bid = Walk(r, "browseEndpoint").Select(b => b.TryGetProperty("browseId", out var x) ? x.GetString() : null).FirstOrDefault(x => x != null && x.StartsWith("UC"));
                if (bid == null || !seen.Add(bid)) continue;
                string name = r.TryGetProperty("flexColumns", out var cols) && cols.GetArrayLength() > 0 ? string.Concat(Runs(cols[0]).Select(x => x.text))
                    : r.TryGetProperty("title", out var t) ? Text(t) : "";
                if (name.Length > 0) list.Add((bid, name));
            }
            var next = NextToken(new[] { doc.RootElement });
            Diag?.Invoke($"{corpus}, page {pages + 1}: {list.Count - before} new, {(next != null ? "more to come" : "last page")}");
            if (next == null || list.Count == before && pages > 0) break;
            body = new Dictionary<string, object> { ["continuation"] = next };
        }
        }
        return list.OrderBy(a => a.name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>A section of YouTube Music's home page: its songs, and the playlists / albums it shows.</summary>
    public sealed record HomeShelf(string Title, List<Track> Songs, List<string> Lists);

    static readonly string[] HomeWant = { "Listen again", "Music videos for you", "Featured playlists for you", "Albums for you",
        "New releases", "Mixed for you", "Song mixes", "Trending songs for you" };

    /// <summary>The home page's sections, as Soranix's Discover shows them (the ones it wants first).</summary>
    public static async Task<List<HomeShelf>> Home(CancellationToken ct)
    {
        var shelves = new List<HomeShelf>();
        var body = new Dictionary<string, object> { ["browseId"] = "FEmusic_home" };
        for (int page = 0; page < 4; page++)
        {
            using var doc = await Post("browse", body, ct);
            foreach (var shelf in Walk(doc.RootElement, "musicCarouselShelfRenderer"))
            {
                var title = shelf.TryGetProperty("header", out var h) ? Walk(h, "title").Select(Text).FirstOrDefault(x => x.Length > 0) ?? "" : "";
                if (title.Length == 0 || shelves.Any(x => x.Title == title)) continue;
                var songs = new List<Track>();
                var lists = new List<string>();
                var seen = new HashSet<string>();
                foreach (var r in Renderers(shelf)) if (SongOf(r) is { } t && seen.Add(t.Path)) songs.Add(t);
                foreach (var r in Walk(shelf, "musicTwoRowItemRenderer"))
                {
                    if (CardSong(r) is { } t) { if (seen.Add(t.Path)) songs.Add(t); continue; }
                    if (r.TryGetProperty("navigationEndpoint", out var ne) && ne.TryGetProperty("browseEndpoint", out var be) &&
                        be.TryGetProperty("browseId", out var b) && b.GetString() is { } bid && (bid.StartsWith("VL") && bid != "VLLM" || bid.StartsWith("MPREb")))
                    {
                        if (r.TryGetProperty("title", out var tt)) _names[bid] = Text(tt);
                        lists.Add(bid);
                    }
                }
                if (songs.Count > 0 || lists.Count > 0) shelves.Add(new HomeShelf(title, songs, lists));
            }
            var next = Walk(doc.RootElement, "nextContinuationData").Select(n => n.TryGetProperty("continuation", out var c) ? c.GetString() : null).FirstOrDefault(c => c != null)
                ?? NextToken(new[] { doc.RootElement });
            if (next == null) break;
            body = new Dictionary<string, object> { ["continuation"] = next };
        }
        static bool Same(string a, string w) => string.Equals(System.Text.RegularExpressions.Regex.Replace(a, @"\s+", " ").Trim(), w, StringComparison.OrdinalIgnoreCase)
            || w.StartsWith("Trending") && a.StartsWith("Trending", StringComparison.OrdinalIgnoreCase);
        var wanted = HomeWant.Select(w => shelves.FirstOrDefault(s => Same(s.Title, w))).Where(s => s != null).Select(s => s!).Distinct().ToList();
        return wanted.Concat(shelves.Where(x => !wanted.Contains(x))).Take(10).ToList();
    }

    static readonly ConcurrentDictionary<string, string> _names = new();

    /// <summary>A home section's songs: its own, else (playlists / albums) songs from its first ones, taken in turn.</summary>
    public static async Task<List<Track>> ShelfSongs(HomeShelf shelf, CancellationToken ct)
    {
        if (shelf.Songs.Count >= 5 || shelf.Lists.Count == 0) return shelf.Songs;
        var parts = await Task.WhenAll(shelf.Lists.Take(6).Select(async id =>
        {
            try { return id.StartsWith("MPREb") ? await AlbumSongs(id, ct) : await BrowseAll(id, 25, ct); } catch { return new List<Track>(); }
        }));
        var list = new List<Track>(shelf.Songs);
        var seen = new HashSet<string>(list.Select(t => t.Path));
        for (int i = 0; i < 25; i++)
            foreach (var part in parts)
                if (i < part.Count && seen.Add(part[i].Path)) list.Add(part[i]);
        return list;
    }

    /// <summary>Songs of all the playlists given (three read at a time), each once.</summary>
    public static async Task<List<Track>> PlaylistsSongs(IEnumerable<string> ids, CancellationToken ct)
    {
        var all = ids.ToList();
        var parts = new List<Track>[all.Count];
        using var three = new SemaphoreSlim(3);
        await Task.WhenAll(all.Select(async (id, i) =>
        {
            await three.WaitAsync(ct);
            try { parts[i] = await Playlist(id, ct); } catch { parts[i] = new(); }
            finally { three.Release(); }
        }));
        var seen = new HashSet<string>();
        return parts.SelectMany(p => p).Where(t => seen.Add(t.Path)).ToList();
    }

    /// <summary>Every song of these artists (their song lists, 3 at a time), each once.</summary>
    public static async Task<List<Track>> ArtistsSongs(IEnumerable<string> ids, CancellationToken ct)
    {
        var all = ids.ToList();
        var parts = new List<Track>[all.Count];
        using var three = new SemaphoreSlim(3);
        await Task.WhenAll(all.Select(async (id, i) =>
        {
            await three.WaitAsync(ct);
            try { parts[i] = await ArtistSongs(id, ct); } catch { parts[i] = new(); }
            finally { three.Release(); }
        }));
        var seen = new HashSet<string>();
        return parts.SelectMany(p => p).Where(t => seen.Add(t.Path)).ToList();
    }

    /// <summary>Where the subscribed-artists page is saved for a look (set by the app: its own data folder).</summary>
    public static string? ArtistsDump;

    /// <summary>The first artist a search finds (their channel id), or null.</summary>
    public static async Task<string?> FindArtist(string query, CancellationToken ct)
    {
        using var doc = await Post("search", new Dictionary<string, object> { ["query"] = query }, ct);
        return Walk(doc.RootElement, "browseEndpoint")
            .Where(b => Walk(b, "pageType").Any(x => x.GetString() == "MUSIC_PAGE_TYPE_ARTIST"))
            .Select(b => b.TryGetProperty("browseId", out var x) ? x.GetString() : null).FirstOrDefault(x => x != null);
    }

    /// <summary>An artist's songs: their page lists the top few, its "Top songs" link leads to the whole list.</summary>
    public static async Task<List<Track>> ArtistSongs(string artistId, CancellationToken ct)
    {
        string? all;
        List<Track> top = new();
        using (var doc = await Post("browse", new Dictionary<string, object> { ["browseId"] = artistId }, ct))
        {
            var shelf = Walk(doc.RootElement, "musicShelfRenderer").FirstOrDefault();
            all = shelf.ValueKind == JsonValueKind.Object
                ? Walk(shelf, "browseEndpoint").Select(b => b.TryGetProperty("browseId", out var x) ? x.GetString() : null).FirstOrDefault(x => x != null && x.StartsWith("VL"))
                : null;
            if (shelf.ValueKind == JsonValueKind.Object) foreach (var r in Renderers(shelf)) if (SongOf(r) is { } t) top.Add(t);
        }
        if (all == null) return top;
        var full = await BrowseAll(all, 300, ct);
        return full.Count > 0 ? full : top;
    }

    /// <summary>An artist's albums and singles, from their page: (album id, name, year or kind).</summary>
    public static async Task<List<(string id, string name, string sub)>> ArtistAlbums(string artistId, CancellationToken ct)
    {
        var list = new List<(string, string, string)>();
        using var doc = await Post("browse", new Dictionary<string, object> { ["browseId"] = artistId }, ct);
        foreach (var r in Walk(doc.RootElement, "musicTwoRowItemRenderer"))
        {
            if (!r.TryGetProperty("navigationEndpoint", out var ne) || !ne.TryGetProperty("browseEndpoint", out var be) || !be.TryGetProperty("browseId", out var b)) continue;
            var id = b.GetString() ?? "";
            var pt = Walk(be, "pageType").Select(x => x.GetString()).FirstOrDefault() ?? "";
            if (!pt.Contains("ALBUM") || list.Any(a => a.Item1 == id)) continue;
            list.Add((id, r.TryGetProperty("title", out var t) ? Text(t) : "", r.TryGetProperty("subtitle", out var st) ? Text(st) : ""));
        }
        // oldest first (no year: last)
        static int Year(string sub) => Regex.Match(sub, @"\b(19|20)\d\d\b") is { Success: true } m ? int.Parse(m.Value) : 9999;
        return list.Select((a, i) => (a, i)).OrderBy(x => Year(x.a.Item3)).ThenBy(x => x.i).Select(x => x.a).ToList();
    }

    /// <summary>An album's songs, with its name and cover (album pages leave them out of each row).</summary>
    public static async Task<List<Track>> AlbumSongs(string albumId, CancellationToken ct)
    {
        using var doc = await Post("browse", new Dictionary<string, object> { ["browseId"] = albumId }, ct);
        var head = new[] { "musicResponsiveHeaderRenderer", "musicDetailHeaderRenderer" }.SelectMany(k => Walk(doc.RootElement, k)).FirstOrDefault();
        string album = head.ValueKind == JsonValueKind.Object && head.TryGetProperty("title", out var ht) ? Text(ht) : "";
        string artist = head.ValueKind == JsonValueKind.Object && head.TryGetProperty("straplineTextOne", out var st) ? Text(st) : "";
        string cover = head.ValueKind == JsonValueKind.Object
            ? Walk(head, "thumbnails").Select(a => a.GetArrayLength() > 0 ? a[a.GetArrayLength() - 1].GetProperty("url").GetString() : null).FirstOrDefault(x => x != null) ?? "" : "";
        var list = new List<Track>();
        foreach (var part in OwnParts(doc.RootElement))
            foreach (var r in Renderers(part))
                if (SongOf(r) is { } t)
                {
                    if (t.Album.Length == 0) t.Album = album;
                    if (t.Artist.Length == 0) t.Artist = artist;
                    if (cover.Length > 0 && IdOf(t.Path) is { } id) Thumbs.TryAdd(id, cover);
                    list.Add(t);
                }
        return list;
    }

    /// <summary>Makes a new (private) playlist in your YouTube Music library; its id.</summary>
    public static async Task<string> CreatePlaylist(string title, CancellationToken ct)
    {
        using var doc = await Post("playlist/create", new Dictionary<string, object> { ["title"] = title, ["description"] = "", ["privacyStatus"] = "PRIVATE" }, ct);
        return doc.RootElement.TryGetProperty("playlistId", out var id) ? id.GetString() ?? "" : throw new InvalidOperationException("YouTube Music did not make the playlist");
    }

    /// <summary>The signed-in account's name, as the website's account menu shows it.</summary>
    public static async Task<string> AccountName(CancellationToken ct)
    {
        using var doc = await Post("account/account_menu", new Dictionary<string, object>(), ct);
        var h = Walk(doc.RootElement, "activeAccountHeaderRenderer").FirstOrDefault();
        return h.ValueKind == JsonValueKind.Object && h.TryGetProperty("accountName", out var n) ? Text(n) : "";
    }

    /// <summary>
    /// Discover new music: the songs on YouTube Music's home page (Quick picks, mixes, new releases;
    /// picked for you when signed in), a few of its parts.
    /// </summary>
    public static async Task<List<Track>> Discover(CancellationToken ct)
    {
        var list = new List<Track>();
        var seen = new HashSet<string>();
        var mixes = new List<string>();   // the first playlist of each shelf
        var body = new Dictionary<string, object> { ["browseId"] = "FEmusic_home" };
        for (int page = 0; page < 4; page++)
        {
            using var doc = await Post("browse", body, ct);
            foreach (var shelf in Walk(doc.RootElement, "musicCarouselShelfRenderer"))
            {
                foreach (var r in Renderers(shelf))
                    if (SongOf(r) is { } t && seen.Add(t.Path)) list.Add(t);
                bool tookMix = false;
                foreach (var r in Walk(shelf, "musicTwoRowItemRenderer"))
                {
                    if (CardSong(r) is { } t) { if (seen.Add(t.Path)) list.Add(t); continue; }
                    if (!tookMix && r.TryGetProperty("navigationEndpoint", out var ne) && ne.TryGetProperty("browseEndpoint", out var be) &&
                        be.TryGetProperty("browseId", out var b) && b.GetString() is { } bid && bid.StartsWith("VL") && bid != "VLLM")
                    { mixes.Add(bid[2..]); tookMix = true; }
                }
            }
            var next = Walk(doc.RootElement, "nextContinuationData").Select(n => n.TryGetProperty("continuation", out var c) ? c.GetString() : null).FirstOrDefault(c => c != null);
            if (next == null) break;
            body = new Dictionary<string, object> { ["continuation"] = next };
        }
        // signed out, the home page shows mixes, not songs: songs from the first few, taken in turn
        if (list.Count < 20 && mixes.Count > 0)
        {
            var parts = await Task.WhenAll(mixes.Take(4).Select(async id =>
            {
                try { return await BrowseAll("VL" + id, 25, ct); } catch { return new List<Track>(); }
            }));
            for (int i = 0; i < 25; i++)
                foreach (var part in parts)
                    if (i < part.Count && seen.Add(part[i].Path)) list.Add(part[i]);
        }
        return list;
    }

    /// <summary>A song shown as a cover (title, and "Song • Artist" under it).</summary>
    static Track? CardSong(JsonElement r)
    {
        if (!r.TryGetProperty("navigationEndpoint", out var ne) || !ne.TryGetProperty("watchEndpoint", out var we) || !we.TryGetProperty("videoId", out var v)) return null;
        var id = v.GetString();
        if (id == null) return null;
        var title = r.TryGetProperty("title", out var t) ? Text(t) : "";
        var parts = (r.TryGetProperty("subtitle", out var st) ? Text(st) : "").Split(" • ").Select(x => x.Trim())
            .Where(x => x.Length > 0 && !Regex.IsMatch(x, @"^(song|video|single|ep|album)$", RegexOptions.IgnoreCase) && !Regex.IsMatch(x, @"(views?|plays?)$", RegexOptions.IgnoreCase)).ToList();
        string thumb = "";
        if (r.TryGetProperty("thumbnailRenderer", out var tr) && tr.TryGetProperty("musicThumbnailRenderer", out var mt) && mt.TryGetProperty("thumbnail", out var th) &&
            th.TryGetProperty("thumbnails", out var arr) && arr.GetArrayLength() > 0)
            thumb = arr[arr.GetArrayLength() - 1].GetProperty("url").GetString() ?? "";
        var track = Known.TryGetValue(id, out var k) ? k : new Track { Dir = "", Name = UrlOf(id), Title = title, Artist = parts.FirstOrDefault() ?? "" };
        Known.TryAdd(id, track);
        if (thumb.Length > 0) Thumbs.TryAdd(id, thumb);
        return track;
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
    static readonly ConcurrentDictionary<string, string> Types = new();        // videoId -> MUSIC_VIDEO_TYPE_...
    static readonly ConcurrentDictionary<string, string> SetIds = new();       // "playlistId videoId" -> its entry id in that playlist
    [ThreadStatic] static string? _browsingPlaylist;

    /// <summary>
    /// A video rather than a song: YouTube Music marks songs (their audio track with the album's
    /// picture) as ATV, official videos as OMV, uploads as UGC. Unknown: a song.
    /// </summary>
    public static bool IsVideo(string path) =>
        IdOf(path) is { } id && Types.TryGetValue(id, out var t) && t.Length > 0 && t != "MUSIC_VIDEO_TYPE_ATV";

    static Track? SongOf(JsonElement r)
    {
        string? id = r.TryGetProperty("playlistItemData", out var pd) && pd.TryGetProperty("videoId", out var v) ? v.GetString() : null;
        if (id != null && _browsingPlaylist != null && pd.TryGetProperty("playlistSetVideoId", out var sv) && sv.GetString() is { } setId)
            SetIds[_browsingPlaylist + " " + id] = setId;
        if (Walk(r, "musicVideoType").Select(x => x.GetString()).FirstOrDefault(x => x != null) is { } type && (id ?? "") is var vid)
            if (vid.Length > 0) Types[vid] = type;
        id ??= Walk(r, "watchEndpoint").Select(w => w.TryGetProperty("videoId", out var wv) ? wv.GetString() : null).FirstOrDefault(x => x != null);
        if (id == null || !r.TryGetProperty("flexColumns", out var cols) || cols.GetArrayLength() < 2) return null;
        var title = string.Concat(Runs(cols[0]).Select(x => x.text));
        var artists = new List<string>();
        string album = "";
        int ms = 0;
        // search rows: "Artist • Album • 3:45" in the second column; list rows: artist, album in columns of their own
        var detail = Enumerable.Range(1, cols.GetArrayLength() - 1).SelectMany(i => Runs(cols[i])).ToList();
        if (Enumerable.Range(1, cols.GetArrayLength() - 1).SelectMany(i => Walk(cols[i], "browseEndpoint"))
                .Select(b => b.TryGetProperty("browseId", out var x) ? x.GetString() : null).FirstOrDefault(x => x != null && x.StartsWith("UC")) is { } artistId)
            ArtistIds[id] = artistId;
        foreach (var (text, page) in detail)
        {
            if (page == "MUSIC_PAGE_TYPE_ARTIST" || page == "MUSIC_PAGE_TYPE_USER_CHANNEL") artists.Add(text);
            else if (page == "MUSIC_PAGE_TYPE_ALBUM") album = text;
            else if (Regex.IsMatch(text, @"^\d+(:\d\d)+$")) ms = (int)ParseTime(text).TotalMilliseconds;
        }
        // in lists the length has its own column
        if (ms == 0 && r.TryGetProperty("fixedColumns", out var fixedCols))
            foreach (var fc in fixedCols.EnumerateArray())
                if (fc.TryGetProperty("musicResponsiveListItemFixedColumnRenderer", out var fr) && fr.TryGetProperty("text", out var ft) &&
                    Regex.IsMatch(Text(ft).Trim(), @"^\d+(:\d\d)+$"))
                    ms = (int)ParseTime(Text(ft).Trim()).TotalMilliseconds;
        // rows without links: "Artist • Album • 3:45" as plain text
        if (artists.Count == 0)
        {
            var parts = string.Concat(Runs(cols[1]).Select(x => x.text)).Split(" • ").ToList();
            // mixed search results start with the kind: "Song • Artist • Album • 3:45"
            if (parts.Count > 1 && parts[0] is "Song" or "Video" or "Episode") parts.RemoveAt(0);
            if (parts.Count > 0 && !Regex.IsMatch(parts[0], @"^\d")) artists.Add(parts[0]);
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
        if (!Types.ContainsKey(id) && Walk(r, "musicVideoType").Select(x => x.GetString()).FirstOrDefault(x => x != null) is { } t1) Types[id] = t1;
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
            catch (YoutubeExplode.Exceptions.YoutubeExplodeException ex) when (attempt >= 2 && ex.Message.Contains("cipher", StringComparison.OrdinalIgnoreCase))
            {
                // YouTube changed its web player: YoutubeExplode (the part that fetches songs) needs an update
                throw new InvalidOperationException("YouTube changed its player; songs can't be fetched until Riffamp's YouTube reader (YoutubeExplode) is updated", ex);
            }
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
    /// views: Riffamp plays the sound itself and keeps the picture in step. Valid for a few hours.
    /// </summary>
    public static async Task<string> VideoUrl(string videoId, bool fresh, CancellationToken ct)
    {
        // yt-dlp first (it follows YouTube's changes), then YoutubeExplode
        try { return await YtDlp.VideoUrl(videoId, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Diag?.Invoke($"video {videoId}: yt-dlp: {ex.Message}; trying YoutubeExplode"); }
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
    /// The song's audio as a file in Riffamp's cache (AAC in MP4, about 1 MB a minute), downloaded first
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

    /// <summary>Which way fetched the last song ("yt-dlp" or "YoutubeExplode"), for the log and tests.</summary>
    public static string LastWay = "";

    static async Task<string> Download(string videoId, string file)
    {
        Directory.CreateDirectory(CacheDir);
        var part = file + ".part";
        // 1. yt-dlp (follows YouTube's changes within days)
        try
        {
            var aac = await YtDlp.Audio(videoId, CancellationToken.None);
            await File.WriteAllBytesAsync(part, aac);
            File.Move(part, file, true);
            LastWay = "yt-dlp";
            _ = Task.Run(Prune);
            return file;
        }
        catch (Exception ex) { Diag?.Invoke($"audio {videoId}: yt-dlp: {ex.Message}; trying YoutubeExplode"); }
        // 2. YoutubeExplode (inside Riffamp)
        LastWay = "YoutubeExplode";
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

/// <summary>Unsubscribing from an artist you are not subscribed to (YouTube Music lists them for your songs).</summary>
public sealed class NotSubscribedException() : InvalidOperationException("you are not subscribed to this artist on YouTube Music");
