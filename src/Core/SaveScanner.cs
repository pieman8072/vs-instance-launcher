namespace VSLauncher.Core;

public sealed record SaveEntry(string FullPath, long Size, DateTime Modified)
{
    public string Name => Path.GetFileNameWithoutExtension(FullPath);
    public string FileName => Path.GetFileName(FullPath);
}

public static class SaveScanner
{
    public static List<SaveEntry> Scan(string savesFolder)
    {
        if (!Directory.Exists(savesFolder)) return [];
        return Directory.EnumerateFiles(savesFolder, "*.vcdbs")
            .Select(f => new FileInfo(f))
            .Select(fi => new SaveEntry(fi.FullName, fi.Length, fi.LastWriteTime))
            .OrderByDescending(s => s.Modified)
            .ToList();
    }
}
