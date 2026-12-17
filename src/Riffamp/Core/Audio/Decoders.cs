using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NAudio.Wave;

namespace Riffamp.Core.Audio;

/// <summary>
/// The formats Windows can't play, with the small official decoders in Riffamp's Decoders folder
/// (see Decoders\README.txt): Monkey's Audio (.ape) is read directly through its DLL; WavPack (.wv),
/// Musepack (.mpc) and SNES music (.spc) are decoded once into a WAV in the cache
/// (<c>Cache\Decoded</c>, at most <see cref="CacheCap"/>, the least recently played go first).
/// </summary>
public static class Decoders
{
    const long CacheCap = 1L << 30;
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "Decoders");
    static string CacheDir => Path.Combine(AppPaths.DataDir, "Cache", "Decoded");

    public static bool IsApe(string path) => Path.GetExtension(path).Equals(".ape", StringComparison.OrdinalIgnoreCase);

    /// <summary>Played from a WAV made first (WavPack, Musepack, SNES music).</summary>
    public static bool NeedsDecoding(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".wv" or ".mpc" or ".mp+" or ".mpp" or ".spc";

    static readonly Dictionary<string, Task<string>> Busy = new();

    /// <summary>The song as a WAV in the cache (made now if it isn't there yet).</summary>
    public static Task<string> DecodedFile(string path)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new FileNotFoundException("The file is not there anymore", path);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{path.ToLowerInvariant()}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}")))[..20];
        var wav = Path.Combine(CacheDir, key + ".wav");
        if (File.Exists(wav)) { try { File.SetLastAccessTimeUtc(wav, DateTime.UtcNow); } catch { } return Task.FromResult(wav); }
        lock (Busy)
        {
            if (Busy.TryGetValue(wav, out var t)) return t;
            t = Task.Run(() => Decode(path, wav));
            Busy[wav] = t;
            t.ContinueWith(_ => { lock (Busy) Busy.Remove(wav); }, TaskScheduler.Default);
            return t;
        }
    }

    static string Decode(string path, string wav)
    {
        Directory.CreateDirectory(CacheDir);
        Prune();
        var part = wav[..^4] + ".part.wav";
        string? temp = null;
        try
        {
            // the old command-line decoders read 8-bit file names: a name with other letters goes in a copy
            var input = path;
            if (!path.All(c => c < 128))
            {
                temp = Path.Combine(CacheDir, "in-" + Path.GetFileNameWithoutExtension(wav) + Path.GetExtension(path));
                File.Copy(path, temp, overwrite: true);
                input = temp;
            }
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".spc")
            {
                var tag = Spc.Read(path);
                Run("spc2wav.exe", input, part, tag?.LengthMs.ToString() ?? "180000", tag?.FadeMs.ToString() ?? "5000");
            }
            else if (ext == ".wv") Run("wvunpack.exe", "-y", "-q", "-z0", input, "-o", part);
            else Run("mpcdec.exe", input, part);
            if (!File.Exists(part) || new FileInfo(part).Length < 64) throw new InvalidDataException("the decoder made no sound");
            File.Move(part, wav, overwrite: true);
            return wav;
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { }
            try { if (temp != null) File.Delete(temp); } catch { }
        }
    }

    static void Run(string exe, params string[] args)
    {
        var file = Path.Combine(Dir, exe);
        if (!File.Exists(file)) throw new FileNotFoundException($"{exe} is missing from Riffamp's Decoders folder");
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        _ = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(180_000)) { try { p.Kill(); } catch { } throw new TimeoutException(exe + " took too long"); }
        if (p.ExitCode != 0)
        {
            var msg = err.Result.Trim().Split('\n').LastOrDefault(l => l.Trim().Length > 0)?.Trim();
            throw new InvalidDataException($"{exe} could not decode it" + (msg is { Length: > 0 } ? ": " + msg : $" (code {p.ExitCode})"));
        }
    }

    static void Prune()
    {
        try
        {
            var files = new DirectoryInfo(CacheDir).GetFiles("*.wav").OrderByDescending(f => f.LastAccessTimeUtc).ToList();
            long total = 0;
            foreach (var f in files)
            {
                total += f.Length;
                if (total > CacheCap) try { f.Delete(); } catch { }
            }
        }
        catch { }
    }
}

