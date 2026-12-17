using System.Drawing.Drawing2D;

namespace Riffamp.UI;

/// <summary>
/// The glyphs of the small icon buttons (drawn on the window's own button face): Download is
/// Soranix's "⤓" (an arrow onto a bar); YouTube is the red play badge.
/// </summary>
static class IconButtons
{
    /// <summary>The "⤓" glyph alone, in <paramref name="c"/> (drawn on a window's own button).</summary>
    public static void DownloadGlyph(Graphics g, Rectangle r, bool pressed, Color c)
    {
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

    /// <summary>YouTube's red play badge alone (drawn on a window's own button).</summary>
    public static void YouTubeGlyph(Graphics g, Rectangle r, bool pressed, bool hover)
    {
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
