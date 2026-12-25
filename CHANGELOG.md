# Changelog

## [1.0.2] - 2026-12-26

### Fixed
- **Cloning the normal game no longer copies itself over and over** when your instances folder is inside VintagestoryData.
- **One mod with a broken modinfo.json can't crash the mod list any more.** It's shown in red like other broken mods.
- **Clone works while the game is running.** It used to stop at the game's locked log files.
- **Adding a mod: the old version is only removed once the new one is in place.** Saying yes to "replace" and then no to "overwrite" used to remove the mod altogether.
- Replacing a folder mod no longer leaves files of the old version behind.
- The launcher can't be closed in the middle of a copy, which left half an instance on your disk.
- Instances can be called things like "con" or "aux" (names Windows keeps for itself), and desktop shortcuts work for names with quotes in them.
- If the launcher's settings or an instance's details can't be read, the old file is kept as `.unreadable` instead of being replaced. A damaged game settings file gives a clear message.

## [1.0.1] - 2026-12-10

### Added
- **Version number in the window.** The title bar and the bottom-right corner show the launcher's version (also in Help → About).

### Changed
- **Worlds show their in-game name.** The Worlds tab now reads each world's name from inside the save, the same name the game shows, so renaming a world in game also renames it in the launcher. The save's file name is shown in its own column. If a save can't be read (for example while the game is writing it), the file name is shown instead.

## [1.0.0] - 2026-12-09

### Added
- **Instances: separate mods, worlds and settings for each modpack.** Every instance is its own Vintage Story data folder (Mods, Saves, ModConfig, settings, logs), and the launcher starts the game with `--dataPath`, the game's built-in option for this. Your normal VintagestoryData folder shows up as "Normal game", and the launcher never moves or changes it.
- **New instance:** start empty, or copy settings and login, mods and/or worlds from your normal game or another instance. **Clone**, **Rename** and **Delete** (to the Recycle Bin).
- **Mods tab:** tick to enable or untick to disable, using the same list as the in-game mod manager. Add mods by drag-and-drop or the file picker (it offers to replace an older version of the same mod), remove them, and copy them to another instance (configs too). It flags mods made for another game version, missing dependencies, duplicate versions and broken zips.
- **Worlds tab:** copy worlds between instances, import them, or delete them (to the Recycle Bin).
- **Mod updates stay inside the instance.** When settings are copied from another data folder, the launcher points the game's mod folder list at the instance's own Mods. Mods installed or updated from the game's own mod manager then only change that instance.
- **Game updates:** you get a warning when an instance's game version changed since it was last played. **Keep game version** copies the current install into the launcher's folder and points the instance at it, so updating the main game doesn't change that instance. Each instance can use any install or kept copy.
- **Desktop shortcut** for each instance that starts it with one click.
- Notes for each instance, extra game arguments, and a "close the launcher when the game starts" setting.
