using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Rinamp.Core;
using Rinamp.Core.Audio;
using Rinamp.Core.YouTube;

namespace Rinamp.UI;

/// <summary>
/// The playing YouTube song's video, without sound: Rinamp plays the sound and this keeps the picture
/// in step with it. Uses Windows' Edge WebView2 engine, started when the view is shown and closed when
/// it is hidden, so it costs nothing while no video is on screen. Plays the video stream itself in a
/// plain &lt;video&gt;, not YouTube's player: no ads, no YouTube page.
/// </summary>
public sealed class VideoView : Panel
{
    readonly App _app;
    WebView2? _web;
    bool _ready, _starting;
    string? _id;            // the video shown
    int _seq, _retries;
    readonly System.Windows.Forms.Timer _sync;

    static Task<CoreWebView2Environment>? _env;

    public VideoView(App app)
    {
        _app = app;
        BackColor = Color.Black;
        _sync = new System.Windows.Forms.Timer { Interval = 400 };
        _sync.Tick += (_, _) => Sync();
    }

    /// <summary>Double-click on the video (or Esc pressed in it).</summary>
    public event Action? DoubleClicked, EscapePressed;

    protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); DoubleClicked?.Invoke(); }

    /// <summary>A note drawn when there is no video (not a YouTube song, or no WebView2).</summary>
    public string Note { get; private set; } = "";

    /// <summary>Shows the playing song's video when it has one; starts the engine the first time.</summary>
    public void Follow()
    {
        var path = _app.Pl.CurrentItem?.Path;
        var id = YtMusic.IdOf(path);
        if (id == null)
        {
            SetNote(path == null ? "Play a song to see its video." : "Videos show for YouTube Music songs.");
            if (_web != null && _id != null) { _id = null; _ = Script("unload()"); }
            return;
        }
        if (id == _id) return;
        _id = id;
        _retries = 0;
        SetNote("");
        if (_web == null) Start(); else if (_ready) Load(id, false);
    }

    void SetNote(string text)
    {
        if (Note == text) return;
        Note = text;
        if (_web != null) _web.Visible = text.Length == 0;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Note.Length == 0) return;
        using var f = new Font("Segoe UI", 9f * DeviceDpi / 96f);
        TextRenderer.DrawText(e.Graphics, Note, f, ClientRectangle, Color.FromArgb(0x9a, 0xa0, 0xc4),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }

    async void Start()
    {
        if (_starting) return;
        _starting = true;
        try
        {
            _env ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.DataDir, "WebView2"),
                new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required --renderer-process-limit=1 --disable-background-networking --disable-component-update --disable-extensions --disable-sync --disable-features=Translate,msSmartScreenProtection,msEdgeShoppingAssistant,SpareRendererForSitePerProcess"));
            var env = await _env;
            if (IsDisposed) return;
            _web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black, Visible = Note.Length == 0 };
            Controls.Add(_web);
            await _web.EnsureCoreWebView2Async(env);
            if (IsDisposed || _web == null) return;
            var core = _web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.WebMessageReceived += (_, e) => OnMessage(e.TryGetWebMessageAsString());
            var done = new TaskCompletionSource();
            core.NavigationCompleted += (_, _) => done.TrySetResult();
            core.NavigateToString(Page);
            await done.Task;
            _ready = true;
            _sync.Start();
            if (_id != null) Load(_id, false);
        }
        catch (Exception ex)
        {
            App.LogError("video: " + ex);
            _web?.Dispose(); _web = null;
            SetNote(ex is WebView2RuntimeNotFoundException
                ? "Videos need Microsoft Edge WebView2, which is part of Windows 11 (get it from microsoft.com/edge/webview2)."
                : "The video could not start: " + ex.Message);
        }
        finally { _starting = false; }
    }

    async void Load(string id, bool fresh)
    {
        int seq = ++_seq;
        try
        {
            var url = await YtMusic.VideoUrl(id, fresh, CancellationToken.None);
            if (seq != _seq || _id != id || _web == null) return;
            var (pos, playing) = Now();
            await Script($"load({System.Text.Json.JsonSerializer.Serialize(url)}, {pos.ToString(System.Globalization.CultureInfo.InvariantCulture)}, {(playing ? "true" : "false")})");
        }
        catch (Exception ex)
        {
            if (seq != _seq) return;
            App.LogError($"video {id}: {ex.Message}");
            if (_retries++ < 2 && ex is not YoutubeExplode.Exceptions.VideoUnavailableException)
            {
                await Task.Delay(2000);
                if (seq == _seq && _id == id) Load(id, true);
                return;
            }
            SetNote("No video for this song: " + ex.Message);
        }
    }

    void OnMessage(string? msg)
    {
        if (msg == "dbl") { DoubleClicked?.Invoke(); return; }
        if (msg == "esc") { EscapePressed?.Invoke(); return; }
        // YouTube now and then refuses an address it just gave: ask for a new one, twice at most
        if (msg == "error" && _id != null && _retries++ < 2) Load(_id, true);
        else if (msg == "error") SetNote("YouTube did not send this video.");
    }

    (double pos, bool playing) Now() => (_app.Engine.Position.TotalSeconds, _app.Engine.State == PlayState.Playing);

    void Sync()
    {
        if (!_ready || _id == null || !Visible) return;
        var (pos, playing) = Now();
        _ = Script($"sync({pos.ToString(System.Globalization.CultureInfo.InvariantCulture)}, {(playing ? "true" : "false")})");
    }

    async Task Script(string js)
    {
        try { if (_web?.CoreWebView2 != null) await _web.CoreWebView2.ExecuteScriptAsync(js); }
        catch { }
    }

    /// <summary>Closes the engine (its processes end with it); the next Follow starts it again.</summary>
    public void Stop()
    {
        _sync.Stop();
        _seq++;
        _ready = false;
        _id = null;
        if (_web != null) { Controls.Remove(_web); _web.Dispose(); _web = null; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Stop(); _sync.Dispose(); }
        base.Dispose(disposing);
    }

    const string Page = """
        <!doctype html><html><head><meta charset="utf-8"><style>
        html,body{margin:0;height:100%;background:#000;overflow:hidden}
        video{width:100%;height:100%;object-fit:contain;background:#000}
        </style></head><body><video id="v" muted playsinline preload="auto"></video><script>
        const v = document.getElementById('v');
        let want = 0, playing = false;
        function load(url, t, p) { want = t; playing = p; v.src = url; v.load(); }
        function unload() { v.removeAttribute('src'); v.load(); }
        v.addEventListener('loadedmetadata', () => { v.currentTime = want; if (playing) v.play().catch(() => {}); });
        document.addEventListener('dblclick', () => chrome.webview.postMessage('dbl'));
        document.addEventListener('keydown', e => { if (e.key === 'Escape') chrome.webview.postMessage('esc'); });
        v.addEventListener('error', () => { if (v.getAttribute('src')) chrome.webview.postMessage('error'); });
        function sync(t, p) {
          want = t; playing = p;
          if (v.readyState < 1) return;
          const d = t - v.currentTime;
          if (Math.abs(d) > 0.4) { v.currentTime = t; v.playbackRate = 1; }
          else v.playbackRate = p ? 1 + Math.max(-0.1, Math.min(0.1, d * 0.5)) : 1;   // small drift: catch up gently
          if (p && v.paused) v.play().catch(() => {});
          if (!p && !v.paused) v.pause();
        }
        </script></body></html>
        """;
}
