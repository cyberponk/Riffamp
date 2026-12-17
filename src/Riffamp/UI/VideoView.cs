using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Riffamp.Core;
using Riffamp.Core.Audio;
using Riffamp.Core.YouTube;

namespace Riffamp.UI;

/// <summary>
/// The playing YouTube song's video, without sound: Riffamp plays the sound and this keeps the picture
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
    bool _framed;           // a picture came: until then the placeholder shows, not a black box
    readonly System.Windows.Forms.Timer _sync;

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
        PlaceWeb();
        Invalidate();
    }

    Image? _placeholder;

    /// <summary>Shown until the video's first picture (the song's cover, so turning the video on doesn't flash).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Image? Placeholder { get => _placeholder; set { if (_placeholder == value) return; _placeholder = value; if (!_framed) Invalidate(); } }

    bool WebShown => Note.Length == 0 && _framed;

    /// <summary>
    /// The engine's window fills the view once a picture came; until then (or with a note) it waits just
    /// outside it, still "visible": a WebView2 that was never shown hangs when it is closed.
    /// </summary>
    void PlaceWeb()
    {
        if (_web == null) return;
        _web.Bounds = WebShown ? ClientRectangle : new Rectangle(Width + 10, 0, Math.Max(1, Width), Math.Max(1, Height));
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (_placeholder is { } img && Note.Length == 0 && !_framed)
        {
            e.Graphics.Clear(Color.Black);
            double k = Math.Min(Width / (double)img.Width, Height / (double)img.Height);
            int w = (int)(img.Width * k), h = (int)(img.Height * k);
            e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(img, (Width - w) / 2, (Height - h) / 2, w, h);
        }
        else base.OnPaintBackground(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Note.Length == 0) return;
        using var f = new Font("Segoe UI", 9f * DeviceDpi / 96f);
        TextRenderer.DrawText(e.Graphics, Note, f, ClientRectangle, Color.FromArgb(0x9a, 0xa0, 0xc4),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceWeb(); Invalidate(); }

    async void Start()
    {
        if (_starting) return;
        _starting = true;
        try
        {
            var env = await WebEnv.Get();
            if (IsDisposed) return;
            _web = new WebView2 { DefaultBackgroundColor = Color.Black };
            PlaceWeb();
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
            WebEnv.Reset();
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
        if (msg == "frame")
        {
            if (!_framed) { _framed = true; PlaceWeb(); Invalidate(); }
            return;
        }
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
        _framed = false;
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
        v.addEventListener('seeked', () => chrome.webview.postMessage('frame'), { once: true });
        v.addEventListener('playing', () => chrome.webview.postMessage('frame'));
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
