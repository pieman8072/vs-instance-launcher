using System.Collections.Concurrent;
using System.Text;

namespace VSLauncher.Core;

public sealed record SaveEntry(string FullPath, long Size, DateTime Modified, string? WorldName = null)
{
    /// <summary>The name the game shows (stored inside the save), or the file name if it couldn't be read.</summary>
    public string Name => !string.IsNullOrWhiteSpace(WorldName) ? WorldName! : FileStem;
    public string FileStem => Path.GetFileNameWithoutExtension(FullPath);
    public string FileName => Path.GetFileName(FullPath);
}

public static class SaveScanner
{
    // Reading a save's game data means reading a few MB, so remember it per file until the file changes.
    static readonly ConcurrentDictionary<string, (long Size, DateTime Modified, string? Name)> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static List<SaveEntry> Scan(string savesFolder)
    {
        if (!Directory.Exists(savesFolder)) return [];
        return Directory.EnumerateFiles(savesFolder, "*.vcdbs")
            .Select(f => new FileInfo(f))
            .Select(fi => new SaveEntry(fi.FullName, fi.Length, fi.LastWriteTime, CachedWorldName(fi)))
            .OrderByDescending(s => s.Modified)
            .ToList();
    }

    static string? CachedWorldName(FileInfo fi)
    {
        if (Cache.TryGetValue(fi.FullName, out var c) && c.Size == fi.Length && c.Modified == fi.LastWriteTimeUtc) return c.Name;
        var name = ReadWorldName(fi.FullName);
        Cache[fi.FullName] = (fi.Length, fi.LastWriteTimeUtc, name);
        return name;
    }

    /// <summary>Protobuf field number of the world name in the game's SaveGame record (checked on a 1.22.7 save).</summary>
    public const int WorldNameField = 13;

    /// <summary>
    /// The world name the game shows, read from the save's "gamedata" table (one row holding the game's
    /// protobuf-serialized SaveGame). Null if the save can't be read, e.g. while the game is writing it.
    /// </summary>
    public static string? ReadWorldName(string savePath)
    {
        try
        {
            using var db = new SqliteReader(savePath);
            foreach (var (_, cols) in db.ReadTable("gamedata", maxRows: 1))
            {
                var blob = cols.OfType<byte[]>().FirstOrDefault();
                if (blob == null) return null;
                var s = ProtoString(blob, WorldNameField);
                return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                                       ArgumentException or IndexOutOfRangeException or EndOfStreamException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>First top-level string field with this number in a protobuf message, or null.</summary>
    public static string? ProtoString(byte[] msg, int field)
    {
        int i = 0;
        while (i < msg.Length)
        {
            ulong key = Varint(msg, ref i);
            int f = (int)(key >> 3), wt = (int)(key & 7);
            switch (wt)
            {
                case 0: Varint(msg, ref i); break;
                case 1: i += 8; break;
                case 5: i += 4; break;
                case 2:
                {
                    var len = (int)Varint(msg, ref i);
                    if (len < 0 || i + len > msg.Length) return null;
                    if (f == field) return Encoding.UTF8.GetString(msg, i, len);
                    i += len;
                    break;
                }
                default: return null; // groups or garbage: give up
            }
        }
        return null;
    }

    static ulong Varint(byte[] b, ref int i)
    {
        ulong v = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            byte x = b[i++];
            v |= (ulong)(x & 0x7F) << shift;
            if ((x & 0x80) == 0) return v;
        }
        throw new InvalidDataException("Bad varint");
    }
}
