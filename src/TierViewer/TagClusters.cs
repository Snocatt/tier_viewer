namespace TierViewer;

/// <summary>
/// Finds groups of tags that probably mean the same thing, by plain rules (no AI):
/// spelling (case, _ - spaces, plural, "(series)", one typo), one name starting another
/// ("samus" / "samus_aran"), and tags that are almost always on the same files.
/// Pairs marked "Not the same" (<see cref="Settings.IgnoredMerges"/>) are never linked.
/// </summary>
public static class TagClusters
{
    public enum Why { Spelling, Typo, Contains, Together, Ai }

    /// <summary>Spelling and typo links are ticked by default; the looser ones are offered unticked.</summary>
    public static bool Strong(Why w) => w is Why.Spelling or Why.Typo;

    public static string Describe(Why w) => w switch
    {
        Why.Spelling => L.T("tagclusters.same spelling", "same spelling"),
        Why.Typo => L.T("tagclusters.one letter apart", "one letter apart"),
        Why.Contains => L.T("tagclusters.name inside the other", "name inside the other"),
        Why.Ai => L.T("tagcleanup.why.ai", "same meaning (AI)"),
        _ => L.T("tagclusters.always on the same files", "always on the same files"),
    };

    public sealed record Member(string Tag, int Count, int Here, Why Why);

    /// <summary>A group: the suggested name to keep (most used) and the others, each with why it joined.</summary>
    public sealed record Cluster(string Target, int TargetCount, List<Member> Others);

