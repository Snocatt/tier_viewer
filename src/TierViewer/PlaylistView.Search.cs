using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>The search words of the list and of filters: plain text, tags, tiers and rules such as plays>3 (see the user guide).</summary>
public partial class PlaylistView
{

    static readonly System.Text.RegularExpressions.Regex RuleRx =
        new(@"^(plays|watched|marks|w|l|win|elo|skips|finish|days|len|size|up|down|tierdays|opens|matches|tags|created|added|mbps|res)(<=|>=|<|>|=)(\d+(?:\.\d+)?)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static bool WordMatches(MediaItem item, string word)
    {
        if (word.Contains('|') && word.Length > 1)
            return word.Split('|', StringSplitOptions.RemoveEmptyEntries).Any(w => WordMatches(item, w));
        if (word.Length > 1 && word[0] == '-') return !WordMatches(item, word[1..]);
        if (word is "?" or "unrated") return item.Stars == null;
        if (word.Equals("untagged", StringComparison.OrdinalIgnoreCase)) return item.Tags.Count == 0;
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
            if (RuleValue(item, m.Groups[1].Value.ToLowerInvariant()) is not { } v) return false;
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

    /// <summary>A number for a rule word; null when it doesn't apply (win rate without matches, finish without opens).</summary>
    static double? RuleValue(MediaItem item, string what)
    {
        var u = CentralDb.Current.UsageOf(item);
        return what switch
        {
            "plays" => u?.Plays ?? 0,
            "watched" => (u?.Seconds ?? 0) / 60,
            "marks" => CentralDb.Current.MomentsOf(item).Count,
            "w" => u?.Wins ?? 0,
            "l" => u?.Losses ?? 0,
            "win" => WinRate(item),
            "elo" => u?.Rating ?? 1500,
            "skips" => u?.Skips ?? 0,
            "finish" => u?.FinishRate,
            "days" => u?.LastPlayed is { } last ? (DateTime.Now - last).TotalDays : 100000,
            "len" => item.Duration?.TotalMinutes,
            "size" => item.Size / 1048576.0,
            "up" or "down" or "tierdays" => TierDays(item, what),
            "opens" => u?.Opens ?? 0,
            "matches" => PlaylistColumns.Matches(item),
            "tags" => item.Tags.Count,
            "created" => item.IsOnline ? null : (DateTime.Now - item.Created).TotalDays,
            "added" => CentralDb.Current.AddedOf(item) is { } t ? (DateTime.Now - t).TotalDays : null,
            "mbps" => PlaylistColumns.Mbps(item),
            "res" => PlaylistColumns.Picture(item)?.Lines,
            _ => null,
        };
    }

    /// <summary>Days since the last promotion (up), demotion (down) or since the file got its current tier (tierdays);
    /// null when the tier history has no such change.</summary>
    static double? TierDays(MediaItem item, string what)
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
