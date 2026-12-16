namespace TierViewer;

public sealed partial class Library
{
    /// <summary>A plan of tags read from comic names and info files: per volume and per series folder, only tags not there yet.</summary>
    public sealed record ComicTagPlan(List<(MediaItem Item, List<ComicTags.Found> Tags)> Volumes, List<(SeriesNode Node, List<ComicTags.Found> Tags)> Series)
    {
        public int Count => Volumes.Sum(v => v.Tags.Count) + Series.Sum(s => s.Tags.Count);
    }

    /// <summary>Read the names and info files of these volumes (and of their series folders). Slow (opens archives):
    /// run it off the UI thread.</summary>
    public ComicTagPlan PlanComicTags(IEnumerable<MediaItem> volumes)
    {
        var vols = new List<(MediaItem, List<ComicTags.Found>)>();
        var nodes = new HashSet<SeriesNode>();
        foreach (var v in volumes.Where(v => v.IsVolume && !v.IsOnline))
        {
            var have = v.Tags; // own and inherited
            var add = ComicTags.ForVolume(v).Where(f => !have.Any(t => string.Equals(t, CleanTag(f.Tag), StringComparison.OrdinalIgnoreCase))).ToList();
            if (add.Count > 0) vols.Add((v, add));
            if (v.Series != null) foreach (var n in v.Series.Chain) nodes.Add(n);
        }
        var series = new List<(SeriesNode, List<ComicTags.Found>)>();
        foreach (var n in nodes)
        {
            var have = SeriesTags(n).ToList();
            var add = ComicTags.FromName(n.Name).Where(f => !have.Any(t => string.Equals(t, CleanTag(f.Tag), StringComparison.OrdinalIgnoreCase))).ToList();
            if (add.Count > 0) series.Add((n, add));
        }
        // A tag the series gets is not added to its volumes again.
        foreach (var (node, tags) in series)
            foreach (var (item, vtags) in vols.Where(x => x.Item1.Series?.Chain.Contains(node) == true))
                vtags.RemoveAll(f => tags.Any(t => string.Equals(CleanTag(t.Tag), CleanTag(f.Tag), StringComparison.OrdinalIgnoreCase)));
        vols.RemoveAll(x => x.Item2.Count == 0);
        return new ComicTagPlan(vols, series);
    }

    /// <summary>Add the planned tags (volume tags as one undo step; series tags stay) and file them in their categories.</summary>
    public void ApplyComicTags(ComicTagPlan plan, string what)
    {
        var prevs = new Dictionary<string, Entry?>();
        var all = new List<string>();
        void Category(ComicTags.Found f, string tag)
        {
            all.Add(tag);
            if (f.Category != null && TagStyle.CategoryOf(tag) == null) TagStyle.SetCategory(tag, f.Category);
        }
        foreach (var (item, tags) in plan.Volumes)
        {
            Db.Files.TryGetValue(item.Key, out var old);
            if (!prevs.ContainsKey(item.Key)) prevs[item.Key] = old?.Clone();
            var e = Db.GetOrCreate(item.Key);
            foreach (var f in tags)
            {
                var tag = CleanTag(f.Tag);
                if (tag == "" || e.TagIndex(tag) >= 0) continue;
                e.Tags.Add(tag);
                Category(f, tag);
            }
            e.Tags.Sort(StringComparer.Ordinal);
            Db.Set(item.Key, e);
        }
        foreach (var (node, tags) in plan.Series)
        {
            var e = Db.Series.GetValueOrDefault(node.Key)?.Clone() ?? new Entry();
            foreach (var f in tags)
            {
                var tag = CleanTag(f.Tag);
                if (tag == "" || e.TagIndex(tag) >= 0) continue;
                e.Tags.Add(tag);
                Category(f, tag);
            }
            e.Tags.Sort(StringComparer.Ordinal);
            Db.Series[node.Key] = e;
        }
        if (all.Count == 0) return;
        if (prevs.Count > 0) PushUndo(new BatchUndo(new List<Move>(), prevs, null, new List<string>()) { What = what });
        CentralDb.Current.RegisterTags(all.Distinct());
        Settings.Current.Save();
        Save();
        foreach (var item in Items) Refresh(item);
        Say(L.F("comictags.added", "{0}: {1} tags added", what, all.Count));
        RaiseChanged();
    }

    /// <summary>Whether the one-time offer on opening was made for this library.</summary>
    public bool ComicTagsOffered
    {
        get => Db.Settings["comicTagsOffered"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<bool>(out var b) && b;
        set { Db.Settings["comicTagsOffered"] = value; Save(); }
    }
}
