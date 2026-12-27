using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace VSLauncher.Core;

public sealed class ModEntry
{
    public required string FullPath { get; init; }
    public string FileName => Path.GetFileName(FullPath);
    public string? ModId { get; init; }
    public string? Name { get; init; }
    public string? Version { get; init; }
    public string? Description { get; init; }
    public string? Authors { get; init; }
    public string? Side { get; init; }
    /// <summary>Lowest game version from dependencies.game.</summary>
    public string? GameDependency { get; init; }
    public IReadOnlyList<string> ModDependencies { get; init; } = [];
    public bool IsFolder { get; init; }
    /// <summary>Why modinfo.json couldn't be read, if it couldn't.</summary>
    public string? Problem { get; init; }

    public string DisplayName => !string.IsNullOrWhiteSpace(Name) ? Name! : FileName;
}

public static class ModScanner
{
    static readonly JsonDocumentOptions JsonOpts = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>A real modinfo.json is a few KB. Anything over this isn't read, so a bad mod can't fill the memory.</summary>
    public const long MaxInfoSize = 1024 * 1024;

    // The list is refreshed every time the window gets focus: read each zip once, until the file changes.
    static readonly ConcurrentDictionary<string, (long Size, DateTime Modified, ModEntry Entry)> ZipCache = new();

    static ModEntry TooBig(string path, bool isFolder) =>
        new() { FullPath = path, IsFolder = isFolder, Problem = "modinfo.json is too big to be real (over 1 MB)" };

    public static List<ModEntry> Scan(string modsFolder)
    {
        var list = new List<ModEntry>();
        if (!Directory.Exists(modsFolder)) return list;
        foreach (var dir in Directory.EnumerateDirectories(modsFolder))
        {
            var info = Path.Combine(dir, "modinfo.json");
            if (File.Exists(info)) list.Add(new FileInfo(info).Length > MaxInfoSize ? TooBig(dir, true) : FromJson(dir, SafeRead(info), isFolder: true));
            else list.Add(new ModEntry { FullPath = dir, IsFolder = true, Problem = "No modinfo.json in this folder" });
        }
        foreach (var file in Directory.EnumerateFiles(modsFolder))
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".zip") list.Add(ReadZip(file));
            else if (ext is ".dll" or ".cs") list.Add(new ModEntry { FullPath = file, Name = Path.GetFileNameWithoutExtension(file), Problem = "Code-only mod (no modinfo.json)" });
        }
        return list.OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static ModEntry ReadZip(string zipPath)
    {
        try
        {
            var file = new FileInfo(zipPath);
            if (file.Exists && ZipCache.TryGetValue(zipPath, out var c) && c.Size == file.Length && c.Modified == file.LastWriteTimeUtc) return c.Entry;
            var mod = ReadInfo(zipPath);
            if (file.Exists) ZipCache[zipPath] = (file.Length, file.LastWriteTimeUtc, mod);
            return mod;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return new ModEntry { FullPath = zipPath, Problem = "Can't open zip: " + ex.Message };
        }
    }

    static ModEntry ReadInfo(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        // modinfo.json must sit at the zip root.
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.Equals("modinfo.json", StringComparison.OrdinalIgnoreCase));
        if (entry == null)
            return new ModEntry { FullPath = zipPath, Problem = "No modinfo.json at the root of the zip" };
        // .NET never unpacks more than the size the zip claims, so checking the claim is enough.
        if (entry.Length > MaxInfoSize || entry.CompressedLength > MaxInfoSize) return TooBig(zipPath, false);
        using var s = entry.Open();
        using var r = new StreamReader(s, Encoding.UTF8);
        return FromJson(zipPath, r.ReadToEnd(), isFolder: false);
    }

    static string SafeRead(string path)
    {
        try { return File.ReadAllText(path); } catch (Exception) { return ""; }
    }

    public static ModEntry FromJson(string path, string json, bool isFolder)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.TrimStart('﻿'), JsonOpts);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new ModEntry { FullPath = path, IsFolder = isFolder, Problem = "modinfo.json is broken: it isn't a list of settings in { }" };
            string? Str(string key)
            {
                foreach (var p in root.EnumerateObject())
                    if (p.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                        return p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.ToString();
                return null;
            }
            JsonElement? Obj(string key)
            {
                foreach (var p in root.EnumerateObject())
                    if (p.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) return p.Value;
                return null;
            }

            var name = Str("name");
            var modId = Str("modid");
            if (string.IsNullOrWhiteSpace(modId) && !string.IsNullOrWhiteSpace(name))
                modId = new string(name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()); // same fallback as the game

            string? authors = null;
            if (Obj("authors") is { ValueKind: JsonValueKind.Array } a)
                authors = string.Join(", ", a.EnumerateArray().Select(x => x.ToString()));
            else authors = Str("author");

            string? game = null;
            var deps = new List<string>();
            if (Obj("dependencies") is { ValueKind: JsonValueKind.Object } d)
            {
                foreach (var p in d.EnumerateObject())
                {
                    var ver = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.ToString();
                    if (p.Name.Equals("game", StringComparison.OrdinalIgnoreCase)) game = ver;
                    else if (!p.Name.Equals("survival", StringComparison.OrdinalIgnoreCase) && !p.Name.Equals("creative", StringComparison.OrdinalIgnoreCase))
                        deps.Add(string.IsNullOrWhiteSpace(ver) || ver == "*" ? p.Name : $"{p.Name}@{ver}");
                }
            }

            return new ModEntry
            {
                FullPath = path,
                IsFolder = isFolder,
                ModId = modId,
                Name = name,
                Version = Str("version"),
                Description = Str("description"),
                Authors = authors,
                Side = Str("side"),
                GameDependency = game,
                ModDependencies = deps,
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) // the second: text with broken characters
        {
            return new ModEntry { FullPath = path, IsFolder = isFolder, Problem = "modinfo.json is broken: " + ex.Message };
        }
    }

    /// <summary>Mod ids that appear more than once (two versions of the same mod).</summary>
    public static HashSet<string> Duplicates(IEnumerable<ModEntry> mods) =>
        mods.Where(m => !string.IsNullOrWhiteSpace(m.ModId))
            .GroupBy(m => m.ModId!, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mod dependencies (by modid) that no mod in the list provides.</summary>
    public static List<string> MissingDependencies(ModEntry mod, IEnumerable<ModEntry> all)
    {
        var have = all.Where(m => m.ModId != null).Select(m => m.ModId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return mod.ModDependencies.Select(d => d.Split('@')[0]).Where(id => !have.Contains(id)).ToList();
    }
}
