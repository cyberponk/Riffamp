# Changelog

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

