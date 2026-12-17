namespace Riffamp.Core;

/// <summary>
/// How songs are named in the playlist and the title scroller, from Riffamp's title template:
/// %artist% %title% %album% %albumartist% %year% %genre% %tracknumber% %filename% %folder%.
/// [ ... ] keeps its contents only when a field inside it has a value.
/// </summary>
public static class TitleFormat
{
    public const string Default = "[%artist% - ]%title%";

    public static readonly string[] Examples =
    {
        Default,
        "%title%[ - %artist%]",
        "[%artist% - ][%album% - ][%tracknumber%. ]%title%",
        "%title%",
        "%filename%",
    };

    public static string Current { get; set; } = Default;

    public readonly record struct Fields(string Title, string Artist, string Album, string AlbumArtist,
        int Year, string Genre, int TrackNo, string Path);

    public static string Apply(in Fields f) => Apply(Current, f);

    public static string Apply(string fmt, in Fields f)
    {
        int i = 0;
        var s = Block(fmt, ref i, f, out _);
        s = s.Trim();
        if (s.Length == 0) s = System.IO.Path.GetFileNameWithoutExtension(f.Path);
        return s;
    }

    static string Block(string fmt, ref int i, in Fields f, out bool any)
    {
        var sb = new System.Text.StringBuilder();
        any = false;
        while (i < fmt.Length)
        {
            char c = fmt[i];
            if (c == ']') { i++; break; }
            if (c == '[')
            {
                i++;
                var inner = Block(fmt, ref i, f, out bool innerAny);
                if (innerAny) { sb.Append(inner); any = true; }
                continue;
            }
            if (c == '%')
            {
                int end = fmt.IndexOf('%', i + 1);
                if (end > i)
                {
                    var v = Field(fmt[(i + 1)..end].ToLowerInvariant(), f);
                    if (v.Length > 0) any = true;
                    sb.Append(v);
                    i = end + 1;
                    continue;
                }
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    static string Field(string name, in Fields f) => name switch
    {
        "title" => f.Title,
        "artist" => f.Artist,
        "album" => f.Album,
        "albumartist" => f.AlbumArtist.Length > 0 ? f.AlbumArtist : f.Artist,
        "year" => f.Year > 0 ? f.Year.ToString() : "",
        "genre" => f.Genre,
        "tracknumber" => f.TrackNo > 0 ? f.TrackNo.ToString("00") : "",
        "filename" => System.IO.Path.GetFileNameWithoutExtension(f.Path),
        "folder" => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(f.Path) ?? ""),
        _ => "",
    };
}
