using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>
/// Tidies tags that come from online databases before they are offered:
/// 1. aliases: a tag once renamed or merged in Manage Tags (CentralDb.TagRenames) becomes the kept tag; a deleted one is dropped;
/// 2. mechanics: a trailing "(series)" is cut, the spelling of an existing tag wins over case / _ / - / spaces,
///    and a tag that is two existing tags joined ("artist_character") becomes those two.
/// </summary>
public static class TagCleanup
{
    /// <summary>Letters and digits only, lowercase: "Samus Aran", "samus_aran" and "samus-aran" are one tag.</summary>
    public static string Key(string tag) => new(TagDb.AsciiLower(tag).Where(char.IsLetterOrDigit).ToArray());

    public static string StripSeries(string tag) => Regex.Replace(tag, @"[\s_]*\([^)]*\)$", "").Trim('_', ' ');

    public static List<TagSuggestion> Clean(IEnumerable<TagSuggestion> incoming)
    {
        var db = CentralDb.Current;
        // Existing tags by loose key; the registry keeps each tag's spelling.
        var known = new Dictionary<string, string>();
        foreach (var t in db.RegisteredTags) known.TryAdd(Key(t), t);

        string? Alias(string tag)
        {
            for (int hops = 0; hops < 5 && db.TagRenames.TryGetValue(TagDb.AsciiLower(tag), out var to); hops++)
            {
                if (to == "") return null; // deleted on purpose
                if (TagDb.AsciiLower(to) == TagDb.AsciiLower(tag)) return to;
                tag = to;
            }
            return tag;
        }

        IEnumerable<string> Tidy(string name)
        {
            if (Alias(name) is not { } a) yield break;
            var stripped = StripSeries(a);
            if (stripped != a && stripped.Length > 1) a = Alias(stripped) ?? "";
            if (a == "") yield break;
            if (known.TryGetValue(Key(a), out var spelled)) { yield return spelled; yield break; }
            // "26regionsfm_samus" = two tags we already have.
            var parts = a.Split(new[] { '_', ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 1; i < parts.Length; i++)
            {
                string left = Key(string.Concat(parts[..i])), right = Key(string.Concat(parts[i..]));
                if (left.Length >= 3 && right.Length >= 3 && known.TryGetValue(left, out var l) && known.TryGetValue(right, out var r))
                {
                    yield return l;
                    yield return r;
                    yield break;
                }
            }
            yield return a;
        }

        var result = new List<TagSuggestion>();
        foreach (var s in incoming)
            foreach (var name in Tidy(s.Name))
                if (!result.Any(x => Key(x.Name) == Key(name)))
                    result.Add(s with { Name = name, Original = s.Original ?? (name == s.Name ? null : s.Name) });
        return result;
    }
}
