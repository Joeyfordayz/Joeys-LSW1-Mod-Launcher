# Joey's LSW1 Mod Launcher

A mod launcher for **LEGO Star Wars: The Video Game** (PC, 2005). Tick the mods you want, click Launch, and play. There is nothing else to install.

## [Download the latest version](https://github.com/Joeyfordayz/Joeys-LSW1-Mod-Launcher/releases/latest)

## Setup

1. Download the zip from the link above and extract the whole folder anywhere, such as Documents.
2. Run `Joeys LSW1 Mod Launcher.exe`.
3. The first time, Windows may ask for permission. The launcher patches the game so it can use up to 4 GB of memory, and keeps a backup.

You need your own installed copy of the game. No game files are included.

### "Windows protected your PC"

Windows shows this for new programs it hasn't seen many people use yet. To avoid it, right-click the zip **before** extracting, choose **Properties**, tick **Unblock** and click OK. Only do this for the zip from this page. All of the launcher's source code is in the [Source](Source) folder if you want to check it or build it yourself.

## What it does

**Mods**
- **NoCut:** skips cutscenes and, if you like, the vehicle levels
- **Cutscene Pausing:** lets you pause during cutscenes
- **Debug Menu:** unlocks the developers' debug menu
- **Anti-aliasing:** x2 to x16
- **CPU Affinity Fix:** helps with stability (on by default)
- **Autosave Fix:** makes the autosave option in the game work

**Display**
- Any resolution, in a borderless window, normal window or fullscreen
- Widescreen fix
- Framerate limit and an FPS counter in the game's own lettering

**Controllers**
- Xbox, PlayStation, GameCube and most others
- A fix for round sticks, so diagonals run at full speed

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
