using System.Buffers.Binary;
using System.Text;

namespace VSLauncher.Core;

/// <summary>
/// Minimal read-only SQLite reader: finds a table by name and returns the rows of its table b-tree.
/// Enough to read a world save's small "gamedata" table without shipping a native SQLite library.
/// File format: https://www.sqlite.org/fileformat2.html
/// </summary>
public sealed class SqliteReader : IDisposable
{
    readonly FileStream fs;
    readonly int pageSize;
    readonly int usable;
    readonly long pageCount;

    public SqliteReader(string path)
    {
        // The game may have the save open; share everything and only read.
        fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var header = new byte[100];
        fs.ReadExactly(header);
        if (Encoding.ASCII.GetString(header, 0, 15) != "SQLite format 3") throw new InvalidDataException("Not an SQLite database");
        int ps = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(16));
        pageSize = ps == 1 ? 65536 : ps;
        if (pageSize < 512 || (pageSize & (pageSize - 1)) != 0) throw new InvalidDataException("Bad page size");
        usable = pageSize - header[20];
        pageCount = fs.Length / pageSize;
    }

    public void Dispose() => fs.Dispose();

    byte[] ReadPage(long n)
    {
        if (n < 1 || n > pageCount) throw new InvalidDataException($"Page {n} out of range");
        var buf = new byte[pageSize];
        fs.Position = (n - 1) * pageSize;
        fs.ReadExactly(buf);
        return buf;
    }

    /// <summary>Root page of a table, from sqlite_master. Null if there's no such table.</summary>
    public long? FindTableRoot(string table)
    {
        foreach (var (_, rec) in Rows(1, maxRows: 10000))
        {
            var cols = DecodeRecord(rec);
            if (cols.Count >= 4 && cols[0] is string type && type == "table" &&
                cols[1] is string name && string.Equals(name, table, StringComparison.OrdinalIgnoreCase))
                return cols[3] is long root ? root : null;
        }
        return null;
    }

    /// <summary>All rows of a table as decoded columns (INTEGER PRIMARY KEY columns come back as null, like SQLite stores them).</summary>
    public IEnumerable<(long RowId, List<object?> Columns)> ReadTable(string table, int maxRows = 1000)
    {
        var root = FindTableRoot(table) ?? throw new InvalidDataException($"No table {table}");
        foreach (var (rowid, rec) in Rows(root, maxRows)) yield return (rowid, DecodeRecord(rec));
    }

    /// <summary>Walk a table b-tree in rowid order and yield each row's raw record.</summary>
    IEnumerable<(long RowId, byte[] Record)> Rows(long rootPage, int maxRows)
    {
        var stack = new Stack<long>();
        stack.Push(rootPage);
        int count = 0, pagesVisited = 0;
        var pending = new List<long>();
        while (stack.Count > 0)
        {
            var pageNo = stack.Pop();
            if (++pagesVisited > 100000) throw new InvalidDataException("b-tree too deep or looped");
            var page = ReadPage(pageNo);
            int hdr = pageNo == 1 ? 100 : 0;
            byte kind = page[hdr];
            int cells = BinaryPrimitives.ReadUInt16BigEndian(page.AsSpan(hdr + 3));
            if (kind == 0x05) // interior table page: children in order, then the right-most pointer
            {
                pending.Clear();
                for (int i = 0; i < cells; i++)
                {
                    int off = BinaryPrimitives.ReadUInt16BigEndian(page.AsSpan(hdr + 12 + 2 * i));
                    pending.Add(BinaryPrimitives.ReadUInt32BigEndian(page.AsSpan(off)));
                }
                pending.Add(BinaryPrimitives.ReadUInt32BigEndian(page.AsSpan(hdr + 8)));
                for (int i = pending.Count - 1; i >= 0; i--) stack.Push(pending[i]);
            }
            else if (kind == 0x0D) // leaf table page
            {
                for (int i = 0; i < cells; i++)
                {
                    int off = BinaryPrimitives.ReadUInt16BigEndian(page.AsSpan(hdr + 8 + 2 * i));
                    long payload = ReadVarint(page, ref off);
                    long rowid = ReadVarint(page, ref off);
                    yield return (rowid, ReadPayload(page, off, payload));
                    if (++count >= maxRows) yield break;
                }
            }
            else throw new InvalidDataException($"Unexpected page type {kind:X2} on page {pageNo}");
        }
    }

    byte[] ReadPayload(byte[] page, int off, long size)
    {
        if (size > 256L * 1024 * 1024) throw new InvalidDataException("Record too big");
        var result = new byte[size];
        int maxLocal = usable - 35;
        int local;
        if (size <= maxLocal) local = (int)size;
        else
        {
            int minLocal = ((usable - 12) * 32 / 255) - 23;
            int k = (int)(minLocal + ((size - minLocal) % (usable - 4)));
            local = k <= maxLocal ? k : minLocal;
        }
        Array.Copy(page, off, result, 0, local);
        if (local == size) return result;

        long next = BinaryPrimitives.ReadUInt32BigEndian(page.AsSpan(off + local));
        int pos = local;
        int guard = 0;
        while (pos < size)
        {
            if (next == 0 || ++guard > 1_000_000) throw new InvalidDataException("Overflow chain ended early");
            var ov = ReadPage(next);
            next = BinaryPrimitives.ReadUInt32BigEndian(ov);
            int n = (int)Math.Min(usable - 4, size - pos);
            Array.Copy(ov, 4, result, pos, n);
            pos += n;
        }
        return result;
    }

    /// <summary>SQLite varint: 1-9 bytes, big-endian 7-bit groups, the 9th byte uses all 8 bits.</summary>
    public static long ReadVarint(byte[] b, ref int i)
    {
        long v = 0;
        for (int n = 0; n < 8; n++)
        {
            byte x = b[i++];
            v = (v << 7) | (uint)(x & 0x7F);
            if ((x & 0x80) == 0) return v;
        }
        return (v << 8) | b[i++];
    }

    public static List<object?> DecodeRecord(byte[] rec)
    {
        int i = 0;
        long headerSize = ReadVarint(rec, ref i);
        var types = new List<long>();
        while (i < headerSize) types.Add(ReadVarint(rec, ref i));
        int p = (int)headerSize;
        var cols = new List<object?>(types.Count);
        foreach (var t in types)
        {
            switch (t)
            {
                case 0: cols.Add(null); break;
                case >= 1 and <= 6:
                {
                    int len = t switch { 1 => 1, 2 => 2, 3 => 3, 4 => 4, 5 => 6, _ => 8 };
                    long v = (sbyte)rec[p]; // sign from the first byte
                    for (int k = 1; k < len; k++) v = (v << 8) | rec[p + k];
                    cols.Add(v);
                    p += len;
                    break;
                }
                case 7: cols.Add(BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64BigEndian(rec.AsSpan(p)))); p += 8; break;
                case 8: cols.Add(0L); break;
                case 9: cols.Add(1L); break;
                case >= 12 when t % 2 == 0:
                {
                    int len = (int)((t - 12) / 2);
                    cols.Add(rec.AsSpan(p, len).ToArray());
                    p += len;
                    break;
                }
                case >= 13:
                {
                    int len = (int)((t - 13) / 2);
                    cols.Add(Encoding.UTF8.GetString(rec, p, len));
                    p += len;
                    break;
                }
                default: cols.Add(null); break;
            }
        }
        return cols;
    }
}
