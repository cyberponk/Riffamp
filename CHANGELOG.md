# Changelog

## v0.11.0 - 2026-12-22 - Add cache settings, fix language crash

### Added
- Preferences > Cache (also Options > Cache folder and size...): choose the folder and maximum size of the cache for YouTube Music songs and decoded WavPack, Musepack and SNES songs, see how much it uses, open it or empty it. Changing the folder moves the cache there in the background; a song in use is finished at the next start.
- The taskbar button shows "Artist - Title" while a song plays or is paused; Preferences > General can make it scroll, to see all of a long one.
- Debug: `Riffamp --test-cache <log> <other folder>`; two language checks in `--selftest`.

### Changed
- One size limit for the whole cache, 1500 MB by default (before: 500 MB for YouTube Music and 1 GB for decoded songs). The songs played longest ago still go first.
- Library names with accented letters now sort next to their plain letters.

### Fixed
- Crash ("Only the invariant culture is supported in globalization-invariant mode") when the keyboard language was switched while Riffamp was open. `InvariantGlobalization` is now off; numbers and dates still look the same on every Windows region.

## v0.10.0 - 2026-12-17 - Add portable version

### Added
- Portable version: `Riffamp-<version>-Portable-win-x64.zip` and `-win-arm64.zip`. Unzip anywhere and run `Riffamp\Riffamp.exe`; nothing to install, .NET included. A `portable.txt` next to Riffamp.exe makes it keep settings, library, playlists, skins and caches in `Riffamp\Data` instead of %APPDATA%, and lets it run beside an installed Riffamp.
- `build.cmd dist` builds the installer and both portable zips (`build.cmd setup` does the same).

### Changed
- README: how to use the portable version, and where to download both.

## v0.9.0 - 2026-12-17 - Add installer for x64 and ARM64

### Added
- Installer: `Riffamp-<version>-Setup.exe` (built with `build.cmd setup`) holds self-contained builds for Windows x64 and Windows ARM64 and installs the one that suits the computer. Per-user install in %LOCALAPPDATA%\Programs\Riffamp, no administrator rights, .NET included; Start menu shortcut, optional desktop shortcut, entry in Windows' installed apps. Installing over a running Riffamp asks it to save and close first. Silent switches /S and /D=folder.
- Uninstaller (Uninstall.exe in the install folder): removes the program, its shortcuts, its Explorer menus and its uninstall entry; settings, library and YouTube sign-in are kept unless the box to delete them is ticked. `Uninstall.exe /S` removes it silently.
- `Riffamp --unregister`: removes the Explorer menus when they point at that copy (used by the uninstaller).
- README: screenshot, install section and a table of platforms.

### Changed
- ARM64 is built but not yet tested on an ARM computer; there Monkey's Audio (.ape) does not play (its library is x64 only). x86 is not built (the decoders and yt-dlp are 64-bit only).

## v0.8.0 - 2026-12-17 - Window raising and SDK lookup

### Changed
- Building no longer needs a fixed SDK folder: build.cmd finds the .NET 10 SDK through DOTNET_ROOT, then the PATH, then the default install folder (%ProgramFiles%\dotnet). A machine-specific SDK folder can be set in a git-ignored local.cmd (see README).
- PL with the main window docked: the main window now stays where it was on the screen while the library is hidden (it redocks when the library comes back).
- Riffamp's windows come forward together when any of them is activated, the main window on top.

### Fixed
- EQ, PL, Now Playing and Video buttons: a window that is open but hidden behind another program now comes to the front instead of staying behind (or being closed); a newly opened window shows in front.
- Moving the main window while it is docked in the library now also moves the windows snapped to the group (Now Playing, Equalizer).

## v0.7.0 - 2026-12-17 - Main window on top, PL redocks

### Changed
- The main window always stays above Riffamp's other windows (library, equalizer, Now Playing, video); while docked, the library (with the main window in it) does. The other windows no longer belong to the main window: minimizing it hides them and restoring shows them again, as before
- PL while docked: the library hides and the main window comes out of it; PL again shows the library with the main window docked again (remembered across restarts)
- Debug: RIFFAMP_TEST_DOCK=pl presses PL twice

### Fixed
- The splitter's arrows stayed as the mouse cursor over the docked main window

## v0.6.0 - 2026-12-17 - Move docked window by title bar

### Changed
- Docked, the main window's title bar (or anywhere with EasyMove) still moves the window: it moves the library with the main window inside

## v0.5.0 - 2026-12-17 - Docking polish

