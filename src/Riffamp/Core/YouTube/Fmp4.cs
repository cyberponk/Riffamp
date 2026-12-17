using System.Buffers.Binary;

namespace Riffamp.Core.YouTube;

/// <summary>
/// YouTube's audio comes as fragmented MP4 (DASH: a header, then moof/mdat pieces), which Windows'
/// own decoder doesn't read. This copies its AAC frames out as a plain ADTS .aac stream, which Windows
/// plays and seeks: the audio is untouched, only the wrapping changes.
/// </summary>
public static class Fmp4
{
    public static byte[] ToAdts(ReadOnlySpan<byte> d)
    {
        byte[]? asc = null;
        uint defaultSize = 0;
        var outp = new MemoryStream(d.Length + d.Length / 40);
        Walk(d, 0, d.Length, ref asc, ref defaultSize, outp);
        if (asc == null) throw new InvalidDataException("no AAC setup in the file");
        if (outp.Length == 0) throw new InvalidDataException("no audio in the file");
        return outp.ToArray();
    }

    static readonly HashSet<string> Containers = ["moov", "trak", "mdia", "minf", "stbl", "mvex"];

    static void Walk(ReadOnlySpan<byte> d, int o, int end, ref byte[]? asc, ref uint defaultSize, MemoryStream outp)
    {
        while (o + 8 <= end)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(d[o..]);
            var type = System.Text.Encoding.ASCII.GetString(d.Slice(o + 4, 4));
            int hdr = 8;
            if (size == 1) { size = (long)BinaryPrimitives.ReadUInt64BigEndian(d[(o + 8)..]); hdr = 16; }
            else if (size == 0) size = end - o;
            if (size < hdr || o + size > end) break;
            int body = o + hdr, next = (int)(o + size);
            if (Containers.Contains(type)) Walk(d, body, next, ref asc, ref defaultSize, outp);
            else if (type == "stsd") asc ??= FindAsc(d[body..next]);
            else if (type == "trex") defaultSize = BinaryPrimitives.ReadUInt32BigEndian(d[(body + 16)..]);
            else if (type == "moof")
            {
                if (asc == null) throw new InvalidDataException("audio before its setup");
                Fragment(d, o, next, asc, defaultSize, outp);
            }
            o = next;
        }
    }

    /// <summary>Copies one fragment's frames: their sizes are in moof/traf/trun, the bytes after it.</summary>
    static void Fragment(ReadOnlySpan<byte> d, int moof, int moofEnd, byte[] asc, uint defaultSize, MemoryStream outp)
    {
        uint fragDefault = defaultSize;
        long baseOffset = moof;
        foreach (var (type, b, e) in Boxes(d, moof + 8, moofEnd))
        {
            if (type != "traf") continue;
            foreach (var (t2, b2, e2) in Boxes(d, b, e))
            {
                uint flags = BinaryPrimitives.ReadUInt32BigEndian(d[b2..]) & 0xFFFFFF;
                int p = b2 + 4;
                if (t2 == "tfhd")
                {
                    p += 4;                                   // track id
                    if ((flags & 0x1) != 0) { baseOffset = (long)BinaryPrimitives.ReadUInt64BigEndian(d[p..]); p += 8; }
                    if ((flags & 0x2) != 0) p += 4;           // description index
                    if ((flags & 0x8) != 0) p += 4;           // default duration
                    if ((flags & 0x10) != 0) fragDefault = BinaryPrimitives.ReadUInt32BigEndian(d[p..]);
                }
                else if (t2 == "trun")
                {
                    int count = (int)BinaryPrimitives.ReadUInt32BigEndian(d[p..]); p += 4;
                    long data = baseOffset;
                    if ((flags & 0x1) != 0) { data = baseOffset + BinaryPrimitives.ReadInt32BigEndian(d[p..]); p += 4; }
                    else data = MdatAfter(d, moofEnd);
                    if ((flags & 0x4) != 0) p += 4;
                    for (int i = 0; i < count; i++)
                    {
                        if ((flags & 0x100) != 0) p += 4;
                        uint size = fragDefault;
                        if ((flags & 0x200) != 0) { size = BinaryPrimitives.ReadUInt32BigEndian(d[p..]); p += 4; }
                        if ((flags & 0x400) != 0) p += 4;
                        if ((flags & 0x800) != 0) p += 4;
                        if (data + size > d.Length) return;
                        WriteAdts(outp, asc, d.Slice((int)data, (int)size));
                        data += size;
                    }
                }
            }
        }
    }

    static long MdatAfter(ReadOnlySpan<byte> d, int o)
    {
        foreach (var (type, b, _) in Boxes(d, o, d.Length)) if (type == "mdat") return b;
        return d.Length;
    }

    static List<(string type, int body, int end)> Boxes(ReadOnlySpan<byte> d, int o, int end)
    {
        var list = new List<(string, int, int)>();
        while (o + 8 <= end)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(d[o..]);
            int hdr = 8;
            if (size == 1) { size = (long)BinaryPrimitives.ReadUInt64BigEndian(d[(o + 8)..]); hdr = 16; }
            else if (size == 0) size = end - o;
            if (size < hdr || o + size > end) break;
            list.Add((System.Text.Encoding.ASCII.GetString(d.Slice(o + 4, 4)), o + hdr, (int)(o + size)));
            o += (int)size;
        }
        return list;
    }

    /// <summary>The AudioSpecificConfig: descriptor tag 5 inside the sample description's esds.</summary>
    static byte[]? FindAsc(ReadOnlySpan<byte> stsd)
    {
        int e = stsd.IndexOf("esds"u8);
        if (e < 0) return null;
        for (int i = e + 8; i < stsd.Length - 2; i++)
        {
            if (stsd[i] != 5) continue;
            int j = i + 1, len = 0;
            for (int k = 0; k < 4 && j < stsd.Length; k++) { byte b = stsd[j++]; len = (len << 7) | (b & 0x7F); if ((b & 0x80) == 0) break; }
            if (len >= 2 && j + 2 <= stsd.Length) return stsd.Slice(j, 2).ToArray();
        }
        return null;
    }

    static void WriteAdts(MemoryStream o, byte[] asc, ReadOnlySpan<byte> frame)
    {
        int objectType = asc[0] >> 3;                                    // 2 = AAC LC
        int freq = ((asc[0] & 7) << 1) | (asc[1] >> 7);
        int channels = (asc[1] >> 3) & 15;
        int profile = Math.Clamp(objectType, 1, 4) - 1;                  // HE-AAC is carried as LC: its base layer
        int len = frame.Length + 7;
        Span<byte> h =
        [
            0xFF, 0xF1,
            (byte)((profile << 6) | (freq << 2) | (channels >> 2)),
            (byte)(((channels & 3) << 6) | (len >> 11)),
            (byte)((len >> 3) & 0xFF),
            (byte)(((len & 7) << 5) | 0x1F),
            0xFC,
        ];
        o.Write(h);
        o.Write(frame);
    }
}
