using System.Drawing;
using System.Drawing.Drawing2D;
// crop <bmp> x y w h scale out.png   : enlarged crop with a 1px grid every pixel
var a = args;
if (a[0] == "crop")
{
    using var src = new Bitmap(a[1]);
    int x = int.Parse(a[2]), y = int.Parse(a[3]), w = int.Parse(a[4]), h = int.Parse(a[5]), s = int.Parse(a[6]);
    using var dst = new Bitmap(w * s, h * s);
    using var g = Graphics.FromImage(dst);
    g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half;
    g.DrawImage(src, new Rectangle(0, 0, w * s, h * s), x, y, w, h, GraphicsUnit.Pixel);
    using var pen = new Pen(Color.FromArgb(60, 255, 0, 255));
    for (int i = 0; i <= w; i++) g.DrawLine(pen, i * s, 0, i * s, h * s);
    for (int j = 0; j <= h; j++) g.DrawLine(pen, 0, j * s, w * s, j * s);
    using var tick = new Pen(Color.Red);
    for (int i = 0; i <= w; i += 10) g.DrawLine(tick, i * s, 0, i * s, 4);
    dst.Save(a[7]);
    Console.WriteLine($"{a[1]}: {src.Width}x{src.Height} {src.PixelFormat}");
}

if (a[0] == "dump")
{
    // dump <bmp> x y w h : one char per pixel, legend of colours
    using var src = new Bitmap(a[1]);
    int x = int.Parse(a[2]), y = int.Parse(a[3]), w = int.Parse(a[4]), h = int.Parse(a[5]);
    var map = new Dictionary<int, char>(); const string sym = ".abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
    var lines = new List<string>();
    for (int j = 0; j < h; j++)
    {
        var sb = new System.Text.StringBuilder($"{y + j,3} ");
        for (int i = 0; i < w; i++)
        {
            int c = src.GetPixel(x + i, y + j).ToArgb() & 0xFFFFFF;
            if (!map.TryGetValue(c, out var ch)) { ch = map.Count < sym.Length ? sym[map.Count] : '?'; map[c] = ch; }
            sb.Append(ch);
        }
        lines.Add(sb.ToString());
    }
    var hdr = new System.Text.StringBuilder("    ");
    for (int i = 0; i < w; i++) hdr.Append((x + i) % 10 == 0 ? '|' : ' ');
    Console.WriteLine(hdr); foreach (var l in lines) Console.WriteLine(l);
    foreach (var (c, ch) in map) Console.WriteLine($"{ch}={c:X6}");
}

if (a[0] == "mask")
{
    // mask <bmp> x y w h : '#' bright, '+' mid, '.' dark (relative to the darkest pixel of each row)
    using var src = new Bitmap(a[1]);
    int x = int.Parse(a[2]), y = int.Parse(a[3]), w = int.Parse(a[4]), h = int.Parse(a[5]);
    var hdr = new System.Text.StringBuilder("    ");
    for (int i = 0; i < w; i++) hdr.Append((x + i) % 10 == 0 ? (char)('0' + (x + i) / 10 % 10) : ' ');
    Console.WriteLine(hdr);
    for (int j = 0; j < h; j++)
    {
        var sb = new System.Text.StringBuilder($"{y + j,3} ");
        for (int i = 0; i < w; i++)
        {
            var c = src.GetPixel(x + i, y + j); int l = (c.R * 3 + c.G * 6 + c.B) / 10;
            sb.Append(l > 170 ? '#' : l > 110 ? '+' : '.');
        }
        Console.WriteLine(sb);
    }
}

if (a[0] == "rebrand") Rebrand.Run(a[1], a[2]);
if (a[0] == "eqtitle") Rebrand.EqTitle(a[1], a[2]);

static class Rebrand
{
    // (bitmap, first text row, W first col, W last col, text last col, bg col left, bg col right)
    static readonly (string bmp, int row, int w0, int w1, int end, int bgL, int bgR)[] Spots =
    {
        ("titlebar.bmp", 5, 145, 152, 183, 142, 187),   // main title, active
        ("titlebar.bmp", 20, 145, 152, 183, 142, 187),  // main title, inactive
        ("titlebar.bmp", 34, 47, 54, 85, 44, 88),       // shade bar, active
        ("titlebar.bmp", 47, 47, 54, 85, 44, 88),       // shade bar, inactive
        ("eqmain.bmp", 139, 95, 102, 187, 92, 190),
        ("eqmain.bmp", 154, 95, 102, 187, 92, 190),
        ("pledit.bmp", 5, 33, 40, 119, 30, 121),
        ("pledit.bmp", 26, 33, 40, 119, 30, 121),
        ("video.bmp", 5, 41, 48, 111, 38, 113),
        ("video.bmp", 26, 41, 48, 111, 38, 113),
        ("mb.bmp", 5, 32, 39, 120, 29, 122),
        ("mb.bmp", 26, 32, 39, 120, 29, 122),
    };
    const int Rows = 6;

