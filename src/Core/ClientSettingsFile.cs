using System.Text.Json;
using System.Text.Json.Nodes;

namespace VSLauncher.Core;

/// <summary>
/// Reads and edits the game's clientsettings.json in a data folder. Only the keys the launcher needs are touched
/// (stringListSettings.modPaths and stringListSettings.disabledMods); everything else is written back unchanged.
/// </summary>
public sealed class ClientSettingsFile
{
    public const string FileName = "clientsettings.json";
    const string ListKey = "stringListSettings";

    public string Path { get; }
    readonly JsonObject root;

    ClientSettingsFile(string path, JsonObject root)
    {
        Path = path;
        this.root = root;
    }

    public static string PathFor(string dataPath) => System.IO.Path.Combine(dataPath, FileName);

    public static bool Exists(string dataPath) => File.Exists(PathFor(dataPath));

    /// <summary>Null if the file is missing (the game hasn't run in this data folder yet).</summary>
    public static ClientSettingsFile? Load(string dataPath)
    {
        var path = PathFor(dataPath);
        if (!File.Exists(path)) return null;
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(File.ReadAllText(path),
                documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The game's settings file is damaged:\n{path}\n\nDelete or rename it and the game makes a new one " +
                                           $"(you'll have to log in and pick your settings again).\n\nDetails: {ex.Message}", ex);
        }
        if (node is not JsonObject obj) throw new InvalidDataException($"{path} is not a JSON object");
        return new ClientSettingsFile(path, obj);
    }

    public void Save()
    {
        // Keep a backup like the game does, then write.
        try { if (File.Exists(Path)) File.Copy(Path, System.IO.Path.ChangeExtension(Path, ".launcher.bkp"), true); } catch (IOException) { }
        FileOps.WriteAllTextAtomic(Path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    public List<string> GetStringList(string key)
    {
        if (root[ListKey] is JsonObject lists && lists[key] is JsonArray arr)
            return arr.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "").Where(s => s.Length > 0).ToList();
        return [];
    }

    public void SetStringList(string key, IEnumerable<string> values)
    {
        if (root[ListKey] is not JsonObject lists)
        {
            lists = new JsonObject();
            root[ListKey] = lists;
        }
        var arr = new JsonArray();
        foreach (var v in values) arr.Add(v);
        lists[key] = arr;
    }

    public string? GetString(string key) =>
        root["stringSettings"] is JsonObject s && s[key] is JsonValue v && v.TryGetValue<string>(out var str) ? str : null;

    // ---- mod folders ----

    public List<string> ModPaths => GetStringList("modPaths");

    /// <summary>
    /// Make the game load mods from this data folder's Mods folder, and not from another data folder's
    /// (copying clientsettings.json from the normal game would otherwise keep pointing at VintagestoryData\Mods).
    /// Returns true if something changed.
    /// </summary>
    public bool FixModPaths(string dataPath, IEnumerable<string> otherDataPaths)
    {
        var current = ModPaths;
        var result = RepointedModPaths(current, dataPath, otherDataPaths);
        if (result.SequenceEqual(current)) return false;
        SetStringList("modPaths", result);
        return true;
    }

    /// <summary>The mod folder list as it should be for this data folder. serverconfig.json has the same kind of list.</summary>
    internal static List<string> RepointedModPaths(List<string> current, string dataPath, IEnumerable<string> otherDataPaths)
    {
        var ownMods = System.IO.Path.Combine(dataPath, "Mods");
        var otherMods = otherDataPaths
            .Where(p => !string.IsNullOrWhiteSpace(p) && !FileOps.SamePath(p, dataPath))
            .Select(p => System.IO.Path.Combine(p, "Mods"))
            .ToList();

        var result = new List<string>();
        foreach (var entry in current)
        {
            // Relative entries ("Mods") are inside the game install folder: always keep them.
            if (!System.IO.Path.IsPathRooted(entry)) { AddUnique(result, entry); continue; }
            if (otherMods.Any(o => FileOps.SamePath(o, entry))) continue;
            // Any other data folder's Mods (an old instance, a moved VintagestoryData) is also dropped.
            if (LooksLikeForeignDataMods(entry, dataPath)) continue;
            AddUnique(result, entry);
        }
        if (!result.Any(e => !System.IO.Path.IsPathRooted(e) && e.Equals("Mods", StringComparison.OrdinalIgnoreCase)))
            result.Insert(0, "Mods");
        if (!result.Any(e => System.IO.Path.IsPathRooted(e) && FileOps.SamePath(e, ownMods)))
            result.Add(ownMods);
        return result;
    }

    static bool LooksLikeForeignDataMods(string entry, string dataPath)
    {
        var norm = FileOps.NormalizePath(entry);
        if (!System.IO.Path.GetFileName(norm).Equals("Mods", StringComparison.OrdinalIgnoreCase)) return false;
        var parent = System.IO.Path.GetDirectoryName(norm);
        if (parent == null || FileOps.SamePath(parent, dataPath)) return false;
        // A data folder has a clientsettings.json; a plain user folder of mods doesn't.
        return File.Exists(System.IO.Path.Combine(parent, FileName));
    }

    static void AddUnique(List<string> list, string entry)
    {
        if (!list.Any(e => string.Equals(e, entry, StringComparison.OrdinalIgnoreCase))) list.Add(entry);
    }

    // ---- disabled mods (same list the in-game mod manager uses: "modid@version") ----

    public static string DisabledKey(string modId, string? version) => $"{modId}@{version}";

    public bool IsDisabled(string modId, string? version) =>
        GetStringList("disabledMods").Contains(DisabledKey(modId, version), StringComparer.OrdinalIgnoreCase);

    public void SetDisabled(string modId, string? version, bool disabled)
    {
        var key = DisabledKey(modId, version);
        var list = GetStringList("disabledMods");
        list.RemoveAll(e => string.Equals(e, key, StringComparison.OrdinalIgnoreCase));
        if (disabled) list.Add(key);
        SetStringList("disabledMods", list);
    }
}
