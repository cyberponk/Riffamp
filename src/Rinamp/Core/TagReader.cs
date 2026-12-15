using System.Collections.Concurrent;

namespace Rinamp.Core;

public static class TagReader
{
    public static void Fill(PlaylistItem item)
    {
        if (item.IsUrl) { item.TagsLoaded = true; return; }
        try
        {
            using var f = TagLib.File.Create(item.Path, null, TagLib.ReadStyle.Average | TagLib.ReadStyle.PictureLazy);
            var t = f.Tag;
            var artist = t.FirstPerformer ?? t.FirstAlbumArtist;
            if (!string.IsNullOrWhiteSpace(t.Title))
                item.Title = string.IsNullOrWhiteSpace(artist) ? t.Title.Trim() : $"{artist.Trim()} - {t.Title.Trim()}";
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

/// <summary>Reads tags one file at a time on a low-priority background thread.</summary>
public sealed class TagLoader : IDisposable
{
    readonly BlockingCollection<PlaylistItem> _queue = new();
    readonly Thread _thread;
    volatile bool _dirty;

    public TagLoader()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Rinamp tags", Priority = ThreadPriority.BelowNormal };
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
