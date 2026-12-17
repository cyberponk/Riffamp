using Riffamp.Core.Audio;

namespace Riffamp.UI;

/// <summary>The 10-band equalizer window (eqmain.bmp).</summary>
public sealed class EqWindow : SkinForm
{
    protected override bool Zoomable => true;
    protected override void OnZoomChanged() => App.S.EqZoom = CustomZoom;

    static readonly Rectangle CloseRect = new(264, 3, 9, 9);
    static readonly Rectangle OnRect = new(14, 18, 26, 12);
    static readonly Rectangle AutoRect = new(40, 18, 32, 12);
    static readonly Rectangle PresetsRect = new(217, 18, 44, 12);
    const int SliderTop = 38, SliderH = 63, ThumbH = 11;

    // sliders: 0 = preamp, 1..10 = bands
    static int SliderX(int i) => i == 0 ? 21 : 78 + (i - 1) * 18;

    string? _pressed;     // "close", "on", "auto", "presets"
    int _drag = -1;

    public static readonly (string name, float[] bands)[] Presets =
    {
        ("Flat",          new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }),
        ("Bass boost",    new float[] { 7, 6, 4, 2, 0, 0, 0, 0, 0, 0 }),
        ("Treble boost",  new float[] { 0, 0, 0, 0, 0, 2, 4, 6, 7, 7 }),
        ("Rock",          new float[] { 5, 3, -2, -4, -1, 2, 5, 6, 6, 6 }),
        ("Pop",           new float[] { -1, 2, 4, 5, 3, 0, -1, -1, -1, -1 }),
        ("Dance",         new float[] { 8, 6, 2, 0, 0, -3, -4, -4, 0, 0 }),
        ("Classical",     new float[] { 0, 0, 0, 0, 0, 0, -4, -4, -4, -6 }),
        ("Vocal",         new float[] { -2, -3, -2, 1, 4, 4, 3, 1, 0, -2 }),
        ("Headphones",    new float[] { 4, 7, 3, -2, -1, 1, 3, 6, 8, 9 }),
        ("Loudness",      new float[] { 6, 4, 0, 0, -2, 0, -1, -5, 5, 1 }),
    };

    public EqWindow(App app) : base(app)
    {
        Text = "Riffamp Equalizer";
        SetLogicalSize(275, 116);
    }

    float Value(int i) => i == 0 ? App.Engine.Eq.Preamp : App.Engine.Eq.GetBand(i - 1);

    protected override void Render(Graphics g)
    {
        var sk = App.Skin;
        var eq = App.Engine.Eq;
        sk.Draw(g, "eqmain", 0, 0, 275, 116, 0, 0);
        sk.Draw(g, "eqmain", 0, IsActive ? 134 : 149, 275, 14, 0, 0);
        if (_pressed == "close") sk.Draw(g, "eqmain", 0, 125, 9, 9, 264, 3);

        int pr(string n) => _pressed == n ? 118 : 0;
        sk.Draw(g, "eqmain", (eq.Enabled ? 69 : 10) + pr("on"), 119, 26, 12, OnRect.X, OnRect.Y);
        sk.Draw(g, "eqmain", (App.S.EqAuto ? 95 : 36) + pr("auto"), 119, 32, 12, AutoRect.X, AutoRect.Y);
        sk.Draw(g, "eqmain", 224, _pressed == "presets" ? 176 : 164, 44, 12, PresetsRect.X, PresetsRect.Y);

        DrawGraph(g, sk);

        for (int i = 0; i <= 10; i++)
        {
            float v = Value(i);
            float frac = (v + EqState.MaxDb) / (2 * EqState.MaxDb);          // 0 = bottom, 1 = top
            int frame = Math.Clamp((int)Math.Round(frac * 27), 0, 27);   // frame 0 = bottom (green) … 27 = top (red)
            int x = SliderX(i);
            sk.Draw(g, "eqmain", 13 + (frame % 14) * 15, 164 + (frame / 14) * 65, 14, SliderH, x, SliderTop);
            int ty = SliderTop + (int)Math.Round((1 - frac) * (SliderH - ThumbH));
            sk.Draw(g, "eqmain", 0, _drag == i ? 176 : 164, 11, 11, x + 1, ty);
        }
    }

    void DrawGraph(Graphics g, Skin sk)
    {
        const int gx = 86, gy = 17, gw = 113, gh = 19;
        sk.Draw(g, "eqmain", 0, 294, gw, gh, gx, gy);
        var eq = App.Engine.Eq;
        int pre = Math.Clamp((int)Math.Round(9 - eq.Preamp / EqState.MaxDb * 9), 0, gh - 1);
        sk.Draw(g, "eqmain", 0, 314, gw, 1, gx, gy + pre);

        // one point per band, joined smoothly; the line's colour comes from the skin (eqmain 115,294)
        var ys = new float[10];
        for (int b = 0; b < 10; b++) ys[b] = 9 - eq.GetBand(b) / EqState.MaxDb * 9;
        int prevY = -1;
        for (int x = 0; x < gw; x++)
        {
            float pos = x / (float)(gw - 1) * 9;
            int b0 = Math.Min(8, (int)pos);
            float t = pos - b0;
            t = t * t * (3 - 2 * t);
            int y = Math.Clamp((int)Math.Round(ys[b0] + (ys[b0 + 1] - ys[b0]) * t), 0, gh - 1);
            int from = prevY < 0 ? y : Math.Min(prevY + 1, y), to = prevY < 0 ? y : Math.Max(prevY - 1, y);
            if (from > to) (from, to) = (to, from);
            for (int yy = from; yy <= to; yy++)
            {
                using var br = new SolidBrush(sk.Pixel("eqmain", 115, 294 + yy, Color.Yellow));
                g.FillRectangle(br, gx + x, gy + yy, 1, 1);
            }
            prevY = y;
        }
    }

    int SliderAt(Point p)
    {
        if (p.Y < SliderTop || p.Y >= SliderTop + SliderH) return -1;
        for (int i = 0; i <= 10; i++) if (p.X >= SliderX(i) && p.X < SliderX(i) + 14) return i;
        return -1;
    }

    void SetFromY(int i, int y)
    {
        float frac = 1 - (y - SliderTop - ThumbH / 2f) / (SliderH - ThumbH);
        float v = (float)Math.Round((Math.Clamp(frac, 0, 1) * 2 - 1) * EqState.MaxDb, 1);
        if (Math.Abs(v) < 0.6f) v = 0;   // easy to put back at 0 dB
        App.SetEq(i, v);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var p = ToL(e.Location);
        if (e.Button == MouseButtons.Right) { App.ShowMainMenu(this, Cursor.Position); return; }
        if (e.Button != MouseButtons.Left) return;

        if (In(p, CloseRect)) _pressed = "close";
        else if (In(p, OnRect)) _pressed = "on";
        else if (In(p, AutoRect)) _pressed = "auto";
        else if (In(p, PresetsRect)) _pressed = "presets";
        else if ((_drag = SliderAt(p)) >= 0) SetFromY(_drag, p.Y);
        else { BeginMove(); return; }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag >= 0) SetFromY(_drag, ToL(e.Location).Y);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var p = ToL(e.Location);
        var pressed = _pressed;
        _pressed = null;
        _drag = -1;
        switch (pressed)
        {
            case "close" when In(p, CloseRect): App.ToggleEq(); break;
            case "on" when In(p, OnRect): App.SetEqEnabled(!App.Engine.Eq.Enabled); break;
            case "auto" when In(p, AutoRect): App.S.EqAuto = !App.S.EqAuto; break;
            case "presets" when In(p, PresetsRect): ShowPresets(); break;
        }
        Invalidate();
    }

    void ShowPresets()
    {
        var m = new ContextMenuStrip();
        foreach (var (name, bands) in Presets)
            m.Items.Add(name, null, (_, _) => App.ApplyEqPreset(bands));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Reset preamp", null, (_, _) => App.SetEq(0, 0));
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(ToScreenL(PresetsRect.X, PresetsRect.Bottom));
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; App.ToggleEq(); }
        base.OnFormClosing(e);
    }
}
