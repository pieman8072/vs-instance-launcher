namespace VSLauncher.Core;

/// <summary>Loose version compare for strings like "1.22.7", "1.22.0-rc.3" or "1.2.0-dev.3".</summary>
public static class GameVersion
{
    public static int[]? Parse(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        v = v.Trim().TrimStart('v', 'V');
        var core = v.Split('-', '+', ' ')[0];
        var parts = core.Split('.');
        var nums = new List<int>();
        foreach (var p in parts)
        {
            if (!int.TryParse(p, out var n)) break;
            nums.Add(n);
        }
        return nums.Count == 0 ? null : nums.ToArray();
    }

    /// <summary>-1, 0 or 1. Unparseable versions compare equal (so nothing gets flagged by mistake).</summary>
    public static int Compare(string? a, string? b)
    {
        var x = Parse(a);
        var y = Parse(b);
        if (x == null || y == null) return 0;
        var len = Math.Max(x.Length, y.Length);
        for (int i = 0; i < len; i++)
        {
            var xi = i < x.Length ? x[i] : 0;
            var yi = i < y.Length ? y[i] : 0;
            if (xi != yi) return xi < yi ? -1 : 1;
        }
        return 0;
    }

    /// <summary>"1.22" for "1.22.7".</summary>
    public static string? MinorOf(string? v)
    {
        var p = Parse(v);
        return p == null || p.Length < 2 ? null : $"{p[0]}.{p[1]}";
    }
}
