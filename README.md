# Riffamp

A lightweight music player for classic `.wsz` skins, written in C# / .NET 10 (WinForms).
The lightweight successor to Soranix: the same player, equalizer and playlist windows, without a
bundled browser engine. Called Newamp in v0.0.1 and Rinamp before that (its data folder, YouTube
sign-in and Explorer menus move to the new name by themselves).

![Riffamp: the main window docked in the library, with the equalizer and Now Playing](docs/screenshot.png)

Before publishing, read [docs/legal-review.md](docs/legal-review.md): the app icon and the built-in
skins are Winamp's own art and must be replaced.

## Status

Works now:
- Main window and equalizer drawn from classic skins (4 MIT skins built in, any `.wsz` loads); both can
  be zoomed freely by dragging their bottom-right corner (snaps to sharp 1×/2×/3× sizes)
- Library window (replaces the playlist editor), laid out and coloured like our Soranix fork: "Local music"
  and "YouTube Music" roots; All songs / Albums / Artists / Genres / Years / Favorites / Recently added /
  Recently played / Most played; My playlists; folder tree; search with Soranix's commands
  (`artist:"Name" album: title: year:1990-1999`); movable splitter; columns that can be moved, resized,
  shown or hidden; Soranix's song menu (play, add to queue, add to My playlists, favorites, sleep timer,
  go to artist/album, share); album covers in the # column and beside the list's title (tags, or
  cover/folder pictures in the song's folder; YouTube Music's covers); double-click a column edge to fit it
- Library, Now Playing and Video windows resize from their right and bottom edges; all windows snap to
  each other's edges while moved or resized; window titles in the skin's own letters
