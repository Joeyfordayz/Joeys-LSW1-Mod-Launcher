# Joey's LSW1 Mod Launcher

A mod launcher for **LEGO Star Wars: The Video Game** (PC, 2005). Tick the mods you want, click Launch, and play. There is nothing else to install.

## [Download the latest version](https://github.com/Joeyfordayz/Joeys-LSW1-Mod-Launcher/releases/latest)

## Setup

1. Download the zip from the link above.
2. Before extracting it, right-click the zip and choose **Properties**. Tick **Unblock** and click **Apply**.

   <img src="Images/unblock.png" alt="The zip's Properties window, with Unblock ticked and Apply circled" width="320">

3. Extract the whole folder anywhere, such as Documents.
4. Run `Joeys LSW1 Mod Launcher.exe`.
5. The first time, Windows may ask for permission to make changes. The launcher patches the game so it can use up to 4 GB of memory, and keeps a backup.

You need your own installed copy of the game. If it isn't **version 1.0.0.2** yet, the launcher offers to open the official updater.

### If Windows says "Windows protected your PC"

This shows up if you skipped step 2, because the launcher is a new program that Windows doesn't recognize yet. Click **More info**, then **Run anyway**.

Only unblock it or run it if you downloaded it from this page. All of the code is in the [Source](Source) folder if you want to check it or build it yourself.

## What it does

**Mods**
- **NoCut:** skips cutscenes and, if you like, the vehicle levels
- **Cutscene Pausing:** lets you pause during cutscenes
- **Debug Menu:** unlocks the developers' debug menu
- **Progress Tracker:** follows your minikits, super-kits, levels and shop items live, with an overlay for OBS
- **Anti-aliasing:** x2 to x16
- **Skip DxDiag:** skips the hardware check, so the game starts and restarts faster
- **CPU Affinity Fix:** helps with stability (on by default)
- **Autosave Fix:** makes the autosave option in the game work

**Display**
- Any resolution, in a borderless window, normal window or fullscreen
- Widescreen fix
- Framerate limit and an FPS counter in the game's own lettering
- A game volume slider that works while you play
- A clock in the corner of the screen, and a choice of colors for both

**Controllers**
- Xbox, PlayStation, GameCube and most others
- A fix for round sticks, so diagonals run at full speed
- Stick calibration, for GameCube notches and round sticks
- Controller and keyboard input displays for OBS, with a custom layout if you want one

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
- Progress Tracker by Joeyfordayz and Saber
- The 1.0.0.2 updater is the game's official one, unchanged
- Debug Menu by [yodadude2003/IsaMorphic](https://github.com/yodadude2003/LSW1DebugPatcher)
- [MinHook](https://github.com/TsudaKageyu/minhook) by Tsuda Kageyu
- Controller layouts from [SDL_GameControllerDB](https://github.com/mdqinc/SDL_GameControllerDB)
- AuToMaNiAk005, whose widescreen tool showed which HUD values matter

This is a fan project. It isn't connected to LEGO, Lucasfilm, Disney, Giant or Traveller's Tales.