/// <summary>Monkey's Audio, read with its own library (MACDll64.dll): plays at once and seeks.</summary>
public sealed class ApeReader : WaveStream
{
    const string Dll = "MACDll64.dll";
    [DllImport(Dll, CharSet = CharSet.Unicode)] static extern IntPtr c_APEDecompress_CreateW(string file, out int error);
    [DllImport(Dll)] static extern void c_APEDecompress_Destroy(IntPtr h);
    [DllImport(Dll)] static extern int c_APEDecompress_GetData(IntPtr h, IntPtr buffer, long blocks, out long retrieved);
    [DllImport(Dll)] static extern int c_APEDecompress_Seek(IntPtr h, long block);
    [DllImport(Dll)] static extern long c_APEDecompress_GetInfo(IntPtr h, int field, long p1 = 0, long p2 = 0);

    static ApeReader() => NativeLibrary.SetDllImportResolver(typeof(ApeReader).Assembly, (name, asm, path) =>
        name == Dll && NativeLibrary.TryLoad(Path.Combine(Decoders.Dir, Dll), out var h) ? h : IntPtr.Zero);

    IntPtr _h;
    readonly WaveFormat _format;
    readonly long _blocks;
    long _block;

    public ApeReader(string path)
    {
        _h = c_APEDecompress_CreateW(path, out int err);
        if (_h == IntPtr.Zero) throw new InvalidDataException($"Monkey's Audio could not open it (error {err})");
        int rate = (int)c_APEDecompress_GetInfo(_h, 1003), bits = (int)c_APEDecompress_GetInfo(_h, 1004), ch = (int)c_APEDecompress_GetInfo(_h, 1006);
        _blocks = c_APEDecompress_GetInfo(_h, 2002);
        if (rate <= 0 || ch <= 0 || bits is not (8 or 16 or 24 or 32)) { Dispose(true); throw new InvalidDataException("unsupported Monkey's Audio format"); }
        _format = new WaveFormat(rate, bits, ch);
    }

    public override WaveFormat WaveFormat => _format;
    public override long Length => _blocks * _format.BlockAlign;

    public override long Position
    {
        get => _block * _format.BlockAlign;
        set
        {
            long b = Math.Clamp(value / _format.BlockAlign, 0, _blocks);
            if (_h != IntPtr.Zero && c_APEDecompress_Seek(_h, b) == 0) _block = b;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_h == IntPtr.Zero) return 0;
        long want = count / _format.BlockAlign;
        if (want <= 0) return 0;
        var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            if (c_APEDecompress_GetData(_h, pin.AddrOfPinnedObject() + offset, want, out long got) != 0) return 0;
            _block += got;
            return (int)(got * _format.BlockAlign);
        }
        finally { pin.Free(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (_h != IntPtr.Zero) { c_APEDecompress_Destroy(_h); _h = IntPtr.Zero; }
        base.Dispose(disposing);
    }
}

/// <summary>A SNES music file's ID666 tag: song, game, artist, and how long to play it.</summary>
public sealed record Spc(string Title, string Game, string Artist, int LengthMs, int FadeMs)
{
    public static Spc? Read(string path)
    {
        try
        {
            var b = new byte[0xD2];
            using (var f = File.OpenRead(path))
            {
                if (f.Length < 0x10200 || f.Read(b, 0, b.Length) < b.Length) return null;
            }
            if (Encoding.ASCII.GetString(b, 0, 27) != "SNES-SPC700 Sound File Data") return null;
            string Str(int at, int len)
            {
                int n = Array.IndexOf(b, (byte)0, at, len);
                return Encoding.Latin1.GetString(b, at, (n < 0 ? at + len : n) - at).Trim();
            }
            if (b[0x23] != 26) return new Spc("", "", "", 180_000, 5_000);   // no tag
            // two layouts: text numbers, or binary ones (the artist then starts a byte earlier)
            bool text = Enumerable.Range(0xA9, 3).All(i => b[i] == 0 || b[i] is >= (byte)'0' and <= (byte)'9')
                        && Enumerable.Range(0xAC, 5).All(i => b[i] == 0 || b[i] is >= (byte)'0' and <= (byte)'9');
            int secs, fade; string artist;
            if (text)
            {
                int.TryParse(Str(0xA9, 3), out secs);
                int.TryParse(Str(0xAC, 5), out fade);
                artist = Str(0xB1, 32);
            }
            else
            {
                secs = b[0xA9] | b[0xAA] << 8 | b[0xAB] << 16;
                fade = b[0xAC] | b[0xAD] << 8 | b[0xAE] << 16 | b[0xAF] << 24;
                artist = Str(0xB0, 32);
            }
            if (secs < 10 || secs > 1800) secs = 180;   // missing or clearly wrong: three minutes
            if (fade < 0 || fade > 60_000) fade = 5_000;
            return new Spc(Str(0x2E, 32), Str(0x4E, 32), artist, secs * 1000, fade);
        }
        catch { return null; }
    }
}