- Now Playing window (Alt+N, or the library's Now Playing button), like Soranix's: cover art (from the
  song's tags or cover/folder images), lyrics (the song's .lrc or tags, else LRCLIB, kept on disk) that
  follow the song (click a line to go there; ◀ ▶ shift them; Search picks other lyrics)
- Every window keeps its place and size; the library also keeps its splitter, columns, sorting and open
  folders
- Library store: one binary file, 13,000 songs load in ~30 ms, rescans only
  read new or changed files, folders are watched while Riffamp runs
- Options menu and Preferences (Ctrl+P): taskbar/tray, always on top, size, EasyMove,
  snapping, one instance, output device, buffer, fade-out, manual advance, resume on start, ReplayGain,
  seek/volume steps, title format, title scrolling, visualizer styles, library folders, Explorer
  integration ("Play / Enqueue in Riffamp"), media keys and Riffamp's global hotkeys (Ctrl+Alt+...), skins
- YouTube Music without a browser: "Search YouTube Music" in the library finds songs (with album, artist,
  length and album cover); play, enqueue or add them to My playlists like local songs; YouTube /
  YouTube Music links open too (Ctrl+L or on the command line). Each song's audio is fetched in under
  a second into a cache (1500 MB by default; folder and size in Preferences > Cache), and the next one is fetched while one plays; lyrics
  come from LRCLIB as for local songs
- YouTube Music in the library: Discover new music (YouTube Music's home page: picked for you when
  signed in, popular mixes otherwise); Sign in to YouTube Music (Google's own page in a WebView2 window
  that closes when you're in) for Liked music and your playlists; F5 gets a list again. The sign-in is
  kept encrypted for your Windows user only (`youtube-signin.dat`); Sign out (right-click YouTube
  Music) deletes it. Signed in: Artists (the ones you subscribed to: their songs, and their albums
  under each), new playlists, hide playlists (Show hidden shows them struck through), Remove from
  playlist / Remove from Liked music (also Delete), Save to Liked music, Add to a YouTube Music playlist
- Soranix's All / Songs / Videos buttons (left of the search box in YouTube Music lists) and its ⤓
  Download icon: the songs as tagged MP3s (192 kbps, with the cover) where you choose (one song: Save
  as; several: a folder, and a whole list goes into a folder named after it; the last folder is
  remembered). The Now Playing window has ⤓ and a YouTube icon (opens the song on YouTube Music)
- Rename a YouTube Music playlist (right-click it in the library)
- Favorite artists: right-click a YouTube Music song > Add artist to Favorites (subscribes to them);
  right-click an artist under Artists > Remove from favorites (unsubscribes, after asking)
- Videos of YouTube songs: the Video window (Alt+V; double-click for full screen) or the Now Playing
  window's Video tab. Riffamp plays the sound and keeps the silent video in step with it, in Windows' Edge
  WebView2 engine (no YouTube player, no ads). The engine runs only while a video shows (about 130 MB
  then) and closes with it
- Local files: MP3, M4A/AAC, FLAC, OGG Vorbis, WAV, WMA, AIFF; Monkey's Audio (APE), WavPack (WV),
  Musepack (MPC) and SNES music (SPC, with its ID666 tag) through the small official decoders in
  `Decoders` (licences there; WV, MPC and SPC are decoded once into a WAV in `Cache\Decoded`);
  internet streams (Ctrl+L)
- YouTube songs are fetched by yt-dlp first (it follows YouTube's changes within days): the first
  YouTube song downloads its folder build once (24 MB) into the data folder's `Tools\yt-dlp`; every
  3 days Riffamp gets a newer version if there is one. It runs only while a song is fetched (about 4 s
  a song, hidden: the next song is fetched while this one loads and plays, with Shuffle too, and a
  YouTube song clicked in the library is fetched before the double-click). If it fails,
  YoutubeExplode (inside Riffamp) is tried
- Right-clicking a row of the library's tree selects it (opens its list) before its menu shows
- Library > Shuffle mix (below Now playing): a click makes a shuffled mix and plays it, or opens the
  last one with "Remember last shuffle" ticked (then it stays the same after a restart). Right-click
  it to tick Liked music, each YouTube Music playlist, local music and each music folder, "Fewer
  switches" (a few songs in a row from each), or "New shuffle". Library > YouTube Music > Shuffle all
  YouTube Music. The list shows at once ("Loading..."); the first list read starts playing and each
  list after is mixed into the songs still to come
- YouTube Music: right-click songs > "Add all artists to Favorites" subscribes to every artist of the
  selected songs; "Remove from favorites" on an artist unsubscribes and checks YouTube Music again
- Local music > Folders: click it for every song of your music folders (right-click: Add folder);
  double-clicking a folder shows it and opens its subfolders, it doesn't start playing
- The library's search box searches the list that is open (a folder, a playlist, an album...); type
  `?` or click ? for its commands (artist:"", album:"", track:"", year:1990-1999) as a menu
- YouTube Music: Discover new music shows the home page's sections as buttons left of Now Playing;
  the Playlists group opens every song of your (shown) playlists, and plays or shuffles them all
  (right-click it); Artists does the same with every song of the artists you follow (double-click or
  the arrow opens the list); subscribed artists are read page by page, their albums oldest first. When a
  YouTube Music list is open or its song plays, the box above the tree is YouTube Music's (refresh,
  New playlist, Shuffle all, Account)
- Radio (Radio Browser's free directory, as in Soranix, no account): Search radio by name, genre or
  country; Top voted, Most played, Recently played, Lo-Fi & Chill, Jazz, Rock, Pop, News & Talk; your
  favorite stations (right-click a station). Stations play through Windows (MP3 and AAC streams), open
  in the background, and a station that drops after playing 10 s is tuned in again
- 10-band equalizer with preamp and presets; volume and balance; spectrum analyzer and oscilloscope


## Keys

| Key | Action | Key | Action |
|---|---|---|---|
| Z / X / C / V / B | previous / play / pause / stop / next | L / Shift+L / Ctrl+L | open files / folder / URL |
| Shift+V / Ctrl+V | stop with fade-out / stop after this song | J / Ctrl+J | jump to song / to time |
| ← / → | seek | ↑ / ↓ | volume |
| Ctrl+Z / Ctrl+B | start / end of the list | Num 1 / Num 3 | 10 songs back / forward |
| S / R | shuffle / repeat | Alt+G / Alt+E | equalizer / library |
| Ctrl+P | preferences | Ctrl+T | time elapsed / remaining |
| Alt+N | Now Playing (cover, lyrics, video) | Alt+V | Video window |
| Ctrl+A | always on top | Ctrl+E / Ctrl+D | EasyMove / double size |

In the library's list: ↑ ↓ PgUp PgDn Home End move (Shift extends), Ctrl+A selects all, Enter plays,
Delete removes from the library (the files stay; Preferences → Library brings them back), or from the
open playlist / Now playing. Q add to queue · E enqueue · M My playlists · L favorite · T sleep timer ·
A go to album · Alt+A go to artist · Ctrl+C copy "Artist - Title" · Ctrl+F search · Tab tree ↔ list ·
Backspace back · F5 rescan.

## Install

`Riffamp-<version>-Setup.exe` installs Riffamp for your user account (no administrator rights) in
`%LOCALAPPDATA%\Programs\Riffamp`, with a Start menu shortcut and an entry in Windows' installed apps.
.NET comes with it. One setup serves both 64-bit platforms: it installs the x64 or the ARM64 build to
suit the computer. Uninstalling keeps your settings and library unless you tick the box to delete them.
Silent: `/S`, with `/D=<folder>` for another folder; `Uninstall.exe /S` to remove it.

Portable version: unzip `Riffamp-<version>-Portable-win-x64.zip` (or `-win-arm64`) anywhere, a USB stick
included, and run `Riffamp\Riffamp.exe`. Nothing to install; because of the `portable.txt` next to it, it
keeps settings, library and caches in `Riffamp\Data` instead of `%APPDATA%`. Both are on the
[Releases](https://github.com/cyberponk/Riffamp/releases) page.

| Platform | Status |
|---|---|
| Windows 10/11 x64 | tested |
| Windows 11 ARM64 | built, not yet tested on an ARM computer; Monkey's Audio (.ape) does not play (its library is x64 only); the other decoders and yt-dlp run under Windows' x64 emulation |
| Windows x86 (32-bit) | not built: the decoders and yt-dlp are 64-bit only |
| Linux, macOS | not yet (the player is WinForms) |

## Build and run

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). `build.cmd` uses `DOTNET_ROOT` when set,
else `dotnet` on the PATH, else the default folder (`%ProgramFiles%\dotnet`). For an SDK kept elsewhere, put
`set DOTNET_ROOT=<its folder>` in a `local.cmd` next to `build.cmd` (git ignores it).

```
run.cmd          rem closes the running Riffamp, rebuilds if the code changed, starts the new version
run.cmd build    rem the same, always rebuilding
build.cmd        rem Release build into publish\fd
build.cmd sc     rem one self-contained Riffamp.exe (~49 MB, nothing to install, ~40 MB more RAM)
build.cmd dist   rem publish\Riffamp-<version>-Setup.exe (x64 + ARM64 installer, src\Setup) and the portable zips
```

`publish\fd` holds `Riffamp.exe`, a small starter on .NET Framework 4.8 (part of Windows), and the player,
`Riffamp.App.exe`. The starter looks for .NET 10 in `DOTNET_ROOT`, the folders listed in `dotnet.path`
(build.cmd writes the SDK's folder there), `%LOCALAPPDATA%\Riffamp\dotnet`, and the system-wide .NET.
When none has it, it asks once, downloads the official runtime zips from Microsoft (~75 MB) into
`%LOCALAPPDATA%\Riffamp\dotnet` (no administrator rights, nothing system-wide) and starts the player.
`Riffamp /EXIT` makes the running Riffamp save and close.

Debug helpers: `--render <folder>` draws every window and Preferences page to PNG; `--selftest <log> <song>`
checks title formats, ReplayGain, fade-out, output devices and hotkeys; `--test-filetypes <log>` tries the
Explorer integration under a scratch registry key; `--scan <library.dat> <folder>` times a library scan.

## Measured (Windows 11, December 2026)

| | Soranix (Electron) | Riffamp |
|---|---|---|
| On disk | ~360 MB | 2.8 MB (+ shared .NET runtime) or 49 MB standalone |
| Private memory | ~956 MB, 7 processes | 19 MB idle, 25-32 MB playing, 1 process |
| CPU while playing with visualizer | ~19 % of one core | ~1-2.5 % of one core |

## Data

Settings, playlist, library, My playlists (`Playlists\*.m3u8`) and user skins: `%APPDATA%\Riffamp`.
Set `RIFFAMP_DATA` to another folder to run a separate Riffamp (its own settings and library).

## Credits

Soranix (MIT, Copyright (c) 2026 mixooo and Soranix contributors): Riffamp rewrites its features in C#.
NAudio (MIT), NVorbis (MIT), TagLib# (LGPL-2.1), YoutubeExplode (LGPL-3.0); yt-dlp (Unlicense, downloaded on first use, not in the package). Built-in skins Classic, Amber, Cherry, Emerald:
MIT, Ted Steen and fdeox (`src/Riffamp/Skins/CREDITS.txt`).
