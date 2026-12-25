// Plain test runner (no NuGet packages needed). Exit code = number of failures.
using System.IO.Compression;
using System.Text.Json.Nodes;
using VSLauncher.Core;

int failures = 0, passes = 0;
void Check(bool ok, string what)
{
    if (ok) { passes++; Console.WriteLine("PASS " + what); }
    else { failures++; Console.WriteLine("FAIL " + what); }
}

var root = Path.Combine(Path.GetTempPath(), "vsl-tests-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(root);
Environment.SetEnvironmentVariable("VSLAUNCHER_CONFIG_DIR", Path.Combine(root, "cfg"));

try
{
    // --- a fake game install and normal data folder ---
    var game = Path.Combine(root, "game");
    Directory.CreateDirectory(game);
    File.WriteAllText(Path.Combine(game, GameInstall.ClientExe), "");
    var normal = Path.Combine(root, "VintagestoryData");
    Directory.CreateDirectory(Path.Combine(normal, "Mods"));
    Directory.CreateDirectory(Path.Combine(normal, "ModConfig"));
    Directory.CreateDirectory(Path.Combine(normal, "Saves"));
    Directory.CreateDirectory(Path.Combine(normal, "Logs"));
    File.WriteAllText(Path.Combine(normal, "Logs", "client-main.log"), "old log");
    File.WriteAllText(Path.Combine(normal, "ModConfig", "carryon.json"), "{}");
    File.WriteAllBytes(Path.Combine(normal, "Saves", "My World.vcdbs"), new byte[1234]);

    var settings = new JsonObject
    {
        ["stringSettings"] = new JsonObject { ["playername"] = "tester", ["sessionkey"] = "abc" },
        ["intSettings"] = new JsonObject { ["viewDistance"] = 256 },
        ["stringListSettings"] = new JsonObject
        {
            ["modPaths"] = new JsonArray("Mods", Path.Combine(normal, "Mods")),
            ["disabledMods"] = new JsonArray("carryon@1.14.2"),
        },
    };
    File.WriteAllText(Path.Combine(normal, "clientsettings.json"), settings.ToJsonString());

    // zip mod: odd casing, comments and a trailing comma (the game accepts these)
    var zipPath = Path.Combine(normal, "Mods", "carryon_1.14.2.zip");
    using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
    {
        var e = zip.CreateEntry("modinfo.json");
        using var w = new StreamWriter(e.Open());
        w.Write("{ // comment\n \"Type\": \"code\", \"Name\": \"Carry On\", \"ModID\": \"carryon\", \"Version\": \"1.14.2\",\n" +
                " \"authors\": [\"Copygirl\", \"NerdScurvy\"], \"dependencies\": { \"game\": \"1.22.0\", \"survival\": \"\", \"somelib\": \"1.0.0\" },\n}");
    }
    // folder mod without modid (id comes from the name)
    var folderMod = Path.Combine(normal, "Mods", "MyFolderMod");
    Directory.CreateDirectory(folderMod);
    File.WriteAllText(Path.Combine(folderMod, "modinfo.json"), "{ \"type\": \"content\", \"name\": \"My Folder-Mod\", \"version\": \"0.1.0\" }");
    // broken zip
    File.WriteAllText(Path.Combine(normal, "Mods", "broken.zip"), "not a zip");

    var cfg = new LauncherConfig { GamePath = game, NormalDataPath = normal, InstancesRoot = Path.Combine(root, "instances") };
    cfg.FillDefaults();
    var store = new InstanceStore(cfg);

    // --- mod scanning ---
    var mods = ModScanner.Scan(Path.Combine(normal, "Mods"));
    Check(mods.Count == 3, "scan finds 3 mods");
    var carry = mods.FirstOrDefault(m => m.ModId == "carryon");
    Check(carry != null && carry.Version == "1.14.2" && carry.Name == "Carry On", "zip modinfo read with odd casing/comments/trailing comma");
    Check(carry?.GameDependency == "1.22.0", "game dependency read");
    Check(carry?.Authors == "Copygirl, NerdScurvy", "authors joined");
    Check(carry != null && carry.ModDependencies.Count == 1 && carry.ModDependencies[0] == "somelib@1.0.0", "mod deps exclude game/survival");
    Check(carry != null && ModScanner.MissingDependencies(carry, mods).SequenceEqual(["somelib"]), "missing dependency found");
    Check(mods.Any(m => m.IsFolder && m.ModId == "myfoldermod"), "folder mod id derived from name like the game does");
    Check(mods.Any(m => m.FileName == "broken.zip" && m.Problem != null), "broken zip reported, not thrown");

    // --- list & normal entry ---
    var list = store.List();
    Check(list.Count == 1 && list[0].IsNormal && list[0].DataPath == normal, "list starts with the normal game");

    // --- create with settings + mods ---
    var a = store.Create(new CreateOptions { Name = "Modded 1", Source = store.Normal(), CopySettings = true, CopyMods = true });
    Check(Directory.Exists(a.DataPath) && a.DataPath.EndsWith(Path.Combine("Modded 1", "data")), "instance data folder created");
    Check(File.Exists(Path.Combine(a.ModsPath, "carryon_1.14.2.zip")), "mods copied");
    Check(File.Exists(Path.Combine(a.ModConfigPath, "carryon.json")), "mod config copied");
    Check(!File.Exists(Path.Combine(a.SavesPath, "My World.vcdbs")), "saves not copied when unticked");
    var acs = ClientSettingsFile.Load(a.DataPath)!;
    Check(acs.ModPaths.SequenceEqual(["Mods", Path.Combine(a.DataPath, "Mods")]), "modPaths now point at the instance, not VintagestoryData");
    Check(acs.GetString("sessionkey") == "abc", "login kept");
    Check(acs.IsDisabled("carryon", "1.14.2"), "disabled list kept");
    var normalCs = ClientSettingsFile.Load(normal)!;
    Check(normalCs.ModPaths.Contains(Path.Combine(normal, "Mods")), "normal game's settings untouched");
    var raw = JsonNode.Parse(File.ReadAllText(Path.Combine(a.DataPath, "clientsettings.json")))!;
    Check((int?)raw["intSettings"]?["viewDistance"] == 256, "other settings preserved on rewrite");

    // --- toggle mods ---
    acs.SetDisabled("carryon", "1.14.2", false);
    acs.SetDisabled("myfoldermod", "0.1.0", true);
    acs.Save();
    var acs2 = ClientSettingsFile.Load(a.DataPath)!;
    Check(!acs2.IsDisabled("carryon", "1.14.2") && acs2.IsDisabled("myfoldermod", "0.1.0"), "enable/disable saved as modid@version");

    // --- validation ---
    Check(store.ValidateName("modded 1") != null, "duplicate name refused (case-insensitive)");
    Check(store.ValidateName("Normal game") != null, "reserved name refused");
    Check(store.ValidateName("  ") != null, "empty name refused");
    Check(InstanceStore.SafeFolderName("a/b:c*?") == "a_b_c__", "unsafe characters replaced");

    // --- empty instance ---
    var e1 = store.Create(new CreateOptions { Name = "Vanilla" });
    Check(Directory.Exists(e1.ModsPath) && !ClientSettingsFile.Exists(e1.DataPath), "empty instance: Mods folder, no settings");

    // --- clone (everything) ---
    var full = store.Create(new CreateOptions { Name = "Full", Source = store.Normal(), CopySettings = true, CopyMods = true, CopySaves = true });
    Check(File.Exists(Path.Combine(full.SavesPath, "My World.vcdbs")), "saves copied when ticked");
    var cl = store.Clone(full, "Full copy");
    Check(File.Exists(Path.Combine(cl.SavesPath, "My World.vcdbs")) && File.Exists(Path.Combine(cl.ModsPath, "carryon_1.14.2.zip")), "clone copies saves and mods");
    Check(ClientSettingsFile.Load(cl.DataPath)!.ModPaths.SequenceEqual(["Mods", Path.Combine(cl.DataPath, "Mods")]), "clone's modPaths point at the clone");
    var cloneNormal = store.Clone(store.Normal(), "From normal");
    Check(!Directory.Exists(Path.Combine(cloneNormal.DataPath, "Logs")), "clone skips logs");

    // --- rename ---
    var renamed = store.Rename(e1, "Vanilla 1.22");
    Check(renamed.Name == "Vanilla 1.22" && renamed.Folder.EndsWith("Vanilla 1.22") && !Directory.Exists(e1.Folder), "rename moves folder");
    Check(store.Find("vanilla 1.22") != null, "find by name");
    var renamed2 = store.Rename(renamed, "VANILLA 1.22");
    Check(renamed2.Name == "VANILLA 1.22", "case-only rename works");

    // --- launching ---
    var psi = store.BuildStartInfo(a);
    Check(psi.FileName == Path.Combine(game, "Vintagestory.exe") && psi.WorkingDirectory == game, "starts the game exe from its folder");
    Check(psi.ArgumentList.SequenceEqual(["--dataPath", a.DataPath]), "passes --dataPath");
    Check(store.BuildStartInfo(store.Normal()).ArgumentList.Count == 0, "normal game gets no --dataPath");
    a.Meta.ExtraArgs = "--tracelog --addModPath \"C:\\My Mods\"";
    Check(store.BuildStartInfo(a).ArgumentList.SequenceEqual(["--dataPath", a.DataPath, "--tracelog", "--addModPath", "C:\\My Mods"]), "extra args split with quotes");
    a.Meta.ExtraArgs = null;

    // modPaths fix also drops another instance's Mods folder
    var b = store.Create(new CreateOptions { Name = "Copy of A", Source = a, CopySettings = true });
    var bcs = ClientSettingsFile.Load(b.DataPath)!;
    Check(bcs.ModPaths.SequenceEqual(["Mods", Path.Combine(b.DataPath, "Mods")]), "copying settings from an instance re-points modPaths");
    // a user's own extra mod folder is kept
    bcs.SetStringList("modPaths", ["Mods", Path.Combine(b.DataPath, "Mods"), Path.Combine(root, "MyDevMods")]);
    bcs.Save();
    Check(!store.FixSettings(b), "user's own extra mod folder left alone");

    // --- game version change + keeping a version ---
    // Any managed DLL has a readable version; use this test's own Core DLL as a stand-in VintagestoryAPI.dll (version 1.0.0).
    var apiStandIn = typeof(InstanceStore).Assembly.Location;
    File.Copy(apiStandIn, Path.Combine(game, "VintagestoryAPI.dll"), true);
    Directory.CreateDirectory(Path.Combine(game, "assets", "survival"));
    File.WriteAllText(Path.Combine(game, "assets", "survival", "x.json"), "{}");
    File.WriteAllText(Path.Combine(game, "unins000.exe"), "");
    var gv = GameInstall.Version(game);
    Check(gv != null && GameVersion.Parse(gv) != null, $"game version read from VintagestoryAPI.dll ({gv})");
    a.Meta.LastGameVersion = gv;
    Check(store.GameVersionChange(a) == null, "no warning when the version is unchanged");
    a.Meta.LastGameVersion = "0.9.0";
    var change = store.GameVersionChange(a);
    Check(change != null && change.Value.Old == "0.9.0" && change.Value.New == gv, "warning when the game was updated");
    a.Meta.LastGameVersion = gv;
    var progressCalls = 0;
    var kept = store.KeepGameVersion(a, new Progress<(int, int)>(_ => progressCalls++));
    Check(GameInstall.IsValid(kept) && kept.StartsWith(store.GamesRoot) && a.Meta.GamePath == kept, "game copy made and instance points at it");
    Check(File.Exists(Path.Combine(kept, "assets", "survival", "x.json")) && !File.Exists(Path.Combine(kept, "unins000.exe")), "copy has assets, not the uninstaller");
    Check(Instance.Load(a.Folder)!.Meta.GamePath == kept, "kept game path saved");
    Check(store.KeptGames().Count == 1, "kept games listed");
    Check(store.List().All(i => !i.Folder.StartsWith(store.GamesRoot)), "_games folder isn't listed as an instance");
    Check(store.KeepGameVersion(a) == kept, "keeping again reuses the copy");
    Check(store.BuildStartInfo(a).FileName == Path.Combine(kept, "Vintagestory.exe"), "instance starts the kept copy");
    a.Meta.GamePath = null; a.SaveMeta();

    // --- saves ---
    var saves = SaveScanner.Scan(full.SavesPath);
    Check(saves.Count == 1 && saves[0].Name == "My World" && saves[0].Size == 1234, "save scanned");

    // --- world names read from inside the save (SQLite gamedata -> protobuf field 13) ---
    var fx = Path.Combine(AppContext.BaseDirectory, "fixtures");
    Check(SaveScanner.ReadWorldName(Path.Combine(fx, "overflow.vcdbs")) == "Serene Doodle Place", "world name read across a long overflow chain");
    Check(SaveScanner.ReadWorldName(Path.Combine(fx, "tiny-pages.vcdbs")) == "Mein schöne Welt é – 世界", "world name with non-English characters, multi-level table list");
    Check(SaveScanner.ReadWorldName(Path.Combine(fx, "small.vcdbs")) == "Small", "world name from a small save");
    Check(SaveScanner.ReadWorldName(Path.Combine(fx, "no-name.vcdbs")) == null, "save without a name gives null");
    Check(SaveScanner.ReadWorldName(Path.Combine(fx, "no-gamedata.vcdbs")) == null, "save without gamedata gives null");
    Check(SaveScanner.ReadWorldName(Path.Combine(fx, "not-a-db.vcdbs")) == null, "non-database file gives null, no exception");
    Check(SaveScanner.ReadWorldName(Path.Combine(fx, "missing.vcdbs")) == null, "missing file gives null");
    var wn = Path.Combine(root, "wn");
    Directory.CreateDirectory(wn);
    File.Copy(Path.Combine(fx, "overflow.vcdbs"), Path.Combine(wn, "some file name.vcdbs"));
    File.Copy(Path.Combine(fx, "not-a-db.vcdbs"), Path.Combine(wn, "broken one.vcdbs"));
    var scanned = SaveScanner.Scan(wn);
    Check(scanned.Any(s => s.Name == "Serene Doodle Place" && s.FileStem == "some file name"), "scan shows the in-game name, file name kept separately");
    Check(scanned.Any(s => s.Name == "broken one" && s.WorldName == null), "unreadable save falls back to its file name");
    using (var db = new SqliteReader(Path.Combine(fx, "tiny-pages.vcdbs")))
        Check(db.FindTableRoot("dummy_table_with_a_long_name_079") != null && db.FindTableRoot("nope") == null, "table lookup through interior pages");
    var realSave = Environment.GetEnvironmentVariable("VSL_REAL_SAVE");
    if (!string.IsNullOrWhiteSpace(realSave) && File.Exists(realSave))
    {
        var expected = Environment.GetEnvironmentVariable("VSL_REAL_SAVE_NAME");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var got = SaveScanner.ReadWorldName(realSave);
        Check(got == expected, $"real save name read: '{got}' in {sw.ElapsedMilliseconds} ms");
    }

    // --- versions ---
    Check(GameVersion.Compare("1.22.7", "1.22.0") > 0, "1.22.7 > 1.22.0");
    Check(GameVersion.Compare("1.21.6", "1.22.0-rc.1") < 0, "pre-release suffix ignored");
    Check(GameVersion.Compare("1.22", "1.22.0") == 0, "missing parts are zero");
    Check(GameVersion.Compare("garbage", "1.0") == 0, "unparseable compares equal");
    Check(GameVersion.MinorOf("1.22.7") == "1.22", "minor version");

    // --- duplicates ---
    var dupDir = Path.Combine(root, "dups");
    Directory.CreateDirectory(dupDir);
    foreach (var v in new[] { "1.0.0", "1.1.0" })
    {
        using var z = ZipFile.Open(Path.Combine(dupDir, $"x_{v}.zip"), ZipArchiveMode.Create);
        using var w = new StreamWriter(z.CreateEntry("modinfo.json").Open());
        w.Write($"{{\"modid\":\"x\",\"name\":\"X\",\"version\":\"{v}\"}}");
    }
    Check(ModScanner.Duplicates(ModScanner.Scan(dupDir)).SetEquals(["x"]), "duplicate versions detected");

    // --- config round trip ---
    cfg.LastSelected = "Full";
    cfg.Save();
    Check(LauncherConfig.Load().LastSelected == "Full" && LauncherConfig.Load().InstancesRoot == cfg.InstancesRoot, "config saved and loaded");

    Check(FileOps.FormatSize(1536) == "1.5 KB", "size formatting");

    // --- unexpected situations ---
    foreach (var bad in new[] { "[]", "\"text\"", "42", "null", "", "{", "{\"name\":\"\\ud800\"}", "{\"modid\":[1],\"dependencies\":7,\"authors\":{}}" })
    {
        ModEntry? got = null;
        try { got = ModScanner.FromJson("x.zip", bad, false); } catch (Exception ex) { Console.WriteLine(ex.GetType().Name); }
        Check(got != null, "odd modinfo.json doesn't throw: " + bad);
    }

    // instances folder inside VintagestoryData
    var normal2 = Path.Combine(root, "Data2");
    Directory.CreateDirectory(Path.Combine(normal2, "Mods"));
    Directory.CreateDirectory(Path.Combine(normal2, "Logs"));
    File.WriteAllText(Path.Combine(normal2, "Mods", "m.zip"), "x");
    var store2 = new InstanceStore(new LauncherConfig { GamePath = game, NormalDataPath = normal2, InstancesRoot = Path.Combine(normal2, "Instances") });
    using (new FileStream(Path.Combine(normal2, "Logs", "client-main.log"), FileMode.Create, FileAccess.Write, FileShare.None))
    {
        var n1 = store2.Clone(store2.Normal(), "One");
        var n2 = store2.Clone(store2.Normal(), "Two");
        Check(File.Exists(Path.Combine(n2.ModsPath, "m.zip")) && !Directory.Exists(Path.Combine(n1.DataPath, "Instances")) &&
              !Directory.Exists(Path.Combine(n2.DataPath, "Instances")), "clone with the instances folder inside the data folder, logs locked");
    }
    FileOps.CopyDirectory(normal2, Path.Combine(normal2, "sub", "copy"));
    Check(!Directory.Exists(Path.Combine(normal2, "sub", "copy", "sub", "copy")), "copying a folder into itself stops");

    Check(InstanceStore.SafeFolderName("con") == "_con" && InstanceStore.SafeFolderName("Aux.old") == "_Aux.old" &&
          InstanceStore.SafeFolderName("com1") == "_com1" && InstanceStore.SafeFolderName("Console") == "Console", "names Windows reserves");
    Check(!FileOps.SamePath(store2.Create(new CreateOptions { Name = "_games" }).Folder, store2.GamesRoot), "an instance can't take the kept games folder");

    // game settings: damaged file, odd entries
    var odd = store2.Create(new CreateOptions { Name = "Odd" });
    File.WriteAllText(ClientSettingsFile.PathFor(odd.DataPath), "{\"stringListSettings\":{\"modPaths\":[1,null,\"Mods\"],\"disabledMods\":[{},\"a@1\"]}}");
    var oddCs = ClientSettingsFile.Load(odd.DataPath)!;
    Check(oddCs.IsDisabled("a", "1") && oddCs.ModPaths.SequenceEqual(["Mods"]), "odd entries in clientsettings.json are skipped");
    File.WriteAllText(ClientSettingsFile.PathFor(odd.DataPath), "{ \"stringList");
    var msg = "";
    try { store2.FixSettings(odd); } catch (InvalidDataException ex) { msg = ex.Message; }
    Check(msg.Contains("damaged"), "damaged clientsettings.json gives a clear message");

    // rename drops the old mods folder from the game's list
    var ren = store2.Create(new CreateOptions { Name = "Before" });
    File.WriteAllText(ClientSettingsFile.PathFor(ren.DataPath), new JsonObject { ["stringListSettings"] = new JsonObject { ["modPaths"] = new JsonArray("Mods", ren.ModsPath) } }.ToJsonString());
    var ren2 = store2.Rename(ren, "After");
    Check(ClientSettingsFile.Load(ren2.DataPath)!.ModPaths.SequenceEqual(["Mods", ren2.ModsPath]), "rename re-points modPaths and drops the old path");

    // unreadable launcher files are kept
    File.WriteAllText(Path.Combine(ren2.Folder, Instance.MetaFile), "{ \"Name\": \"After\", \"GamePath\": \"D:/old game");
    Check(Instance.Load(ren2.Folder)!.Name == "After" && File.ReadAllText(Path.Combine(ren2.Folder, Instance.MetaFile + ".unreadable")).Contains("old game"), "unreadable instance.json is kept");
    File.WriteAllText(LauncherConfig.ConfigFile, "{ \"InstancesRoot\": \"E:/mine\", ");
    LauncherConfig.Load().Save();
    Check(File.ReadAllText(LauncherConfig.ConfigFile + ".unreadable").Contains("E:/mine"), "unreadable launcher settings are kept");

    Check(FileOps.QuoteArg("My pack") == "\"My pack\"" && FileOps.QuoteArg("6\" gun") == "\"6\\\" gun\"" && FileOps.QuoteArg("a\\") == "\"a\\\\\"", "shortcut arguments quoted");
}
catch (Exception ex)
{
    failures++;
    Console.WriteLine("FAIL unexpected exception: " + ex);
}
finally
{
    try { Directory.Delete(root, true); } catch (Exception) { }
}

Console.WriteLine($"{passes} passed, {failures} failed");
return failures;
