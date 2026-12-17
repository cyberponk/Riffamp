using Riffamp.Core.Audio;

namespace Riffamp.UI;

/// <summary>The main player window (275×116 skin pixels), laid out like a classic skin expects.</summary>
public sealed class MainWindow : SkinForm
{
    protected override bool Zoomable => true;
    protected override void OnZoomChanged() => App.S.MainZoom = CustomZoom;

    enum H { None, Menu, Min, Shade, Close, Clutter, Time, Vis, Vol, Bal, Eq, Pl, Pos, Prev, Play, Pause, Stop, Next, Eject, Shuffle, Repeat, About }

    static readonly (H hit, Rectangle r)[] Areas =
    {
        (H.Menu, new(6, 3, 9, 9)), (H.Min, new(244, 3, 9, 9)), (H.Shade, new(254, 3, 9, 9)), (H.Close, new(264, 3, 9, 9)),
        (H.Clutter, new(10, 22, 8, 43)), (H.Time, new(36, 26, 63, 13)), (H.Vis, new(24, 43, 76, 16)),
        (H.Vol, new(107, 57, 68, 13)), (H.Bal, new(177, 57, 38, 13)), (H.Eq, new(219, 58, 23, 12)), (H.Pl, new(242, 58, 23, 12)),
        (H.Pos, new(16, 72, 248, 10)),
        (H.Prev, new(16, 88, 23, 18)), (H.Play, new(39, 88, 23, 18)), (H.Pause, new(62, 88, 23, 18)),
        (H.Stop, new(85, 88, 23, 18)), (H.Next, new(108, 88, 22, 18)), (H.Eject, new(136, 89, 22, 16)),
        (H.Shuffle, new(164, 89, 47, 15)), (H.Repeat, new(210, 89, 28, 15)), (H.About, new(253, 91, 13, 15)),
    };

    static readonly Rectangle MarqueeRect = new(111, 27, 154, 6);
    static readonly Rectangle LiveRect = new(24, 26, 241, 56);   // time, vis, title, position bar

    H _pressed;
    float? _dragPos;
    readonly Visualizer _vis = new();
    string _marqueeText = "";
    Bitmap? _marqueeStrip;
    Skin? _marqueeSkin;
    int _marqueeOffset;
    long _marqueeNext;

    public MainWindow(App app) : base(app)
    {
        ShowInTaskbar = true;
        Text = "Riffamp";
        ApplyVisSettings();
        SetLogicalSize(275, 116);
    }

    public int VisMode => _vis.Mode;

