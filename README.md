# Rinamp

A lightweight music player for classic `.wsz` skins, written in C# / .NET 10 (WinForms).
The lightweight successor to Soranix: the same player, equalizer and playlist windows, without a
bundled browser engine.

## Status

Works now:
- Main window and equalizer drawn from classic skins (4 MIT skins built in, any `.wsz` loads); both can
  be zoomed freely by dragging their bottom-right corner (snaps to sharp 1×/2×/3× sizes)
- Library window (replaces the playlist editor): music folders, All songs / Albums / Artists / Genres /
  Years / Recently added / Most played, folder tree, search, sortable list, Now playing queue
- Library store like Winamp's Media Library: one binary file, 13,000 songs load in ~30 ms, rescans only
  read new or changed files, folders are watched while Rinamp runs
- Options menu and Preferences (Ctrl+P) like Winamp's: taskbar/tray, always on top, size, EasyMove,
  snapping, one instance, output device, buffer, fade-out, manual advance, resume on start, ReplayGain,
  seek/volume steps, title format, title scrolling, visualizer styles, library folders, Explorer
  integration ("Play / Enqueue in Rinamp"), media keys and Winamp's global hotkeys, skins
- Local files: MP3, M4A/AAC, FLAC, OGG Vorbis, WAV, WMA, AIFF; internet streams (Ctrl+L)
- 10-band equalizer with preamp and presets; volume and balance; spectrum analyzer and oscilloscope

Next: Now Playing window (cover, lyrics, video) · YouTube Music · Radio, Plex, Navidrome, SoundCloud.

## Keys

| Key | Action | Key | Action |
|---|---|---|---|
| Z / X / C / V / B | previous / play / pause / stop / next | L / Shift+L / Ctrl+L | open files / folder / URL |
| Shift+V / Ctrl+V | stop with fade-out / stop after this song | J / Ctrl+J | jump to song / to time |
| ← / → | seek | ↑ / ↓ | volume |
| Ctrl+Z / Ctrl+B | start / end of the list | Num 1 / Num 3 | 10 songs back / forward |
| S / R | shuffle / repeat | Alt+G / Alt+E | equalizer / library |
| Ctrl+P | preferences | Ctrl+T | time elapsed / remaining |
| Ctrl+A | always on top | Ctrl+E / Ctrl+D | EasyMove / double size |

## Build and run

The .NET 10 SDK lives in `Y:\tools\DOTNET-10-SDK` (not on PATH).

```
run.cmd          rem starts Rinamp (builds it first if there is no build yet)
run.cmd build    rem builds the latest code, then starts it
build.cmd        rem Release build into publish\fd (needs the .NET 10 Desktop Runtime)
build.cmd sc     rem one self-contained Rinamp.exe (~49 MB, nothing to install, ~40 MB more RAM)
```

Debug helpers: `--render <folder>` draws every window and Preferences page to PNG; `--selftest <log> <song>`
checks title formats, ReplayGain, fade-out, output devices and hotkeys; `--test-filetypes <log>` tries the
Explorer integration under a scratch registry key; `--scan <library.dat> <folder>` times a library scan.

## Measured (Windows 11, December 2026)

| | Soranix (Electron) | Rinamp |
|---|---|---|
| On disk | ~360 MB | 2.8 MB (+ shared .NET runtime) or 49 MB standalone |
| Private memory | ~956 MB, 7 processes | 19 MB idle, 25-32 MB playing, 1 process |
| CPU while playing with visualizer | ~19 % of one core | ~1-2.5 % of one core |

## Data

Settings, playlist, library and user skins: `%APPDATA%\Rinamp`.

## Credits

NAudio (MIT), NVorbis (MIT), TagLib# (LGPL-2.1). Built-in skins Classic, Amber, Cherry, Emerald:
MIT, Ted Steen and fdeox (`src/Rinamp/Skins/CREDITS.txt`).
