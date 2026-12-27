using System.Text.Json;
using System.Text.Json.Nodes;

namespace VSLauncher.Core;

/// <summary>
/// The game's serverconfig.json in a data folder. It has its own list of mod folders (ModPaths), which a clone would
/// otherwise keep pointing at the folder it was copied from. Everything else in the file is written back unchanged.
/// </summary>
public static class ServerConfigFile
{
    public const string FileName = "serverconfig.json";
    const string ModPathsKey = "ModPaths";

    public static string PathFor(string dataPath) => Path.Combine(dataPath, FileName);

    /// <summary>
    /// Same rules as <see cref="ClientSettingsFile.FixModPaths"/>. A missing, damaged or locked file is left alone and
    /// doesn't stop anything: the game deals with it, and it's tried again at the next start. Returns true if the file changed.
    /// </summary>
    public static bool FixModPaths(string dataPath, IEnumerable<string> otherDataPaths)
    {
        var path = PathFor(dataPath);
        if (!File.Exists(path)) return false;
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(path),
                documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject;
            // Without the list the game uses this data folder's Mods by itself.
            if (root?[ModPathsKey] is not JsonArray list) return false;
            var current = list.Select(n => n!.GetValue<string>()).ToList();
            var result = ClientSettingsFile.RepointedModPaths(current, dataPath, otherDataPaths);
            if (result.SequenceEqual(current)) return false;
            list.Clear();
            foreach (var p in result) list.Add(p);
            FileOps.WriteAllTextAtomic(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch (Exception) { return false; }
    }
}
