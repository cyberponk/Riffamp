using System.Drawing.Drawing2D;

namespace Riffamp.Core;

/// <summary>A song's cover: the picture in its tags, else cover / folder / front images in its folder.</summary>
public static class CoverArt
{
    static readonly string[] Names = { "cover", "folder", "front", "albumart", "album", "albumartsmall" };
    static readonly string[] Exts = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp" };

    /// <summary>The cover, at most <paramref name="max"/> pixels on its long side (kept small in memory).</summary>
    public static Bitmap? Load(string path, int max = 640)
    {
        if (YouTube.YtMusic.IdOf(path) is { } ytId)
            return (max <= 160 ? YouTube.YtMusic.ThumbBytes(ytId) : YouTube.YtMusic.CoverBytes(ytId)) is { } yb ? Decode(yb, max) : null;
        if (Radio.RadioBrowser.Find(path) != null)
            return Radio.RadioBrowser.IconBytes(path) is { } rb ? Decode(rb, max) : null;
        if (SingleInstance.IsUrl(path)) return null;
        try
        {
            using (var f = TagLib.File.Create(path, null, TagLib.ReadStyle.Average))
            {
                var pics = f.Tag.Pictures;
                var pic = pics.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? pics.FirstOrDefault();
                if (pic?.Data?.Data is { Length: > 0 } bytes && Decode(bytes, max) is { } fromTag) return fromTag;
            }
        }
        catch { }
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (dir == null || !Directory.Exists(dir)) return null;
            var images = Directory.EnumerateFiles(dir).Where(f => Exts.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
            var named = images
                .Select(f => (f, rank: Array.FindIndex(Names, n => Path.GetFileNameWithoutExtension(f).StartsWith(n, StringComparison.OrdinalIgnoreCase))))
                .Where(x => x.rank >= 0).OrderBy(x => x.rank).Select(x => x.f).FirstOrDefault();
            // no usual name: the folder's only picture
            var file = named ?? (images.Count == 1 ? images[0] : null);
            if (file != null) return Decode(File.ReadAllBytes(file), max);
        }
        catch { }
        return null;
    }

    public static Bitmap? Decode(byte[] bytes, int max)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            using var img = Image.FromStream(ms);
            double k = Math.Min(1, max / (double)Math.Max(img.Width, img.Height));
            int w = Math.Max(1, (int)(img.Width * k)), h = Math.Max(1, (int)(img.Height * k));
            var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(bmp);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(img, 0, 0, w, h);
            return bmp;
        }
        catch { return null; }
    }
}