    static double Lum(Color c) => c.R * 0.3 + c.G * 0.59 + c.B * 0.11;
    static Color Lerp(Color a, Color b, double t) { t = Math.Clamp(t, 0, 1); return Color.FromArgb(
        (int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t)); }

    // background at (x, y): blend of the two plain columns either side of the text
    static Color Bg(Bitmap b, int x, int y, int bgL, int bgR) =>
        Lerp(b.GetPixel(bgL, y), b.GetPixel(bgR, y), (x - bgL) / (double)(bgR - bgL));

    static Color TextColor(Bitmap b, int row, int x0, int x1)
    {
        Color best = Color.Black;
        for (int y = row; y < row + Rows; y++) for (int x = x0; x <= x1; x++) { var c = b.GetPixel(x, y); if (Lum(c) > Lum(best)) best = c; }
        return best;
    }

    static double[,] Alpha(Bitmap b, int row, int x0, int x1, int bgL, int bgR, Color fg)
    {
        var a = new double[x1 - x0 + 1, Rows];
        for (int x = x0; x <= x1; x++) for (int j = 0; j < Rows; j++)
        {
            var bg = Bg(b, x, row + j, bgL, bgR);
            double d = Lum(fg) - Lum(bg);
            a[x - x0, j] = d <= 1 ? 0 : Math.Clamp((Lum(b.GetPixel(x, row + j)) - Lum(bg)) / d, 0, 1);
        }
        return a;
    }

    /// <summary>"RINAMP EQUALIZER" -> "EQUALIZER": keeps the last word of the equalizer's titles, centred.</summary>
    public static void EqTitle(string inWsz, string outWsz)
    {
        var files = ReadZip(inWsz);
        using var ms0 = new MemoryStream(files["eqmain.bmp"].data);
        using var b0 = new Bitmap(ms0);
        var b = new Bitmap(b0);
        foreach (int row in new[] { 139, 154 })
        {
            const int x0 = 95, x1 = 187, bgL = 92, bgR = 190;
            var fg = TextColor(b, row, x0, x1);
            var al = Alpha(b, row, x0, x1, bgL, bgR, fg);
            bool Ink(int i) { for (int j = 0; j < Rows; j++) if (al[i, j] > 0.2) return true; return false; }
            int first = -1, last = -1, gapAt = -1, gapLen = 0, run = 0;
            for (int i = 0; i < al.GetLength(0); i++)
            {
                if (Ink(i))
                {
                    if (first >= 0 && run > gapLen) { gapLen = run; gapAt = i; }
                    if (first < 0) first = i;
                    last = i; run = 0;
                }
                else if (first >= 0) run++;
            }
            if (gapAt < 0 || gapLen < 3) { Console.WriteLine($"row {row}: one word already"); continue; }
            int w = last - gapAt + 1;
            int centre = x0 + (first + last) / 2;
            int start = centre - w / 2;
            for (int x = x0; x <= x1; x++) for (int j = 0; j < Rows; j++) b.SetPixel(x, row + j, Bg(b, x, row + j, bgL, bgR));
            for (int i = 0; i < w; i++) for (int j = 0; j < Rows; j++)
            {
                double v = al[gapAt + i, j];
                if (v > 0) b.SetPixel(start + i, row + j, Lerp(Bg(b, start + i, row + j, bgL, bgR), fg, v));
            }
            Console.WriteLine($"eqmain row {row}: text {x0 + first}-{x0 + last}, gap of {gapLen} before {x0 + gapAt} -> {start}-{start + w - 1}");
        }
        files["eqmain.bmp"] = (files["eqmain.bmp"].name, Bmp24(b));
        b.Dispose();
        WriteZip(outWsz, files);
    }

    static Dictionary<string, (string name, byte[] data)> ReadZip(string wsz)
    {
        var files = new Dictionary<string, (string name, byte[] data)>(StringComparer.OrdinalIgnoreCase);
        using var z = System.IO.Compression.ZipFile.OpenRead(wsz);
        foreach (var e in z.Entries)
        {
            if (e.FullName.EndsWith('/')) continue;
            using var es = e.Open(); using var ms = new MemoryStream(); es.CopyTo(ms);
            files[Path.GetFileName(e.FullName)] = (e.FullName, ms.ToArray());
        }
        return files;
    }