### Changed
- Dragging the main window brings it above the other windows (library, equalizer, Now Playing); they go back on top of it when let go
- Over the library's dock spot the dragged main window turns see-through, so the outline under it shows
- Docked, the main window starts at the library's top-left corner and reaches the splitter: both title bars are on one line, and the library's title is centred in the rest of its bar
- Debug: RIFFAMP_TEST_DOCK=cycle now docks or undocks three times

### Fixed
- Undocking from the main window's menu: it now runs after the menu has closed, and every window that was open is shown and brought to the front again

## v0.4.0 - 2026-12-17 - Dock main window, source icons

### Added
- Dock the main window inside the library: drag it onto the library's top-left corner (a dashed outline shows where it goes) and let go, or right-click > "Dock main window in the library". It sits above the sidebar's buttons, as wide as the sidebar (it follows the splitter), and the buttons and tree move down. Right-click > "Undock main window" puts it back. While docked the library is the window on the taskbar; hiding the library undocks first
- Now playing and Shuffle mix show where each song comes from, left of its cover: a yellow folder (local), YouTube's badge, or a radio
- Debug: RIFFAMP_TEST_DOCK=cycle undocks and docks again after start (to check both ways)

### Changed
- The songs menu follows each song's source in every list: local-library items (Favorites, Remove from library, Go to album) only for local songs; for a YouTube Music song "Go to artist" (and Alt+A) opens its YouTube Music artist page

### Fixed
- An unfollowed artist came back in Artists until a manual reload: YouTube's list of subscriptions lags behind its answer. Riffamp now trusts the answer and keeps the artist out of reloads for 30 minutes
- Resizing a window now snaps to the windows it touches that don't move: the equalizer right of the main window snaps to the main window's bottom (same height)

## v0.3.0 - 2026-12-17 - Skinned popups, list follows song

### Added
- The library's song list follows the music: when the next song starts and the list on show is the one it plays from, the list scrolls to it
- Riffamp's own message box, in the skin's window frame (title bar, the library's colours and buttons; Enter = first button, Esc = Cancel). Used for removing a favorite artist, signing out, removing YouTube Music songs, deleting a playlist, skin and file errors, and About

### Changed
- Shuffle mix menu: "Open shuffle mix" shows only when there is a remembered mix to open; otherwise "New shuffle" is the bold item (what a click does). "Fewer switches" now says what it does (3 to 6 songs in a row from one list)

### Fixed
- "Remove from favorites" kept failing (YouTube: "Error unsubscribing, try again"): an artist's music page and the channel you are subscribed to can have different ids (Galinha Pintadinha: UCzbro… vs UCBAb_…). Subscribing and unsubscribing now send exactly what the artist page's own button sends, and an artist that isn't really a subscription is reported as such

## v0.2.0 - 2026-12-17 - Retry refused unsubscribe

### Fixed
- "Remove from favorites": YouTube Music refused the unsubscribe (answer 400). When it does, Riffamp now asks again the way YouTube's website ends a subscription, and any refusal carries YouTube's own reason into the message and errors.log

## v0.1.0 - 2026-12-17 - Rename to Riffamp, Shuffle mix item

### Added
- Library > "Shuffle mix" below Now playing (then an empty row before Local music). A click makes a shuffled mix and plays it; right-click for what goes in, "New shuffle", "Play" and "Remember last shuffle" (keeps the same mix after a restart, in shufflemix.m3u8; without it each click makes a new mix)
- YouTube Music: "Add all artists to Favorites" in the songs menu when several songs are selected (subscribes to each artist once; tells which ones failed)

### Changed
- Renamed to Riffamp ("Newamp" and the requested "Rewamp" are already used by other music players). Data folder, YouTube sign-in and Explorer menus move over from Newamp or Rinamp by themselves; skins' title bars read RIFFAMP; RIFFAMP_DATA replaces NEWAMP_DATA
- Discover new music: the section buttons use two rows and the "Discover new music" title is never cut; what doesn't fit is under "▾"
- The Shuffle button's right-click menu moved to the Shuffle mix item; "Shuffle this list" is gone from it (the Shuffle button and S still do that)

### Fixed
- "Remove from favorites" on an artist: it leaves the list at once, YouTube Music's answer is checked and the subscriptions are read again; a failure says so and is written to errors.log
- Scrollbars (library tree and song list): dragging the thumb follows the mouse 1:1 instead of running ahead
- Versioned builds work from the mapped network drive (build.cmd uses pushd)

