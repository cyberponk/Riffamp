namespace Riffamp.UI;

/// <summary>
/// Riffamp's own message box: the skin's general window frame (as the library and Now Playing), the
/// message in the library's font and colours, and buttons drawn like the library's. Enter is the first
/// button, Esc the last; it can be moved by any free spot. Use it for every new question or notice.
/// </summary>
public sealed class SkinMessage : SkinForm
{
    const int FrameL = 11, FrameR = 8, FrameT = 20, FrameB = 14;
    const int Pad = 12, BtnH = 20, BtnGap = 6;

    readonly string _title, _text;
    readonly string[] _buttons;
    int _pressed = -1, _hot = -1;
    Font? _font, _bold, _titleFont;
    int _fontScale;
    bool _letterTitle;

    /// <summary>The button chosen (0 = the first), or -1 when closed another way.</summary>
    public int Choice { get; private set; } = -1;

    SkinMessage(App app, string title, string text, string[] buttons) : base(app)
    {
        _title = title.ToUpperInvariant();
        _text = text;
        _buttons = buttons;
        Text = "Riffamp";
        KeyPreview = true;
        Layout1();
    }

    /// <summary>Asks a question: true when the first button (<paramref name="ok"/>) is chosen.</summary>
    public static bool Ask(App app, IWin32Window? owner, string title, string text, string ok = "OK", string cancel = "Cancel") =>
        Show(app, owner, title, text, ok, cancel) == 0;

    /// <summary>Tells something, with one button.</summary>
    public static void Tell(App app, IWin32Window? owner, string title, string text) => Show(app, owner, title, text, "OK");

    public static int Show(App app, IWin32Window? owner, string title, string text, params string[] buttons)
    {
        using var f = new SkinMessage(app, title, text, buttons.Length > 0 ? buttons : new[] { "OK" });
        // centred on the window it belongs to
        var ow = owner as Control ?? app.Main;
        var r = ow.RectangleToScreen(ow.ClientRectangle);
        var wa = Screen.FromRectangle(r).WorkingArea;
        f.Location = new Point(Math.Clamp(r.X + (r.Width - f.Width) / 2, wa.Left, Math.Max(wa.Left, wa.Right - f.Width)),
                               Math.Clamp(r.Y + (r.Height - f.Height) / 2, wa.Top, Math.Max(wa.Top, wa.Bottom - f.Height)));
        f.ShowDialog(owner);
        return f.Choice;
    }

    /// <summary>For --render: the box drawn to a bitmap.</summary>
    internal static Bitmap Snap(App app, string title, string text, params string[] buttons)
    {
        using var f = new SkinMessage(app, title, text, buttons);
        return f.Snapshot();
    }

