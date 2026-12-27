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
    Check(store.BuildStartInfo(store.Normal()).ArgumentList.SequenceEqual(["--dataPath", normal]), "normal game in another folder than usual: that folder is passed");
    var usual = new LauncherConfig { GamePath = game, InstancesRoot = cfg.InstancesRoot };
    usual.FillDefaults();
    Check(new InstanceStore(usual).BuildStartInfo(new InstanceStore(usual).Normal()).ArgumentList.Count == 0, "normal game in the usual folder gets no --dataPath");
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

    // serverconfig.json has its own mod folder list: clones and renamed instances get their own folder in it too
    var normalServer = ServerConfigFile.PathFor(normal2);
    var devMods = Path.Combine(root, "MyDevMods");
    var serverJson = new JsonObject
    {
        ["ServerName"] = "Zoë's <server> & co", ["MaxClients"] = 16, ["Upnp"] = null, ["SpawnRate"] = 1.50m,
        ["ModPaths"] = new JsonArray("Mods", Path.Combine(normal2, "Mods"), devMods),
        ["Roles"] = new JsonArray(new JsonObject { ["Code"] = "admin", ["Privileges"] = new JsonArray("build", "ban") }),
    }.ToJsonString();
    File.WriteAllText(normalServer, serverJson);
    List<string> ServerMods(Instance i) => JsonNode.Parse(File.ReadAllText(ServerConfigFile.PathFor(i.DataPath)))!["ModPaths"]!.AsArray().Select(n => (string)n!).ToList();
    bool RestSame(Instance i)
    {
        var was = JsonNode.Parse(serverJson)!.AsObject();
        var now = JsonNode.Parse(File.ReadAllText(ServerConfigFile.PathFor(i.DataPath)))!.AsObject();
        was.Remove("ModPaths");
        now.Remove("ModPaths");
        return JsonNode.DeepEquals(was, now) && was.Select(p => p.Key).SequenceEqual(now.Select(p => p.Key));
    }
    var sc1 = store2.Clone(store2.Normal(), "Server one");
    Check(ServerMods(sc1).SequenceEqual(["Mods", devMods, sc1.ModsPath]) && RestSame(sc1), "clone of the normal game: serverconfig.json points at the clone, the rest and your own mod folder stay");
    var sc2 = store2.Clone(sc1, "Server two");
    Check(ServerMods(sc2).SequenceEqual(["Mods", devMods, sc2.ModsPath]) && RestSame(sc2), "clone of an instance: serverconfig.json points at the new clone");
    Check(ServerMods(sc1).SequenceEqual(["Mods", devMods, sc1.ModsPath]), "cloning an instance leaves its own serverconfig.json alone");
    var sc3 = store2.Rename(sc2, "Server three");
    Check(!FileOps.SamePath(sc3.Folder, sc2.Folder) && ServerMods(sc3).SequenceEqual(["Mods", devMods, sc3.ModsPath]) && RestSame(sc3), "rename re-points serverconfig.json and drops the old path");
    Check(File.ReadAllText(normalServer) == serverJson, "the normal game's serverconfig.json is never changed");

    // a clone made by an older launcher is put right when it's started; one that's right isn't written again
    var sc3File = ServerConfigFile.PathFor(sc3.DataPath);
    File.WriteAllText(sc3File, serverJson);
    Check(store2.FixSettings(sc3) && ServerMods(sc3).SequenceEqual(["Mods", devMods, sc3.ModsPath]), "older clone's serverconfig.json put right at the next start");
    var sc3Text = File.ReadAllText(sc3File);
    Check(!store2.FixSettings(sc3) && File.ReadAllText(sc3File) == sc3Text, "serverconfig.json that's right already is left alone");

    // files the launcher can't use never stop a clone or a start, and stay as they are
    foreach (var bad in new[] { "{ \"ModPaths\": [\"Mods\"", "", "[]", "{}", "{\"ModPaths\":null}", "{\"ModPaths\":[1,\"Mods\"]}", "{\"A\":1,\"A\":2,\"ModPaths\":[\"Mods\"]}" })
    {
        File.WriteAllText(sc3File, bad);
        Check(!store2.FixSettings(sc3) && File.ReadAllText(sc3File) == bad, "serverconfig.json left alone: " + bad);
    }
    File.WriteAllText(sc3File, serverJson);
    using (new FileStream(sc3File, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        Check(!store2.FixSettings(sc3), "serverconfig.json in use by another program doesn't stop the start");
    Directory.CreateDirectory(sc3File + ".tmp"); // the new file can't be written
    Check(!store2.FixSettings(sc3) && File.ReadAllText(sc3File) == serverJson, "serverconfig.json is still whole when writing fails");
    Directory.Delete(sc3File + ".tmp");
    File.Delete(sc3File);
    store2.FixSettings(sc3);
    Check(!File.Exists(sc3File), "no serverconfig.json is made when there is none");

    // unreadable launcher files are kept
    File.WriteAllText(Path.Combine(ren2.Folder, Instance.MetaFile), "{ \"Name\": \"After\", \"GamePath\": \"D:/old game");
    Check(Instance.Load(ren2.Folder)!.Name == "After" && File.ReadAllText(Path.Combine(ren2.Folder, Instance.MetaFile + ".unreadable")).Contains("old game"), "unreadable instance.json is kept");
    File.WriteAllText(LauncherConfig.ConfigFile, "{ \"InstancesRoot\": \"E:/mine\", ");
    LauncherConfig.Load().Save();
    Check(File.ReadAllText(LauncherConfig.ConfigFile + ".unreadable").Contains("E:/mine"), "unreadable launcher settings are kept");

    Check(FileOps.QuoteArg("My pack") == "\"My pack\"" && FileOps.QuoteArg("6\" gun") == "\"6\\\" gun\"" && FileOps.QuoteArg("a\\") == "\"a\\\\\"", "shortcut arguments quoted");

    // --- worlds: the old one is never at risk ---
    var from = Path.Combine(root, "worlds from");
    var to = Path.Combine(root, "worlds to");
    Directory.CreateDirectory(from);
    Directory.CreateDirectory(to);
    string World(string dir, string name) => Path.Combine(dir, name);
    string[] Names(string dir) => Directory.GetFileSystemEntries(dir).Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal).ToArray();
    File.WriteAllText(World(from, "A.vcdbs"), "new A");
    File.WriteAllText(World(from, "A.vcdbs-wal"), "new A unsaved");
    File.WriteAllText(World(to, "A.vcdbs"), "old A");
    File.WriteAllText(World(to, "A.vcdbs-journal"), "old A journal");

    // the copy fails after the world itself was copied: its side file is locked
    using (new FileStream(World(from, "A.vcdbs-wal"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    {
        var r = WorldCopy.CopyAll([World(from, "A.vcdbs")], to);
        Check(r.Copied == 0 && r.Failed.Count == 1 && r.Replaced.Count == 0 && File.ReadAllText(World(to, "A.vcdbs")) == "old A" &&
              Names(to).SequenceEqual(["A.vcdbs", "A.vcdbs-journal"]), "failed world copy: the old world is untouched, nothing left behind");
    }
    var gone = WorldCopy.CopyAll([World(from, "gone.vcdbs"), World(from, "A.vcdbs")], to);
    Check(gone.Copied == 1 && gone.Failed.Count == 1 && gone.Failed[0].StartsWith("gone: "), "one world that can't be read doesn't stop the others");
    Check(File.ReadAllText(World(to, "A.vcdbs")) == "new A" && File.ReadAllText(World(to, "A.vcdbs-wal")) == "new A unsaved" && !File.Exists(World(to, "A.vcdbs-journal")),
        "overwritten world: the new one with its own side files, none of the old one's");
    Check(gone.Replaced.SequenceEqual([World(to, "A (old).vcdbs"), World(to, "A (old).vcdbs-journal")]) && File.ReadAllText(gone.Replaced[0]) == "old A", "the old world is handed back for the Recycle Bin");
    File.WriteAllText(World(to, "B.vcdbs"), "old B");
    Check(WorldCopy.CopyAll([World(from, "B.vcdbs")], to).Failed.Count == 1 && File.ReadAllText(World(to, "B.vcdbs")) == "old B", "a missing world doesn't move the old one away");
    Check(WorldCopy.CopyAll([World(from, "A.vcdbs")], Path.Combine(root, "worlds new")) is { Copied: 1, Replaced.Count: 0 }, "world copied where there was none");

    // the swap itself fails halfway: put everything back
    var threw = false;
    try { FileOps.MoveAll([(World(to, "A.vcdbs"), World(to, "A2.vcdbs")), (World(to, "not there"), World(to, "A.vcdbs"))]); } catch (IOException) { threw = true; }
    Check(threw && File.ReadAllText(World(to, "A.vcdbs")) == "new A" && !File.Exists(World(to, "A2.vcdbs")), "a swap that fails halfway is undone");

    // --- adding mods: copied first, the old one only moved away after that ---
    var mdir = Path.Combine(root, "modsdir");
    string ModFolder(string path, string version, params string[] extra)
    {
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "modinfo.json"), $"{{\"modid\":\"foo\",\"version\":\"{version}\"}}");
        foreach (var x in extra) File.WriteAllText(Path.Combine(path, x), version);
        return path;
    }
    // a zip unpacked one level too deep: the inner folder is dropped on the list
    var inner = ModFolder(Path.Combine(mdir, "foo", "foo"), "1");
    var oldFoo = FileOps.InstallMod(inner, mdir);
    Check(File.Exists(Path.Combine(mdir, "foo", "modinfo.json")) && oldFoo == Path.Combine(mdir, "foo (old)") && Directory.Exists(Path.Combine(oldFoo, "foo")), "the inner folder of a double-nested mod is moved up, not lost");
    Directory.Delete(oldFoo!, true);
    var foo2 = ModFolder(Path.Combine(root, "elsewhere", "foo"), "2", "z.txt");
    using (new FileStream(Path.Combine(foo2, "z.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    {
        threw = false;
        try { FileOps.InstallMod(foo2, mdir); } catch (IOException) { threw = true; }
        Check(threw && ModScanner.Scan(mdir) is [{ Version: "1" }] && Names(mdir).SequenceEqual(["foo"]), "failed folder mod copy: the old mod is untouched, nothing left behind");
    }
    Directory.CreateDirectory(Path.Combine(mdir, "_unfinished copy", "foo")); // as if the launcher was killed while copying
    File.WriteAllText(Path.Combine(mdir, "foo", "only in 1.txt"), "");
    var old1 = FileOps.InstallMod(foo2, mdir);
    Check(ModScanner.Scan(mdir).Single(m => m.FileName == "foo").Version == "2" && Names(Path.Combine(mdir, "foo")).SequenceEqual(["modinfo.json", "z.txt"]) &&
          File.Exists(Path.Combine(old1!, "only in 1.txt")) && Names(mdir).SequenceEqual(["foo", "foo (old)"]), "folder mod replaced, no files of the old version in it");
    var zipNew = Path.Combine(root, "elsewhere", "bar.zip");
    File.WriteAllText(zipNew, "new");
    File.WriteAllText(Path.Combine(mdir, "bar.zip"), "old zip");
    using (new FileStream(zipNew, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    {
        threw = false;
        try { FileOps.InstallMod(zipNew, mdir); } catch (IOException) { threw = true; }
        Check(threw && File.ReadAllText(Path.Combine(mdir, "bar.zip")) == "old zip", "failed zip copy: the old zip is untouched");
    }
    Check(FileOps.InstallMod(zipNew, mdir) == null && File.ReadAllText(Path.Combine(mdir, "bar.zip")) == "new" && Names(mdir).SequenceEqual(["bar.zip", "foo", "foo (old)"]), "zip mod overwritten");

    // --- kept game versions: unfinished copies ---
    var store3 = new InstanceStore(new LauncherConfig { GamePath = game, NormalDataPath = normal, InstancesRoot = Path.Combine(root, "inst3") });
    var k = store3.Create(new CreateOptions { Name = "K" });
    var half = store3.KeptGamePath(gv!) + ".copying";
    var cancel = new CancellationTokenSource();
    var seen = 0;
    threw = false;
    try { store3.KeepGameVersion(k, new Now(() => { if (File.Exists(Path.Combine(half, GameInstall.ClientExe))) { seen = store3.KeptGames().Count + 1; cancel.Cancel(); } }), cancel.Token); }
    catch (OperationCanceledException) { threw = true; }
    Check(threw && seen == 1, "a game copy that's still being made isn't offered");
    Check(!Directory.Exists(half) && store3.KeptGames().Count == 0 && k.Meta.GamePath == null, "a failed game copy is cleaned up and the instance unchanged");
    Directory.CreateDirectory(half); // left by a crash or an older launcher
    File.Copy(Path.Combine(game, GameInstall.ClientExe), Path.Combine(half, GameInstall.ClientExe));
    File.Copy(Path.Combine(game, "VintagestoryAPI.dll"), Path.Combine(half, "VintagestoryAPI.dll"));
    Check(store3.KeptGames().Count == 0, "a left-over unfinished game copy isn't offered");
    k.Meta.GamePath = half;
    threw = false;
    try { store3.KeepGameVersion(k); } catch (InvalidOperationException) { threw = true; }
    Check(threw && Directory.Exists(half), "keeping the version of an unfinished copy is refused");
    k.Meta.GamePath = null;
    Check(store3.KeepGameVersion(k) == store3.KeptGamePath(gv!) && store3.KeptGames().Count == 1 && !Directory.Exists(half), "the next try makes a complete copy");

    // --- clones keep what the update warning needs ---
    var orig = store3.Create(new CreateOptions { Name = "Played" });
    orig.Meta.LastGameVersion = "0.9.0";
    orig.Meta.ExtraArgs = "--tracelog";
    orig.SaveMeta();
    var twin = Instance.Load(store3.Clone(orig, "Played copy").Folder)!;
    Check(store3.GameVersionChange(twin)?.Old == "0.9.0" && twin.Meta.ExtraArgs == "--tracelog", "clone warns about a game update and keeps the extra arguments");
    var withWorlds = store3.Create(new CreateOptions { Name = "With worlds", Source = orig, CopySaves = true });
    var modsOnly = store3.Create(new CreateOptions { Name = "Mods only", Source = orig, CopyMods = true });
    Check(store3.GameVersionChange(withWorlds) != null && store3.GameVersionChange(modsOnly) == null && withWorlds.Meta.ExtraArgs == null, "new instance warns only when worlds were copied");

    // --- instance.json in use by another program ---
    orig.Meta.GamePath = Path.Combine(root, "kept old game");
    orig.SaveMeta();
    var details = File.ReadAllText(Path.Combine(orig.Folder, Instance.MetaFile));
    using (new FileStream(Path.Combine(orig.Folder, Instance.MetaFile), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    {
        var locked = store3.List().First(i => i.Folder == orig.Folder);
        string Refused(Action act) { try { act(); return ""; } catch (InvalidOperationException ex) { return ex.Message; } }
        Check(locked.MetaUnread, "instance with a locked instance.json is listed as unreadable");
        Check(Refused(() => store3.Launch(locked)).Contains("instance.json"), "it isn't started on the default game version");
        locked.Meta.Notes = "typed";
        Check(new Action[] { locked.SaveMeta, () => store3.Clone(locked, "Twin"), () => store3.Rename(locked, "Other"), () => store3.KeepGameVersion(locked) }
            .All(act => Refused(act).Contains("instance.json")) && store3.Find("Twin") == null, "saving, cloning, renaming or keeping a version is refused, not skipped");
    }
    Check(File.ReadAllText(Path.Combine(orig.Folder, Instance.MetaFile)) == details && !Instance.Load(orig.Folder)!.MetaUnread, "its details are unchanged and readable again");

    // --- oversized modinfo.json ---
    var bigDir = Path.Combine(root, "big mods");
    Directory.CreateDirectory(Path.Combine(bigDir, "folder"));
    var blank = new string(' ', 8 * 1024 * 1024);
    File.WriteAllText(Path.Combine(bigDir, "folder", "modinfo.json"), blank);
    using (var z = ZipFile.Open(Path.Combine(bigDir, "big.zip"), ZipArchiveMode.Create))
    using (var w = new StreamWriter(z.CreateEntry("modinfo.json").Open())) w.Write(blank);
    using (var z = ZipFile.Open(Path.Combine(bigDir, "ok.zip"), ZipArchiveMode.Create))
    using (var w = new StreamWriter(z.CreateEntry("modinfo.json").Open())) w.Write("{\"modid\":\"ok\"}" + new string(' ', 500_000));
    var before = GC.GetTotalAllocatedBytes();
    var big = ModScanner.Scan(bigDir);
    var used = GC.GetTotalAllocatedBytes() - before;
    Check(big.Count == 3 && big.Count(m => m.Problem?.Contains("too big") == true) == 2 && big.Any(m => m.ModId == "ok") && used < 8_000_000, $"huge modinfo.json isn't read ({used / 1024} KB used)");
    before = GC.GetTotalAllocatedBytes();
    ModScanner.Scan(bigDir);
    used = GC.GetTotalAllocatedBytes() - before;
    Check(used < 100_000, $"unchanged zips aren't read again ({used / 1024} KB used)");
    using (var z = ZipFile.Open(Path.Combine(bigDir, "ok.zip"), ZipArchiveMode.Update)) z.CreateEntry("extra.txt");
    File.Delete(Path.Combine(bigDir, "big.zip"));
    using (var z = ZipFile.Open(Path.Combine(bigDir, "big.zip"), ZipArchiveMode.Create))
    using (var w = new StreamWriter(z.CreateEntry("modinfo.json").Open())) w.Write("{\"modid\":\"fixed\"}");
    Check(ModScanner.Scan(bigDir).Any(m => m.ModId == "fixed") && ModScanner.Scan(bigDir).Any(m => m.ModId == "ok"), "a changed zip is read again");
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

/// <summary>Progress that reports straight away (Progress&lt;T&gt; reports later, on another thread).</summary>
sealed class Now(Action report) : IProgress<(int Done, int Total)>
{
    public void Report((int Done, int Total) value) => report();
}
