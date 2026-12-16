using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>The search words of the list and of filters: plain text, tags, tiers and rules such as plays>3 (see the user guide).</summary>
public partial class PlaylistView
{

    /// <summary>Number rule words: one per registry column that has a <see cref="ColumnDef.Rule"/>, plus up/down
    /// (days since the last promotion / demotion), which have no column of their own.</summary>
    public static readonly IReadOnlyDictionary<string, Func<MediaItem, double?>> Rules =
        PlaylistColumns.All.Where(c => c.Rule != null && c.Number != null)
            .ToDictionary(c => c.Rule!, c => c.Number!, StringComparer.OrdinalIgnoreCase)
            .Concat(new Dictionary<string, Func<MediaItem, double?>>
            {
                ["up"] = i => TierDays(i, "up"),
                ["down"] = i => TierDays(i, "down"),
            }).ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);

    /// <summary>word, operator, number. Longest words first so "win" is not read as "w".</summary>
    public static readonly System.Text.RegularExpressions.Regex RuleRx =
        new("^(" + string.Join("|", Rules.Keys.OrderByDescending(k => k.Length).Select(System.Text.RegularExpressions.Regex.Escape))
            + @")(<=|>=|<|>|=)(-?\d+(?:\.\d+)?)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static bool WordMatches(MediaItem item, string word)
    {
        if (word.Contains('|') && word.Length > 1)
            return word.Split('|', StringSplitOptions.RemoveEmptyEntries).Any(w => WordMatches(item, w));
        if (word.Length > 1 && word[0] == '-') return !WordMatches(item, word[1..]);
        if (word is "?" or "unrated") return item.Stars == null;
        if (word.Equals("untagged", StringComparison.OrdinalIgnoreCase)) return item.Tags.Count == 0;
        // Comics: kind:comic / kind:video / kind:image, unread, reading (started, not finished), series:name.
        if (Prefixed(word, "kind:") is { } kind)
            return kind.ToLowerInvariant() switch
            {
                "comic" or "comics" or "volume" or "book" => item.IsVolume,
                "video" or "videos" => !item.IsVolume,
                _ => false, // "image": single pictures come with a later slice
            };
        if (word.Equals("unread", StringComparison.OrdinalIgnoreCase)) return Reading.Unread(item);
        if (word.Equals("reading", StringComparison.OrdinalIgnoreCase)) return Reading.InProgress(item);
        if (Prefixed(word, "series:") is { } series)
            return item.Series?.Chain.Any(n => n.Name.Contains(series, StringComparison.OrdinalIgnoreCase)) == true;
        // no:actor = no tag filed under that category (Genre, Actor, Studio, Series, Director, Label, Keyword, Artist …).
        if (word.Length > 3 && word.StartsWith("no:", StringComparison.OrdinalIgnoreCase))
            return !item.Tags.Any(t => string.Equals(TagStyle.CategoryOf(t), word[3..], StringComparison.OrdinalIgnoreCase));
        // nosubs / subs = no subtitles at all (sidecar files or tracks inside); nosubs:ko / subs:ko = a sidecar in that language.
        if (word.Equals("nosubs", StringComparison.OrdinalIgnoreCase)) return !item.IsOnline && !SubtitleInfo.Has(item);
        if (word.Equals("subs", StringComparison.OrdinalIgnoreCase)) return SubtitleInfo.Has(item);
        if (word.Length > 7 && word.StartsWith("nosubs:", StringComparison.OrdinalIgnoreCase)) return !item.IsOnline && !SubtitleInfo.HasLanguage(item, word[7..]);
        if (word.Length > 5 && word.StartsWith("subs:", StringComparison.OrdinalIgnoreCase)) return SubtitleInfo.HasLanguage(item, word[5..]);
        if (word.Equals("held", StringComparison.OrdinalIgnoreCase))
            return HoldDir != null && item.FullPath.StartsWith(HoldDir + "\\", StringComparison.OrdinalIgnoreCase);
        // folder:clips, ext:mkv, channel:name = text in that column.
        if (Prefixed(word, "folder:") is { } folder) return PlaylistColumns.Folder(item).Contains(folder, StringComparison.OrdinalIgnoreCase);
        if (Prefixed(word, "ext:") is { } ext) return PlaylistColumns.Ext(item).Equals(ext.TrimStart('.'), StringComparison.OrdinalIgnoreCase);
        if (Prefixed(word, "channel:") is { } channel) return item.Channel.Contains(channel, StringComparison.OrdinalIgnoreCase);
        if (word.Length > 1 && word[0] == '#') return item.Tags.Any(t => t.Equals(word[1..], StringComparison.OrdinalIgnoreCase));
        if (RuleRx.Match(word) is { Success: true } m)
        {
            double value = double.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
            if (Rules[m.Groups[1].Value](item) is not { } v) return false;
            return m.Groups[2].Value switch
            {
                "<" => v < value, ">" => v > value, "<=" => v <= value, ">=" => v >= value, _ => Math.Abs(v - value) < 0.5,
            };
        }
        var tier = Config.Tiers.FirstOrDefault(t =>
            word.Equals(t.Label, StringComparison.OrdinalIgnoreCase) ||
            word.Equals(t.Label + "-tier", StringComparison.OrdinalIgnoreCase));
        if (tier != null) return item.Stars == tier.Stars;
        return TextHit(item, word);
    }

    /// <summary>Days since the last promotion (up), demotion (down) or since the file got its current tier (tierdays);
    /// null when the tier history has no such change.</summary>
    internal static double? TierDays(MediaItem item, string what)
    {
        static int Rank(string? folder) => Config.StarsOf(folder) ?? int.MinValue;
        var list = CentralDb.Current.TierHistoryOf(item);
        CentralDb.TierChange? hit = what switch
        {
            "up" => list.LastOrDefault(c => Rank(c.To) > Rank(c.From)),
            "down" => list.LastOrDefault(c => Rank(c.To) < Rank(c.From)),
            _ => list.LastOrDefault(),
        };
        return hit == null ? null : (DateTime.UtcNow - hit.At).TotalDays;
    }

    /// <summary>How many of these items a filter text matches (for collection counts).</summary>
    public static int CountMatching(IEnumerable<MediaItem> items, string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return items.Count(i => words.All(w => WordMatches(i, w)));
    }

    static string? Prefixed(string word, string prefix) =>
        word.Length > prefix.Length && word.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? word[prefix.Length..] : null;

    static bool TextHit(MediaItem item, string word) =>
        item.Name.Contains(word, StringComparison.OrdinalIgnoreCase) ||
        item.Tags.Any(t => t.Contains(word, StringComparison.OrdinalIgnoreCase));
}