    void EnsureFonts()
    {
        if (_font != null && _fontScale == S) return;
        _font?.Dispose(); _bold?.Dispose(); _titleFont?.Dispose();
        _font = new Font("Arial", 12f * S, GraphicsUnit.Pixel);
        _bold = new Font("Arial", 11f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _titleFont = new Font("Arial", 8.5f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        _fontScale = S;
    }

    // the message wraps at this many skin pixels
    const int TextW = 280;

    int BtnW(int i) => Math.Max(64, (int)Math.Ceiling(TextRenderer.MeasureText(_buttons[i], _bold!).Width / (double)S) + 20);

    Size TextSize() => TextRenderer.MeasureText(_text, _font!, new Size(TextW * S, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

    void Layout1()
    {
        EnsureFonts();
        var ts = TextSize();
        int tw = (int)Math.Ceiling(ts.Width / (double)S), th = (int)Math.Ceiling(ts.Height / (double)S);
        int bw = Enumerable.Range(0, _buttons.Length).Sum(BtnW) + BtnGap * (_buttons.Length - 1);
        int w = Math.Max(Math.Max(tw, bw), 200) + FrameL + FrameR + 2 * Pad;
        int h = FrameT + Pad + th + Pad + BtnH + Pad + FrameB;
        SetLogicalSize(w, h);
    }

    // in skin pixels
    Rectangle ButtonRect(int i)
    {
        int bw = Enumerable.Range(0, _buttons.Length).Sum(BtnW) + BtnGap * (_buttons.Length - 1);
        int x = LW - FrameR - Pad - bw;
        for (int k = 0; k < i; k++) x += BtnW(k) + BtnGap;
        return new Rectangle(x, LH - FrameB - Pad - BtnH, BtnW(i), BtnH);
    }

    Rectangle CloseRect => new(LW - 13, 3, 11, 11);

    int TitleWidthL() => (int)Math.Ceiling(TextRenderer.MeasureText(_title, _titleFont!).Width / (double)S) + 6;

    protected override void Render(Graphics g)
    {
        EnsureFonts();
        _letterTitle = DrawGenFrameTitled(g, _title, App.Skin.GenLetters == null ? TitleWidthL() : 0, _pressed == -2);
    }

    protected override void RenderOverlay(Graphics g, int s)
    {
        EnsureFonts();
        var c = App.Skin.Gen;
        double z = Zoom;
        Rectangle Sc(Rectangle r) => new((int)(r.X * z), (int)(r.Y * z), (int)(r.Width * z), (int)(r.Height * z));
        if (!_letterTitle)
            TextRenderer.DrawText(g, _title, _titleFont!, new Rectangle(0, 0, ClientSize.Width, (int)(FrameT * z)), c.WinText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        // the message on the list's black, as the library shows its songs
        var box = Sc(new Rectangle(FrameL + Pad / 2, FrameT + Pad / 2, LW - FrameL - FrameR - Pad, LH - FrameT - FrameB - Pad - BtnH - Pad));
        g.FillRectangle(Brushes.Black, box);
        using (var p = new Pen(c.Divider)) g.DrawRectangle(p, box.X, box.Y, box.Width - 1, box.Height - 1);
        var tr = new Rectangle(box.X + (int)(Pad / 2 * z), box.Y + (int)(Pad / 2 * z), box.Width - (int)(Pad * z), box.Height - (int)(Pad * z));
        TextRenderer.DrawText(g, _text, _font!, tr, c.ItemFg, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
        for (int i = 0; i < _buttons.Length; i++)
        {
            var r = Sc(ButtonRect(i));
            bool down = _pressed == i && _hot == i;
            using (var b = new SolidBrush(down ? LibraryWindow.Lighter(c.HeadBg, 1.3) : c.HeadBg)) g.FillRectangle(b, r);
            using (var p = new Pen(i == 0 ? c.ButtonText : c.Divider)) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
            var txt = down ? new Rectangle(r.X + 1, r.Y + 1, r.Width, r.Height) : r;
            TextRenderer.DrawText(g, _buttons[i], _bold!, txt, LibraryWindow.ButtonText(c),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    int ButtonAt(Point l) { for (int i = 0; i < _buttons.Length; i++) if (ButtonRect(i).Contains(l)) return i; return -1; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var l = ToL(e.Location);
        if (CloseRect.Contains(l)) { _pressed = -2; Invalidate(); return; }
        int b = ButtonAt(l);
        if (b >= 0) { _pressed = _hot = b; Capture = true; Invalidate(); return; }
        base.OnMouseDown(e);
        BeginMove();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed >= 0) { int h = ButtonAt(ToL(e.Location)); if (h != _hot) { _hot = h; Invalidate(); } }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var l = ToL(e.Location);
        if (_pressed == -2) { _pressed = -1; if (CloseRect.Contains(l)) Close(); else Invalidate(); return; }
        if (_pressed >= 0)
        {
            int b = _pressed;
            _pressed = _hot = -1;
            Capture = false;
            if (ButtonAt(l) == b) { Choice = b; Close(); } else Invalidate();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter) { Choice = 0; Close(); return; }
        if (e.KeyCode == Keys.Escape) { Choice = _buttons.Length > 1 ? _buttons.Length - 1 : -1; Close(); }
        // (no player keys here: base not called)
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _font?.Dispose(); _bold?.Dispose(); _titleFont?.Dispose(); }
        base.Dispose(disposing);
    }
}
