# Can Riffamp be published? (review of 2026-12-17, name updated for Riffamp)

This is a technical review of what the project contains and where it came from, not legal advice.
For a public release, the points marked **must fix** should be fixed first; a lawyer can confirm the rest.

## Summary

| # | What | Risk | Action |
|---|------|------|--------|
| 1 | App icon (`src/Riffamp/Riffamp.ico`) is Winamp's lightning-bolt logo (taken from Winamp's `Elevator.exe`, through the Soranix fork) | **High**: Winamp's trademark and copyrighted art | **Must fix**: draw an original icon |
| 2 | Built-in skins (Classic, Amber, Cherry, Emerald) are Winamp 2's own base skin: `MAIN.BMP` is pixel-identical to `Winamp/resource/MAIN.BMP` in Winamp's source; `REGION.TXT` is signed by Nullsoft ("-Justin"). The main window shows Winamp's bolt (bottom right) | **High**: Nullsoft/Winamp copyright. The MIT notice (Ted Steen, fdeox) can't license art they don't own | **Must fix**: ship an original default skin; let users add classic skins themselves |
| 3 | The name. "Newamp" (v0.0.1) clashed with two open-source Winamp-style players; "Rewamp" (considered next) is an active retro player on every store. Now **"Riffamp"**: no app, product or project of that name found on 2026-12-17 | **Low**: the "-amp" ending next to a Winamp look still points at Winamp, but "-amp" is a common ending (MacAmp, XMMS-era players) | Before publishing: a trademark search (USPTO, EUIPO, INPI) for "Riffamp" |
| 4 | YouTube Music: playing through yt-dlp / YoutubeExplode, the sign-in cookies, and **Download as MP3** | **Medium**: against YouTube's terms; downloading is the riskiest part (RIAA's 2020 takedown of youtube-dl, later reversed) | **Should**: drop or hide MP3 download in public builds; say plainly it's unofficial; never bundle yt-dlp (it's downloaded on first use, as now) |
| 5 | Leaked Winamp source (`N:\Claude\Winamp-Soranix\winamp-source-code`, 2020 CVS tree) | **Low as used**: only read to identify the version (Winamp 5.7 build 3402, `Main.h`); no code copied | Keep it out of the repo and don't use it further |
| 6 | Soranix (MIT, "mixooo and Soranix contributors") | **Low**: Riffamp is a C# rewrite of its features; some UI ideas and glyph designs (download icon) come from it | Add Soranix's MIT notice to the credits |
| 7 | Winamp-like behaviour: menus, Preferences tree, global hotkeys, title templates, `/ADD`, docking | **Low**: functions and layouts aren't protected by copyright; many players do the same | Fine. Don't call it "Winamp" or use its logo or skin |
| 8 | Classic skin format (.wsz) support | **Low**: interoperability; Webamp, Audacious, XMMS do it | Fine |
| 9 | Third-party code and tools | **Low** if notices ship | See below |

## 1. The icon

`git show cf75ea1` added `Rinamp.ico`; the Soranix fork notes say the fork's icon was "replaced with the
Winamp (Elevator.exe) icon", and the icon shows the gold lightning bolt on a dark tile. The bolt is Winamp's
logo: trademark and copyright of Winamp Group (formerly Llama Group; Nullsoft/AOL/Radionomy before).
An app published with it presents itself as Winamp. Replace it with an original design.

## 2. The skins

The four built-in `.wsz` came from Soranix's `skins` folder, whose CREDITS say "MIT License, Copyright (c)
2025 Ted Steen, (c) 2026 fdeox". But their bitmaps are Winamp's base skin (checked: `MAIN.BMP` 100 % of
pixels identical to the base skin in Winamp's source; the "Classic" variants are recolours). A third party
can't relicense Nullsoft's art, so the MIT notice doesn't make them safe to redistribute. Webamp ships the
base skin too and has been tolerated, but tolerance isn't a licence.

What would be safe: an original default skin (same .wsz layout, new artwork, no bolt, no Winamp lettering),
and a "get skins" link to the Winamp Skin Museum (skins.webamp.org) for users to add classic skins
themselves. Skins that users load are their business; skins we ship are ours.

## 3. The name

