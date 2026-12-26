![FPS Throttle](https://rjoande.github.io/headers/fps-throttle.jpg)

[![CKAN](https://img.shields.io/badge/CKAN-indexed-3fa34d?labelColor=1b2130)](https://github.com/KSP-CKAN/CKAN-meta/tree/master/FPSThrottle) [![Version](https://img.shields.io/github/v/release/Rjoande/FPS-Throttle?include_prereleases&label=version&labelColor=1b2130&color=f2a541)](https://github.com/Rjoande/FPS-Throttle/releases)

# FPS Throttle

A Kerbal Space Program mod that watches the frame time while you fly and, when the game falls below the frame rate you ask for, switches off or slows down things you are not looking at. When the frame rate recovers, it gives them back.

**This is a public beta (0.3.0).** It has been flown on one heavily modded install and checked on a clean one. The settings file may still change between versions.

## Why

On a heavily modded game the limit is usually one processor core, not the graphics card: scripts, physics and the processor's share of rendering all queue on the main thread. Lowering the resolution or the shadow quality gains almost nothing there. What does help is doing less work: FPS Throttle does that only while it is needed.

The other half of the idea is to lose as little as possible of what you see. The levers go first for things that are out of sight or out of reach: scenery tens of kilometres away, cockpit screens while you are looking at the craft from outside, effects on pieces you are not flying. In the test flights so far no significant change in how the game looks was noticed.

## How it works

A governor compares the measured frame time with your target and moves between four states, one step at a time:

| State | When | 
|---|---|
| Rest | above the target plus a margin |
| Alert | within the margin |
| Limit | below the target |
| Emergency | below half the target |

Each state tightens a set of **levers**. A state is left again only after the frame rate has held for a few seconds, and a release that had to be undone is retried later and later, so the levers do not flap.

The target is 60 FPS, and 40 FPS within 10 km of a launch site, where the scenery makes 60 unrealistic. With vertical sync or a frame limiter at or below the target, a frame held at the cap counts as on target.

## Levers

| Lever | What it does | Needs |
|---|---|---|
| **Far statics** | Launch sites and other static scenery far from the active vessel are switched off, and come back as you approach. Always on beyond 80 km; closer in as the state rises. | nothing |
| **MAS screens** | Text on AvionicsSystems screens stops updating outside the cockpit view and updates less often inside it; screen cameras are off outside the cockpit view. | [AvionicsSystems (MAS)](https://github.com/MOARdV/AvionicsSystems) |
| **Secondary effects** | From Alert up, Firefly's re-entry effects are kept on the active vessel only. Also removes the effect cameras Firefly 1.0.6 leaves behind when a vessel breaks up. | [Firefly](https://github.com/M1rageDev/Firefly) 1.0.6 |
| **Debris** | From Limit up, debris is unloaded 150 m from the active vessel instead of the usual 2.5 to 22.5 km. | nothing |

A lever whose mod is missing, or is a version it does not recognise, says so in the window and does nothing.

**What counts as debris:** vessels of type Debris, and any piece that came off the active vessel during the flight, whatever the game calls it. Never a vessel with somebody aboard, the active vessel or its target. By default, pieces with crew seats, with a command part or probe core, and asteroids and comets are left alone; each of these has a box under **Options**. Unloaded debris is not deleted: the game treats it as it treats any vessel out of range.

Measured by switching a single lever off and on in the same scene:

| Scene | Lever | Frame time | Frame rate |
|-------|-------|------------|------------|
| Airliner with 15 MAS screens, external view | MAS screens | 47.8 → 17.0 ms | 21 → 59 FPS |
| Same airliner, 87 static objects switched off | Far statics | 21.9 → 17.5 ms | 46 → 57 FPS |
| Station breaking up on re-entry, 10 vessels loaded | Secondary effects | 34.4 → 26.2 ms | 29 → 38 FPS |

Test system: Intel Core Ultra 9 285K, 64 GB of RAM, NVIDIA RTX 5080 16 GB, Windows 11, 3840 x 2160 with vertical sync at 60 Hz (so nothing reads above 60 FPS), on a heavily modded (~200) install with Scatterer, EVE, Parallax, TUFX, Firefly and AvionicsSystems among others. Your numbers will differ.

## The window

The toolbar button (a gauge) opens it in flight. It shows the state, the frame time, the cost of a physics step, the mod's own cost, and one line per lever with a box to switch it off. **Target FPS**, **Near a base** and **Alert margin** are changed with the − and + buttons. **Save** keeps your choices, **Reset to defaults** forgets them. **Log snapshot** writes all the readings to `KSP.log` in one line, which is the way to measure a lever: one snapshot with its box unticked, one with it ticked.

The **ON** button switches the whole mod off: every lever is released and nothing is measured.

## Requirements

- Kerbal Space Program 1.12.x
- [Harmony 2](https://github.com/KSPModdingLibs/HarmonyKSP)

## Installation

Install it with [CKAN](https://github.com/KSP-CKAN/CKAN), which also installs Harmony 2. To install by hand, copy `GameData/FPSThrottle` into your `GameData` folder and make sure Harmony 2 is installed. To remove the mod, delete that folder: nothing is written to your saves.

## Settings

Defaults are in `GameData/FPSThrottle/FPSThrottle.cfg`, with a comment on every value, and can be changed with a ModuleManager patch on the `FPSTHROTTLE` node. What you change in the window is kept in `GameData/FPSThrottle/PluginData/settings.cfg`.

## Known limitations

- Works in flight only.
- English only.
- When the graphics card is the limit (some volumetric effect mods can do that), the levers help little: they save processor time. For that side, look at [KerbalOverEngineering (KOE)](https://forum.kerbalspaceprogram.com/topic/232077-1125-kerbaloverengineering-koe-performance-optimization-for-ksp-and-its-mods/), which optimises the game and its graphics mods and complements FPS Throttle rather than overlapping with it.
- With **Keep command parts** unticked, a probe or lander you undock on purpose is unloaded beyond 150 m like any other piece, while the governor is in Limit or above.
- After a quickload, pieces that separated before the save count as debris only if the game classes them as Debris.
- "Secondary effects" is written for Firefly 1.0.6 and may need an update if Firefly changes.
- The target is a frame rate to hold, not a cap: the mod never slows the game down.

## Suggest a lever

Every lever so far comes from something measured on one install. If you know a mod, or a part of the stock game, that costs frames and could be slowed down or switched off while nobody is looking at it, please say so in an issue on the GitHub page: what it is, in which scene it hurts, and if you can a `KSP.log` with two snapshots. Mods that already expose a setting for it are the easiest to add.

## Sending logs and screenshots

If a bug is hard to describe, files help more than words. Zip them and upload the archive here — no account needed:

**https://www.dropbox.com/request/3yix5g4b6kxagxwebn10**

Name the zip `FPSThrottle_<issue number or forum nick>.zip` (for example `FPSThrottle_issue12.zip` or `FPSThrottle_forum-yournick.zip`) and mention it in your issue or forum post.

Useful files, in order of importance:

- `KSP.log`, in the KSP folder (FPS Throttle's lines start with `[FPSThrottle]`). Press **Log snapshot** while the problem is on screen, and for a frame rate problem once more with the suspect lever unticked. With `log = True` in `FPSThrottle.cfg` every change of state is logged too;
- `Player.log`:
  - Windows: `%USERPROFILE%\AppData\LocalLow\Squad\Kerbal Space Program\Player.log`
  - Linux: `~/.config/unity3d/Squad/Kerbal Space Program/Player.log`
  - macOS: `~/Library/Logs/Unity/Player.log`
- `GameData/FPSThrottle/PluginData/settings.cfg`: what you changed in the window;
- `GameData/ModuleManager.ConfigCache`, if a patch changes the defaults;
- screenshots (F1, saved in `Screenshots/`), ideally with the FPS Throttle window open;
- the save (`saves/<name>/persistent.sfs`) or the `.craft` file, if the bug depends on a specific vessel or situation.

Please reproduce the problem in a fresh game session first, then quit KSP before zipping, so the logs are complete.

**Privacy.** Logs contain the paths of your KSP install, which on Windows usually include your user name. Edit them out if you prefer; it does not affect the diagnosis. Dropbox asks for a name and an email before uploading: a nickname is fine. Files are deleted once the issue is closed.

## Credits

Written with the help of [Claude Code](https://claude.com/claude-code) (Claude Fable 5.2).

## License

The mod is released under the MIT license: see `LICENSE`. The screenshots in `docs/images` are licensed under CC BY-SA 4.0 (see `docs/images/LICENSE.txt`); only the mod's window is covered, not the game graphics.

Kerbal Space Program, the Kerbals and all related characters, names, marks and settings belong to their respective owners. They appear here as fan content and are not covered by this license. This project is not affiliated with or endorsed by the owners of Kerbal Space Program.
