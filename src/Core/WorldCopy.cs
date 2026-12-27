namespace VSLauncher.Core;

/// <summary>What a copy of several worlds did.</summary>
/// <param name="Copied">How many worlds were copied.</param>
/// <param name="Replaced">Files of overwritten worlds, renamed to "... (old)": send these to the Recycle Bin.</param>
/// <param name="Failed">"world: reason" for each one that couldn't be copied. Nothing changed for those.</param>
public sealed record WorldCopyResult(int Copied, List<string> Replaced, List<string> Failed);

/// <summary>Copies worlds (.vcdbs files) between Saves folders without ever risking the world that's being overwritten.</summary>
public static class WorldCopy
{
    // A save is an SQLite database. These sit next to it while it has unfinished work, and belong to that one file.
    static readonly string[] Parts = ["", "-wal", "-journal"];

    public static WorldCopyResult CopyAll(IEnumerable<string> worlds, string savesFolder)
    {
        Directory.CreateDirectory(savesFolder);
        var result = new WorldCopyResult(0, [], []);
        foreach (var w in worlds)
        {
            try
            {
                result.Replaced.AddRange(Copy(w, Path.Combine(savesFolder, Path.GetFileName(w))));
                result = result with { Copied = result.Copied + 1 };
            }
            catch (Exception ex) { result.Failed.Add($"{Path.GetFileNameWithoutExtension(w)}: {ex.Message}"); }
        }
        return result;
    }

    /// <summary>
    /// Copy one world: first to a temp name in the same folder, and only when that worked swap it with the old world.
    /// If anything fails the old world is still there under its own name. Returns the old world's files (renamed).
    /// </summary>
    public static List<string> Copy(string source, string target)
    {
        string Temp(string part) => target + ".copying" + part;
        try
        {
            var before = Stamp(source);
            foreach (var p in Parts)
                if (p == "" || File.Exists(source + p)) FileOps.CopyFileChecked(source + p, Temp(p));
            if (Stamp(source) != before)
                throw new IOException("The world changed while it was being copied. Close the game and try again.");

            var old = FileOps.FreeOldName(target);
            var aside = Parts.Where(p => File.Exists(target + p)).ToList();
            FileOps.MoveAll([.. aside.Select(p => (target + p, old + p)),
                             .. Parts.Where(p => File.Exists(Temp(p))).Select(p => (Temp(p), target + p))]);
            return aside.Select(p => old + p).ToList();
        }
        finally
        {
            foreach (var p in Parts) try { File.Delete(Temp(p)); } catch (Exception) { }
        }
    }

    static string Stamp(string world) =>
        string.Join('|', Parts.Select(p => new FileInfo(world + p)).Select(f => f.Exists ? $"{f.Length},{f.LastWriteTimeUtc.Ticks}" : "-"));
}
