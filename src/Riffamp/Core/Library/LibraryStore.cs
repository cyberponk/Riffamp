using System.Text;

namespace Riffamp.Core.Library;

/// <summary>
/// The library on disk: one binary file (Riffamp's library.dat). Strings that repeat (folders,
/// artists, albums, genres) are written once in a table and referenced by number, so loading
/// thousands of songs is one sequential read and the strings come back shared.
/// </summary>
public static class LibraryStore
{
    const uint Magic = 0x424C4E52;   // "RNLB"
    const int Version = 1;

    public static void Save(string file, IReadOnlyList<Track> tracks)
    {
        var pool = new List<string>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        int Ref(string s)
        {
            if (!index.TryGetValue(s, out var i)) { i = pool.Count; pool.Add(s); index[s] = i; }
            return i;
        }
        foreach (var t in tracks) { Ref(t.Dir); Ref(t.Artist); Ref(t.Album); Ref(t.AlbumArtist); Ref(t.Genre); }

        var tmp = file + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        using (var w = new BinaryWriter(fs, Encoding.UTF8))
        {
            w.Write(Magic);
            w.Write(Version);
            w.Write7BitEncodedInt(pool.Count);
            foreach (var s in pool) w.Write(s);
            w.Write7BitEncodedInt(tracks.Count);
            foreach (var t in tracks)
            {
                w.Write7BitEncodedInt(index[t.Dir]);
                w.Write(t.Name);
                w.Write7BitEncodedInt64(t.Size);
                w.Write(t.MTime);
                w.Write(t.Title);
                w.Write7BitEncodedInt(index[t.Artist]);
                w.Write7BitEncodedInt(index[t.Album]);
                w.Write7BitEncodedInt(index[t.AlbumArtist]);
                w.Write7BitEncodedInt(index[t.Genre]);
                w.Write7BitEncodedInt(t.Year);
                w.Write7BitEncodedInt(t.TrackNo);
                w.Write7BitEncodedInt(t.Disc);
                w.Write7BitEncodedInt(t.DurationMs);
                w.Write7BitEncodedInt(t.Bitrate);
                w.Write7BitEncodedInt(t.SampleRate);
                w.Write(t.Channels);
                w.Write((byte)(t.HasCover ? 1 : 0));
                w.Write(t.Added);
                w.Write(t.LastPlayed);
                w.Write7BitEncodedInt(t.PlayCount);
                w.Write(t.Rating);
            }
        }
        File.Move(tmp, file, true);
    }

    public static List<Track> Load(string file)
    {
        var list = new List<Track>();
        if (!File.Exists(file)) return list;
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        using var r = new BinaryReader(fs, Encoding.UTF8);
        if (r.ReadUInt32() != Magic || r.ReadInt32() != Version) return list;   // another format: rescan
        var pool = new string[r.Read7BitEncodedInt()];
        for (int i = 0; i < pool.Length; i++) pool[i] = r.ReadString();
        int n = r.Read7BitEncodedInt();
        list.Capacity = n;
        for (int i = 0; i < n; i++)
        {
            var t = new Track { Dir = pool[r.Read7BitEncodedInt()], Name = r.ReadString() };
            t.Size = r.Read7BitEncodedInt64();
            t.MTime = r.ReadInt64();
            t.Title = r.ReadString();
            t.Artist = pool[r.Read7BitEncodedInt()];
            t.Album = pool[r.Read7BitEncodedInt()];
            t.AlbumArtist = pool[r.Read7BitEncodedInt()];
            t.Genre = pool[r.Read7BitEncodedInt()];
            t.Year = r.Read7BitEncodedInt();
            t.TrackNo = r.Read7BitEncodedInt();
            t.Disc = r.Read7BitEncodedInt();
            t.DurationMs = r.Read7BitEncodedInt();
            t.Bitrate = r.Read7BitEncodedInt();
            t.SampleRate = r.Read7BitEncodedInt();
            t.Channels = r.ReadByte();
            t.HasCover = r.ReadByte() != 0;
            t.Added = r.ReadInt64();
            t.LastPlayed = r.ReadInt64();
            t.PlayCount = r.Read7BitEncodedInt();
            t.Rating = r.ReadByte();
            list.Add(t);
        }
        return list;
    }
}
