namespace Rinamp.Core.Library;

/// <summary>One song in the local library (the fields Winamp's Media Library keeps per file).</summary>
public sealed class Track
{
    public required string Dir { get; init; }      // shared between the songs of a folder
    public required string Name { get; init; }     // file name with extension
    public long Size { get; set; }
    public long MTime { get; set; }                // last write time, UTC ticks

    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string AlbumArtist { get; set; } = "";
    public string Genre { get; set; } = "";
    public int Year { get; set; }
    public int TrackNo { get; set; }
    public int Disc { get; set; }
    public int DurationMs { get; set; }
    public int Bitrate { get; set; }               // kbps
    public int SampleRate { get; set; }
    public byte Channels { get; set; }
    public bool HasCover { get; set; }             // a picture inside the file

    public long Added { get; set; }                // UTC ticks
    public long LastPlayed { get; set; }
    public int PlayCount { get; set; }
    public byte Rating { get; set; }               // 0-5

    public string Path => System.IO.Path.Join(Dir, Name);
    public TimeSpan Duration => TimeSpan.FromMilliseconds(DurationMs);

    /// <summary>"Artist - Title", the way the playlist shows a song.</summary>
    public string Display => Artist.Length > 0 ? $"{Artist} - {Title}" : Title;

    /// <summary>The album's artist for grouping: album artist, else artist.</summary>
    public string GroupArtist => AlbumArtist.Length > 0 ? AlbumArtist : Artist;

    string? _search;
    /// <summary>Lower-case text searched by the library's search box.</summary>
    public string SearchText => _search ??= $"{Title}\n{Artist}\n{Album}\n{AlbumArtist}\n{Genre}\n{Name}".ToLowerInvariant();
    public void ResetSearchText() => _search = null;

    /// <summary>A song that isn't in the library (a playlist entry, a stream), from what the playlist knows.</summary>
    public static Track FromItem(PlaylistItem it)
    {
        if (YouTube.YtMusic.Find(it.Path) is { } yt) return yt;   // what a YouTube Music search told about it
        var d = it.Display;
        int dash = d.IndexOf(" - ", StringComparison.Ordinal);
        return new Track
        {
            Dir = it.IsUrl ? "" : System.IO.Path.GetDirectoryName(it.Path) ?? "",
            Name = it.IsUrl ? it.Path : System.IO.Path.GetFileName(it.Path),
            Title = dash > 0 ? d[(dash + 3)..] : d,
            Artist = dash > 0 ? d[..dash] : "",
            DurationMs = (int)(it.Duration?.TotalMilliseconds ?? 0),
            Bitrate = it.Bitrate,
        };
    }

    public PlaylistItem ToPlaylistItem() => new(Path)
    {
        Title = Dir.Length == 0 && Genre == "Radio" ? Title : TitleFormat.Apply(new TitleFormat.Fields(Title, Artist, Album, AlbumArtist, Year, Genre, TrackNo, Path)),
        Duration = DurationMs > 0 ? Duration : null,
        Bitrate = Bitrate,
        TagsLoaded = true,
    };
}
