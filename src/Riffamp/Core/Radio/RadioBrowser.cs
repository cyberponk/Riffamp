using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using Riffamp.Core.Library;

namespace Riffamp.Core.Radio;

/// <summary>A radio station, as kept in the favorites.</summary>
public sealed class RadioStation
{
    public string Uuid { get; set; } = "";
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string Favicon { get; set; } = "";
    public string Country { get; set; } = "";
    public string Meta { get; set; } = "";       // "MP3 • 128 kbps • jazz"
    public string Homepage { get; set; } = "";
}

/// <summary>
/// Online radio from Radio Browser (https://www.radio-browser.info/), as in Soranix: a free, open
/// directory of stations, no account. Stations are songs whose address is their stream; they play
/// like any internet stream. HLS-only stations are left out (Windows doesn't play them here).
/// </summary>
public static class RadioBrowser
{
    static readonly string[] Servers = { "https://de1.api.radio-browser.info", "https://at1.api.radio-browser.info", "https://nl1.api.radio-browser.info" };
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    static string? _server;

    static RadioBrowser() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("Riffamp/0.1");

    /// <summary>The stations seen, by stream address.</summary>
    static readonly ConcurrentDictionary<string, RadioStation> Known = new(StringComparer.OrdinalIgnoreCase);

    public static RadioStation? Find(string? path) => path != null && Known.TryGetValue(path, out var s) ? s : null;
    public static bool IsStation(string? path) => Find(path) != null;
    public static Track? TrackFor(string? path) => Find(path) is { } s ? TrackOf(s) : null;

    /// <summary>The favorites (kept in the settings) are known stations from the start.</summary>
    public static void Remember(IEnumerable<RadioStation> stations) { foreach (var s in stations) Known[s.Url] = s; }

    /// <summary>Its little picture (the station's icon), for the covers.</summary>
    public static byte[]? IconBytes(string path)
    {
        if (Find(path) is not { Favicon.Length: > 0 } s) return null;
        try { return Http.GetByteArrayAsync(s.Favicon).GetAwaiter().GetResult(); } catch { return null; }
    }

