using System.IO;

namespace TierViewer;

/// <summary>
/// A comic series or a part of one: a folder below the library root that holds volumes, directly or further down.
/// The top folder is the series, folders below it are parts (any depth). Volumes inherit the tags of every series
/// folder above them. A series can be rated; with no rating of its own, the average of its rated volumes is shown.
/// </summary>
public sealed class SeriesNode
{
    /// <summary>Lowercased path from the top series folder, '/' separated: "starship", "starship/part 2".</summary>
    public required string Key { get; init; }
    public required string Name { get; init; }
    /// <summary>The folder on disk.</summary>
    public required string Dir { get; init; }
    public SeriesNode? Parent { get; init; }
    public List<SeriesNode> Children { get; } = new();
    /// <summary>Volumes directly in this folder.</summary>
    public List<MediaItem> Volumes { get; } = new();
    /// <summary>Tier this series was given (stars), null = none.</summary>
    public int? Stars { get; set; }

    public SeriesNode Top => Parent?.Top ?? this;
    /// <summary>Tier history id in library.json.</summary>
    public string Id => "series:" + Key;
    /// <summary>"Starship › Part 2".</summary>
    public string Path => Parent == null ? Name : Parent.Path + " › " + Name;

    /// <summary>Every volume of this series, parts included, in natural name order of their place.</summary>
    public IEnumerable<MediaItem> AllVolumes => Volumes.Concat(Children.SelectMany(c => c.AllVolumes));
    public IEnumerable<SeriesNode> SelfAndParts => new[] { this }.Concat(Children.SelectMany(c => c.SelfAndParts));
    /// <summary>This folder and the series folders above it, nearest first.</summary>
    public IEnumerable<SeriesNode> Chain { get { for (var n = this; n != null; n = n.Parent) yield return n; } }

    /// <summary>The average tier of the rated volumes (rounded), with how many are rated of how many.</summary>
    public (int? Stars, int Rated, int Total) Average()
    {
        var all = AllVolumes.ToList();
        var rated = all.Where(v => v.Stars != null).Select(v => v.Stars!.Value).ToList();
        int? avg = rated.Count == 0 ? null : (int)Math.Round(rated.Average(), MidpointRounding.AwayFromZero);
        if (avg is { } a && Config.ByStars(a) == null) avg = Config.Tiers.MinBy(t => Math.Abs(t.Stars - a))?.Stars;
        return (avg, rated.Count, all.Count);
    }

    /// <summary>The tier the list places the series in: its own, else the average of its volumes.</summary>
    public int? ListStars => Stars ?? Average().Stars;
}

public sealed partial class Library
{
    readonly Dictionary<string, SeriesNode> _series = new(StringComparer.Ordinal);
    /// <summary>Series and parts by key.</summary>
    public IReadOnlyDictionary<string, SeriesNode> Series => _series;
    /// <summary>Top-level series, in natural order.</summary>
    public IEnumerable<SeriesNode> TopSeries => _series.Values.Where(s => s.Parent == null).OrderBy(s => MediaItem.NaturalKey(s.Name), StringComparer.Ordinal);

