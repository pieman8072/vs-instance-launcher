# Notes for future sessions

Windows launcher (WinForms, net10.0-windows, framework-dependent single-file exe) that gives Vintage Story separate
instances via the client's `--dataPath` argument.

## Layout
- `src/Core`: plain net10.0 library with all file logic (instances, clientsettings.json edits, mod/save scanning, launch,
  kept game copies). Builds and tests on Linux.
- `src/App`: WinForms UI. Builds only on Windows (the session can't restore the Windows Desktop targeting pack because
  nuget.org is blocked), so UI compile errors show up in CI (`build.txt` on the results branch).
- `tests/CoreTests`: plain console test runner, no NuGet (`dotnet run --project tests/CoreTests`), runs in the session.
- Copying over something the user has (`WorldCopy`, `FileOps.InstallMod`): copy to a temp name in the same folder, then
  swap by renaming (`FileOps.MoveAll` undoes a half-done swap). The old one ends up as "name (old)" and the UI sends it to
  the Recycle Bin. Keep new copy code on this pattern.
- Delete with `Ui.Recycle*` only. Windows' own questions stay on (`Ui.RecycleDialogs`), because it erases what doesn't fit in
  the Recycle Bin for good. "No" throws `OperationCanceledException`. In the self-test they're off: nobody can answer.
- `Instance.MetaUnread`: instance.json was locked, so its details aren't known. Core refuses to start, change or clone it.
- `src/App/SelfTest.cs`: `VSInstanceLauncher.exe --selftest <file>` drives the real window and dialogs in CI
  (whoami.exe stands in for Vintagestory.exe). It writes PASS/FAIL lines and DONE.
  Questions get their default answer. `GameInstall.RunningOverride` fakes a running game. Background copies need the
  `Start` helper there (outside a message loop WinForms has no context to come back to).

## Game facts this relies on (checked against anegostudios/vsapi `Config/GamePaths.cs`, Dec 2026)
- `--dataPath` replaces `GamePaths.DataPath`. Mods, Saves, ModConfig, Logs, Cache, Playerdata, Macros and
  clientsettings.json all live under it, and in-game mod installs/updates go to `DataPath/Mods`.
- `clientsettings.json` → `stringListSettings.modPaths` lists the mod folders. The normal game's copy has an
  **absolute** `...\VintagestoryData\Mods`, so a copied settings file must be re-pointed
  (`ClientSettingsFile.FixModPaths`, run on create, clone, rename and every launch). Relative `Mods` = game install
  (vanilla mods): always kept. A user's own extra mod folders are kept.
- `serverconfig.json` → `ModPaths` is the same kind of list and gets the same treatment (`ServerConfigFile`). Not checked
  whether single player uses it. A file that can't be read or written is left alone and never stops a clone or a start.
- Disabled mods: `stringListSettings.disabledMods`, entries `modid@version`. The game rewrites clientsettings.json when it
  closes, so toggling while the game runs gets undone (the UI warns about this).
- Game version: ProductVersion of `VintagestoryAPI.dll`.
- World name: a `.vcdbs` save is SQLite. Table `gamedata (savegameid integer PRIMARY KEY, data BLOB)` has one row whose
  blob is the game's protobuf SaveGame; **field 13 = world name** (checked on a real 1.22.7 save whose file name differs
  from its in-game name). Other fields seen: 17 a save timestamp string, 18 and 21 game version strings, 34 a GUID.
  Read with the built-in `SqliteReader` (no native SQLite dependency); cached per file size + mtime.

## Releases
Same as the mod repos: `[release]` in a commit message on main (or a dispatch with release=true) publishes `v<version>`
with the zip and that version's CHANGELOG section. The csproj `<Version>` must match the top CHANGELOG section.
Read CI results with `git clone -q --depth 1 -b ci-results-main https://github.com/pieman8072/vs-instance-launcher /tmp/cires`.
