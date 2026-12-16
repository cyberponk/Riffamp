using System.Drawing.Drawing2D;

namespace Rinamp.UI;

/// <summary>
/// Soranix's small icon buttons: a black square with a green glyph (white while hovered), a 1-pixel
/// light edge below and right, pressed in when held. Download is "⤓" (an arrow onto a bar);
/// YouTube is the red play badge.
/// </summary>
static class IconButtons
{
    static readonly Color Green = Color.FromArgb(0x00, 0xe0, 0x00);

    static void Frame(Graphics g, Rectangle r, bool pressed, Color hi)
    {
        g.FillRectangle(Brushes.Black, r);
        using var p = new Pen(pressed ? Color.FromArgb(0x33, 0x33, 0x33) : hi);
        if (pressed)
        {
            g.DrawLine(p, r.X, r.Y, r.Right - 1, r.Y);
            g.DrawLine(p, r.X, r.Y, r.X, r.Bottom - 1);
        }
        else
        {
            g.DrawLine(p, r.X + 1, r.Bottom - 1, r.Right - 1, r.Bottom - 1);
            g.DrawLine(p, r.Right - 1, r.Y + 1, r.Right - 1, r.Bottom - 1);
        }
    }

    public static void Download(Graphics g, Rectangle r, bool pressed, bool hover, bool enabled, Color hi)
    {
        Frame(g, r, pressed, hi);
        var c = !enabled ? Color.FromArgb(0x30, 0x60, 0x30) : hover ? Color.White : Green;
        int off = pressed ? 1 : 0;
        float cx = r.X + r.Width / 2f + off - 0.5f, k = Math.Min(r.Width, r.Height) / 18f;
        float top = r.Y + 4 * k + off, tip = r.Y + 11.5f * k + off, bar = r.Y + 13.5f * k + off;
        var sm = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var p = new Pen(c, Math.Max(1.4f, 1.6f * k)) { StartCap = LineCap.Flat, EndCap = LineCap.Flat })
        {
            g.DrawLine(p, cx, top, cx, tip - 1.5f * k);
            g.DrawLine(p, cx - 5f * k, bar, cx + 5f * k, bar);
        }
        using (var b = new SolidBrush(c))
            g.FillPolygon(b, new[] { new PointF(cx - 3.8f * k, tip - 3.6f * k), new PointF(cx + 3.8f * k, tip - 3.6f * k), new PointF(cx, tip + 0.4f * k) });
        g.SmoothingMode = sm;
    }

    public static void YouTube(Graphics g, Rectangle r, bool pressed, bool hover, Color hi)
    {
        Frame(g, r, pressed, hi);
        int off = pressed ? 1 : 0;
        float k = Math.Min(r.Width, r.Height) / 18f;
        float w = 12.5f * k, h = 9f * k;
        var badge = new RectangleF(r.X + (r.Width - w) / 2f + off, r.Y + (r.Height - h) / 2f + off, w, h);
        var sm = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Rounded(badge, 2.5f * k))
        using (var b = new SolidBrush(hover ? Color.FromArgb(0xff, 0x33, 0x33) : Color.FromArgb(0xe0, 0x10, 0x10)))
            g.FillPath(b, path);
        float cx = badge.X + badge.Width / 2f + 0.5f * k, cy = badge.Y + badge.Height / 2f;
        g.FillPolygon(Brushes.White, new[] { new PointF(cx - 2f * k, cy - 2.6f * k), new PointF(cx - 2f * k, cy + 2.6f * k), new PointF(cx + 2.8f * k, cy) });
        g.SmoothingMode = sm;
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