    static byte[] Bmp24(Bitmap b)
    {
        using var b24 = new Bitmap(b.Width, b.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(b24)) g.DrawImage(b, new Rectangle(0, 0, b.Width, b.Height));
        using var ms = new MemoryStream(); b24.Save(ms, System.Drawing.Imaging.ImageFormat.Bmp);
        return ms.ToArray();
    }

    static void WriteZip(string wsz, Dictionary<string, (string name, byte[] data)> files)
    {
        var tmp = wsz + ".tmp";
        if (File.Exists(tmp)) File.Delete(tmp);
        using (var outZ = System.IO.Compression.ZipFile.Open(tmp, System.IO.Compression.ZipArchiveMode.Create))
            foreach (var (_, (name, data)) in files)
            {
                var e = outZ.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal);
                using var es = e.Open(); es.Write(data);
            }
        File.Move(tmp, wsz, overwrite: true);
    }

    public static void Run(string inWsz, string outWsz)
    {
        var files = new Dictionary<string, (string name, byte[] data)>(StringComparer.OrdinalIgnoreCase);
        using (var z = System.IO.Compression.ZipFile.OpenRead(inWsz))
            foreach (var e in z.Entries)
            {
                if (e.FullName.EndsWith('/')) continue;
                using var es = e.Open(); using var ms = new MemoryStream(); es.CopyTo(ms);
                files[Path.GetFileName(e.FullName)] = (e.FullName, ms.ToArray());
            }

        Bitmap Load(string n) { using var ms = new MemoryStream(files[n].data); using var b0 = new Bitmap(ms); return new Bitmap(b0); }
        var bmps = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

        // the R: last letter of EQUALIZER in the active equalizer title
        var eq = Load("eqmain.bmp");
        var eqFg = TextColor(eq, 139, 95, 187);
        var eqA = Alpha(eq, 139, 95, 187, 92, 190, eqFg);
        int rStart = 182 - 95, rW = 6;                     // the R is x 182..187
        var rA = new double[rW, Rows];
        for (int i = 0; i < rW; i++) for (int j = 0; j < Rows; j++) rA[i, j] = eqA[rStart + i, j];
        Console.WriteLine($"R glyph: {rW} px wide");
        eq.Dispose();

        foreach (var (bmpName, row, w0, w1, end, bgL, bgR) in Spots)
        {
            if (!files.ContainsKey(bmpName)) continue;
            if (!bmps.TryGetValue(bmpName, out var b)) bmps[bmpName] = b = Load(bmpName);
            var fg = TextColor(b, row, w0, end);
            var restA = Alpha(b, row, w1 + 1, end, bgL, bgR, fg);       // gap + "INAMP ..."
            int oldW = end - w0 + 1, newW = oldW - (w1 - w0 + 1) + rW;
            int start = w0 + (oldW - newW) / 2;
            for (int x = w0; x <= end; x++) for (int j = 0; j < Rows; j++) b.SetPixel(x, row + j, Bg(b, x, row + j, bgL, bgR));
            void Put(int x, int j, double al) { if (al > 0) b.SetPixel(x, row + j, Lerp(Bg(b, x, row + j, bgL, bgR), fg, al)); }
            for (int i = 0; i < rW; i++) for (int j = 0; j < Rows; j++) Put(start + i, j, rA[i, j]);
            for (int i = 0; i < restA.GetLength(0); i++) for (int j = 0; j < Rows; j++) Put(start + rW + i, j, restA[i, j]);
            Console.WriteLine($"{bmpName} row {row}: fg #{fg.ToArgb() & 0xFFFFFF:X6}, text {w0}-{end} -> {start}-{start + newW - 1}");
        }

        foreach (var (n, b) in bmps)
        {
            using var b24 = new Bitmap(b.Width, b.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(b24)) g.DrawImage(b, new Rectangle(0, 0, b.Width, b.Height));
            using var ms = new MemoryStream(); b24.Save(ms, System.Drawing.Imaging.ImageFormat.Bmp);
            files[n] = (files[n].name, ms.ToArray());
            b.Dispose();
        }
        if (File.Exists(outWsz)) File.Delete(outWsz);
        using var outZ = System.IO.Compression.ZipFile.Open(outWsz, System.IO.Compression.ZipArchiveMode.Create);
        foreach (var (_, (name, data)) in files)
        {
            var e = outZ.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal);
            using var es = e.Open(); es.Write(data);
        }
    }
}
