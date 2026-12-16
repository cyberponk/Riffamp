using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Rinamp.UI;

/// <summary>
/// A borderless window drawn from skin bitmaps. Everything is drawn at skin size (1×) into a
/// back buffer, then scaled up with sharp pixels; text that should stay crisp is drawn after,
/// at screen size (RenderOverlay).
/// </summary>
public abstract class SkinForm : Form
{
    protected readonly App App;
    Bitmap? _buffer;
    bool _moving;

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
        Text = "Rinamp";
        BackColor = Color.Black;
        Icon = AppIcon;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque |
                 ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected int S => App.Scale;

    /// <summary>The app icon, shared by every window (taskbar, Alt+Tab).</summary>
    public static Icon AppIcon { get; } = LoadIcon();

    static Icon LoadIcon()
    {
        using var s = typeof(SkinForm).Assembly.GetManifestResourceStream("Rinamp.ico");
        return s != null ? new Icon(s) : SystemIcons.Application;
    }

    public void SetLogicalSize(int w, int h)
    {
        LW = w; LH = h;
        ClientSize = new Size(w * S, h * S);
        if (_buffer == null || _buffer.Width != w || _buffer.Height != h)
        {
            _buffer?.Dispose();
            _buffer = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        }
        Invalidate();
    }

    public void Rescale() => SetLogicalSize(LW, LH);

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
        }
        var eg = e.Graphics;
        eg.InterpolationMode = InterpolationMode.NearestNeighbor;
        eg.PixelOffsetMode = PixelOffsetMode.Half;
        eg.CompositingMode = CompositingMode.SourceCopy;
        eg.DrawImage(_buffer, new Rectangle(0, 0, LW * S, LH * S), 0, 0, LW, LH, GraphicsUnit.Pixel);
        eg.CompositingMode = CompositingMode.SourceOver;
        RenderOverlay(eg, S);
    }

    /// <summary>The window drawn to a bitmap at the given scale (for --render).</summary>
    public Bitmap Snapshot()
    {
        var bmp = new Bitmap(LW * S, LH * S, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        using var pe = new PaintEventArgs(g, new Rectangle(0, 0, bmp.Width, bmp.Height));
        OnPaint(pe);
        return bmp;
    }

    /// <summary>Invalidates a rectangle given in skin pixels.</summary>
    protected void InvalidateL(Rectangle r) => Invalidate(new Rectangle(r.X * S, r.Y * S, r.Width * S, r.Height * S));

    protected Point ToL(Point p) => new(p.X / S, p.Y / S);

    protected bool IsActive => ActiveForm == this;

    protected void BeginMove()
    {
        _moving = true;
        App.Windows.BeginDrag(this);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_moving) App.Windows.DragTo(this);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_moving) { _moving = false; App.Windows.EndDrag(); }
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
