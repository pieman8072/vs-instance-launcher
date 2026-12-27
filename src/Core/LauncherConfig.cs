using System.Text.Json;

namespace VSLauncher.Core;

/// <summary>Launcher-wide settings, saved in %APPDATA%\VSInstanceLauncher\config.json.</summary>
public sealed class LauncherConfig
{
    /// <summary>Default game install folder (the one with Vintagestory.exe).</summary>
    public string GamePath { get; set; } = "";

    /// <summary>Folder that holds one sub-folder per instance.</summary>
    public string InstancesRoot { get; set; } = "";

    /// <summary>The normal game's data folder (VintagestoryData). Shown as "Normal game", never moved.</summary>
    public string NormalDataPath { get; set; } = "";

    /// <summary>Name of the instance selected last time.</summary>
    public string? LastSelected { get; set; }

    /// <summary>Close the launcher after starting the game.</summary>
    public bool CloseOnLaunch { get; set; }

    /// <summary>When the normal game was last started from the launcher (nothing is written into VintagestoryData).</summary>
    public DateTime? NormalLastPlayed { get; set; }

    static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    /// <summary>Folder the config lives in. VSLAUNCHER_CONFIG_DIR overrides it (used by tests and the self-test).</summary>
    public static string ConfigDir
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("VSLAUNCHER_CONFIG_DIR");
            if (!string.IsNullOrWhiteSpace(env)) return env;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VSInstanceLauncher");
        }
    }

    public static string ConfigFile => Path.Combine(ConfigDir, "config.json");

    public static LauncherConfig Load()
    {
        LauncherConfig cfg;
        try
        {
            cfg = File.Exists(ConfigFile)
                ? JsonSerializer.Deserialize<LauncherConfig>(File.ReadAllText(ConfigFile)) ?? new LauncherConfig()
                : new LauncherConfig();
        }
        catch (Exception)
        {
            FileOps.KeepUnreadable(ConfigFile); // it's written again when the launcher closes
            cfg = new LauncherConfig();
        }
        cfg.FillDefaults();
        return cfg;
    }

    public void Save()
    {
        Directory.CreateDirectory(ConfigDir);
        FileOps.WriteAllTextAtomic(ConfigFile, JsonSerializer.Serialize(this, JsonOpts));
    }

    /// <summary>Where the game keeps its data when it's started without --dataPath.</summary>
    public static string DefaultNormalDataPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VintagestoryData");

    public void FillDefaults()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(GamePath)) GamePath = GameInstall.FindDefault() ?? Path.Combine(appData, "Vintagestory");
        if (string.IsNullOrWhiteSpace(NormalDataPath)) NormalDataPath = DefaultNormalDataPath;
        if (string.IsNullOrWhiteSpace(InstancesRoot)) InstancesRoot = Path.Combine(appData, "VintagestoryInstances");
    }
}
