using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>Reading progress of comic volumes (from library.json: Read ranges, Finished) and volume numbers read from names.</summary>
public static class Reading
{
    /// <summary>Pages read (counted from the "1-48,60-72" ranges).</summary>
    public static int PagesRead(MediaItem item)
    {
        if (CentralDb.Current.UsageOf(item)?.Read is not { Length: > 0 } read) return 0;
        int n = 0;
        foreach (var part in read.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var ab = part.Split('-');
            if (int.TryParse(ab[0], out var a)) n += (ab.Length > 1 && int.TryParse(ab[1], out var b) ? b : a) - a + 1;
        }
        return n;
    }

    /// <summary>Share of the pages read, 0-100 (null: not a volume, or its page count is unknown).</summary>
    public static double? Percent(MediaItem item) =>
        item.IsVolume && item.Pages is > 0 and var p ? Math.Min(100, 100.0 * PagesRead(item) / p) : null;

    public static bool Finished(MediaItem item) => CentralDb.Current.UsageOf(item) is { Finished: > 0 };
    public static bool Unread(MediaItem item) => item.IsVolume && PagesRead(item) == 0 && !Finished(item);
    /// <summary>Started (more than one page read) and not read to the end.</summary>
    public static bool InProgress(MediaItem item) => item.IsVolume && !Finished(item) && PagesRead(item) > 1;

    static readonly Regex[] NumberRx =
    {
        new(@"(?:^|[\s_\-\.\[\(])(?:v|vol|volume|book|tome|band|t)\.?\s*(\d{1,4})(?!\d)", RegexOptions.IgnoreCase),
        new(@"第\s*(\d{1,4})\s*[巻卷권]"),
        new(@"(\d{1,4})\s*[巻卷권]"),
        new(@"#\s*(\d{1,4})(?!\d)"),
        new(@"(?:^|[\s_\-])(\d{1,3})(?:\s*[\)\]])?\s*$"),
        new(@"^(\d{1,3})(?!\d)"),
    };

    /// <summary>The volume number in a name ("Starship v03", "Vol 2", "第3巻", "#4", "Book 05"), else null.</summary>
    public static int? VolumeNumber(string name)
    {
        name = System.IO.Path.GetFileNameWithoutExtension(name);
        foreach (var rx in NumberRx)
            if (rx.Match(name) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n)) return n;
        return null;
    }

    /// <summary>Volumes of a series in reading order: by volume number when every volume has one, else by name.</summary>
    public static List<MediaItem> InOrder(SeriesNode s)
    {
        var all = s.AllVolumes.ToList();
        var nums = all.Select(v => VolumeNumber(v.Name)).ToList();
        bool numbered = nums.All(n => n != null) && nums.Distinct().Count() == nums.Count && s.Children.Count == 0;
        return numbered ? all.OrderBy(v => VolumeNumber(v.Name)).ToList()
            : all.OrderBy(v => MediaItem.NaturalKey(v.FullPath), StringComparer.Ordinal).ToList();
    }

    /// <summary>Volume numbers missing between the lowest and highest of a series ("4, 7"), when the volumes are numbered.</summary>
    public static List<int> Missing(SeriesNode s)
    {
        var nums = s.AllVolumes.Select(v => VolumeNumber(v.Name)).ToList();
        if (nums.Count < 2 || nums.Any(n => n == null)) return new();
        var have = nums.Select(n => n!.Value).ToHashSet();
        int lo = Math.Max(1, have.Min()), hi = have.Max();
        if (hi - lo > 500) return new();
        return Enumerable.Range(lo, hi - lo + 1).Where(n => !have.Contains(n)).ToList();
    }
}