    public static List<Cluster> Find(Library library)
    {
        var global = library.GlobalTagCounts();
        var here = library.TagCounts().ToDictionary(c => TagDb.AsciiLower(c.Tag), c => c.Count);
        var tags = library.TagCounts().Select(c => c.Tag).ToList();
        int n = tags.Count;
        int Count(string t) => Math.Max(global.GetValueOrDefault(TagDb.AsciiLower(t)), here.GetValueOrDefault(TagDb.AsciiLower(t)));

        // Files of each tag in this library, for "always together".
        var files = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        for (int i = 0; i < library.Items.Count; i++)
            foreach (var t in library.Items[i].Tags)
            {
                var k = TagDb.AsciiLower(t);
                if (!files.TryGetValue(k, out var set)) files[k] = set = new HashSet<int>();
                set.Add(i);
            }

        var links = new List<(int A, int B, Why Why)>();
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            {
                if (IsIgnored(tags[i], tags[j])) continue;
                if (Link(tags[i], tags[j], files) is { } why) links.Add((i, j, why));
            }

        // Union the linked tags into groups: sure links first; a loose link may not grow a group past 6
        // (one common word would otherwise chain half the tags together).
        var parent = Enumerable.Range(0, n).ToArray();
        var size = Enumerable.Repeat(1, n).ToArray();
        int Root(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        links.Sort((p, q) => p.Why.CompareTo(q.Why));
        foreach (var (a, b, why) in links)
        {
            int ra = Root(a), rb = Root(b);
            if (ra == rb || (!Strong(why) && size[ra] + size[rb] > 6)) continue;
            parent[ra] = rb;
            size[rb] += size[ra];
        }
        links.RemoveAll(l => Root(l.A) != Root(l.B));

        var result = new List<Cluster>();
        foreach (var group in Enumerable.Range(0, n).GroupBy(Root).Where(g => g.Count() > 1))
        {
            var members = group.Select(i => tags[i]).ToList();
            var target = members.OrderByDescending(Count).ThenBy(t => t.Length).ThenBy(t => t, StringComparer.Ordinal).First();
            var set = group.ToHashSet();
            var others = new List<Member>();
            foreach (var m in members.Where(m => m != target))
            {
                // The strongest link that ties this tag to the group.
                int mi = tags.IndexOf(m);
                var why = links.Where(l => (l.A == mi || l.B == mi) && set.Contains(l.A) && set.Contains(l.B))
                    .Select(l => l.Why).Min();
                others.Add(new Member(m, Count(m), here.GetValueOrDefault(TagDb.AsciiLower(m)), why));
            }
            others.Sort((x, y) => x.Why != y.Why ? x.Why.CompareTo(y.Why) : y.Count.CompareTo(x.Count));
            result.Add(new Cluster(target, Count(target), others));
        }
        // Sure groups first, then by how many files they touch.
        return result.OrderBy(c => c.Others.Min(o => o.Why)).ThenByDescending(c => c.TargetCount + c.Others.Sum(o => o.Count)).ToList();
    }

    static Why? Link(string a, string b, Dictionary<string, HashSet<int>> files)
    {
        string x = Norm(a), y = Norm(b);
        if (x == y || SKey(a) == SKey(b)) return Why.Spelling;
        if (Typo(x, y)) return Why.Typo;
        if (Contained(a, b)) return Why.Contains;
        if (Together(a, b, files)) return Why.Together;
        return null;
    }

    /// <summary>Tags that look like the same thing (spelling or one typo, or a name inside a name), for Manage Tags.</summary>
    public static bool Similar(string a, string b)
    {
        string x = Norm(a), y = Norm(b);
        return x == y || SKey(a) == SKey(b)
               || Contained(a, b, loose: false) || Typo(x, y);
    }

    static bool Typo(string x, string y)
    {
        if (x.Any(char.IsDigit) || y.Any(char.IsDigit)) return false; // "part1" / "part2" are different on purpose
        return x.Length >= 5 && y.Length >= 5 && Math.Abs(x.Length - y.Length) <= 1 && Distance(x, y) == 1;
    }

    /// <summary>On at least 3 files each, and 80 % or more of their files are shared.</summary>
    static bool Together(string a, string b, Dictionary<string, HashSet<int>> files)
    {
        if (!files.TryGetValue(TagDb.AsciiLower(a), out var fa) || !files.TryGetValue(TagDb.AsciiLower(b), out var fb)) return false;
        if (fa.Count < 3 || fb.Count < 3) return false;
        int both = fa.Count(fb.Contains);
        return both >= 0.8 * (fa.Count + fb.Count - both);
    }

    static readonly Dictionary<string, string> NormCache = new(StringComparer.Ordinal);
    static readonly Dictionary<string, string[]> WordCache = new(StringComparer.Ordinal);
    static readonly Dictionary<string, string> KeyCache = new(StringComparer.Ordinal);

    static string SKey(string t) => KeyCache.TryGetValue(t, out var k) ? k : KeyCache[t] = TagCleanup.Key(TagCleanup.StripSeries(t));

    static string Norm(string t)
    {
        if (NormCache.TryGetValue(t, out var c)) return c;
        var s = new string(TagDb.AsciiLower(t).Where(char.IsLetterOrDigit).ToArray());
        // Plurals: "sceneries" = "scenery", "cars" = "car".
        return NormCache[t] = s.Length > 4 && s.EndsWith("ies") ? s[..^3] + "y" : s.Length > 3 && s.EndsWith('s') ? s[..^1] : s;
    }

    public static string PairKey(string a, string b) =>
        string.CompareOrdinal(TagDb.AsciiLower(a), TagDb.AsciiLower(b)) < 0 ? TagDb.AsciiLower(a) + "|" + TagDb.AsciiLower(b) : TagDb.AsciiLower(b) + "|" + TagDb.AsciiLower(a);

    public static bool IsIgnored(string a, string b) => Settings.Current.IgnoredMerges.Contains(PairKey(a, b));

    static readonly string[] NamedCategories = { "artist", "character", "series", "actor", "director", "studio" };

    static bool Named(string tag) => TagStyle.CategoryOf(tag) is { } c && NamedCategories.Contains(c.ToLowerInvariant());

    static string[] Words(string t) => WordCache.TryGetValue(t, out var w) ? w
        : WordCache[t] = TagDb.AsciiLower(TagCleanup.StripSeries(t)).Split(new[] { '_', ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// "samus" and "samus_aran": the shorter one's words start the longer one's. For names (artists, characters…)
    /// 4 letters are enough; other tags need a whole word of 5+ letters at the start or end ("racing" / "car_racing").
    /// </summary>
    static bool Contained(string a, string b, bool loose = true)
    {
        var (s, l) = Words(a).Length <= Words(b).Length ? (Words(a), Words(b)) : (Words(b), Words(a));
        if (s.Length == 0 || s.Length >= l.Length) return false;
        bool start = s.SequenceEqual(l.Take(s.Length)), end = s.SequenceEqual(l.Skip(l.Length - s.Length));
        if (Named(a) || Named(b)) return start && string.Concat(s).Length >= 4;
        return loose && (start || end) && string.Concat(s).Length >= 5;
    }

    static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}