    /// <summary>Takes the visualizer options from the settings.</summary>
    public void ApplyVisSettings()
    {
        var s = App.S;
        _vis.Mode = Math.Clamp(s.VisMode, 0, 2);
        _vis.Style = s.VisStyle;
        _vis.Thin = s.VisThinBands;
        _vis.Peaks = s.VisPeaks;
        _vis.Falloff = s.VisFalloff;
        _vis.PeakFalloff = s.VisPeakFalloff;
        _vis.OscStyle = s.VisOscStyle;
        App.KickTimer();
        Invalidate();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style |= 0x00020000 | 0x00080000;   // WS_MINIMIZEBOX | WS_SYSMENU: minimize and restore from the taskbar
            return cp;
        }
    }

    static H HitTest(Point p)
    {
        foreach (var (hit, r) in Areas) if (r.Contains(p)) return hit;
        return H.None;
    }

    // ---------------------------------------------------------------- drawing

    protected override void Render(Graphics g)
    {
        var sk = App.Skin;
        var eng = App.Engine;
        sk.Draw(g, "main", 0, 0, 275, 116, 0, 0);
        sk.Draw(g, "titlebar", 27, IsActive ? 0 : 15, 275, 14, 0, 0);
        if (_pressed == H.Menu) sk.Draw(g, "titlebar", 0, 9, 9, 9, 6, 3);
        if (_pressed == H.Min) sk.Draw(g, "titlebar", 9, 9, 9, 9, 244, 3);
        if (_pressed == H.Shade) sk.Draw(g, "titlebar", 9, 18, 9, 9, 254, 3);
        if (_pressed == H.Close) sk.Draw(g, "titlebar", 18, 9, 9, 9, 264, 3);
        sk.Draw(g, "titlebar", 304, 0, 8, 43, 10, 22);   // clutter bar

        // play / pause / stop indicator
        var st = eng.State;
        sk.Draw(g, "playpaus", st == PlayState.Playing ? 0 : st == PlayState.Paused ? 9 : 18, 0, 9, 9, 26, 28);
        sk.Draw(g, "playpaus", st == PlayState.Playing ? 39 : 36, 0, 3, 9, 24, 28);

        DrawTime(g, sk);

        if (eng.IsOpen)
        {
            int kbps = App.CurrentKbps;
            if (kbps > 0) SkinText.Draw(g, sk, Math.Min(kbps, 999).ToString().PadLeft(3), 111, 43);
            if (eng.SampleRate > 0) SkinText.Draw(g, sk, Math.Min(eng.SampleRate / 1000, 99).ToString().PadLeft(2), 156, 43);
            bool stereo = eng.Channels >= 2;
            sk.Draw(g, "monoster", 29, stereo ? 12 : 0, 27, 12, 212, 41);
            sk.Draw(g, "monoster", 0, stereo ? 0 : 12, 29, 12, 239, 41);
        }
        else
        {
            sk.Draw(g, "monoster", 29, 12, 27, 12, 212, 41);
            sk.Draw(g, "monoster", 0, 12, 29, 12, 239, 41);
        }

        DrawMarquee(g, sk);
        _vis.Draw(g, sk, 24, 43);

        // volume and balance
        float vol = App.Engine.Volume;
        int vi = (int)Math.Round(vol * 27);
        sk.Draw(g, "volume", 0, vi * 15, 68, 13, 107, 57);
        if ((sk.Get("volume")?.Height ?? 0) >= 433)
            sk.Draw(g, "volume", _pressed == H.Vol ? 0 : 15, 422, 14, 11, 107 + (int)(vol * 54), 58);
        float bal = App.Engine.Balance;
        int bi = (int)Math.Round(Math.Abs(bal) * 27);
        sk.Draw(g, "balance", 9, bi * 15, 38, 13, 177, 57);
        if ((sk.Get("balance")?.Height ?? 0) >= 433)
            sk.Draw(g, "balance", _pressed == H.Bal ? 0 : 15, 422, 14, 11, 177 + (int)((bal + 1) / 2 * 24), 58);

        // EQ / PL toggles
        bool eqOn = App.EqWin.Visible, plOn = App.LibWin.Visible;
        sk.Draw(g, "shufrep", _pressed == H.Eq ? 46 : 0, eqOn ? 73 : 61, 23, 12, 219, 58);
        sk.Draw(g, "shufrep", _pressed == H.Pl ? 69 : 23, plOn ? 73 : 61, 23, 12, 242, 58);

        // position bar
        sk.Draw(g, "posbar", 0, 0, 248, 10, 16, 72);
        var dur = eng.Duration;
        if (st != PlayState.Stopped && dur > TimeSpan.Zero)
        {
            float frac = _dragPos ?? (float)(eng.Position.TotalSeconds / dur.TotalSeconds);
            sk.Draw(g, "posbar", _pressed == H.Pos ? 278 : 248, 0, 29, 10, 16 + (int)(Math.Clamp(frac, 0, 1) * (248 - 29)), 72);
        }

        // transport buttons
        int[] bx = { 0, 23, 46, 69, 92 };
        H[] bh = { H.Prev, H.Play, H.Pause, H.Stop, H.Next };
        for (int i = 0; i < 5; i++)
            sk.Draw(g, "cbuttons", bx[i], _pressed == bh[i] ? 18 : 0, i == 4 ? 22 : 23, 18, 16 + bx[i], 88);
        sk.Draw(g, "cbuttons", 114, _pressed == H.Eject ? 16 : 0, 22, 16, 136, 89);

        // shuffle / repeat
        sk.Draw(g, "shufrep", 28, (App.S.Shuffle ? 30 : 0) + (_pressed == H.Shuffle ? 15 : 0), 47, 15, 164, 89);
        sk.Draw(g, "shufrep", 0, (App.S.Repeat ? 30 : 0) + (_pressed == H.Repeat ? 15 : 0), 28, 15, 210, 89);
    }

    void DrawTime(Graphics g, Skin sk)
    {
        var eng = App.Engine;
        if (eng.State == PlayState.Stopped) return;
        if (eng.State == PlayState.Paused && Environment.TickCount64 / 500 % 2 == 1) return;   // blinks while paused

        var pos = eng.Position;
        bool remaining = App.S.TimeRemaining && eng.Duration > TimeSpan.Zero;
        var t = remaining ? eng.Duration - pos : pos;
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        int min = (int)t.TotalMinutes % 100, sec = t.Seconds;

        bool ex = sk.Get("nums_ex") != null;
        string nums = ex ? "nums_ex" : "numbers";
        if (remaining)
        {
            if (ex) sk.Draw(g, nums, 99, 0, 9, 13, 36, 26);
            else sk.Draw(g, nums, 20, 6, 5, 1, 38, 32);
        }
        void Digit(int d, int x) => sk.Draw(g, nums, d * 9, 0, 9, 13, x, 26);
        Digit(min / 10, 48); Digit(min % 10, 60);
        Digit(sec / 10, 78); Digit(sec % 10, 90);
    }

    void DrawMarquee(Graphics g, Skin sk)
    {
        var text = SkinText.Simplify(App.TitleText);
        if (text != _marqueeText || _marqueeSkin != sk || _marqueeStrip == null)
        {
            _marqueeText = text;
            _marqueeSkin = sk;
            _marqueeOffset = 0;
            _marqueeStrip?.Dispose();
            bool scroll = App.S.ScrollTitle && text.Length * SkinText.CharW > MarqueeRect.Width;
            _marqueeStrip = SkinText.Strip(sk, scroll ? text + "  ***  " : text);
        }
        var strip = _marqueeStrip;
        int w = MarqueeRect.Width, x = MarqueeRect.X, y = MarqueeRect.Y;
        if (strip.Width <= w && _marqueeText.Length * SkinText.CharW <= w || !App.S.ScrollTitle)
        {
            _marqueeOffset = 0;
            g.DrawImage(strip, new Rectangle(x, y, strip.Width, 6), 0, 0, strip.Width, 6, GraphicsUnit.Pixel);
            return;
        }
        int off = _marqueeOffset % strip.Width;
        int first = Math.Min(w, strip.Width - off);
        g.DrawImage(strip, new Rectangle(x, y, first, 6), off, 0, first, 6, GraphicsUnit.Pixel);
        if (first < w) g.DrawImage(strip, new Rectangle(x + first, y, w - first, 6), 0, 0, w - first, 6, GraphicsUnit.Pixel);
    }

    /// <summary>Called by the app's timer. Returns true while something still moves.</summary>
    public bool Tick()
    {
        bool moving = _vis.Update(App.Engine);
        bool scrolling = App.S.ScrollTitle && _marqueeText.Length * SkinText.CharW > MarqueeRect.Width;
        long now = Environment.TickCount64;
        if (scrolling && now >= _marqueeNext)
        {
            _marqueeOffset += SkinText.CharW;
            _marqueeNext = now + 200;
            InvalidateL(MarqueeRect);
        }
        if (moving || App.Engine.State != PlayState.Stopped) InvalidateL(LiveRect);
        return moving || scrolling;
    }

    public void TrackChanged()
    {
        _marqueeOffset = 0;
        Invalidate();
        App.LibWin?.FollowPlaying();   // (the library's list scrolls to it when it plays from there)
    }

    // ---------------------------------------------------------------- mouse

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var p = ToL(e.Location);
        if (e.Button == MouseButtons.Right)
        {
            if (HitTest(p) == H.Vis) App.ShowVisMenu(this, Cursor.Position);
            else App.ShowMainMenu(this, Cursor.Position);
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        var h = HitTest(p);
        switch (h)
        {
            case H.None: case H.Clutter:
                if (App.S.EasyMove || p.Y < 14) BeginMove();   // EasyMove: drag from anywhere, else by the title bar
                return;
            case H.Pos:
                if (App.Engine.State == PlayState.Stopped || App.Engine.Duration <= TimeSpan.Zero) return;
                _dragPos = PosFrac(p);
                break;
            case H.Vol: SetVolume(p); break;
            case H.Bal: SetBalance(p); break;
            case H.Time:
                App.S.TimeRemaining = !App.S.TimeRemaining;
                Invalidate();
                return;
            case H.Vis:
                _vis.NextMode();
                App.S.VisMode = _vis.Mode;
                if (_vis.Mode == 2) App.KickTimer();
                App.KickTimer();
                Invalidate();
                return;
        }
        _pressed = h;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed == H.None) return;
        var p = ToL(e.Location);
        switch (_pressed)
        {
            case H.Pos: _dragPos = PosFrac(p); Invalidate(); break;
            case H.Vol: SetVolume(p); break;
            case H.Bal: SetBalance(p); break;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var h = _pressed;
        if (h == H.None) return;
        _pressed = H.None;
        var p = ToL(e.Location);
        bool inside = HitTest(p) == h;
        switch (h)
        {
            case H.Pos:
                if (_dragPos is { } f) App.SeekFraction(f);
                _dragPos = null;
                break;
            case H.Vol: case H.Bal:
                break;
            default:
                if (inside) OnButton(h);
                break;
        }
        Invalidate();
    }

    void OnButton(H h)
    {
        switch (h)
        {
            case H.Menu: App.ShowMainMenu(this, ToScreenL(6, 12)); break;
            case H.Min: App.TopWindow.WindowState = FormWindowState.Minimized; break;
            case H.Shade: break;                       // shade mode: later
            case H.Close: Close(); break;
            case H.Prev: App.Prev(); break;
            case H.Play: App.Play(); break;
            case H.Pause: App.Pause(); break;
            case H.Stop: App.Stop(); break;
            case H.Next: App.Next(); break;
            case H.Eject: App.OpenFilesDialog(replace: true); break;
            case H.Shuffle: App.ToggleShuffle(); break;
            case H.Repeat: App.ToggleRepeat(); break;
            case H.Eq: App.ToggleEq(); break;
            case H.Pl: App.LibWin.BeginInvoke(App.ToggleLibrary); break;   // (after the click: docked, this window is taken out of the library)
            case H.About: App.ShowAbout(); break;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        App.SetVolume(App.Engine.Volume + Math.Sign(e.Delta) * App.S.VolumeStep / 100f);
    }

    static float PosFrac(Point p) => Math.Clamp((p.X - 16 - 14) / (float)(248 - 29), 0f, 1f);

    void SetVolume(Point p) => App.SetVolume((p.X - 107 - 7) / 54f);

    void SetBalance(Point p)
    {
        float b = (p.X - 177 - 7) / 24f * 2 - 1;
        if (Math.Abs(b) < 0.12f) b = 0;   // easy to put back in the middle
        App.SetBalance(b);
    }

    protected override void OnFilesDropped(string[] files, Point client) => App.AddPaths(files, replace: true, play: true);

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _marqueeStrip?.Dispose();
        base.OnFormClosed(e);
    }
}
