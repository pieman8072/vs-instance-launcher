using System.Text.Json;
using System.Text.Json.Serialization;

namespace VSLauncher.Core;

/// <summary>What's saved in each instance's instance.json.</summary>
public sealed class InstanceMeta
{
    public string Name { get; set; } = "";
    /// <summary>Game install for this instance; empty = the launcher's default.</summary>
    public string? GamePath { get; set; }
    public string? Notes { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime? LastPlayed { get; set; }
    /// <summary>Extra command-line arguments for the game (advanced).</summary>
    public string? ExtraArgs { get; set; }
    /// <summary>Game version the instance was last started with (to warn when the game has been updated).</summary>
    public string? LastGameVersion { get; set; }
}

public sealed class Instance
{
    public const string MetaFile = "instance.json";
    public const string DataFolderName = "data";

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Instance folder (holds instance.json and data). For the normal game: the VintagestoryData folder.</summary>
    public string Folder { get; }
    public InstanceMeta Meta { get; }
    /// <summary>True for the built-in "Normal game" entry (the regular VintagestoryData folder).</summary>
    public bool IsNormal { get; }

    public Instance(string folder, InstanceMeta meta, bool isNormal = false)
    {
        Folder = folder;
        Meta = meta;
        IsNormal = isNormal;
    }

    /// <summary>
    /// instance.json is there but couldn't be opened (another program has it open), so the name, game version and notes
    /// here are not the real ones. Don't start, change or copy such an instance; loading it again fixes it.
    /// </summary>
    public bool MetaUnread { get; private init; }

    public const string UnreadText = "This instance's details (instance.json) can't be read right now. Another program may have the file open.";

    /// <summary>Throws if the details couldn't be read.</summary>
    public void RequireMeta()
    {
        if (MetaUnread) throw new InvalidOperationException(UnreadText + " Close that program, then try again.");
    }

    public string Name => Meta.Name;

    /// <summary>The folder passed to the game as --dataPath.</summary>
    public string DataPath => IsNormal ? Folder : Path.Combine(Folder, DataFolderName);

    public string ModsPath => Path.Combine(DataPath, "Mods");
    public string SavesPath => Path.Combine(DataPath, "Saves");
    public string LogsPath => Path.Combine(DataPath, "Logs");
    public string ModConfigPath => Path.Combine(DataPath, "ModConfig");

    public string EffectiveGamePath(LauncherConfig cfg) =>
        !string.IsNullOrWhiteSpace(Meta.GamePath) ? Meta.GamePath! : cfg.GamePath;

    public static Instance? Load(string folder)
    {
        var file = Path.Combine(folder, MetaFile);
        if (!File.Exists(file)) return null;
        try
        {
            var meta = JsonSerializer.Deserialize<InstanceMeta>(File.ReadAllText(file), JsonOpts) ?? new InstanceMeta();
            if (string.IsNullOrWhiteSpace(meta.Name)) meta.Name = Path.GetFileName(folder);
            return new Instance(folder, meta);
        }
        catch (JsonException)
        {
            FileOps.KeepUnreadable(file); // the kept game version and notes can still be read out of it by hand
            return new Instance(folder, new InstanceMeta { Name = Path.GetFileName(folder), Notes = "instance.json was unreadable and has been reset. The old one is kept as instance.json.unreadable." });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // In use or not allowed right now: list it anyway, and don't write over details that couldn't be read.
            return new Instance(folder, new InstanceMeta { Name = Path.GetFileName(folder) }) { MetaUnread = true };
        }
    }

    public void SaveMeta()
    {
        RequireMeta();
        if (IsNormal) return; // nothing is written into the normal data folder
        FileOps.WriteAllTextAtomic(Path.Combine(Folder, MetaFile), JsonSerializer.Serialize(Meta, JsonOpts));
    }
}
