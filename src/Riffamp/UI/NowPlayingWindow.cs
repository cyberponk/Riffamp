using Riffamp.Core;
using Riffamp.Core.Audio;
using Riffamp.Core.Library;

using Riffamp.Core.YouTube;

namespace Riffamp.UI;

/// <summary>
/// Now Playing, as Soranix's: the cover art, the song and its lyrics. Timed lyrics follow the song
/// (the line being sung is lit and kept in the middle; click a line to go there); Earlier / Later
/// shift them, Search picks other lyrics. Cover art and Lyrics can each be switched off. The frame is
/// the skin's (gen.bmp); the window is resized with its grip.
/// </summary>
public sealed class NowPlayingWindow : SkinForm
{
    const int FrameL = 11, FrameR = 8, FrameT = 20, FrameB = 14;
    public const int MinW = 220, MinH = 200;
    protected override Size MinLogicalSize => new(MinW, MinH);
    const string TitleText = "NOW PLAYING";

    static readonly Color Green = C("#00f800"), LineNow = Color.White, LineNext = C("#2fae2f"), LineOther = C("#1f8a1f"), LinePast = C("#0f5a0f");
    static readonly Color SubText = C("#9aa0c4"), Dim = C("#7a7e9c"), LedOff = C("#2a4a2a"), LedOn = C("#33ff33");
    static Color C(string hex) => ColorTranslator.FromHtml(hex);

    // what is shown
    string? _key;                 // path of the song shown
    Track? _track;
    Bitmap? _cover;
    LyricsResult? _lyrics;
    string _lyricsMsg = "Play a song and its lyrics show up here.";
    CancellationTokenSource? _cts;

    // lyrics scrolling: smooth follow of the current line; the wheel takes over for a few seconds
    double _scroll, _scrollTarget;
    DateTime _manualUntil;
    int _cur = -1;
    readonly List<(int index, Rectangle r)> _lineRects = new();
    int _plainHeight;

    readonly System.Windows.Forms.Timer _timer;
    string? _pressed, _flash;
    DateTime _flashUntil;
    bool _closePressed;
    Font? _font, _bold, _now, _title, _small, _smallBold, _titleBar, _mono;
    int _fontScale;

    int _iconsX;   // where the icon buttons start (the SYNCED tag goes left of them)
    string? _hoverBtn;
    ToolTip? _tip;
    Rectangle _content, _tabs, _art, _info, _lyr, _foot, _src, _offRect;
    readonly List<(Rectangle r, string id, string text)> _buttons = new();

    public NowPlayingWindow(App app) : base(app)
    {
        Text = "Riffamp Now Playing";
        SetLogicalSize(Math.Max(MinW, app.S.NpW), Math.Max(MinH, app.S.NpH));
        _timer = new System.Windows.Forms.Timer { Interval = 100 };
        _timer.Tick += (_, _) => Tick();
        VisibleChanged += (_, _) =>
        {
            if (Visible) { _key = null; Tick(); _timer.Start(); }
            else { _timer.Stop(); _cts?.Cancel(); }
            UpdateVideo();
        };
    }

    // ---------------------------------------------------------------- the song

    void Tick()
    {
        var item = App.Pl.CurrentItem;
        if (item?.Path != _key) LoadSong(item);
        if (_lyrics is { Synced: true } && App.S.NpLyrics)
        {
            int t = (int)App.Engine.Position.TotalMilliseconds - App.S.LyricsOffsetMs;
            int cur = _lyrics.Lines.FindLastIndex(l => l.Ms <= t);
            if (cur != _cur) { _cur = cur; Invalidate(); }
            if (Math.Abs(_scroll - _scrollTarget) > 0.5) { _scroll += (_scrollTarget - _scroll) * 0.25; Invalidate(_lyr); }
        }
        if (_flash != null && DateTime.UtcNow > _flashUntil) { _flash = null; Invalidate(); }
        UpdateVideo();
        // quick while lyrics move, slow otherwise (only to notice the next song)
        _timer.Interval = _lyrics is { Synced: true } && App.Engine.State == PlayState.Playing ? 50 : 250;
    }

