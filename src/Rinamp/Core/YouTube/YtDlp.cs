using System.Diagnostics;
using System.Net.Http;

namespace Rinamp.Core.YouTube;

/// <summary>
/// yt-dlp (https://github.com/yt-dlp/yt-dlp, Unlicense): the first way Rinamp fetches a YouTube Music
/// song, because it follows YouTube's changes within days. It isn't in Rinamp's package: the first
/// YouTube song downloads it (about 23 MB) into Rinamp's data folder (Tools\yt-dlp.exe), and it
/// updates itself every few days. It runs only while a song is fetched, with no window.
/// If it can't be got or fails, YoutubeExplode (inside Rinamp) is tried next.
/// </summary>
public static class YtDlp
{
    const string DownloadUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    static readonly TimeSpan UpdateEvery = TimeSpan.FromDays(3);
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly HttpClient Http = MakeClient();

    public static string Dir => Path.Combine(AppPaths.DataDir, "Tools");
    public static string Exe => Path.Combine(Dir, "yt-dlp.exe");
    static string Stamp => Path.Combine(Dir, "yt-dlp.checked");

    /// <summary>Shown while it is being got the first time.</summary>
    public static bool Getting { get; private set; }

    static HttpClient MakeClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Rinamp/0.1");
        return h;
    }

    /// <summary>yt-dlp's path, downloaded first if needed; updated now and then (in the background).</summary>
    public static async Task<string> Ensure(CancellationToken ct)
    {
        if (!File.Exists(Exe))
        {
            await Gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (!File.Exists(Exe))
                {
                    Getting = true;
                    Directory.CreateDirectory(Dir);
                    var part = Exe + ".part";
                    using (var r = await Http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                    {
                        r.EnsureSuccessStatusCode();
                        await using var f = File.Create(part);
                        await r.Content.CopyToAsync(f, ct).ConfigureAwait(false);
                    }
                    if (new FileInfo(part).Length < 1_000_000) throw new IOException("yt-dlp came incomplete");
                    File.Move(part, Exe, true);
                    File.WriteAllText(Stamp, DateTime.UtcNow.ToString("o"));
                }
            }
            finally { Getting = false; Gate.Release(); }
        }
        else if (DateTime.UtcNow - LastChecked() > UpdateEvery) _ = Task.Run(Update);
        return Exe;
    }

    static DateTime LastChecked()
    {
        try { return File.GetLastWriteTimeUtc(Stamp); } catch { return DateTime.MinValue; }
    }

    static int _updating;

    /// <summary>yt-dlp's own update (-U), between fetches.</summary>
    static async Task Update()
    {
        if (Interlocked.Exchange(ref _updating, 1) == 1) return;
        try
        {
            File.WriteAllText(Stamp, DateTime.UtcNow.ToString("o"));
            await Gate.WaitAsync().ConfigureAwait(false);
            try { await Run(new[] { "-U" }, TimeSpan.FromMinutes(3), CancellationToken.None).ConfigureAwait(false); }
            finally { Gate.Release(); }
        }
        catch (Exception ex) { YtMusic.Diag?.Invoke("yt-dlp update: " + ex.Message); }
        finally { _updating = 0; }
    }

    /// <summary>
    /// The song's audio as plain AAC (ADTS) bytes. Its audio-only HLS streams come first (they need no
    /// JavaScript to unlock), then the usual M4A one.
    /// </summary>
    public static async Task<byte[]> Audio(string videoId, CancellationToken ct)
    {
        await Ensure(ct).ConfigureAwait(false);
        var tmp = Path.Combine(Path.GetTempPath(), "rinamp-ytdlp-" + videoId + "-" + Environment.ProcessId);
        Directory.CreateDirectory(tmp);
        try
        {
            await Gate.WaitAsync(ct).ConfigureAwait(false);   // (not while it updates itself)
            Gate.Release();
            var (code, err) = await Run(new[]
            {
                "-f", "234/233/140/bestaudio[ext=m4a]", "--no-playlist", "--no-part", "--no-progress", "--no-warnings",
                "--ignore-config", "--no-cache-dir", "--no-mtime", "-q", "-o", Path.Combine(tmp, "a.%(ext)s"),
                "https://music.youtube.com/watch?v=" + videoId,
            }, TimeSpan.FromSeconds(90), ct).ConfigureAwait(false);
            var file = Directory.EnumerateFiles(tmp).FirstOrDefault(f => new FileInfo(f).Length > 0);
            if (code != 0 || file == null) throw new InvalidOperationException("yt-dlp: " + LastLine(err, code));
            return ToAdts(await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false));
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    /// <summary>An address of the song's picture (H.264 in MP4, at most 720p), for the video views.</summary>
    public static async Task<string> VideoUrl(string videoId, CancellationToken ct)
    {
        await Ensure(ct).ConfigureAwait(false);
        var (code, outp, err) = await RunOut(new[]
        {
            "-g", "-f", "bestvideo[ext=mp4][vcodec^=avc1][height<=720][protocol=https]/best[ext=mp4][protocol=https]",
            "--no-playlist", "--no-warnings", "--ignore-config", "--no-cache-dir",
            "https://music.youtube.com/watch?v=" + videoId,
        }, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
        var url = outp.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(l => l.StartsWith("http"));
        if (code != 0 || url == null) throw new InvalidOperationException("yt-dlp: " + LastLine(err, code));
        return url;
    }

    static string LastLine(string err, int code) =>
        err.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault(l => l.StartsWith("ERROR")) is { } e
            ? e.Replace("ERROR: ", "") : $"failed (exit {code})";

    /// <summary>Plain AAC: HLS audio is ADTS with an ID3 timestamp before each piece (taken out); M4A is unpacked.</summary>
    static byte[] ToAdts(byte[] d)
    {
        bool adts = d.Length > 2 && (d[0] == 'I' && d[1] == 'D' && d[2] == '3' || d[0] == 0xFF && (d[1] & 0xF0) == 0xF0);
        if (!adts) return Fmp4.ToAdts(d);
        var o = new MemoryStream(d.Length);
        int i = 0;
        while (i + 7 <= d.Length)
        {
            if (d[i] == 'I' && d[i + 1] == 'D' && d[i + 2] == '3' && i + 10 <= d.Length)
            {
                int size = (d[i + 6] & 0x7F) << 21 | (d[i + 7] & 0x7F) << 14 | (d[i + 8] & 0x7F) << 7 | d[i + 9] & 0x7F;
                i += 10 + size + ((d[i + 5] & 0x10) != 0 ? 10 : 0);
                continue;
            }
            if (d[i] == 0xFF && (d[i + 1] & 0xF6) == 0xF0)
            {
                int len = (d[i + 3] & 0x03) << 11 | d[i + 4] << 3 | d[i + 5] >> 5;
                if (len >= 7 && i + len <= d.Length) { o.Write(d, i, len); i += len; continue; }
            }
            i++;   // (not a frame: look further)
        }
        if (o.Length == 0) throw new InvalidDataException("yt-dlp gave no audio");
        return o.ToArray();
    }

    static async Task<(int code, string err)> Run(string[] args, TimeSpan timeout, CancellationToken ct)
    {
        var (code, _, err) = await RunOut(args, timeout, ct).ConfigureAwait(false);
        return (code, err);
    }

    static async Task<(int code, string outp, string err)> RunOut(string[] args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
            WorkingDirectory = Dir,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("yt-dlp did not start");
        var outTask = p.StandardOutput.ReadToEndAsync(ct);
        var errTask = p.StandardError.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try { await p.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            throw new TimeoutException("yt-dlp took too long");
        }
        return (p.ExitCode, await outTask.ConfigureAwait(false), await errTask.ConfigureAwait(false));
    }
}
