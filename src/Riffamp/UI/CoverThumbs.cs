using System.Drawing.Drawing2D;
using Riffamp.Core;
using Riffamp.Core.Library;
using Riffamp.Core.YouTube;

namespace Riffamp.UI;

/// <summary>
/// Small album covers for the library list (the # column and the view's heading), as Soranix shows.
/// Loaded in the background, the rows asked for last first (the ones on screen); one per album for
/// local songs (its tags, else cover / folder pictures in its folder), one per song on YouTube Music.
/// Kept small: at most <see cref="Max"/> pictures of <see cref="Px"/> pixels.
/// </summary>
public static class CoverThumbs
{
    public const int Px = 96;
    const int Max = 1500;

    static readonly object Gate = new();
    static readonly Dictionary<string, LinkedListNode<(string key, Bitmap? bmp)>> Cache = new();
    static readonly LinkedList<(string key, Bitmap? bmp)> Order = new();     // most recently used first
    static readonly List<(string key, string path)> Wanted = new();          // a stack: the last asked first
    static readonly HashSet<string> Pending = new();
    static int _workers;

    public static bool Busy { get { lock (Gate) return Pending.Count > 0; } }

    /// <summary>A cover came: the windows showing covers draw again.</summary>
    public static event Action? Loaded;

    public static string KeyOf(Track t) =>
        YtMusic.IdOf(t.Path) is { } id ? "yt:" + id
        : Core.Radio.RadioBrowser.Find(t.Path) is { Favicon.Length: > 0 } st ? "rad:" + st.Favicon
        : SingleInstance.IsUrl(t.Path) ? ""
        : (t.Dir + "|" + t.Album).ToLowerInvariant();

    /// <summary>The cover if it's here; else null, and it is fetched (<see cref="Loaded"/> tells when).</summary>
    public static Bitmap? Get(Track t)
    {
        var key = KeyOf(t);
        if (key.Length == 0) return null;
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var node))
            {
                Order.Remove(node); Order.AddFirst(node);
                return node.Value.bmp;
            }
            if (Pending.Add(key)) Wanted.Add((key, t.Path));
            else
            {
                // asked again: to the top of the stack
                int i = Wanted.FindIndex(w => w.key == key);
                if (i >= 0 && i != Wanted.Count - 1) { var w = Wanted[i]; Wanted.RemoveAt(i); Wanted.Add(w); }
            }
            while (_workers < 3 && Wanted.Count > 0) { _workers++; Task.Run(Work); }
        }
        return null;
    }

    static void Work()
    {
        while (true)
        {
            (string key, string path) job;
            lock (Gate)
            {
                if (Wanted.Count == 0) { _workers--; return; }
                job = Wanted[^1];
                Wanted.RemoveAt(Wanted.Count - 1);
            }
            Bitmap? bmp = null;
            try { bmp = CoverArt.Load(job.path, Px); } catch { }
            lock (Gate)
            {
                Pending.Remove(job.key);
                Cache[job.key] = Order.AddFirst((job.key, bmp));
                while (Order.Count > Max)
                {
                    var last = Order.Last!;
                    Order.RemoveLast();
                    Cache.Remove(last.Value.key);
                    last.Value.bmp?.Dispose();
                }
            }
            Loaded?.Invoke();
        }
    }

    /// <summary>Draws a cover filling the square (cropped to its middle), or a dim square when there is none.</summary>
    public static void Draw(Graphics g, Bitmap? bmp, Rectangle r, Color none)
    {
        if (bmp == null)
        {
            using var b = new SolidBrush(none);
            g.FillRectangle(b, r);
            return;
        }
        int side = Math.Min(bmp.Width, bmp.Height);
        var src = new Rectangle((bmp.Width - side) / 2, (bmp.Height - side) / 2, side, side);
        var im = g.InterpolationMode; var po = g.PixelOffsetMode;
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(bmp, r, src, GraphicsUnit.Pixel);
        g.InterpolationMode = im; g.PixelOffsetMode = po;
    }
}
