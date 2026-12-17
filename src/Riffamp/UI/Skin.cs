using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Riffamp.UI;

/// <summary>
/// A classic .wsz skin: a ZIP of BMPs and a few text files. Bitmaps a skin lacks come from the
/// built-in default skin, as in the original players.
/// </summary>
public sealed class Skin : IDisposable
{
    readonly Dictionary<string, Bitmap> _bmp = new(StringComparer.OrdinalIgnoreCase);
    readonly Skin? _fallback;

    public string Name { get; }
    public string? Path { get; }
    public Color[] VisColors { get; }
    public Color PlNormal { get; } = Color.FromArgb(0, 255, 0);
    public Color PlCurrent { get; } = Color.White;
    public Color PlNormalBg { get; } = Color.Black;
    public Color PlSelectedBg { get; } = Color.FromArgb(0, 0, 198);
    public string PlFont { get; } = "Arial";

    /// <summary>Colours of the general windows (library, Now Playing): genex.bmp, else the playlist's.</summary>
    public GenColors Gen { get; private set; } = null!;

    Skin(string name, string? path, Dictionary<string, byte[]> files, Skin? fallback)
    {
        Name = name; Path = path; _fallback = fallback;
        foreach (var (file, data) in files)
        {
            if (!file.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                using var ms = new MemoryStream(data);
                using var src = new Bitmap(ms);
                _bmp[System.IO.Path.GetFileNameWithoutExtension(file)] = ToPArgb(src);
            }
            catch { /* a bitmap GDI+ can't read: use the default one */ }
        }

        VisColors = fallback?.VisColors.ToArray() ?? DefaultVisColors();
        if (files.TryGetValue("viscolor.txt", out var vis)) ParseVisColors(Latin1(vis), VisColors);

        if (files.TryGetValue("pledit.txt", out var pl))
        {
            var ini = ParseIni(Latin1(pl));
            PlNormal = Col(ini, "normal", PlNormal);
            PlCurrent = Col(ini, "current", PlCurrent);
            PlNormalBg = Col(ini, "normalbg", PlNormalBg);
            PlSelectedBg = Col(ini, "selectedbg", PlSelectedBg);
            if (ini.TryGetValue("font", out var f) && f.Length > 0) PlFont = f;
        }
        else if (fallback != null)
        {
            PlNormal = fallback.PlNormal; PlCurrent = fallback.PlCurrent;
            PlNormalBg = fallback.PlNormalBg; PlSelectedBg = fallback.PlSelectedBg; PlFont = fallback.PlFont;
        }

        // genex.bmp keeps its colours as single pixels at fixed places (the same ones classic skins expect)
        if (_bmp.TryGetValue("genex", out var gx) && gx.Width > 76)
        {
            Color P(int x) => Color.FromArgb(255, gx.GetPixel(x, 0));
            Gen = new GenColors(P(48), P(50), P(52), P(54), P(56), P(58), P(60), P(62), P(64), P(74), P(76));
        }
        else if (fallback?.Gen is { } fg && !_bmp.ContainsKey("main")) Gen = fg;
        else Gen = new GenColors(PlNormalBg, PlNormal, PlNormalBg, PlNormal, PlNormal, PlNormal, PlSelectedBg, PlNormalBg, PlNormal, PlNormal, PlNormalBg);
    }

    public static Skin LoadDefault()
    {
        using var s = typeof(Skin).Assembly.GetManifestResourceStream("Riffamp.Default.wsz")
            ?? throw new InvalidOperationException("The built-in skin is missing from the build.");
        return new Skin("Classic", null, ReadZip(s), null);
    }

