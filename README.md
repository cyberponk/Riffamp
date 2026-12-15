# Rinamp

A lightweight music player for classic `.wsz` skins, written in C# / .NET 10 (WinForms).
The lightweight successor to Soranix: the same player, equalizer and playlist windows, without a
bundled browser engine.

## Status: stage 1 (player core)

Works now:
- Main window, equalizer and playlist editor drawn from classic skins (4 MIT skins built in, any `.wsz` loads)
- Windows snap to each other and to screen edges; docked windows move with the main window
- Normal / double / triple size (Ctrl+D), always on top (Ctrl+T)
- Local files: MP3, M4A/AAC, FLAC, OGG Vorbis, WAV, WMA, AIFF (Windows Media Foundation + NVorbis)
- Tags and durations (TagLib#), read in the background
- 10-band equalizer with preamp and presets; volume and balance
- Spectrum analyzer and oscilloscope (click the display to switch)
- Playlists: drag and drop files/folders, sort, select, remove, `.m3u`/`.m3u8` load and save
- Shuffle and repeat; the playlist, window positions and settings are restored on start
- Opening files from Explorer hands them to the running Rinamp (single instance)

Next stages: 2 library, lyrics, covers, bigger visualizer · 3 YouTube Music · 4 Radio/TuneIn, Plex, Navidrome, SoundCloud.

## Keys

| Key | Action | Key | Action |
|---|---|---|---|
| Z / X / C / V / B | previous / play / pause / stop / next | L / Shift+L | play files / folder |
| ← / → | seek 5 s | ↑ / ↓ | volume |
| S / R | shuffle / repeat | Alt+G / Alt+E | equalizer / playlist |
| Ctrl+D | double size | Ctrl+T | always on top |
| Playlist: Enter, Delete, Ctrl+A, Shift/Ctrl+click | | | |

## Build and run

The .NET 10 SDK lives in `Y:\tools\DOTNET-10-SDK` (not on PATH).

```
build.cmd        rem Release build into publish\fd (2.8 MB, needs the .NET 10 Desktop Runtime)
run.cmd          rem runs publish\fd\Rinamp.exe with the SDK's runtime
build.cmd sc     rem one self-contained Rinamp.exe (~49 MB, nothing to install, ~40 MB more RAM)
```

Debug helper: `Rinamp.exe --render <folder> [music files]` draws every window to PNG files and exits.

## Measured (Windows 11, December 2026)

| | Soranix (Electron) | Rinamp |
|---|---|---|
| On disk | ~360 MB | 2.8 MB (+ shared .NET runtime) or 49 MB standalone |
| Private memory | ~956 MB, 7 processes | 19 MB idle, 25-32 MB playing, 1 process |
| CPU while playing with visualizer | ~19 % of one core | ~1-2.5 % of one core |

## Data

Settings, playlist and user skins: `%APPDATA%\Rinamp`.

## Credits

NAudio (MIT), NVorbis (MIT), TagLib# (LGPL-2.1). Built-in skins Classic, Amber, Cherry, Emerald:
MIT, Ted Steen and fdeox (`src/Rinamp/Skins/CREDITS.txt`).