"NewAmp" is in use by at least two open-source players of the same kind (links below), and "Rewamp"
by an active retro and chiptune player (rewamp.app, on Windows, Flathub, Google Play and the App Store).
Web searches on 2026-12-17 found no app, product or project called "Riffamp"; also taken were Retroamp
(many players), Bitamp, Groovamp and TapeAmp32. A web search is not a trademark search: check the
trademark registers before publishing. Riffamp doesn't sound like "Win-", which keeps some distance
from Winamp's trademark.

## 4. YouTube Music

- YouTube's Terms of Service forbid accessing content other than through YouTube's players and forbid
  downloading unless YouTube shows a download button. This is a contract issue with Google (account or
  access can be cut off), mainly for users, but distributors of such tools get takedown requests.
- yt-dlp and YoutubeExplode are legal, widely used open-source projects; GitHub reinstated youtube-dl after
  the 2020 DMCA claim. Riffamp downloads yt-dlp on first use instead of shipping it, which is good.
- **Download as MP3** turns streaming into keeping copies of copyrighted music: the most exposed feature.
  For a public release consider removing it, or keeping it only for content the user has rights to.
- Sign-in: cookies stay on the user's PC, encrypted (DPAPI); nothing is sent elsewhere. Good.
- Use "for YouTube Music" wording, not YouTube's logos as if official (the red YouTube icon button
  in Now Playing is YouTube's mark; a plain "open on YouTube" link icon is safer).

## 5. Winamp's source code

The tree in `winamp-source-code` (and `winamp-cvs.zip`) is dated February 2020: it's the Winamp source
that leaked in 2022, with no open licence (its `resources/license` holds only Nullsoft's end-user
licence). Llama Group's own 2024 GitHub release used the "Winamp Collaborative License", which banned
distributing modified versions, and was deleted after three weeks. Neither allows reuse.
Riffamp's predecessor used it only to identify the installed version; no Winamp code is in Riffamp. Keep it that way.

## 6–9. Credits to ship

| Component | Licence | Shipped how | Needs |
|-----------|---------|-------------|-------|
| Soranix (ideas, glyphs) | MIT | rewritten | its copyright and MIT text in the credits |
| NAudio, NVorbis | MIT | DLLs | notices (README has them) |
| TagLib# | LGPL-2.1 | DLL | licence text; users can swap the DLL (framework-dependent build: yes) |
| YoutubeExplode | LGPL-3.0 | DLL | licence text; the single-file self-contained build (`build.cmd sc`) packs it in the exe, which makes swapping it hard: ship the framework-dependent build, or the DLL beside the exe |
| WebView2 SDK | Microsoft (redistributable) | DLLs | its licence terms |
| Monkey's Audio, WavPack, Musepack, spc2wav | BSD-style / LGPL-2.1 (spc2wav) | separate files in `Decoders` | licence files (present); spc2wav source offer or link (LGPL) |
| yt-dlp | Unlicense | downloaded on first use | nothing (mention it) |
| Radio Browser, LRCLIB | open APIs | network | attribution is good manners |

## Also: the Soranix fork itself

The fork `cyberponk/Soranix` (branch `winamp-customizations`) replaced Soranix's icon with Winamp's and
names itself "Winamp (Soranix)" on the taskbar. If that fork is public, it carries the same trademark
problem as point 1.

## Sources

- [Evilander/newamp](https://github.com/Evilander/newamp), [TheJoshGriffith/NewAmp](https://github.com/TheJoshGriffith/NewAmp/pull/1), [Rewamp](https://rewamp.app) ([GitHub](https://github.com/yoyofr/rewamp-app))
- [Hackster.io: the Winamp source release and its restrictive licence](https://www.hackster.io/news/llama-group-releases-the-winamp-source-code-but-beware-its-restrictive-license-189e1b933c42)
- [The Register: Releasing WinAmp source goes badly](https://www.theregister.com/2024/10/16/opensourcing_of_winamp_goes_badly/)
- [AlternativeTo: Winamp deletes its GitHub repository](https://alternativeto.net/news/2024/10/winamp-entirely-deletes-github-repository-after-controversial-source-code-release/)
- [Wikipedia: Winamp (licence history)](https://en.wikipedia.org/wiki/Winamp)
