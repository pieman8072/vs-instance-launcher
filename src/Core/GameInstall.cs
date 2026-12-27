using System.Diagnostics;

namespace VSLauncher.Core;

public static class GameInstall
{
    public const string ClientExe = "Vintagestory.exe";

    public static string ExePath(string gamePath) => Path.Combine(gamePath, ClientExe);

    public static bool IsValid(string? gamePath) =>
        !string.IsNullOrWhiteSpace(gamePath) && File.Exists(ExePath(gamePath));

    /// <summary>The usual install places on Windows.</summary>
    public static string? FindDefault()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Vintagestory"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Vintagestory"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vintagestory"),
        };
        return candidates.FirstOrDefault(IsValid);
    }

    /// <summary>Game version, read from VintagestoryAPI.dll. Null if unknown.</summary>
    public static string? Version(string? gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath)) return null;
        var api = Path.Combine(gamePath, "VintagestoryAPI.dll");
        if (!File.Exists(api)) return null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(api);
            var v = info.ProductVersion ?? info.FileVersion;
            if (string.IsNullOrWhiteSpace(v)) return null;
            var plus = v.IndexOf('+');
            return plus > 0 ? v[..plus] : v;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Pretend the game is (not) running. Only used by the tests and the self-test.</summary>
    public static bool? RunningOverride;

    /// <summary>Is a Vintage Story client running right now?</summary>
    public static bool IsGameRunning()
    {
        if (RunningOverride != null) return RunningOverride.Value;
        try
        {
            var procs = Process.GetProcessesByName("Vintagestory");
            foreach (var p in procs) p.Dispose();
            return procs.Length > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
