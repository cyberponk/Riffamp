using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Riffamp.UI;

/// <summary>
/// A borderless window drawn from skin bitmaps. Everything is drawn at skin size (1×) into a
/// back buffer, then scaled up with sharp pixels; text that should stay crisp is drawn after,
/// at screen size (RenderOverlay).
/// </summary>
public abstract class SkinForm : Form
{
    protected readonly App App;
    Bitmap? _buffer, _mid;
    bool _moving, _sizing;
    SkinForm? _moveTarget;   // the window being moved: this one, or the library this one is docked in
    double _zoom;   // 0 = follow the app's scale

    public int LW { get; private set; }   // size in skin pixels
    public int LH { get; private set; }

    protected SkinForm(App app)
    {
        App = app;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        KeyPreview = true;
        AllowDrop = true;
        Text = "Riffamp";
        BackColor = Color.Black;
        Icon = AppIcon;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque |
                 ControlStyles.OptimizedDoubleBuffer, true);
    }

    // child windows (the video, the search box) are never painted over: no flicker under them
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.Style |= 0x02000000 | 0x04000000; return cp; }   // WS_CLIPCHILDREN | WS_CLIPSIBLINGS
    }

    protected int S => App.Scale;

    /// <summary>Screen pixels per skin pixel. Free (not whole) for windows that can be zoomed with their grip.</summary>
    public double Zoom => _zoom > 0 ? _zoom : S;

    /// <summary>The zoom chosen with the grip, 0 when the window follows the app's scale.</summary>
    public double CustomZoom => _zoom;

    /// <summary>True for windows resized by zooming (main, equalizer): the grip keeps the shape.</summary>
    protected virtual bool Zoomable => false;

    /// <summary>The app icon, shared by every window (taskbar, Alt+Tab).</summary>
    public static Icon AppIcon { get; } = LoadIcon();

    static Icon LoadIcon()
    {
        using var s = typeof(SkinForm).Assembly.GetManifestResourceStream("Riffamp.ico");
        return s != null ? new Icon(s) : SystemIcons.Application;
    }

    public void SetLogicalSize(int w, int h)
    {
        LW = w; LH = h;
        ClientSize = new Size((int)Math.Round(w * Zoom), (int)Math.Round(h * Zoom));
        if (_buffer == null || _buffer.Width != w || _buffer.Height != h)
        {
            _buffer?.Dispose();
            _buffer = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        }
        Invalidate();
    }

    /// <summary>Any zoom, smaller than 1 too (the main window inside the library, as wide as its tree).</summary>
    public void SetZoomFree(double z) { _zoom = Math.Max(0.25, z); SetLogicalSize(LW, LH); }

    /// <summary>Back to the app's scale (Size menu, Ctrl+D).</summary>
    public void Rescale() { _zoom = 0; SetLogicalSize(LW, LH); }

    public void SetZoom(double z)
    {
        _zoom = z > 0 ? Math.Clamp(z, 1, MaxZoom()) : 0;
        if (_zoom > 0 && Math.Abs(_zoom - S) < 0.001) _zoom = 0;
        SetLogicalSize(LW, LH);
    }

    double MaxZoom()
    {
        var wa = Screen.FromControl(this).WorkingArea;
        return Math.Max(1, Math.Min(wa.Width / (double)LW, wa.Height / (double)LH));
    }

    // ---------------------------------------------------------------- zoom grip

    const int WM_SETCURSOR = 0x20, WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_CAPTURECHANGED = 0x215, HTCLIENT = 1;

    /// <summary>Corner that starts a zoom, in skin pixels.</summary>
    protected virtual int GripSize => 10;

    Point _zoomStart;
    Size _zoomStartSize;

    static Point MsgPoint(Message m)
    {
        long lp = m.LParam.ToInt64();
        return new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
    }

    bool InGrip(Point client)
    {
        int g = (int)(GripSize * Zoom);
        return client.X >= ClientSize.Width - g && client.Y >= ClientSize.Height - g && client.X < ClientSize.Width && client.Y < ClientSize.Height;
    }

    /// <summary>
    /// The grip zooms the window, keeping its shape. A borderless window gets no native sizing from
    /// Windows (it has no sizing frame), so the drag is done here: the button press in the corner never
    /// reaches the window's own mouse handling.
    /// </summary>
    protected override void WndProc(ref Message m)
    {
        if (Zoomable && TopLevel)
        {
            switch (m.Msg)
            {
                case WM_SETCURSOR when (m.LParam.ToInt64() & 0xFFFF) == HTCLIENT && (_sizing || InGrip(PointToClient(Cursor.Position))):
                    Cursor.Current = Cursors.SizeNWSE;
                    m.Result = 1;
                    return;
                case WM_LBUTTONDOWN when InGrip(MsgPoint(m)):
                    _sizing = true;
                    _zoomStart = PointToScreen(MsgPoint(m));
                    _zoomStartSize = ClientSize;
                    App.Windows.BeginResize(this);
                    Capture = true;
                    Cursor.Current = Cursors.SizeNWSE;
                    return;
                case WM_MOUSEMOVE when _sizing:
                {
                    var c = PointToScreen(MsgPoint(m));   // captured: client coordinates, also outside the window
                    double z = Math.Max((_zoomStartSize.Width + c.X - _zoomStart.X) / (double)LW, (_zoomStartSize.Height + c.Y - _zoomStart.Y) / (double)LH);
                    z = Math.Clamp(z, 1, MaxZoom());
                    double whole = Math.Round(z);
                    // pulled to another window's edge, else to sharp sizes
                    int right = Left + (int)Math.Round(LW * z), bottom = Top + (int)Math.Round(LH * z);
                    var r = new Rectangle(Left, Top, right - Left, bottom - Top);
                    int sr = App.Windows.SnapEdge(this, true, right, r), sb = App.Windows.SnapEdge(this, false, bottom, r);
                    if (sr != right && (sb == bottom || Math.Abs(sr - right) <= Math.Abs(sb - bottom))) z = (sr - Left) / (double)LW;
                    else if (sb != bottom) z = (sb - Top) / (double)LH;
                    else if (Math.Abs(z - whole) * LW < 12) z = whole;
                    z = Math.Clamp(z, 1, MaxZoom());
                    if (Math.Abs(z - Zoom) > 0.0005)
                    {
                        _zoom = z;
                        SetLogicalSize(LW, LH);   // OnResize moves the docked windows along
                        Update();
                    }
                    Cursor.Current = Cursors.SizeNWSE;
                    return;
                }
                case WM_LBUTTONUP when _sizing:
                    Capture = false;   // WM_CAPTURECHANGED ends the zoom
                    return;
                case WM_CAPTURECHANGED when _sizing:
                    _sizing = false;
                    App.Windows.EndResize();
                    if (Math.Abs(_zoom - S) < 0.001) _zoom = 0;
                    OnZoomChanged();
                    App.SaveLayout();
                    break;
            }
        }
        else if (Resizable && EdgeResize(ref m)) return;
        base.WndProc(ref m);
    }

    // ---------------------------------------------------------------- resizing by the right and bottom edges

    /// <summary>Smallest size, in skin pixels, of a window resized by its edges; empty: not resizable.</summary>
    protected virtual Size MinLogicalSize => Size.Empty;

    bool Resizable => !Zoomable && !MinLogicalSize.IsEmpty;

    int _edge;   // being dragged: 1 right, 2 bottom, 3 the corner
    Point _edgeStart;
    Size _edgeStartSize;

    /// <summary>Right edge, bottom edge or the corner (its grip) under a point of the window.</summary>
    int EdgeAt(Point c)
    {
        int w = ClientSize.Width, h = ClientSize.Height, band = (int)(5 * Zoom), grip = (int)(14 * Zoom);
        if (c.X < 0 || c.Y < 0 || c.X >= w || c.Y >= h) return 0;
        if (c.X >= w - grip && c.Y >= h - grip) return 3;
        int e = 0;
        if (c.X >= w - band && c.Y > 20 * Zoom) e |= 1;
        if (c.Y >= h - band) e |= 2;
        return e;
    }

    static Cursor EdgeCursor(int e) => e == 1 ? Cursors.SizeWE : e == 2 ? Cursors.SizeNS : Cursors.SizeNWSE;

    /// <summary>
    /// Like the zoom grip, done here: the press on an edge never reaches the window's own mouse
    /// handling. The dragged edges snap to other windows and the screen.
    /// </summary>
    bool EdgeResize(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_SETCURSOR when (m.LParam.ToInt64() & 0xFFFF) == HTCLIENT && (_edge != 0 || EdgeAt(PointToClient(Cursor.Position)) != 0):
                Cursor.Current = EdgeCursor(_edge != 0 ? _edge : EdgeAt(PointToClient(Cursor.Position)));
                m.Result = 1;
                return true;
            case WM_LBUTTONDOWN when EdgeAt(MsgPoint(m)) is var e and > 0:
                _edge = e;
                _sizing = true;
                _edgeStart = PointToScreen(MsgPoint(m));
                _edgeStartSize = ClientSize;
                App.Windows.BeginResize(this);
                Capture = true;
                return true;
            case WM_MOUSEMOVE when _sizing:
            {
                var c = PointToScreen(MsgPoint(m));
                int w = (_edge & 1) != 0 ? _edgeStartSize.Width + c.X - _edgeStart.X : ClientSize.Width;
                int h = (_edge & 2) != 0 ? _edgeStartSize.Height + c.Y - _edgeStart.Y : ClientSize.Height;
                var r = new Rectangle(Left, Top, w, h);
                if ((_edge & 1) != 0) w = App.Windows.SnapEdge(this, true, Left + w, r) - Left;
                if ((_edge & 2) != 0) h = App.Windows.SnapEdge(this, false, Top + h, r) - Top;
                var min = MinLogicalSize;
                int lw = Math.Max(min.Width, (int)Math.Round(w / Zoom)), lh = Math.Max(min.Height, (int)Math.Round(h / Zoom));
                if (lw != LW || lh != LH) { SetLogicalSize(lw, lh); Update(); }
                Cursor.Current = EdgeCursor(_edge);
                return true;
            }
            case WM_LBUTTONUP when _sizing:
                Capture = false;
                return true;
            case WM_CAPTURECHANGED when _sizing:
                _sizing = false;
                _edge = 0;
                App.Windows.EndResize();
                App.SaveLayout();
                return false;
        }
        return false;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_sizing) { App.Windows.ResizeTo(this); Invalidate(); }
    }

    /// <summary>After the user zoomed the window with its grip.</summary>
    protected virtual void OnZoomChanged() { }

    // the ridges of the size grip in gen.bmp's bottom-right corner (x 112-118, y 58-64), as the library shows it
    static readonly (int x, int y)[] GripRidges =
    {
        (118, 58), (117, 59), (118, 59), (116, 60), (117, 60), (118, 60), (115, 61), (116, 61), (117, 61), (118, 61),
        (114, 62), (115, 62), (116, 62), (117, 62), (118, 62), (113, 63), (114, 63), (115, 63), (116, 63), (117, 63), (118, 63),
        (112, 64), (113, 64), (114, 64), (115, 64), (116, 64), (117, 64), (118, 64),
    };

    /// <summary>The library's size grip, in the skin's own colours, on the corner that zooms the window.</summary>
    void DrawGrip(Graphics g)
    {
        int x0 = LW - 11 - 112, y0 = LH - 11 - 58;   // inside the frame's edge lines
        foreach (var (x, y) in GripRidges) App.Skin.Draw(g, "gen", x, y, 1, 1, x0 + x, y0 + y);
    }

    /// <summary>
    /// The frame of the skin's general windows (gen.bmp: library, Now Playing), at skin size, with
    /// room for a title <paramref name="titleW"/> wide in the middle of the title bar.
    /// </summary>
    protected void DrawGenFrame(Graphics g, int titleW, bool closePressed, int left = 0)
    {
        var sk = App.Skin;
        int ay = IsActive ? 0 : 21;
        sk.Draw(g, "gen", 0, ay, 25, 20, 0, 0);
        for (int x = 25; x < LW - 25; x += 25) sk.Draw(g, "gen", 104, ay, Math.Min(25, LW - 25 - x), 20, x, 0);
        int tx = left + (LW - left - titleW) / 2;   // (left: the part covered by the docked main window)
        sk.Draw(g, "gen", 26, ay, 25, 20, tx - 25, 0);
        for (int x = tx; x < tx + titleW; x += 25) sk.Draw(g, "gen", 52, ay, Math.Min(25, tx + titleW - x), 20, x, 0);
        sk.Draw(g, "gen", 78, ay, 25, 20, tx + titleW, 0);
        sk.Draw(g, "gen", 130, ay, 25, 20, LW - 25, 0);
        if (closePressed) sk.Draw(g, "gen", 148, 42, 9, 9, LW - 12, 4);

        const int top = 20, bottom = 14;
        for (int y = top; y < LH - bottom; y += 29)
        {
            int h = Math.Min(29, LH - bottom - y);
            sk.Draw(g, "gen", 127, 42, 11, h, 0, y);
            sk.Draw(g, "gen", 139, 42, 8, h, LW - 8, y);
        }
        for (int x = 125; x < LW - 125; x += 25) sk.Draw(g, "gen", 127, 72, Math.Min(25, LW - 125 - x), 14, x, LH - 14);
        sk.Draw(g, "gen", 0, 42, Math.Min(125, LW / 2 + 1), 14, 0, LH - 14);
        sk.Draw(g, "gen", Math.Max(0, 125 - (LW - LW / 2)), 57, Math.Min(125, LW - LW / 2), 14, Math.Max(LW - 125, LW / 2), LH - 14);

        using var bg = new SolidBrush(sk.Gen.WinBg);
        g.FillRectangle(bg, 11, top, LW - 11 - 8, LH - top - bottom);
    }

    /// <summary>
    /// The general frame with its title in the skin's own title letters (as the main window's title
    /// looks); false when the skin has no such letters, and the caller draws the title in a font.
    /// </summary>
    protected bool DrawGenFrameTitled(Graphics g, string title, int fallbackW, bool closePressed, int left = 0)
    {
        var sk = App.Skin;
        if (sk.GenLetters == null) { DrawGenFrame(g, fallbackW, closePressed, left); return false; }
        int w = sk.GenTextWidth(title);
        DrawGenFrame(g, w + 2, closePressed, left);
        sk.DrawGenText(g, title, left + (LW - left - w - 2) / 2 + 1, 6, IsActive);
        return true;
    }

    protected abstract void Render(Graphics g);
    protected virtual void RenderOverlay(Graphics g, int scale) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_buffer == null) return;
        using (var g = Graphics.FromImage(_buffer))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            Render(g);
            if (Zoomable) DrawGrip(g);
        }
        var eg = e.Graphics;
        eg.InterpolationMode = InterpolationMode.NearestNeighbor;
        eg.PixelOffsetMode = PixelOffsetMode.Half;
        eg.CompositingMode = CompositingMode.SourceCopy;
        var dest = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
        double z = Zoom;
        if (Math.Abs(z - Math.Round(z)) < 0.001)
        {
            _mid?.Dispose(); _mid = null;
            eg.DrawImage(_buffer, dest, 0, 0, LW, LH, GraphicsUnit.Pixel);
        }
        else
        {
            // between whole sizes: sharp pixels at the next whole size, then a smooth step down,
            // so no pixel row comes out thicker than its neighbours
            int k = (int)Math.Ceiling(z);
            if (_mid == null || _mid.Width != LW * k || _mid.Height != LH * k)
            {
                _mid?.Dispose();
                _mid = new Bitmap(LW * k, LH * k, PixelFormat.Format32bppPArgb);
            }
            using (var gm = Graphics.FromImage(_mid))
            {
                gm.InterpolationMode = InterpolationMode.NearestNeighbor;
                gm.PixelOffsetMode = PixelOffsetMode.Half;
                gm.CompositingMode = CompositingMode.SourceCopy;
                gm.DrawImage(_buffer, new Rectangle(0, 0, _mid.Width, _mid.Height), 0, 0, LW, LH, GraphicsUnit.Pixel);
            }
            eg.InterpolationMode = InterpolationMode.HighQualityBilinear;
            eg.PixelOffsetMode = PixelOffsetMode.HighQuality;
            eg.DrawImage(_mid, dest, 0, 0, _mid.Width, _mid.Height, GraphicsUnit.Pixel);
            eg.InterpolationMode = InterpolationMode.NearestNeighbor;
            eg.PixelOffsetMode = PixelOffsetMode.Half;
        }
        eg.CompositingMode = CompositingMode.SourceOver;
        RenderOverlay(eg, S);
    }

    /// <summary>The window drawn to a bitmap at the given scale (for --render).</summary>
    public Bitmap Snapshot()
    {
        var bmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        using var pe = new PaintEventArgs(g, new Rectangle(0, 0, bmp.Width, bmp.Height));
        OnPaint(pe);
        return bmp;
    }

    /// <summary>Invalidates a rectangle given in skin pixels.</summary>
    protected void InvalidateL(Rectangle r)
    {
        double z = Zoom;
        int x0 = (int)Math.Floor(r.X * z) - 1, y0 = (int)Math.Floor(r.Y * z) - 1;
        Invalidate(Rectangle.FromLTRB(x0, y0, (int)Math.Ceiling(r.Right * z) + 1, (int)Math.Ceiling(r.Bottom * z) + 1));
    }

    protected Point ToL(Point p) => new((int)(p.X / Zoom), (int)(p.Y / Zoom));

    /// <summary>A point in skin pixels, on the screen (to open menus at).</summary>
    protected Point ToScreenL(int x, int y) => PointToScreen(new Point((int)(x * Zoom), (int)(y * Zoom)));

    protected bool IsActive => ActiveForm == this || !TopLevel && ActiveForm != null && ActiveForm == TopLevelControl;

    protected void BeginMove()
    {
        // inside the library (docked): its title bar moves the library, with it inside
        _moveTarget = TopLevel ? this : TopLevelControl as SkinForm;
        if (_moveTarget == null) return;
        _moving = true;
        App.Windows.BeginDrag(_moveTarget);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_moving && _moveTarget != null) App.Windows.DragTo(_moveTarget);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_moving) { _moving = false; App.Windows.EndDrag(); App.SaveLayout(); }
    }

    protected override void OnActivated(EventArgs e) { base.OnActivated(e); Invalidate(); }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Invalidate(); }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (ActiveControl is TextBoxBase) return;   // typing in a text box: no player hotkeys
        if (!e.Handled && App.HandleKey(e)) { e.Handled = true; e.SuppressKeyPress = true; }
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) OnFilesDropped(files, PointToClient(new Point(e.X, e.Y)));
    }

    protected virtual void OnFilesDropped(string[] files, Point client) => App.AddPaths(files, replace: false, play: false);

    protected static bool In(Point p, Rectangle r) => r.Contains(p);
}