    static async Task<JsonDocument> Api(string path, CancellationToken ct)
    {
        Exception? last = null;
        foreach (var b in (_server != null ? new[] { _server } : Array.Empty<string>()).Concat(Servers.Where(x => x != _server)))
        {
            try
            {
                using var r = await Http.GetAsync(b + path, ct).ConfigureAwait(false);
                if (!r.IsSuccessStatusCode) throw new HttpRequestException($"Radio Browser answered {(int)r.StatusCode}");
                var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                _server = b;
                return doc;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { last = ex; }
        }
        throw last ?? new HttpRequestException("Could not reach Radio Browser");
    }

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
    static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

    static List<Track> Stations(JsonDocument doc)
    {
        var list = new List<Track>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var url = Str(e, "url_resolved") is { Length: > 0 } u ? u : Str(e, "url");
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || Int(e, "hls") == 1 || url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase)) continue;
            if (!seen.Add(url)) continue;
            var codec = Str(e, "codec");
            int kbps = Int(e, "bitrate");
            var tag = Str(e, "tags").Split(',').FirstOrDefault()?.Trim() ?? "";
            var st = new RadioStation
            {
                Uuid = Str(e, "stationuuid"), Name = Str(e, "name") is { Length: > 0 } n ? n : "Radio station", Url = url,
                Favicon = Str(e, "favicon") is var f && f.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? f : "",
                Country = ShortCountry(Str(e, "country") is { Length: > 0 } c ? c : Str(e, "countrycode")),
                Meta = string.Join(" • ", new[] { codec, kbps > 0 ? kbps + " kbps" : "", tag }.Where(x => x.Length > 0)),
                Homepage = Str(e, "homepage"),
            };
            list.Add(TrackOf(st, kbps));
        }
        return list;
    }

    /// <summary>A station as a row of the library (title: its name, artist: its country, album: its format).</summary>
    public static Track TrackOf(RadioStation st, int kbps = 0)
    {
        Known[st.Url] = st;
        return new Track { Dir = "", Name = st.Url, Title = st.Name, Artist = st.Country, Album = st.Meta.Length > 0 ? st.Meta : "Live radio", Genre = "Radio", Bitrate = kbps };
    }

    static string ShortCountry(string c) => c switch
    {
        "The United States Of America" => "USA",
        "The United Kingdom Of Great Britain And Northern Ireland" => "UK",
        "The Russian Federation" => "Russia",
        "Islamic Republic Of Iran" => "Iran",
        "The Netherlands" => "Netherlands",
        "Republic Of Korea" => "South Korea",
        _ when c.StartsWith("The ") => c[4..],
        _ => c,
    };

    const string Good = "hidebroken=true&order=votes&reverse=true";

    /// <summary>Soranix's radio sections: (id, name).</summary>
    public static readonly (string id, string name, string path)[] Shelves =
    {
        ("topvote", "Top voted", "/json/stations/topvote?hidebroken=true"),
        ("topclick", "Most played", "/json/stations/topclick?hidebroken=true"),
        ("lastclick", "Recently played", "/json/stations/lastclick?hidebroken=true"),
        ("lofi", "Lo-Fi & Chill", "/json/stations/search?tag=lofi&" + Good),
        ("jazz", "Jazz", "/json/stations/search?tag=jazz&" + Good),
        ("rock", "Rock", "/json/stations/search?tag=rock&" + Good),
        ("pop", "Pop", "/json/stations/search?tag=pop&" + Good),
        ("news", "News & Talk", "/json/stations/search?tag=news&" + Good),
    };

    public static async Task<List<Track>> Shelf(string id, CancellationToken ct)
    {
        var s = Shelves.FirstOrDefault(x => x.id == id);
        if (s.path == null) return new();
        using var doc = await Api(s.path + "&limit=100", ct).ConfigureAwait(false);
        return Stations(doc);
    }

    /// <summary>Stations by name, genre (tag) or country (a name such as "brazil", "uk", or a code such as "DE").</summary>
    public static async Task<List<Track>> Search(string q, string by, CancellationToken ct)
    {
        q = q.Trim();
        if (q.Length == 0) return new();
        string param = by == "tag" ? "tag" : "name", value = q;
        if (by == "country")
        {
            param = "countrycode";
            value = await CountryCode(q, ct).ConfigureAwait(false);
            if (value.Length == 0) return new();
        }
        using var doc = await Api($"/json/stations/search?{param}={Uri.EscapeDataString(value)}&{Good}&limit=200", ct).ConfigureAwait(false);
        return Stations(doc);
    }

    static List<(string code, string name)>? _countries;
    static readonly Dictionary<string, string> Short = new(StringComparer.OrdinalIgnoreCase)
        { ["uk"] = "GB", ["england"] = "GB", ["britain"] = "GB", ["usa"] = "US", ["america"] = "US", ["uae"] = "AE", ["holland"] = "NL", ["brasil"] = "BR" };

    static string Plain(string s)
    {
        var d = s.Normalize(System.Text.NormalizationForm.FormD);
        return new string(d.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray())
            .ToLowerInvariant().Replace("the ", "").Trim();
    }

    static async Task<string> CountryCode(string q, CancellationToken ct)
    {
        if (Short.TryGetValue(q, out var sc)) return sc;
        if (q.Length == 2) return q.ToUpperInvariant();
        if (_countries == null)
        {
            using var doc = await Api("/json/countries?order=stationcount&reverse=true", ct).ConfigureAwait(false);
            _countries = doc.RootElement.EnumerateArray()
                .Select(c => (code: Str(c, "iso_3166_1"), name: Plain(Str(c, "name")))).Where(c => c.code.Length == 2).ToList();
        }
        var want = Plain(q);
        return _countries.FirstOrDefault(c => c.name == want).code
            ?? _countries.FirstOrDefault(c => c.name.StartsWith(want)).code
            ?? _countries.FirstOrDefault(c => c.name.Contains(want)).code ?? "";
    }

    /// <summary>Tells Radio Browser the station was played (its "most played" counts); no personal data.</summary>
    public static void CountClick(string path)
    {
        if (Find(path) is not { Uuid.Length: > 0 } s) return;
        _ = Task.Run(async () => { try { using var _ = await Api("/json/url/" + Uri.EscapeDataString(s.Uuid), CancellationToken.None); } catch { } });
    }
}