    /// <summary>
    /// Work out the series tree from where the volumes sit: every folder between the library root and a volume is a
    /// series level (old tier folders and the hold folder are skipped, so a volume in "1_S" is not a series of "1_S").
    /// </summary>
    void BuildSeries()
    {
        _series.Clear();
        foreach (var item in Items)
        {
            item.Series = null;
            if (!item.IsVolume || item.IsOnline || !IsUnder(item.FullPath, Root)) continue;
            var dir = Path.GetDirectoryName(item.FullPath);
            if (dir == null || Same(dir, Root)) continue;
            var parts = Path.GetRelativePath(Root, dir).Split(Path.DirectorySeparatorChar)
                .Where(p => p != "" && Config.StarsOf(p) == null && !string.Equals(p, Settings.Current.HoldFolder, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (parts.Count == 0) continue;
            SeriesNode? node = null;
            string key = "", path = Root;
            foreach (var p in Path.GetRelativePath(Root, dir).Split(Path.DirectorySeparatorChar))
            {
                path = Path.Combine(path, p);
                if (!parts.Contains(p)) continue;
                key = key == "" ? TagDb.AsciiLower(p) : key + "/" + TagDb.AsciiLower(p);
                if (!_series.TryGetValue(key, out var next))
                {
                    _series[key] = next = new SeriesNode { Key = key, Name = p, Dir = path, Parent = node };
                    node?.Children.Add(next);
                }
                node = next;
            }
            node!.Volumes.Add(item);
            item.Series = node;
        }
        foreach (var s in _series.Values)
        {
            s.Children.Sort((a, b) => string.CompareOrdinal(MediaItem.NaturalKey(a.Name), MediaItem.NaturalKey(b.Name)));
            s.Volumes.Sort((a, b) => string.CompareOrdinal(MediaItem.NaturalKey(a.Name), MediaItem.NaturalKey(b.Name)));
            s.Stars = Db.Series.GetValueOrDefault(s.Key)?.Tier is { } t ? Config.StarsOf(t) : null;
        }
    }

    /// <summary>Tags of the series folders above an item (or of a series and those above it), nearest first.</summary>
    public IEnumerable<string> SeriesTags(SeriesNode? node) =>
        node == null ? Array.Empty<string>()
        : node.Chain.SelectMany(n => Db.Series.GetValueOrDefault(n.Key)?.Tags ?? new List<string>()).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>The series' own tags (not those from above).</summary>
    public IReadOnlyList<string> OwnSeriesTags(SeriesNode node) => Db.Series.GetValueOrDefault(node.Key)?.Tags ?? new List<string>();

    /// <summary>One change to a series entry, undone by putting the old entry back.</summary>
    sealed record SeriesUndo(string Key, Entry? Prev, string What)
    {
        public DateTime When { get; } = DateTime.Now;
    }

    void ChangeSeries(SeriesNode node, string what, Action<Entry> change)
    {
        var prev = Db.Series.GetValueOrDefault(node.Key)?.Clone();
        var e = Db.Series.GetValueOrDefault(node.Key)?.Clone() ?? new Entry();
        change(e);
        SetSeriesEntry(node.Key, e);
        PushUndo(new SeriesUndo(node.Key, prev, what));
        Save();
        Say(what);
        RaiseChanged();
    }

    /// <summary>Store a series entry and show its effects: the series tier (recorded in the tier history) and the
    /// tags its volumes inherit.</summary>
    void SetSeriesEntry(string key, Entry? e)
    {
        if (e == null || e.IsEmpty) Db.Series.Remove(key); else Db.Series[key] = e;
        if (!_series.TryGetValue(key, out var node)) return;
        var old = node.Stars;
        node.Stars = e?.Tier is { } t ? Config.StarsOf(t) : null;
        if (old != node.Stars)
            CentralDb.Current.RecordTier(node.Id, old is { } o ? Config.ByStars(o)?.Folder : null,
                node.Stars is { } n ? Config.ByStars(n)?.Folder : null, TierSource);
        foreach (var v in node.AllVolumes) Refresh(v);
    }

    void UndoSeries(SeriesUndo r)
    {
        SetSeriesEntry(r.Key, r.Prev?.Clone());
        Save();
        Say(L.F("series.undone", "Undone: {0}", r.What));
        RaiseChanged();
    }

    /// <summary>Rate (1..5) or clear (null) a whole series. Its volumes keep their own ratings.</summary>
    public void RateSeries(SeriesNode node, int? stars)
    {
        var tier = stars is { } s ? Config.ByStars(s) : null;
        if (stars != null && tier == null) return;
        ChangeSeries(node, tier != null ? L.F("series.rated", "Series {0}: {1}  {2}", node.Path, Config.StarsText(tier.Stars), tier.Label)
                                        : L.F("series.cleared", "Series {0}: rating cleared", node.Path),
            e => e.Tier = tier?.Folder);
    }

    /// <summary>Add or remove one tag on a series; its volumes show it as inherited.</summary>
    public void ToggleSeriesTag(SeriesNode node, string tag)
    {
        tag = CleanTag(tag);
        if (tag == "") return;
        bool has = OwnSeriesTags(node).Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
        ChangeSeries(node, has ? L.F("series.tagRemoved", "Series {0}: tag removed: {1}", node.Path, tag)
                               : L.F("series.tagAdded", "Series {0}: tag added: {1}", node.Path, tag), e =>
        {
            if (has) e.Tags.RemoveAll(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
            else { e.Tags.Add(tag); e.Tags.Sort(StringComparer.Ordinal); }
        });
        if (!has) CentralDb.Current.RegisterTags(new[] { tag });
    }

    /// <summary>Add free tags (comma separated) to a series.</summary>
    public void AddSeriesTags(SeriesNode node, string text)
    {
        var tags = text.Split(',').Select(CleanTag).Where(t => t != "")
            .Where(t => !OwnSeriesTags(node).Any(o => string.Equals(o, t, StringComparison.OrdinalIgnoreCase))).Distinct().ToList();
        if (tags.Count == 0) return;
        ChangeSeries(node, L.F("series.tagAdded", "Series {0}: tag added: {1}", node.Path, string.Join(", ", tags)), e =>
        {
            e.Tags.AddRange(tags);
            e.Tags.Sort(StringComparer.Ordinal);
        });
        CentralDb.Current.RegisterTags(tags);
    }
}