    /// <summary>Loads a .wsz file or an unzipped skin folder.</summary>
    public static Skin Load(string path, Skin fallback)
    {
        Dictionary<string, byte[]> files;
        if (Directory.Exists(path))
        {
            files = new(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                files[System.IO.Path.GetFileName(f)] = File.ReadAllBytes(f);
        }
        else
        {
            using var fs = File.OpenRead(path);
            files = ReadZip(fs);
        }
        if (!files.ContainsKey("main.bmp")) throw new InvalidDataException("This is not a classic skin (no main.bmp).");
        return new Skin(System.IO.Path.GetFileNameWithoutExtension(path), path, files, fallback);
    }

    static Dictionary<string, byte[]> ReadZip(Stream s)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var zip = new ZipArchive(s, ZipArchiveMode.Read);
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith('/') || e.Length > 8_000_000) continue;
            var name = e.FullName.Replace('\\', '/').Split('/')[^1];
            using var es = e.Open();
            using var ms = new MemoryStream();
            es.CopyTo(ms);
            files[name] = ms.ToArray();
        }
        return files;
    }

    static Bitmap ToPArgb(Bitmap src)
    {
        var dst = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(dst);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
        return dst;
    }

    // ---------------------------------------------------------------- the title letters of gen.bmp

    (int x, int w)[]? _letters;
    bool _lettersRead;

    /// <summary>
    /// The letters A-Z the skin draws for its general windows' titles (gen.bmp: lit at y 88, dim at
    /// y 96, each between two marker columns), as Riffamp's library window shows its title. Null
    /// when the skin has none.
    /// </summary>
    public (int x, int w)[]? GenLetters
    {
        get
        {
            if (_lettersRead) return _letters;
            _lettersRead = true;
            var b = Get("gen");
            if (b == null || b.Height < 103 || b.Width < 160) return null;
            var mark = b.GetPixel(0, 88).ToArgb();
            var bg = b.GetPixel(1, 88).ToArgb();
            if (mark == bg) return null;
            var cols = new List<int>();
            for (int x = 0; x < b.Width; x++) if (b.GetPixel(x, 88).ToArgb() == mark) cols.Add(x);
            if (cols.Count < 26) return null;
            var list = new List<(int, int)>();
            for (int i = 0; i < 25; i++) list.Add((cols[i] + 1, cols[i + 1] - cols[i] - 1));
            // Z: up to the next mark, else to its last inked column
            int zx = cols[25] + 1, zEnd = cols.Count > 26 ? cols[26] : zx;
            if (cols.Count <= 26)
                for (int x = zx; x < Math.Min(b.Width, zx + 12); x++)
                    for (int y = 89; y <= 94; y++) if (b.GetPixel(x, y).ToArgb() != bg) zEnd = x + 1;
            list.Add((zx, Math.Max(1, zEnd - zx)));
            if (list.Any(l => l.Item2 <= 0 || l.Item2 > 12)) return null;
            return _letters = list.ToArray();
        }
    }

    const int SpaceW = 5;

    /// <summary>Width of a title in the skin's title letters (skin pixels).</summary>
    public int GenTextWidth(string text) =>
        GenLetters is { } l ? text.ToUpperInvariant().Sum(c => c is >= 'A' and <= 'Z' ? l[c - 'A'].w : SpaceW) : 0;

    /// <summary>Draws a title in the skin's title letters, lit or dim, its top-left at (x, y).</summary>
    public void DrawGenText(Graphics g, string text, int x, int y, bool active)
    {
        if (GenLetters is not { } l) return;
        foreach (var c in text.ToUpperInvariant())
        {
            if (c is >= 'A' and <= 'Z')
            {
                var (sx, w) = l[c - 'A'];
                Draw(g, "gen", sx, active ? 88 : 96, w, 7, x, y);
                x += w;
            }
            else x += SpaceW;
        }
    }

    public Bitmap? Get(string name) => _bmp.TryGetValue(name, out var b) ? b : _fallback?.Get(name);

    /// <summary>Draws part of one of the skin's bitmaps (all coordinates in skin pixels).</summary>
    public void Draw(Graphics g, string bmp, int sx, int sy, int w, int h, int dx, int dy)
    {
        var b = Get(bmp);
        if (b == null) return;
        // a smaller bitmap than the standard one: take the part that exists (as the originals do)
        if (sx >= b.Width || sy >= b.Height) return;
        w = Math.Min(w, b.Width - sx); h = Math.Min(h, b.Height - sy);
        if (w <= 0 || h <= 0) return;
        g.DrawImage(b, new Rectangle(dx, dy, w, h), sx, sy, w, h, GraphicsUnit.Pixel);
    }

    public Color Pixel(string bmp, int x, int y, Color fallback)
    {
        var b = Get(bmp);
        return b != null && x < b.Width && y < b.Height ? b.GetPixel(x, y) : fallback;
    }

    static string Latin1(byte[] b) => Encoding.Latin1.GetString(b);

    static Dictionary<string, string> ParseIni(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var l = raw.Trim();
            int eq = l.IndexOf('=');
            if (eq > 0) d[l[..eq].Trim()] = l[(eq + 1)..].Trim();
        }
        return d;
    }

    static Color Col(Dictionary<string, string> ini, string key, Color def)
    {
        if (!ini.TryGetValue(key, out var v)) return def;
        v = v.TrimStart('#');
        return v.Length >= 6 && int.TryParse(v[..6], NumberStyles.HexNumber, null, out var rgb)
            ? Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255) : def;
    }

    static void ParseVisColors(string text, Color[] colors)
    {
        int i = 0;
        foreach (var line in text.Split('\n'))
        {
            if (i >= colors.Length) break;
            var m = Regex.Match(line, @"^\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)");
            if (!m.Success) continue;
            colors[i++] = Color.FromArgb(Math.Min(255, int.Parse(m.Groups[1].Value)),
                Math.Min(255, int.Parse(m.Groups[2].Value)), Math.Min(255, int.Parse(m.Groups[3].Value)));
        }
    }

    static Color[] DefaultVisColors()
    {
        int[] v = { 0,0,0, 24,33,41, 239,49,16, 206,41,16, 214,90,0, 214,102,0, 214,115,0, 198,123,8, 222,165,24,
            214,181,33, 189,222,41, 148,222,33, 41,206,16, 50,190,16, 57,181,16, 49,156,8, 41,148,0, 24,132,8,
            255,255,255, 214,214,222, 181,189,189, 160,170,175, 148,156,165, 150,150,150 };
        var c = new Color[24];
        for (int i = 0; i < 24; i++) c[i] = Color.FromArgb(v[i * 3], v[i * 3 + 1], v[i * 3 + 2]);
        return c;
    }

    public void Dispose()
    {
        foreach (var b in _bmp.Values) b.Dispose();
        _bmp.Clear();
    }
}

