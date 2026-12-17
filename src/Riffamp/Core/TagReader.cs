using System.Collections.Concurrent;

namespace Riffamp.Core;

public static class TagReader
{
    public static void Fill(PlaylistItem item)
    {
        if (item.IsUrl) { item.TagsLoaded = true; return; }
        if (Audio.Spc.Read(item.Path) is { } spc && Path.GetExtension(item.Path).Equals(".spc", StringComparison.OrdinalIgnoreCase))
        {
            if (spc.Title.Length > 0)
                item.Title = TitleFormat.Apply(new TitleFormat.Fields(spc.Title, spc.Artist, spc.Game, "", 0, "Game", 0, item.Path));
            item.Duration = TimeSpan.FromMilliseconds(spc.LengthMs + spc.FadeMs);
            item.TagsLoaded = true;
            return;
        }
        try
        {
            using var f = TagLib.File.Create(item.Path, null, TagLib.ReadStyle.Average | TagLib.ReadStyle.PictureLazy);
            var t = f.Tag;
            var artist = (t.FirstPerformer ?? t.FirstAlbumArtist ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(t.Title))
                item.Title = TitleFormat.Apply(new TitleFormat.Fields(t.Title.Trim(), artist, (t.Album ?? "").Trim(),
                    (t.FirstAlbumArtist ?? "").Trim(), (int)t.Year, (t.FirstGenre ?? "").Trim(), (int)t.Track, item.Path));
            if (f.Properties is { } p)
            {
                if (p.Duration > TimeSpan.Zero) item.Duration = p.Duration;
                if (p.AudioBitrate > 0) item.Bitrate = p.AudioBitrate;
            }
        }
        catch { /* not a tagged file, or unreadable: keep the file name */ }
        item.TagsLoaded = true;
    }
}

/// <summary>ReplayGain values of a file, in dB (NaN when the file has none).</summary>
public readonly record struct ReplayGain(double Track, double TrackPeak, double Album, double AlbumPeak)
{
    public static readonly ReplayGain None = new(double.NaN, double.NaN, double.NaN, double.NaN);

    public static ReplayGain Read(string path)
    {
        try
        {
            using var f = TagLib.File.Create(path, null, TagLib.ReadStyle.PictureLazy);
            var t = f.Tag;
            return new ReplayGain(t.ReplayGainTrackGain, t.ReplayGainTrackPeak, t.ReplayGainAlbumGain, t.ReplayGainAlbumPeak);
        }
        catch { return None; }
    }

    /// <summary>The volume factor for a mode (1 track, 2 album), with the preamp and, optionally, kept from clipping.</summary>
    public float Factor(int mode, float defaultDb, float preampDb, bool noClip)
    {
        if (mode == 0) return 1f;
        double g = mode == 2 && !double.IsNaN(Album) ? Album : Track;
        double peak = mode == 2 && !double.IsNaN(AlbumPeak) ? AlbumPeak : TrackPeak;
        if (mode == 1 && double.IsNaN(g)) { g = Album; peak = AlbumPeak; }
        double db = (double.IsNaN(g) ? defaultDb : g) + preampDb;
        double f = Math.Pow(10, db / 20);
        if (noClip && !double.IsNaN(peak) && peak > 0 && f * peak > 1) f = 1 / peak;
        return (float)Math.Clamp(f, 0.01, 8);
    }
}

/// <summary>Reads tags one file at a time on a low-priority background thread.</summary>
public sealed class TagLoader : IDisposable
{
    readonly BlockingCollection<PlaylistItem> _queue = new();
    readonly Thread _thread;
    volatile bool _dirty;

    public TagLoader()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Riffamp tags", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>True once since the last call if any tag was read (the UI polls this).</summary>
    public bool TakeDirty() { bool d = _dirty; _dirty = false; return d; }

    public void Enqueue(IEnumerable<PlaylistItem> items)
    {
        foreach (var i in items) if (!i.TagsLoaded) _queue.Add(i);
    }

    void Run()
    {
        foreach (var item in _queue.GetConsumingEnumerable())
        {
            if (item.TagsLoaded) continue;
            TagReader.Fill(item);
            _dirty = true;
        }
    }

    public void Dispose() => _queue.CompleteAdding();
}
