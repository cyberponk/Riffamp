using Rinamp.Core.YouTube;

namespace Rinamp.UI;

/// <summary>
/// The video window (Alt+V): the playing YouTube song's video, as big as you make it; double-click
/// for full screen. The video engine runs only while the window is open.
/// </summary>
public sealed class VideoWindow : SkinForm
{
    const int FrameL = 11, FrameR = 8, FrameT = 20, FrameB = 14;
    public const int MinW = 200, MinH = 140;
    const string TitleText = "VIDEO";

    readonly VideoView _view;
    readonly System.Windows.Forms.Timer _timer;
    bool _closePressed, _resizing;
    Point _resStart;
    Size _resSize;
    Font? _titleBar;
    int _fontScale;
    Form? _full;

    public VideoWindow(App app) : base(app)
    {
        Text = "Rinamp Video";
        _view = new VideoView(app);
        _view.DoubleClicked += ToggleFullScreen;
        _view.EscapePressed += () => { if (_full != null) ToggleFullScreen(); };
        Controls.Add(_view);
        SetLogicalSize(Math.Max(MinW, app.S.VideoW), Math.Max(MinH, app.S.VideoH));
        _timer = new System.Windows.Forms.Timer { Interval = 250 };
        _timer.Tick += (_, _) => _view.Follow();
        VisibleChanged += (_, _) =>
        {
            if (Visible) { _view.Follow(); _timer.Start(); }
            else { _timer.Stop(); _view.Stop(); }
        };
    }

    Font TitleFont()
    {
        if (_titleBar == null || _fontScale != S)
        {
            _titleBar?.Dispose();
            _titleBar = new Font("Arial", 8.5f * S, FontStyle.Bold, GraphicsUnit.Pixel);
            _fontScale = S;
        }
        return _titleBar;
    }

    int TitleWidthL() => (int)Math.Ceiling(TextRenderer.MeasureText(TitleText, TitleFont()).Width / (double)S) + 6;

    protected override void Render(Graphics g) => DrawGenFrame(g, TitleWidthL(), _closePressed);

    protected override void RenderOverlay(Graphics g, int s)
    {
        TextRenderer.DrawText(g, TitleText, TitleFont(), new Rectangle(0, 0, ClientSize.Width, FrameT * s), App.Skin.Gen.WinText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        int u = S;
        if (_full == null)
            _view.Bounds = new Rectangle(FrameL * u, FrameT * u, Math.Max(1, ClientSize.Width - (FrameL + FrameR) * u), Math.Max(1, ClientSize.Height - (FrameT + FrameB) * u));
        Invalidate();
    }

    /// <summary>Full screen on the window's monitor; double-click or Esc to come back.</summary>
    void ToggleFullScreen()
    {
        if (_full != null)
        {
            var f = _full;
            _full = null;
            f.Controls.Remove(_view);
            _view.Dock = DockStyle.None;
            Controls.Add(_view);
            f.Close();
            OnResize(EventArgs.Empty);
            return;
        }
        _full = new Form
        {
            FormBorderStyle = FormBorderStyle.None, BackColor = Color.Black, StartPosition = FormStartPosition.Manual,
            Bounds = Screen.FromControl(this).Bounds, TopMost = true, ShowInTaskbar = false, KeyPreview = true, Text = "Rinamp Video",
        };
        _full.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) ToggleFullScreen(); };
        _full.FormClosed += (_, _) => { if (_full != null) ToggleFullScreen(); };
        Controls.Remove(_view);
        _view.Dock = DockStyle.Fill;
        _full.Controls.Add(_view);
        _full.Show(this);
        _view.Follow();
    }

    Rectangle CloseRect => new(ClientSize.Width - 13 * S, 3 * S, 11 * S, 11 * S);
    Rectangle GripRect => new(ClientSize.Width - 14 * S, ClientSize.Height - 14 * S, 14 * S, 14 * S);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var p = e.Location;
        if (e.Button == MouseButtons.Right) { ShowMenu(Cursor.Position); return; }
        if (e.Button != MouseButtons.Left) return;
        if (p.Y < FrameT * S && CloseRect.Contains(p)) { _closePressed = true; Invalidate(); return; }
        if (GripRect.Contains(p)) { _resizing = true; _resStart = Cursor.Position; _resSize = new Size(LW, LH); return; }
        if (e.Clicks == 2 && p.Y < FrameT * S) { ToggleFullScreen(); return; }
        BeginMove();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_resizing)
        {
            var c = Cursor.Position;
            int w = Math.Max(MinW, _resSize.Width + (c.X - _resStart.X) / S);
            int h = Math.Max(MinH, _resSize.Height + (c.Y - _resStart.Y) / S);
            if (w != LW || h != LH) { SetLogicalSize(w, h); App.S.VideoW = w; App.S.VideoH = h; }
        }
        Cursor = _resizing || GripRect.Contains(e.Location) ? Cursors.SizeNWSE : Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_resizing) { _resizing = false; App.SaveLayout(); return; }
        if (_closePressed)
        {
            _closePressed = false;
            if (CloseRect.Contains(e.Location)) App.ToggleVideo();
            Invalidate();
        }
    }

    void ShowMenu(Point screen)
    {
        var m = new ContextMenuStrip();
        m.Items.Add(new ToolStripMenuItem("Full screen", null, (_, _) => ToggleFullScreen()) { ShortcutKeyDisplayString = "double-click" });
        m.Items.Add(new ToolStripMenuItem("Size 16:9", null, (_, _) => FitWide()));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem("Close", null, (_, _) => App.ToggleVideo()) { ShortcutKeyDisplayString = "Alt+V" });
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(screen);
    }

    /// <summary>Makes the picture area 16:9 at the current width.</summary>
    void FitWide()
    {
        int vw = LW - FrameL - FrameR;
        int h = Math.Max(MinH, vw * 9 / 16 + FrameT + FrameB);
        SetLogicalSize(LW, h);
        App.S.VideoW = LW; App.S.VideoH = h;
        App.SaveLayout();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; App.ToggleVideo(); }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _titleBar?.Dispose(); _full?.Dispose(); }
        base.Dispose(disposing);
    }
}
