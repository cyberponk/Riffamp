namespace Riffamp.UI;

/// <summary>
/// The outline shown while the main window is dragged to the library's top-left corner: where it
/// will sit if let go there. A see-through window above the others that never takes the focus.
/// </summary>
sealed class DockHint : Form
{
    static readonly Color Key = Color.FromArgb(255, 0, 255);

    public DockHint()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Key;
        TransparencyKey = Key;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00000020; return cp; }   // NOACTIVATE, TOOLWINDOW, TRANSPARENT (clicks go through)
    }

    public void ShowAt(Rectangle r)
    {
        if (Bounds != r) Bounds = r;
        if (!Visible) Show();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Key);
        int t = Math.Max(2, Width / 140);
        using var outer = new Pen(Color.FromArgb(0, 0, 0), t + 2);
        using var inner = new Pen(Color.FromArgb(0, 230, 0), t) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
        var r = new Rectangle(t, t, Width - 2 * t - 1, Height - 2 * t - 1);
        g.DrawRectangle(outer, r);
        g.DrawRectangle(inner, r);
    }
}
