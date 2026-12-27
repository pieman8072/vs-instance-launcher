using System.Diagnostics;

namespace VSLauncher.Core;

public sealed class CreateOptions
{
    public required string Name { get; init; }
    /// <summary>Copy from this instance (or the normal game). Null = start empty.</summary>
    public Instance? Source { get; init; }
    /// <summary>clientsettings.json (graphics, controls, login) and Macros.</summary>
    public bool CopySettings { get; init; }
    /// <summary>Mods and ModConfig.</summary>
    public bool CopyMods { get; init; }
    /// <summary>Saves, Playerdata and Maps.</summary>
    public bool CopySaves { get; init; }
    /// <summary>The whole data folder (used by Clone). Overrides the three flags above.</summary>
    public bool CopyEverything { get; init; }
    public string? GamePath { get; init; }
    public string? Notes { get; init; }
}

public sealed class InstanceStore
{
    public LauncherConfig Config { get; }

    public InstanceStore(LauncherConfig config) => Config = config;

    public const string NormalName = "Normal game";

    public Instance Normal()
    {
        return new Instance(Config.NormalDataPath, new InstanceMeta
        {
            Name = NormalName,
            Notes = "Your regular Vintage Story data folder (VintagestoryData). The launcher never moves or deletes it.",
            LastPlayed = Config.NormalLastPlayed,
        }, isNormal: true);
    }

