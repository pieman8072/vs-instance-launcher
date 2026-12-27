# Vintage Story Instance Launcher

A small Windows launcher for Vintage Story that keeps **separate mods, worlds and settings for each modpack** (instance), the way Minecraft launchers do.

Each instance is its own Vintage Story data folder. The launcher starts the game with the game's built-in `--dataPath` option, so nothing is hacked or patched. Your normal game (`%APPDATA%\VintagestoryData`) appears as **Normal game** and is never moved or changed.

## Installing
1. Download `VSInstanceLauncher_<version>.zip` from Releases and unzip it anywhere, for example `D:\Games\VSInstanceLauncher`.
2. Run `VSInstanceLauncher.exe`. It needs the .NET 10 Desktop Runtime, which Vintage Story 1.22 already needs, so if the game runs, the launcher runs.
3. If your game isn't in `%APPDATA%\Vintagestory`, set the folder in **File → Settings**.

## Using it
- **New…**: name the instance and choose what to start from:
  - *Nothing*: a fresh, empty instance. You log in the first time it starts.
  - *My normal game* or another instance: copy **settings and login**, **mods** and/or **worlds**.
- **Play**: starts the selected instance. Double-click or Enter also works.
- **Mods tab**:
  - Tick to enable a mod, untick to disable it (the same list the in-game mod manager uses).
  - Drag mod zips onto the list to add them.
  - Remove mods, or copy them to another instance.
  - Warnings show for wrong game version, missing dependencies, two versions of one mod, and broken zips.
- **Worlds tab**: shows each world's in-game name (read from inside the save, so renaming a world in game shows up here too) next to its file name. Copy worlds between instances, import them, or delete them. Close the game first; the launcher asks if it's still running.
- **Clone / Rename / Delete**: Clone copies the worlds too, so it asks first if the game is running. Delete sends the instance to the Recycle Bin. If it doesn't fit in there, Windows asks before erasing it for good.
- **Desktop shortcut**: a shortcut that starts that instance straight away.

## Updates
- **Mod updates from the in-game mod manager** only affect the instance you're playing. The game saves mods into the running instance's own Mods folder, and the launcher makes sure copied settings don't point back at your normal game's Mods folder.
- **Game updates** change the game install, and every instance using it moves to the new version. You get a warning when an instance's game version has changed. To keep an instance on its current version, click **Keep game version** *before* updating the game. That copies the install (about the size of the game folder) into the launcher's folder, and the instance keeps using the copy. Other instances can use the same copy (**Options…**).

## Version
The launcher's version is in the title bar and the bottom-right corner of the window (also in Help → About).

## Where things are
- Instances: `%APPDATA%\VintagestoryInstances\<name>\data` (changeable in Settings)
- Normal game: `%APPDATA%\VintagestoryData` (changeable in Settings; Play then starts the game with that folder)
- Kept game versions: `%APPDATA%\VintagestoryInstances\_games`
- Launcher settings: `%APPDATA%\VSInstanceLauncher\config.json`
