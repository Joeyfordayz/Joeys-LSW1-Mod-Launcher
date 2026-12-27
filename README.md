# Joey's LSW1 Mod Launcher

A mod launcher for **LEGO Star Wars: The Video Game** (PC, 2005). Tick the mods you want, click Launch, and play. There is nothing else to install.

## [Download the latest version](https://github.com/Joeyfordayz/Joeys-LSW1-Mod-Launcher/releases/latest)

## Setup

1. Download the zip from the link above and extract the whole folder anywhere, such as Documents.
2. Run `Joeys LSW1 Mod Launcher.exe`.
3. Windows may show a blue **"Windows protected your PC"** screen when you open it. Click **More info**, then **Run anyway**. See below for why.
4. The first time, Windows may also ask for permission to make changes. The launcher patches the game so it can use up to 4 GB of memory, and keeps a backup.

You need your own installed copy of the game, **updated to version 1.0.0.2**. No game files are included.

### Why Windows shows a warning

Extracting the zip works like normal. The warning only comes up when you open the launcher, because it's a new program that Windows doesn't recognize yet. It usually shows if you extracted the zip with Windows itself, and not with 7-Zip.

To skip it, right-click the zip **before** you extract it, choose **Properties**, tick **Unblock** and click OK. Only do this, or click Run anyway, if you downloaded the zip from this page. All of the launcher's source code is in the [Source](Source) folder if you want to check it or build it yourself.

## What it does

**Mods**
- **NoCut:** skips cutscenes and, if you like, the vehicle levels
- **Cutscene Pausing:** lets you pause during cutscenes
- **Debug Menu:** unlocks the developers' debug menu
- **Anti-aliasing:** x2 to x16
- **Skip DxDiag:** skips the hardware check, so the game starts and restarts faster
- **CPU Affinity Fix:** helps with stability (on by default)
- **Autosave Fix:** makes the autosave option in the game work

**Display**
- Any resolution, in a borderless window, normal window or fullscreen
- Widescreen fix
- Framerate limit and an FPS counter in the game's own lettering
- A clock in the corner of the screen

**Controllers**
- Xbox, PlayStation, GameCube and most others
- A fix for round sticks, so diagonals run at full speed
- Input display for OBS, in GameCube, Xbox and PlayStation style, with a custom layout if you want one

**Also**
- Quick restart
- Built-in updates that keep your settings and mods
- Add your own mods by dragging them onto the window

`Readme.txt` in the download explains every option, and how to make a mod for the launcher.

## Speedruns

Some options, such as widescreen and Autosave Fix, aren't allowed in speedruns. Check the rules or ask a moderator before using a mod in a run.

## Something wrong?

[Open an issue](https://github.com/Joeyfordayz/Joeys-LSW1-Mod-Launcher/issues) and attach `display.log`, which is next to the launcher.

## Credits

- Launcher, CPU Affinity Fix, Cutscene Pausing and Autosave Fix by Joeyfordayz
- NoCut by Joeyfordayz and Sonic7
- Debug Menu by [yodadude2003/IsaMorphic](https://github.com/yodadude2003/LSW1DebugPatcher)
- [MinHook](https://github.com/TsudaKageyu/minhook) by Tsuda Kageyu
- Controller layouts from [SDL_GameControllerDB](https://github.com/mdqinc/SDL_GameControllerDB)
- AuToMaNiAk005, whose widescreen tool showed which HUD values matter

This is a fan project. It isn't connected to LEGO, Lucasfilm, Disney, Giant or Traveller's Tales.
