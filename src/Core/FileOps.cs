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

    /// <summary>Copy a folder tree. Existing files are overwritten only when <paramref name="overwrite"/> is set.</summary>
    public static void CopyDirectory(string source, string dest, bool overwrite = false)
    {
        if (!Directory.Exists(source)) return;
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(source, dir)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dest, Path.GetRelativePath(source, file));
            if (!overwrite && File.Exists(target)) continue;
            File.Copy(file, target, overwrite);
        }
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
