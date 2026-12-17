using Riffamp.Core.Library;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace Riffamp.Core.YouTube;

/// <summary>
/// Soranix's Download button: a YouTube Music song saved as an MP3 (192 kbps) with its tags and
/// cover, in Music\Riffamp Downloads. The audio is the one Riffamp plays (got once, in the cache).
/// </summary>
public static class YtDownload
{
    public static string? FolderOverride;   // tests
    public static string Folder => FolderOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Riffamp Downloads");

    static readonly SemaphoreSlim OneAtATime = new(1, 1);

    public static string FileFor(Track t) => Path.Combine(Folder, FileName(t));

    /// <summary>"Artist - Title.mp3", safe for a file name.</summary>
    public static string FileName(Track t)
    {
        var name = (t.Artist.Length > 0 ? t.Artist + " - " : "") + (t.Title.Length > 0 ? t.Title : YtMusic.IdOf(t.Path));
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        if (name.Length > 150) name = name[..150];
        return name.Trim().TrimEnd('.') + ".mp3";
    }

    /// <summary>Saves one song; returns its file (already there: that file, untouched).</summary>
    public static Task<string> Save(Track t, CancellationToken ct) => Save(t, FileFor(t), overwrite: false, ct);

    /// <summary>Saves one song as <paramref name="target"/> (kept as it is when it exists, unless <paramref name="overwrite"/>).</summary>
    public static async Task<string> Save(Track t, string target, bool overwrite, CancellationToken ct)
    {
        var id = YtMusic.IdOf(t.Path) ?? throw new ArgumentException("not a YouTube Music song");
        if (File.Exists(target) && !overwrite) return target;
        var audio = await YtMusic.AudioFile(id, ct).ConfigureAwait(false);
        var cover = await Task.Run(() => YtMusic.CoverBytes(id), ct).ConfigureAwait(false);
        await OneAtATime.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var part = target + ".part";
                MediaFoundationApi.Startup();
                using (var reader = new MediaFoundationReader(audio))
                using (var output = File.Create(part))
                    MediaFoundationEncoder.EncodeToMp3(reader, output, 192_000);
                Tag(part, t, cover);
                File.Move(part, target, overwrite: true);
            }, ct).ConfigureAwait(false);
        }
        finally { OneAtATime.Release(); }
        return target;
    }

    static void Tag(string path, Track t, byte[]? cover)
    {
        try
        {
            using var f = TagLib.File.Create(new TagLib.File.LocalFileAbstraction(path), "audio/mpeg", TagLib.ReadStyle.None);
            if (t.Title.Length > 0) f.Tag.Title = t.Title;
            if (t.Artist.Length > 0) f.Tag.Performers = new[] { t.Artist };
            if (t.Album.Length > 0) f.Tag.Album = t.Album;
            if (t.Year > 0) f.Tag.Year = (uint)t.Year;
            f.Tag.Comment = YtMusic.UrlOf(YtMusic.IdOf(t.Path)!);
            if (cover is { Length: > 0 })
                f.Tag.Pictures = new TagLib.IPicture[] { new TagLib.Picture(new TagLib.ByteVector(cover)) { Type = TagLib.PictureType.FrontCover, MimeType = "image/jpeg" } };
            f.Save();
        }
        catch { /* the sound is what matters */ }
    }
}
