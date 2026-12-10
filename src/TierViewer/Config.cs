using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>Tiers, quick-tag keys and file types. Defaults match the original tier-tagger script.</summary>
public static class Config
{
    public sealed record Tier(int Stars, string Folder, string Label);

    /// <summary>"stars:folder" pairs. The number prefix only makes folders sort best-first in Explorer.</summary>
    public const string TierSpec = "5:1_S,4:2_A,3:3_B,2:4_C,1:5_D";
    public const string TagSpec = "a:action,s:scenery,d:people,g:music,h:rewatch,j:edit";

    public static IReadOnlyList<Tier> Tiers { get; private set; } = ParseTiers(TierSpec);
    public static IReadOnlyList<(string Key, string Tag)> TagKeys { get; private set; } = ParseTags(TagSpec);
    public static int MaxStars { get; } = Tiers.Max(t => t.Stars);

    /// <summary>Apply display names and quick-tag keys from the preferences.</summary>
    public static void Apply(Settings s)
    {
        Tiers = ParseTiers(TierSpec)
            .Select(t => s.TierNames.TryGetValue(t.Stars, out var n) && !string.IsNullOrWhiteSpace(n) ? t with { Label = n.Trim() } : t)
            .ToList();
        TagKeys = ParseTags(s.TagKeys);
        StarsByName = BuildStarsByName();
    }

    public static string DefaultLabel(int stars) => ParseTiers(TierSpec).FirstOrDefault(t => t.Stars == stars)?.Label ?? "";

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

    public static string StarsText(int stars) => new string('★', stars) + new string('☆', MaxStars - stars);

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