    /// <summary>The normal game first, then every instance by name.</summary>
    public List<Instance> List()
    {
        var list = new List<Instance> { Normal() };
        if (Directory.Exists(Config.InstancesRoot))
        {
            list.AddRange(Directory.EnumerateDirectories(Config.InstancesRoot)
                .Select(Instance.Load)
                .Where(i => i != null)
                .Select(i => i!)
                .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase));
        }
        return list;
    }

    public Instance? Find(string name) =>
        List().FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<string> AllDataPaths() => List().Select(i => i.DataPath);

    public static string SafeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var s = new string(name.Trim().Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim('.', ' ');
        if (s.Length == 0) return "instance";
        // Names Windows keeps for itself (CON, NUL, COM1...), and the launcher's own folder for kept game versions.
        var stem = s.Split('.')[0].TrimEnd().ToUpperInvariant();
        var reserved = stem is "CON" or "PRN" or "AUX" or "NUL" ||
                       (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])) ||
                       s.Equals(GamesFolderName, StringComparison.OrdinalIgnoreCase);
        return reserved ? "_" + s : s;
    }

    /// <summary>Problem with this name, or null if it's fine.</summary>
    public string? ValidateName(string name, Instance? renaming = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Give the instance a name.";
        if (name.Trim().Equals(NormalName, StringComparison.OrdinalIgnoreCase)) return $"\"{NormalName}\" is reserved.";
        if (name.Length > 80) return "That name is too long (80 characters max).";
        var clash = List().FirstOrDefault(i => !i.IsNormal && i != renaming && i.Folder != renaming?.Folder &&
                                              string.Equals(i.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        return clash != null ? "An instance with that name already exists." : null;
    }

    string FreeFolder(string name)
    {
        var baseName = SafeFolderName(name);
        var path = Path.Combine(Config.InstancesRoot, baseName);
        for (int n = 2; Directory.Exists(path) || File.Exists(path); n++)
            path = Path.Combine(Config.InstancesRoot, $"{baseName} ({n})");
        return path;
    }

    public Instance Create(CreateOptions o)
    {
        var err = ValidateName(o.Name);
        if (err != null) throw new ArgumentException(err);
        o.Source?.RequireMeta();

        var folder = FreeFolder(o.Name);
        var inst = new Instance(folder, new InstanceMeta
        {
            Name = o.Name.Trim(),
            GamePath = string.IsNullOrWhiteSpace(o.GamePath) ? null : o.GamePath,
            Notes = o.Notes,
        });
        Directory.CreateDirectory(inst.DataPath);

        try
        {
            if (o.Source != null)
            {
                var src = o.Source.DataPath;
                // Copied worlds were last opened in this version: warn before a newer game upgrades them.
                if (o.CopyEverything || o.CopySaves) inst.Meta.LastGameVersion = o.Source.Meta.LastGameVersion;
                if (o.CopyEverything) inst.Meta.ExtraArgs = o.Source.Meta.ExtraArgs;
                if (o.CopyEverything)
                {
                    // Logs and caches belong to the old instance (and the logs are locked while the game runs).
                    // The instances folder can be inside VintagestoryData: don't copy every other instance along.
                    FileOps.CopyDirectory(src, inst.DataPath, skip: [Path.Combine(src, "Logs"), Path.Combine(src, "Cache"), Config.InstancesRoot]);
                    if (o.Source.IsNormal == false && inst.Meta.GamePath == null) inst.Meta.GamePath = o.Source.Meta.GamePath;
                }
                else
                {
                    if (o.CopySettings)
                    {
                        var cs = ClientSettingsFile.PathFor(src);
                        if (File.Exists(cs)) File.Copy(cs, ClientSettingsFile.PathFor(inst.DataPath), true);
                        FileOps.CopyDirectory(Path.Combine(src, "Macros"), Path.Combine(inst.DataPath, "Macros"));
                    }
                    if (o.CopyMods)
                    {
                        FileOps.CopyDirectory(Path.Combine(src, "Mods"), inst.ModsPath);
                        FileOps.CopyDirectory(Path.Combine(src, "ModConfig"), inst.ModConfigPath);
                    }
                    if (o.CopySaves)
                    {
                        foreach (var d in new[] { "Saves", "Playerdata", "Maps" })
                            FileOps.CopyDirectory(Path.Combine(src, d), Path.Combine(inst.DataPath, d));
                    }
                }
            }
            Directory.CreateDirectory(inst.ModsPath);
            Directory.CreateDirectory(inst.SavesPath);
            FixSettings(inst);
            inst.SaveMeta();
        }
        catch
        {
            try { Directory.Delete(folder, true); } catch (Exception) { }
            throw;
        }
        return inst;
    }

    public Instance Clone(Instance source, string newName) =>
        Create(new CreateOptions { Name = newName, Source = source, CopyEverything = true, Notes = source.IsNormal ? null : source.Meta.Notes });

    /// <summary>Rename; the folder is renamed too when it's free. Returns the reloaded instance.</summary>
    public Instance Rename(Instance inst, string newName)
    {
        if (inst.IsNormal) throw new InvalidOperationException("The normal game can't be renamed.");
        inst.RequireMeta();
        var err = ValidateName(newName, inst);
        if (err != null) throw new ArgumentException(err);
        inst.Meta.Name = newName.Trim();
        inst.SaveMeta();

        var wanted = FileOps.NormalizePath(Path.Combine(Config.InstancesRoot, SafeFolderName(newName)));
        var current = FileOps.NormalizePath(inst.Folder);
        var oldDataPath = inst.DataPath;
        if (string.Equals(wanted, current, StringComparison.Ordinal)) return Instance.Load(inst.Folder)!;
        if (string.Equals(wanted, current, StringComparison.OrdinalIgnoreCase))
        {
            // Only the letter case changed: Windows needs a move via a temp name.
            var tmp = current + ".renaming";
            Directory.Move(current, tmp);
            Directory.Move(tmp, wanted);
        }
        else if (Directory.Exists(wanted) || File.Exists(wanted))
        {
            return Instance.Load(inst.Folder)!; // folder name taken: keep the old folder, the display name still changes
        }
        else Directory.Move(current, wanted);
        var moved = Instance.Load(wanted)!;
        FixSettings(moved, oldDataPath);
        return moved;
    }

    /// <summary>Point the mod folders in clientsettings.json and serverconfig.json at this instance. Returns true if a file changed.</summary>
    public bool FixSettings(Instance inst, string? oldDataPath = null)
    {
        var others = AllDataPaths().Append(Config.NormalDataPath).Append(oldDataPath ?? "").ToList();
        var changed = ServerConfigFile.FixModPaths(inst.DataPath, others);
        var cs = ClientSettingsFile.Load(inst.DataPath);
        if (cs == null || !cs.FixModPaths(inst.DataPath, others)) return changed;
        cs.Save();
        return true;
    }

    // ---- launching ----

    public ProcessStartInfo BuildStartInfo(Instance inst)
    {
        var game = inst.EffectiveGamePath(Config);
        var psi = new ProcessStartInfo(GameInstall.ExePath(game))
        {
            WorkingDirectory = game,
            UseShellExecute = false,
        };
        // The game finds the usual VintagestoryData by itself, but not another folder picked in Settings.
        if (!inst.IsNormal || !FileOps.SamePath(inst.DataPath, LauncherConfig.DefaultNormalDataPath))
        {
            psi.ArgumentList.Add("--dataPath");
            psi.ArgumentList.Add(inst.DataPath);
        }
        foreach (var a in SplitArgs(inst.Meta.ExtraArgs)) psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>Start the game for this instance. Throws with a readable message if it can't.</summary>
    public Process? Launch(Instance inst)
    {
        inst.RequireMeta(); // it could be kept on another game version than the default
        var game = inst.EffectiveGamePath(Config);
        if (!GameInstall.IsValid(game))
            throw new FileNotFoundException($"Vintagestory.exe wasn't found in \"{game}\". Set the game folder in Settings or in this instance's options.");
        if (!inst.IsNormal)
        {
            Directory.CreateDirectory(inst.ModsPath);
            FixSettings(inst);
        }
        var p = Process.Start(BuildStartInfo(inst));
        if (inst.IsNormal)
        {
            Config.NormalLastPlayed = DateTime.Now;
            Config.Save();
        }
        else
        {
            inst.Meta.LastPlayed = DateTime.Now;
            inst.Meta.LastGameVersion = GameInstall.Version(game) ?? inst.Meta.LastGameVersion;
            inst.SaveMeta();
        }
        return p;
    }

    /// <summary>
    /// If the game install has changed version since this instance last ran, returns (old, new); otherwise null.
    /// </summary>
    public (string Old, string New)? GameVersionChange(Instance inst)
    {
        if (inst.IsNormal || string.IsNullOrWhiteSpace(inst.Meta.LastGameVersion)) return null;
        var now = GameInstall.Version(inst.EffectiveGamePath(Config));
        if (now == null || GameVersion.Compare(now, inst.Meta.LastGameVersion) == 0) return null;
        return (inst.Meta.LastGameVersion!, now);
    }

    // ---- kept game versions ----

    /// <summary>Copies of game installs made by "Keep this game version" live here (no instance.json, so they aren't listed as instances).</summary>
    public string GamesRoot => Path.Combine(Config.InstancesRoot, GamesFolderName);
    const string GamesFolderName = "_games";

    /// <summary>Folder a kept copy of this game version goes in.</summary>
    public string KeptGamePath(string version) => Path.Combine(GamesRoot, "Vintagestory " + InstanceStore.SafeFolderName(version));

    /// <summary>Added to the folder name until the whole game is copied.</summary>
    const string UnfinishedSuffix = ".copying";
    static bool IsUnfinished(string folder) => FileOps.NormalizePath(folder).EndsWith(UnfinishedSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Kept game copies: (version, folder). Unfinished ones are left out.</summary>
    public List<(string Version, string Path)> KeptGames()
    {
        if (!Directory.Exists(GamesRoot)) return [];
        return Directory.EnumerateDirectories(GamesRoot)
            .Where(d => GameInstall.IsValid(d) && !IsUnfinished(d))
            .Select(d => (GameInstall.Version(d) ?? Path.GetFileName(d), d))
            .OrderByDescending(t => t.Item1, Comparer<string>.Create(GameVersion.Compare))
            .ToList();
    }

    /// <summary>
    /// Copy the instance's current game install into the launcher's folder (once per version) and point the instance at it,
    /// so updating the main game doesn't change this instance. Reports progress as (filesDone, filesTotal).
    /// </summary>
    public string KeepGameVersion(Instance inst, IProgress<(int Done, int Total)>? progress = null, CancellationToken ct = default)
    {
        if (inst.IsNormal) throw new InvalidOperationException("The normal game always uses the default install.");
        inst.RequireMeta();
        var source = inst.EffectiveGamePath(Config);
        if (!GameInstall.IsValid(source)) throw new FileNotFoundException($"No game install at \"{source}\".");
        if (IsUnfinished(source)) throw new InvalidOperationException($"\"{source}\" is an unfinished copy of the game. Pick another game folder in Options first.");
        var version = GameInstall.Version(source) ?? throw new InvalidDataException("Couldn't read the game version from VintagestoryAPI.dll.");
        var target = KeptGamePath(version);
        if (FileOps.SamePath(source, target)) return target; // already on its own copy

        if (!GameInstall.IsValid(target))
        {
            var tmp = target + UnfinishedSuffix;
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
                // the uninstaller belongs to the real install
                .Where(f => !Path.GetFileName(f).StartsWith("unins", StringComparison.OrdinalIgnoreCase))
                // nor do the instances, if they're kept inside the game folder
                .Where(f => FileOps.IsInside(source, Config.InstancesRoot) || !FileOps.IsInside(f, Config.InstancesRoot))
                .ToList();
            int done = 0;
            try
            {
                foreach (var f in files)
                {
                    ct.ThrowIfCancellationRequested();
                    var dest = Path.Combine(tmp, Path.GetRelativePath(source, f));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Copy(f, dest, true);
                    progress?.Report((++done, files.Count));
                }
                Directory.Move(tmp, target);
            }
            catch
            {
                try { Directory.Delete(tmp, true); } catch (Exception) { }
                throw;
            }
        }
        inst.Meta.GamePath = target;
        inst.SaveMeta();
        return target;
    }

    /// <summary>Split a command line on spaces, honouring double quotes.</summary>
    public static List<string> SplitArgs(string? s)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(s)) return result;
        var cur = new System.Text.StringBuilder();
        bool inQ = false, has = false;
        foreach (var c in s)
        {
            if (c == '"') { inQ = !inQ; has = true; continue; }
            if (char.IsWhiteSpace(c) && !inQ)
            {
                if (has) { result.Add(cur.ToString()); cur.Clear(); has = false; }
                continue;
            }
            cur.Append(c);
            has = true;
        }
        if (has) result.Add(cur.ToString());
        return result;
    }
}
