# Changes in our Soranix fork

Our fork is `cyberponk/Soranix`, branch `winamp-customizations`, on top of Soranix 1.0.348 (`fb43a18`).
Its 6 commits are listed below. The other branches of the fork are upstream's (mixooo/Soranix)
pull requests, which upstream merged before 1.0.348.

For each change, the last column says where it stands in Riffamp.

## 2983fca: YouTube Music: Remove from playlist; Winamp icon and taskbar name (2026-12-15)

| Change | Riffamp |
|---|---|
| Right-click a song of an open YouTube Music playlist: **Remove from playlist** (below "Add to My playlists"), also on the Delete key; asks first, then sends `browse/edit_playlist ACTION_REMOVE_VIDEO` with each entry's `setVideoId` | Done: Remove from playlist, and Remove from Liked music (also Delete; asks first) |
| App icon (exe, window, tray, installer) replaced with the Winamp (Elevator.exe) icon | Done (Riffamp icon) |
| Taskbar / window / tray / shortcut name "Winamp (Soranix)" | Done ("Riffamp") |

## 209f9e9: Fix taskbar title; Remove from playlist everywhere; safer confirm dialog

| Change | Riffamp |
|---|---|
| The taskbar host window's page title still said "Soranix" | n/a (no host page) |
| Remove from playlist / Delete also for a YouTube Music playlist opened from Home, Search or a link; removed songs don't come back when switching the All / Songs / Videos tabs | Done for your playlists and Liked music; All / Songs / Videos are buttons on every YouTube Music list |
| Dialogs: Tab / Shift+Tab and arrows move between buttons, Enter presses the focused one; "safe" option (Cancel on the right, focused first) for Remove songs | Windows dialogs (keyboard works natively) |

## 2e5af77: Library: Local music and YouTube Music in one tree

| Change | Riffamp |
|---|---|
| Two roots, "Local music" and "YouTube Music", each with its own items; roots fold and unfold (remembered) | Done |
| An item under the other root switches service | n/a: Riffamp plays both at once, no switch |
| YouTube Music's playlist list kept in a saved copy, shown at once | Done (settings `YtPlaylists`) |

## cb6164b: Background local scan, no startup question, shuffle everything

| Change | Riffamp |
|---|---|
| Local folders read in a worker thread; progress shows in the library; songs appear as found | Done |
| No "Choose your music" question at start | n/a (no service switch) |
| Library > Shuffle mix (right-click): pick what goes into a shuffled mix (Liked music, each YouTube Music playlist, local music by folder); "Shuffle all YouTube Music" | Done (Library > Shuffle mix; Library > YouTube Music) |
| Mixed playlists: the website's "last song" cue could land on top of the requested song | n/a (no website player) |

## 06410a4: Library tree polish, seamless service switch, subfolders, more local formats

| Change | Riffamp |
|---|---|
| Combined tree: the other service's items grey, the open item white; root arrows red | Done (the playing service's root is white) |
| Switching YouTube Music ↔ Local no longer blinks | n/a |
| Local music folders expand into subfolders (collapsed by default); a subfolder lists the songs in and below it | Done |
| WMA, ASF, MPG/MPEG, MP2, AC3 and non-PCM WAVs play (converted once with Windows' codecs); ffmpeg only for APE/MPC/WavPack | WMA, MP2, WAV play directly through Windows; APE through Monkey's Audio's DLL; WavPack and Musepack through their official decoders (no ffmpeg) |
| A newly opened list starts at its top | Done |

## d838348: Keep music across switches, save layout to disk, SPC playback, close quits

| Change | Riffamp |
|---|---|
| The song playing keeps playing when you switch between Local and YouTube Music | n/a (one player for both) |
| Window places and sizes, splitter and playlist kept in `ui-state.json`, written right after each change | Done (`settings.json`, saved after each move or resize) |
| Local music opens from the saved library without reading the folders again; folders watched while running; refresh reads them all | Done |
| SNES music (.spc) through `spc2wav.exe` (blargg's snes_spc), then MP3 | Done (the same spc2wav.exe, kept as WAV) |
| Closing the player quits; the tray stays an option | Done |
