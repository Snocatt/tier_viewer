using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>Tiers, quick-tag keys and file types. Defaults match the original tier-tagger script.</summary>
public static class Config
{
    /// <summary>A tier. Stars order tiers (higher is better): S..D are 5..1, added tiers 0, -1, ….
    /// Key is the number key that rates it (1-9, 0 = none). Ratings are stored as the folder name.</summary>
    public sealed record Tier(int Stars, string Folder, string Label, int Key = 0, bool Extra = false);

    /// <summary>"stars:folder" pairs. The number prefix only makes folders sort best-first in Explorer.</summary>
    public const string TierSpec = "5:1_S,4:2_A,3:3_B,2:4_C,1:5_D";
    public const string TagSpec = "s:scenery,g:music,h:rewatch,j:edit,-:action,-:people";
    /// <summary>In a quick-tag list, the key of a tag that has none (a and d went to previous / next).</summary>
    public const string NoKey = "-";
    /// <summary>Tiers that can be added after D (number keys 6-9).</summary>
    public const int MaxExtraTiers = 4;
    /// <summary>Sort value for unrated items: below every tier.</summary>
    public const int UnratedRank = -100;

    public static IReadOnlyList<Tier> Tiers { get; private set; } = BuildTiers(new Dictionary<int, string>(), Array.Empty<Settings.ExtraTier>());
    public static IReadOnlyList<(string Key, string Tag)> TagKeys { get; private set; } = ParseTags(TagSpec);
    /// <summary>Stars of the best tier (the star display counts up to it).</summary>
    public static int MaxStars { get; } = 5;

    /// <summary>Apply display names, added tiers and quick-tag keys from the preferences.</summary>
    public static void Apply(Settings s)
    {
        Tiers = BuildTiers(s.TierNames, s.ExtraTiers);
        TagKeys = ParseTags(s.TagKeys);
        StarsByName = BuildStarsByName();
    }

    /// <summary>The five fixed tiers with their display names, then the added ones (worst last).</summary>
    public static List<Tier> BuildTiers(IReadOnlyDictionary<int, string> names, IEnumerable<Settings.ExtraTier> extras)
    {
        var list = ParseTiers(TierSpec)
            .Select(t => t with { Key = t.Stars })
            .Select(t => names.TryGetValue(t.Stars, out var n) && !string.IsNullOrWhiteSpace(n) ? t with { Label = n.Trim() } : t)
            .ToList();
        int i = 0;
        foreach (var e in extras.Take(MaxExtraTiers))
        {
            if (string.IsNullOrWhiteSpace(e.Folder) || list.Any(t => TagDb.AsciiLower(t.Folder) == TagDb.AsciiLower(e.Folder))) continue;
            var label = string.IsNullOrWhiteSpace(e.Name) ? BareTier(e.Folder) : e.Name.Trim();
            list.Add(new Tier(-i, e.Folder.Trim(), label, 6 + i, true));
            i++;
        }
        return list;
    }

    /// <summary>A folder name for a new tier after the given ones: "6_E", "7_F", … (skipping names in use).</summary>
    public static string NewTierFolder(IReadOnlyList<Tier> tiers)
    {
        int num = tiers.Select(t => Regex.Match(t.Folder, @"^(\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0)
            .DefaultIfEmpty(5).Max() + 1;
        var used = tiers.Select(t => TagDb.AsciiLower(BareTier(t.Folder))).ToHashSet();
        char letter = 'E';
        while (used.Contains(char.ToLowerInvariant(letter).ToString()) && letter < 'Z') letter++;
        return $"{num}_{letter}";
    }

    public static string DefaultLabel(int stars) =>
        ParseTiers(TierSpec).FirstOrDefault(t => t.Stars == stars)?.Label
        ?? (ByStars(stars) is { Extra: true } t ? BareTier(t.Folder) : "");

    /// <summary>The tier a number key (1-9) rates.</summary>
    public static Tier? ByKey(int key) => key <= 0 ? null : Tiers.FirstOrDefault(t => t.Key == key);

    public static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // video
        ".mp4", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".m4v", ".flv", ".ts", ".m2ts", ".mpg", ".mpeg", ".3gp",
        // audio
        ".mp3", ".flac", ".m4a", ".aac", ".wav", ".ogg", ".opus", ".wma",
    };

    static Dictionary<string, int> StarsByName = BuildStarsByName();

    /// <summary>"1_S" -> "S".</summary>
    public static string BareTier(string name) => Regex.Replace(name, @"^\d\d?[\s_.\-]+", "");

    public static Tier? ByStars(int stars) => Tiers.FirstOrDefault(t => t.Stars == stars);

    /// <summary>Stars for a tier folder name or saved tier ("1_S", or a bare "S" from before the prefix).</summary>
    public static int? StarsOf(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (StarsByName.TryGetValue(TagDb.AsciiLower(name), out var s)) return s;
        if (StarsByName.TryGetValue(TagDb.AsciiLower(BareTier(name)), out s)) return s;
        return null;
    }

    /// <summary>"★★★☆☆" for S..D; added tiers below D show no stars.</summary>
    public static string StarsText(int stars) =>
        stars < 1 ? "" : new string('★', Math.Min(stars, MaxStars)) + new string('☆', Math.Max(0, MaxStars - stars));

    static List<Tier> ParseTiers(string spec) =>
        Regex.Matches(spec, @"(\d+)\s*:\s*([^,]+)")
            .Select(m =>
            {
                var folder = m.Groups[2].Value.Trim();
                var bare = BareTier(folder);
                return new Tier(int.Parse(m.Groups[1].Value), folder, bare == "" ? folder : bare);
            })
            .OrderByDescending(t => t.Stars)
            .ToList();

    public static List<(string, string)> ParseTags(string spec) =>
        Regex.Matches(spec, @"([^,:\s]+)\s*:\s*([^,]+)")
            .Select(m => (m.Groups[1].Value, m.Groups[2].Value.Trim()))
            .ToList();

    static Dictionary<string, int> BuildStarsByName()
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in Tiers)
        {
            map[TagDb.AsciiLower(t.Folder)] = t.Stars;
            map.TryAdd(TagDb.AsciiLower(t.Label), t.Stars);
        }
        return map;
    }
}