/// <summary>The general windows' colours (genex.bmp).</summary>
public sealed record GenColors(Color ItemBg, Color ItemFg, Color WinBg, Color ButtonText, Color WinText,
    Color Divider, Color SelBg, Color HeadBg, Color HeadText, Color ScrollFg, Color ScrollBg);

/// <summary>The skin's 5×6 pixel font (text.bmp).</summary>
public static class SkinText
{
    public const int CharW = 5, CharH = 6;
    const string Row0 = "abcdefghijklmnopqrstuvwxyz\"@";
    const string Row1 = "0123456789….:()-'!_+\\/[]^&%,=$#";

    static (int col, int row) Map(char c)
    {
        c = char.ToLowerInvariant(c);
        int i = Row0.IndexOf(c);
        if (i >= 0) return (i, 0);
        i = Row1.IndexOf(c);
        if (i >= 0) return (i, 1);
        return c switch
        {
            'å' => (0, 2), 'ö' => (1, 2), 'ä' => (2, 2), '?' => (3, 2), '*' => (4, 2),
            '<' or '{' => (22, 1), '>' or '}' => (23, 1), ';' => (12, 1), '|' => (20, 1), '`' => (16, 1), '~' => (15, 1),
            _ => (30, 0),   // space
        };
    }

    /// <summary>Accents removed (é → e), so names in any Latin language show.</summary>
    public static string Simplify(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (c is 'å' or 'ö' or 'ä' or 'Å' or 'Ö' or 'Ä') { sb.Append(c); continue; }
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static void Draw(Graphics g, Skin skin, string text, int x, int y)
    {
        for (int i = 0; i < text.Length; i++)
        {
            var (col, row) = Map(text[i]);
            skin.Draw(g, "text", col * CharW, row * CharH, CharW, CharH, x + i * CharW, y);
        }
    }

    /// <summary>The text drawn once into its own bitmap (for the scrolling title).</summary>
    public static Bitmap Strip(Skin skin, string text)
    {
        var b = new Bitmap(Math.Max(1, text.Length * CharW), CharH, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(b);
        Draw(g, skin, text, 0, 0);
        return b;
    }
}
