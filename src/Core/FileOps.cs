namespace VSLauncher.Core;

public static class FileOps
{
    /// <summary>Write via a temp file and a move, so a crash never leaves a half-written file.</summary>
    public static void WriteAllTextAtomic(string path, string text)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>
    /// Copy a folder tree. Existing files are overwritten only when <paramref name="overwrite"/> is set. Folders in
    /// <paramref name="skip"/> are left out, and so is the destination itself if it lies inside the source
    /// (otherwise the copy would keep copying itself until the disk is full).
    /// </summary>
    public static void CopyDirectory(string source, string dest, bool overwrite = false, IEnumerable<string>? skip = null)
    {
        if (!Directory.Exists(source)) return;
        CopyTree(source, dest, overwrite, (skip ?? []).Append(dest).ToList());
    }

    static void CopyTree(string source, string dest, bool overwrite, List<string> skip)
    {
        var files = Directory.GetFiles(source);
        var dirs = Directory.GetDirectories(source);
        Directory.CreateDirectory(dest);
        foreach (var file in files)
        {
            var target = Path.Combine(dest, Path.GetFileName(file));
            if (!overwrite && File.Exists(target)) continue;
            File.Copy(file, target, overwrite);
        }
        foreach (var dir in dirs)
        {
            if (skip.Any(s => SamePath(s, dir))) continue;
            CopyTree(dir, Path.Combine(dest, Path.GetFileName(dir)), overwrite, skip);
        }
    }

    /// <summary>Is this path inside that folder (or the folder itself)?</summary>
    public static bool IsInside(string path, string folder)
    {
        var p = NormalizePath(path) + Path.DirectorySeparatorChar;
        var f = NormalizePath(folder) + Path.DirectorySeparatorChar;
        return p.StartsWith(f, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>Keep a copy of a settings file that couldn't be read, before it's replaced with a fresh one.</summary>
    public static void KeepUnreadable(string path)
    {
        try { File.Copy(path, path + ".unreadable", true); } catch (Exception) { }
    }

    /// <summary>Quote one argument the way Windows programs split their command line.</summary>
    public static string QuoteArg(string arg)
    {
        var sb = new System.Text.StringBuilder("\"");
        int slashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { slashes++; continue; }
            // backslashes only need doubling in front of a quote
            sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return sb.Append('\\', slashes * 2).Append('"').ToString();
    }

    public static long DirectorySize(string path)
    {
        if (!Directory.Exists(path)) return 0;
        long total = 0;
        foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            try { total += new FileInfo(f).Length; } catch (IOException) { }
        }
        return total;
    }

    /// <summary>Copy a file or folder into a folder, keeping its name.</summary>
    public static string CopyInto(string sourcePath, string destFolder, bool overwrite)
    {
        Directory.CreateDirectory(destFolder);
        var name = Path.GetFileName(sourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var target = Path.Combine(destFolder, name);
        if (Directory.Exists(sourcePath)) CopyDirectory(sourcePath, target, overwrite);
        else File.Copy(sourcePath, target, overwrite);
        return target;
    }

    /// <summary>Copy one file and make sure all of it arrived.</summary>
    public static void CopyFileChecked(string source, string dest)
    {
        File.Copy(source, dest, true);
        if (new FileInfo(source).Length != new FileInfo(dest).Length)
            throw new IOException($"Only part of {Path.GetFileName(source)} was copied.");
    }

    /// <summary>
    /// Add a mod file or folder to a Mods folder, replacing one with the same name. The copy is made first, in a sub-folder
    /// the game doesn't load, so a failed copy changes nothing. An old folder is only renamed; its new path is returned
    /// (send it to the Recycle Bin), otherwise null.
    /// </summary>
    public static string? InstallMod(string source, string modsFolder)
    {
        source = NormalizePath(source);
        if (Path.GetFileName(source).Length == 0) throw new ArgumentException("That's a whole drive, not a mod.");
        var target = Path.Combine(modsFolder, Path.GetFileName(source));
        var tempFolder = Path.Combine(modsFolder, "_unfinished copy");
        var staged = Path.Combine(tempFolder, Guid.NewGuid().ToString("N"), Path.GetFileName(source));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
            if (Directory.Exists(source)) CopyDirectory(source, staged);
            else CopyFileChecked(source, staged);

            if (File.Exists(staged) && !Directory.Exists(target))
            {
                File.Move(staged, target, overwrite: true);
                return null;
            }
            if (!File.Exists(target) && !Directory.Exists(target))
            {
                Directory.Move(staged, target);
                return null;
            }
            var old = FreeOldName(target);
            MoveAll([(target, old), (staged, target)]);
            return old;
        }
        finally
        {
            try { Directory.Delete(tempFolder, true); } catch (Exception) { } // also what a crash left behind
        }
    }

    /// <summary>A free name next to this file or folder for its old version: "World (old).vcdbs", "World (old 2).vcdbs"...</summary>
    public static string FreeOldName(string path)
    {
        var ext = Directory.Exists(path) ? "" : Path.GetExtension(path);
        var stem = path[..(path.Length - ext.Length)];
        for (int n = 1; ; n++)
        {
            var name = stem + (n == 1 ? " (old)" : $" (old {n})") + ext;
            if (!File.Exists(name) && !Directory.Exists(name)) return name;
        }
    }

    /// <summary>Rename files or folders one after the other. If one can't be renamed, the earlier ones are put back.</summary>
    public static void MoveAll(IReadOnlyList<(string From, string To)> moves)
    {
        static void Move(string from, string to)
        {
            if (Directory.Exists(from)) Directory.Move(from, to);
            else File.Move(from, to);
        }
        int done = 0;
        try
        {
            for (; done < moves.Count; done++) Move(moves[done].From, moves[done].To);
        }
        catch
        {
            while (--done >= 0) try { Move(moves[done].To, moves[done].From); } catch (Exception) { }
            throw;
        }
    }

    public static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double v = bytes;
        int i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{bytes} B" : $"{v:0.#} {units[i]}";
    }

    public static string NormalizePath(string path)
    {
        try { path = Path.GetFullPath(path); } catch (Exception) { }
        return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(NormalizePath(a), NormalizePath(b),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
