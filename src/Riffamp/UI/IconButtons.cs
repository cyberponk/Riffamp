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

    public enum Source { Local, YouTube, Radio }

    /// <summary>Where a song comes from, for lists that mix them: a yellow folder, YouTube's badge, a radio.</summary>
    public static void SourceGlyph(Graphics g, Rectangle r, Source src)
    {
        if (src == Source.YouTube) { YouTubeGlyph(g, r, false, false); return; }
        float k = Math.Min(r.Width, r.Height) / 18f;
        var sm = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
        if (src == Source.Local)
        {
            // a folder: its tab, then the body in front
            float w = 13f * k, h = 9.5f * k, x = cx - w / 2, y = cy - h / 2 + 0.5f * k;
            using (var back = new SolidBrush(Color.FromArgb(0xd8, 0xa0, 0x10)))
            {
                using var tab = Rounded(new RectangleF(x, y - 1.8f * k, w * 0.45f, 3f * k), 0.9f * k);
                g.FillPath(back, tab);
            }
            using var body = Rounded(new RectangleF(x, y, w, h), 1.2f * k);
            using var front = new SolidBrush(Color.FromArgb(0xff, 0xc8, 0x2a));
            g.FillPath(front, body);
        }
        else
        {
            // a radio: the box, its dial and the aerial
            float w = 13f * k, h = 8.5f * k, x = cx - w / 2, y = cy - h / 2 + 1.5f * k;
            using (var p = new Pen(Color.FromArgb(0xb0, 0xb8, 0xc8), 1.1f * k)) g.DrawLine(p, x + 3f * k, y, x + 9.5f * k, y - 3.5f * k);
            using (var box = Rounded(new RectangleF(x, y, w, h), 1.5f * k))
            using (var b = new SolidBrush(Color.FromArgb(0x4a, 0x9e, 0xe8))) g.FillPath(b, box);
            g.FillEllipse(Brushes.White, x + w - 5.2f * k, y + h / 2 - 2f * k, 4f * k, 4f * k);
            using var line = new Pen(Color.White, 0.9f * k);
            g.DrawLine(line, x + 2f * k, y + 2.8f * k, x + 6.5f * k, y + 2.8f * k);
            g.DrawLine(line, x + 2f * k, y + 5.2f * k, x + 6.5f * k, y + 5.2f * k);
        }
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