    /// <summary>Looks again for the playing song's cover and lyrics (after its title became known).</summary>
    public void Reload() => LoadSong(App.Pl.CurrentItem);

    void LoadSong(PlaylistItem? item)
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _key = item?.Path;
        if (_video != null) _video.Placeholder = null;
        _cover?.Dispose(); _cover = null;
        _lyrics = null; _cur = -1; _scroll = _scrollTarget = 0;
        _track = item == null ? null : App.Library.Find(item.Path) ?? Core.YouTube.YtMusic.Find(item.Path) ?? Core.Radio.RadioBrowser.TrackFor(item.Path) ?? Track.FromItem(item);
        if (LW > 0) DoLayout();   // the YouTube buttons come and go
        _lyricsMsg = item == null ? "Play a song and its lyrics show up here." : "Looking for lyrics...";
        Invalidate();
        if (item == null) return;
        var t = _track!;
        string path = item.Path;
        _ = Task.Run(() => CoverArt.Load(path)).ContinueWith(task =>
        {
            if (ct.IsCancellationRequested || IsDisposed) { task.Result?.Dispose(); return; }
            BeginInvoke(() => { if (_key == path) { _cover = task.Result; if (_video != null) _video.Placeholder = _cover; Invalidate(); } else task.Result?.Dispose(); });
        }, TaskScheduler.Default);
        FindLyrics(t, path, ct);
    }

    /// <summary>For --render: the current song's cover and lyrics, waited for, shown as at <paramref name="atMs"/>.</summary>
    public void LoadForRender(int atMs)
    {
        var item = App.Pl.CurrentItem;
        _key = item?.Path;
        _track = item == null ? null : App.Library.Find(item.Path) ?? Core.YouTube.YtMusic.Find(item.Path) ?? Core.Radio.RadioBrowser.TrackFor(item.Path) ?? Track.FromItem(item);
        if (item == null || _track == null) return;
        var path = item.Path;
        _cover = Task.Run(() => CoverArt.Load(path)).Result;   // (not on this thread: it may wait for the internet)
        try
        {
            var t = _track;
            var task = Task.Run(() => Lyrics.Find(t, CancellationToken.None));   // (not on this thread: it is waited for)
            _lyrics = task.Wait(TimeSpan.FromSeconds(20)) ? task.Result : null;
        }
        catch (Exception e) { _lyricsMsg = "Could not reach the lyrics service.\n" + e.Message; }
        if (_lyrics == null && !_lyricsMsg.StartsWith("Could not")) _lyricsMsg = "No lyrics found for this song.\nPress Search below to look for them yourself.";
        if (_lyrics is { Synced: true } l) _cur = l.Lines.FindLastIndex(x => x.Ms <= atMs);
        DoLayout();
        // where the smooth scroll ends up
        using var bmp = new Bitmap(1, 1);
        using var g = Graphics.FromImage(bmp);
        RenderOverlay(g, S);
        _scroll = _scrollTarget;
    }

    async void FindLyrics(Track t, string path, CancellationToken ct)
    {
        try
        {
            var r = await Task.Run(() => Lyrics.Find(t, ct), ct);
            if (ct.IsCancellationRequested || _key != path) return;
            _lyrics = r;
            _lyricsMsg = r == null ? "No lyrics found for this song.\nPress Search below to look for them yourself." : "";
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            if (_key != path) return;
            _lyricsMsg = "Could not reach the lyrics service.\n" + e.Message;
        }
        Invalidate();
    }

    void SearchLyrics()
    {
        if (_track == null) return;
        var t = _track;
        var words = (t.Artist + " " + Lyrics.CleanTitle(t.Title)).Trim();
        var (id, ok) = Dialogs.SearchLyrics(this, words, q => Lyrics.Search(q, CancellationToken.None));
        if (!ok) return;
        Lyrics.Pick(t, id);
        var path = _key;
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        _lyrics = null; _cur = -1; _lyricsMsg = "Looking for lyrics...";
        Invalidate();
        if (path != null) FindLyrics(t, path, _cts.Token);
    }

    void Flash(string text)
    {
        _flash = text;
        _flashUntil = DateTime.UtcNow.AddSeconds(4);
        Invalidate();
    }

    void ShiftLyrics(int ms)
    {
        App.S.LyricsOffsetMs = Math.Clamp(App.S.LyricsOffsetMs + ms, -30000, 30000);
        Invalidate();
    }

    // ---------------------------------------------------------------- layout

    void EnsureFonts()
    {
        if (_font != null && _fontScale == S) return;
        foreach (var f in new[] { _font, _bold, _now, _title, _small, _smallBold, _titleBar, _mono }) f?.Dispose();
        _font = new Font("Arial", 14f * S, GraphicsUnit.Pixel);
        _bold = new Font("Arial", 12f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _now = new Font("Arial", 16f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _title = new Font("Arial", 15f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _small = new Font("Arial", 12f * S, GraphicsUnit.Pixel);
        _smallBold = new Font("Arial", 11f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _titleBar = new Font("Arial", 8.5f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _mono = new Font("Consolas", 11f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _fontScale = S;
    }

    VideoView? _video;

    /// <summary>
    /// The Video tab: a YouTube song's video where the cover is (the cover for other songs). The video
    /// engine runs only while it shows.
    /// </summary>
    void UpdateVideo()
    {
        bool want = App.S.NpVideo && Visible && _art.Height > 0 && YtMusic.IsYouTube(App.Pl.CurrentItem?.Path);
        if (!want)
        {
            if (_video != null) { Controls.Remove(_video); _video.Dispose(); _video = null; }
            return;
        }
        if (_video == null) { _video = new VideoView(App); Controls.Add(_video); }
        if (_video.Bounds != _art) _video.Bounds = _art;
        _video.Placeholder = _cover;
        _video.Follow();
    }

    void DoLayout()
    {
        EnsureFonts();
        int u = S, pad = 4 * u;
        _buttons.Clear();
        var c = _content = new Rectangle(FrameL * u, FrameT * u, ClientSize.Width - (FrameL + FrameR) * u, ClientSize.Height - (FrameT + FrameB) * u);
        int x = c.X + pad, y = c.Y + pad, w = c.Width - 2 * pad;
        _tabs = new Rectangle(x, y, w, 20 * u);
        int bx = x;
        foreach (var (id, text, bw) in new[] { ("cover", "Cover art", 86), ("lyrics", "Lyrics", 66), ("video", "Video", 64) })
        {
            _buttons.Add((new Rectangle(bx, y, bw * u, 20 * u), id, text));
            bx += (bw + 4) * u;
        }
        _iconsX = _tabs.Right;
        if (YtMusic.IsYouTube(_track?.Path))
        {
            // Soranix's download icon, and the YouTube one right of it, at the window's right
            int iw = 20 * u, ih = 18 * u, iy = y + (20 * u - ih) / 2;
            _buttons.Add((new Rectangle(_tabs.Right - iw, iy, iw, ih), "ytopen", "Open on YouTube Music"));
            _buttons.Add((new Rectangle(_tabs.Right - 2 * iw - 3 * u, iy, iw, ih), "ytdl", "Download as MP3"));
            _iconsX = _tabs.Right - 2 * iw - 3 * u;
        }
        y = _tabs.Bottom + pad;
        bool cover = App.S.NpCover || App.S.NpVideo, lyrics = App.S.NpLyrics;
        int footH = lyrics ? 22 * u : 0, infoH = 40 * u;
        int bottom = c.Bottom - pad - (lyrics ? footH + pad : 0);
        int free = bottom - y;
        int artH = !cover ? 0 : lyrics ? (int)(free * 0.44) - infoH / 2 : free - infoH;
        artH = Math.Max(0, artH);
        _art = new Rectangle(x, y, w, artH);
        y += artH + (artH > 0 ? pad : 0);
        _info = new Rectangle(x, y, w, infoH);

        y = _info.Bottom + pad;
        _lyr = lyrics ? new Rectangle(x, y, w, Math.Max(0, bottom - y)) : Rectangle.Empty;
        if (lyrics)
        {
            int fy = c.Bottom - pad - footH;
            _buttons.Add((new Rectangle(x, fy, 24 * u, footH), "earlier", "◀"));
            _offRect = new Rectangle(x + 26 * u, fy, 46 * u, footH);
            _buttons.Add((new Rectangle(x + 74 * u, fy, 24 * u, footH), "later", "▶"));
            _buttons.Add((new Rectangle(x + 102 * u, fy, 60 * u, footH), "search", "Search"));
            _src = new Rectangle(x + 166 * u, fy, w - 166 * u, footH);
            _foot = new Rectangle(x, fy, w, footH);
        }
        if (_video != null) UpdateVideo();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (LW > 0) DoLayout();
        Invalidate();
    }

    // ---------------------------------------------------------------- drawing

    int TitleWidthL()
    {
        EnsureFonts();
        return (int)Math.Ceiling(TextRenderer.MeasureText(TitleText, _titleBar).Width / (double)S) + 6;
    }

    bool _letterTitle;
    protected override void Render(Graphics g) => _letterTitle = DrawGenFrameTitled(g, TitleText, App.Skin.GenLetters == null ? TitleWidthL() : 0, _closePressed);

    const TextFormatFlags One = TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
    const TextFormatFlags Wrap = TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter;

    protected override void RenderOverlay(Graphics g, int s)
    {
        EnsureFonts();
        if (_tabs.IsEmpty) DoLayout();
        var gen = App.Skin.Gen;
        if (!_letterTitle) TextRenderer.DrawText(g, TitleText, _titleBar, new Rectangle(0, 0, ClientSize.Width, FrameT * s), gen.WinText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        using var black = new SolidBrush(Color.Black);

        // tabs: LED buttons, and SYNCED / TEXT on the right
        foreach (var (r, id, text) in _buttons)
        {
            if (id == "ytdl") { DrawButton(g, r, "", _pressed == id, null); IconButtons.DownloadGlyph(g, r, _pressed == id, Color.White); continue; }
            if (id == "ytopen") { DrawButton(g, r, "", _pressed == id, null); IconButtons.YouTubeGlyph(g, r, _pressed == id, _hoverBtn == id); continue; }
            bool? led = id switch { "cover" => App.S.NpCover, "lyrics" => App.S.NpLyrics, "video" => App.S.NpVideo, _ => null };
            DrawButton(g, r, text, _pressed == id, led);
        }
        string tag = _lyrics == null ? "" : _lyrics.Instrumental ? "INSTR" : _lyrics.Synced ? "SYNCED" : "TEXT";
        if (tag.Length > 0)
        {
            var sz = TextRenderer.MeasureText(tag, _mono);
            int right = _iconsX - (_iconsX < _tabs.Right ? 4 * s : 0);
            var tr = new Rectangle(right - sz.Width - 8 * s, _tabs.Y + 2 * s, sz.Width + 8 * s, _tabs.Height - 4 * s);
            int lastTab = _buttons.Where(b => b.id is "cover" or "lyrics" or "video").Max(b => b.r.Right);
            if (tr.X > lastTab + 2 * s) g.FillRectangle(black, tr); else tr = Rectangle.Empty;
            if (!tr.IsEmpty) TextRenderer.DrawText(g, tag, _mono, tr, Green, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        // cover art
        if (_art.Height > 0)
        {
            g.FillRectangle(black, _art);
            if (_cover != null)
            {
                double k = Math.Min(_art.Width / (double)_cover.Width, _art.Height / (double)_cover.Height);
                int w = (int)(_cover.Width * k), h = (int)(_cover.Height * k);
                var dst = new Rectangle(_art.X + (_art.Width - w) / 2, _art.Y + (_art.Height - h) / 2, w, h);
                var im = g.InterpolationMode; var pm = g.PixelOffsetMode;
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(_cover, dst);
                g.InterpolationMode = im; g.PixelOffsetMode = pm;
            }
            else
            {
                // no cover: Soranix's empty disc
                int d = Math.Min(_art.Width, _art.Height) * 6 / 10;
                using var disc = new SolidBrush(C("#1a1c2c"));
                g.FillEllipse(disc, _art.X + (_art.Width - d) / 2, _art.Y + (_art.Height - d) / 2, d, d);
                int h = d / 5;
                g.FillEllipse(black, _art.X + (_art.Width - h) / 2, _art.Y + (_art.Height - h) / 2, h, h);
            }
        }

        // the song
        string title = _track?.Title is { Length: > 0 } tt ? tt : _track != null ? Path.GetFileNameWithoutExtension(_track.Path) : "Nothing playing";
        string by = _track == null ? "" : string.Join(" · ", new[] { _track.Artist, _track.Album }.Where(x => x.Length > 0));
        TextRenderer.DrawText(g, title, _title, new Rectangle(_info.X, _info.Y, _info.Width, 21 * s), Color.White, One);
        TextRenderer.DrawText(g, by, _small, new Rectangle(_info.X, _info.Y + 21 * s, _info.Width, 17 * s), SubText, One);

        if (!App.S.NpLyrics) return;

        // lyrics
        g.FillRectangle(black, _lyr);
        var clip = g.Clip;
        g.SetClip(_lyr);
        _lineRects.Clear();
        var inner = new Rectangle(_lyr.X + 12 * s, _lyr.Y, _lyr.Width - 24 * s, _lyr.Height);
        if (_lyrics is { Synced: true } ly)
        {
            // the lines' heights (word-wrapped); the current one bigger
            var heights = new int[ly.Lines.Count];
            int total = 0, curTop = 0;
            for (int i = 0; i < ly.Lines.Count; i++)
            {
                var text = LineText(ly.Lines[i]);
                var f = i == _cur ? _now! : _font!;
                heights[i] = TextRenderer.MeasureText(g, text, f, new Size(inner.Width, int.MaxValue), Wrap).Height + 8 * s;
                if (i == _cur) curTop = total;
                total += heights[i];
            }
            // keep the current line in the middle (before the first one: the top)
            if (DateTime.UtcNow > _manualUntil)
                _scrollTarget = _cur < 0 ? 0 : curTop + heights[_cur] / 2.0 - _lyr.Height / 2.0;
            int y = _lyr.Y + 20 * s - (int)_scroll;
            for (int i = 0; i < ly.Lines.Count; i++)
            {
                var r = new Rectangle(inner.X, y, inner.Width, heights[i]);
                y += heights[i];
                if (r.Bottom < _lyr.Y || r.Y > _lyr.Bottom) continue;
                var col = i == _cur ? LineNow : i == _cur + 1 ? LineNext : i < _cur ? LinePast : LineOther;
                var tr = new Rectangle(r.X, r.Y + 4 * s, r.Width, r.Height - 8 * s);
                TextRenderer.DrawText(g, LineText(ly.Lines[i]), i == _cur ? _now : _font, tr, col, Wrap);
                _lineRects.Add((i, r));
            }
        }
        else if (_lyrics is { Instrumental: true })
            TextRenderer.DrawText(g, "♪ Instrumental ♪", _font, new Rectangle(inner.X, _lyr.Y + 20 * s, inner.Width, 40 * s), Dim, Wrap);
        else if (_lyrics?.Plain is { Length: > 0 } plain)
        {
            _plainHeight = TextRenderer.MeasureText(g, plain, _font, new Size(inner.Width, int.MaxValue), Wrap).Height + 40 * s;
            _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _plainHeight - _lyr.Height));
            TextRenderer.DrawText(g, plain, _font, new Rectangle(inner.X, _lyr.Y + 20 * s - (int)_scroll, inner.Width, _plainHeight), Green, Wrap);
        }
        else
            TextRenderer.DrawText(g, _lyricsMsg, _small, new Rectangle(inner.X, _lyr.Y + 20 * s, inner.Width, _lyr.Height - 20 * s), Dim, Wrap);
        g.Clip = clip;

        // foot: offset, source (or a message)
        var off = App.S.LyricsOffsetMs;
        g.FillRectangle(black, _offRect);
        TextRenderer.DrawText(g, (off >= 0 ? "" : "-") + $"{Math.Abs(off) / 1000.0:0.0}s", _mono, _offRect, Green,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        var src = _flash ?? (_lyrics != null ? "lyrics: " + _lyrics.Source : _track != null && _lyricsMsg.StartsWith("No lyrics") ? "lyrics: none found" : "");
        TextRenderer.DrawText(g, src, _small, _src, Dim, One | TextFormatFlags.Right);
    }

    static string LineText(LyricLine l) => l.Text.Length > 0 ? l.Text : "♪";

    /// <summary>Soranix's skinned buttons (flat, header colour), with the LED of the Now Playing tabs.</summary>
    void DrawButton(Graphics g, Rectangle r, string text, bool pressed, bool? led)
    {
        var c = App.Skin.Gen;
        var face = c.HeadBg;
        if (pressed) face = Color.FromArgb(Math.Min(255, face.R * 13 / 10 + 8), Math.Min(255, face.G * 13 / 10 + 8), Math.Min(255, face.B * 13 / 10 + 8));
        using (var b = new SolidBrush(face)) g.FillRectangle(b, r);
        using (var p = new Pen(c.Divider)) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
        var tr = r;
        if (led is { } on)
        {
            int d = 6 * S, lx = r.X + 6 * S, ly = r.Y + (r.Height - d) / 2;
            using (var lb = new SolidBrush(on ? LedOn : LedOff)) g.FillRectangle(lb, lx, ly, d, d);
            using (var lp = new Pen(Color.Black)) g.DrawRectangle(lp, lx, ly, d, d);
            tr = new Rectangle(lx + d + 4 * S, r.Y, r.Right - lx - d - 6 * S, r.Height);
        }
        TextRenderer.DrawText(g, text, _smallBold, tr, ButtonText(c), (led != null ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) |
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    static Color ButtonText(GenColors c)
    {
        if (Contrast(c.ButtonText, c.HeadBg) >= 3) return c.ButtonText;
        foreach (var t in new[] { c.HeadText, Color.White, Color.Black })
            if (Contrast(t, c.HeadBg) >= 4.5) return t;
        return c.HeadText;
    }

    static double Contrast(Color a, Color b)
    {
        static double Ch(int v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        static double Lum(Color c) => 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        double x = Lum(a), y = Lum(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    // ---------------------------------------------------------------- mouse

    Rectangle CloseRect => new(ClientSize.Width - 13 * S, 3 * S, 11 * S, 11 * S);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var p = e.Location;
        if (e.Button == MouseButtons.Right)
        {
            if (p.Y < FrameT * S) App.ShowMainMenu(this, Cursor.Position);
            else ShowMenu(Cursor.Position);
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (p.Y < FrameT * S)
        {
            if (CloseRect.Contains(p)) { _closePressed = true; Invalidate(); }
            else BeginMove();
            return;
        }
        foreach (var (r, id, _) in _buttons)
            if (r.Contains(p)) { _pressed = id; Invalidate(r); return; }
        if (_lyr.Contains(p) && _lyrics is { Synced: true } ly)
        {
            // a line: the song goes there
            foreach (var (i, r) in _lineRects)
                if (r.Contains(p))
                {
                    App.Engine.Seek(TimeSpan.FromMilliseconds(Math.Max(0, ly.Lines[i].Ms + App.S.LyricsOffsetMs)));
                    _manualUntil = DateTime.MinValue;
                    return;
                }
            return;
        }
        if (!_lyr.Contains(p) && !_art.Contains(p)) BeginMove();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = _lyrics is { Synced: true } && _lineRects.Any(l => l.r.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
        var hb = _buttons.FirstOrDefault(b => b.id is "ytdl" or "ytopen" && b.r.Contains(e.Location));
        if (hb.id != _hoverBtn)
        {
            _hoverBtn = hb.id;
            Invalidate();
            _tip ??= new ToolTip();
            if (hb.id != null) _tip.Show(hb.id == "ytdl" ? "Download this song as an MP3" : "Open on YouTube Music", this, hb.r.X, hb.r.Bottom + 4 * S, 2500);
            else _tip.Hide(this);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverBtn != null) { _hoverBtn = null; _tip?.Hide(this); Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_closePressed)
        {
            _closePressed = false;
            if (CloseRect.Contains(e.Location)) App.ToggleNowPlaying();
            Invalidate();
        }
        var id = _pressed;
        _pressed = null;
        if (id == null) return;
        Invalidate();
        if (!_buttons.Any(b => b.id == id && b.r.Contains(e.Location))) return;
        switch (id)
        {
            case "cover": ToggleCover(); break;
            case "lyrics": ToggleLyrics(); break;
            case "video": ToggleVideo(); break;
            case "ytopen": if (YtMusic.IdOf(_track?.Path) is { } oid) App.OpenUrl(YtMusic.UrlOf(oid)); break;
            case "ytdl": Download(); break;
            case "earlier": ShiftLyrics(+100); break;   // lyrics come too early: show them later
            case "later": ShiftLyrics(-100); break;
            case "search": SearchLyrics(); break;
        }
    }

    /// <summary>Soranix's download: the song as an MP3, where you choose (the last folder first).</summary>
    void Download()
    {
        if (_track is { } t && YtMusic.IsYouTube(t.Path)) App.DownloadSongs(this, new[] { t }, null, Flash);
    }

    // cover and video share the top; something always shows
    void ToggleCover()
    {
        if (App.S.NpVideo) { App.S.NpVideo = false; App.S.NpCover = true; }
        else App.S.NpCover = !App.S.NpCover;
        if (!App.S.NpCover && !App.S.NpLyrics) App.S.NpLyrics = true;
        DoLayout(); UpdateVideo(); Invalidate();
    }

    void ToggleLyrics()
    {
        App.S.NpLyrics = !App.S.NpLyrics;
        if (!App.S.NpCover && !App.S.NpVideo && !App.S.NpLyrics) App.S.NpCover = true;
        DoLayout(); UpdateVideo(); Invalidate();
    }

    void ToggleVideo()
    {
        if (App.S.NpVideo) { App.S.NpVideo = false; if (!App.S.NpLyrics) App.S.NpCover = true; }
        else
        {
            App.S.NpVideo = true; App.S.NpCover = false;
            if (!YtMusic.IsYouTube(App.Pl.CurrentItem?.Path)) Flash("The video shows when a YouTube Music song plays");
        }
        DoLayout(); UpdateVideo(); Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!_lyr.Contains(e.Location)) return;
        _scroll -= Math.Sign(e.Delta) * 40 * S;
        if (_scroll < 0) _scroll = 0;
        _scrollTarget = _scroll;
        _manualUntil = DateTime.UtcNow.AddSeconds(4);   // then it follows the song again
        Invalidate(_lyr);
    }

    void ShowMenu(Point screen)
    {
        var m = new ContextMenuStrip();
        m.Items.Add(new ToolStripMenuItem("Cover art", null, (_, _) => ToggleCover()) { Checked = App.S.NpCover });
        m.Items.Add(new ToolStripMenuItem("Lyrics", null, (_, _) => ToggleLyrics()) { Checked = App.S.NpLyrics });
        m.Items.Add(new ToolStripMenuItem("Video", null, (_, _) => ToggleVideo()) { Checked = App.S.NpVideo });
        m.Items.Add(new ToolStripMenuItem("Video window", null, (_, _) => App.ToggleVideo()) { Checked = App.VideoWin.Visible, ShortcutKeyDisplayString = "Alt+V" });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Search lyrics...", null, (_, _) => SearchLyrics());
        m.Items.Add("Reset lyrics timing", null, (_, _) => { App.S.LyricsOffsetMs = 0; Invalidate(); });
        if (_lyrics is { } l && (l.Plain is { Length: > 0 } || l.Synced))
            m.Items.Add("Copy lyrics", null, (_, _) => App.CopyText(l.Synced ? string.Join(Environment.NewLine, l.Lines.Select(x => x.Text)) : l.Plain!));
        if (YtMusic.IdOf(_track?.Path) is { } yid)
        {
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Open on YouTube Music", null, (_, _) => App.OpenUrl(YtMusic.UrlOf(yid)));
            m.Items.Add("Download as MP3", null, (_, _) => Download());
        }
        if (_track != null && !SingleInstance.IsUrl(_track.Path))
        {
            var path = _track.Path;
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Show in folder", null, (_, _) => App.ShowInFolder(path));
        }
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(screen);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; App.ToggleNowPlaying(); }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _tip?.Dispose();
            _cts?.Cancel();
            _cover?.Dispose();
            foreach (var f in new[] { _font, _bold, _now, _title, _small, _smallBold, _titleBar, _mono }) f?.Dispose();
        }
        base.Dispose(disposing);
    }
}
