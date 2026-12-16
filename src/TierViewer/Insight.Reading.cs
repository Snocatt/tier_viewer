namespace TierViewer;

/// <summary>Insight groups for comics (image viewer slice 9): continue reading, next volume, new volumes, missing volumes.</summary>
public static partial class Insight
{
    static void AddReading(IReadOnlyCollection<MediaItem> items, Action<string, string, string, string, IEnumerable<(MediaItem, string)>> add)
    {
        var vols = items.Where(i => i.IsVolume).ToList();
        if (vols.Count == 0) return;
        var db = CentralDb.Current;
        var now = DateTime.Now;
        string Pct(MediaItem i) => Reading.Percent(i) is { } p ? $"{p:0}%" : "";

        add("continue", "Read", L.T("insight.continue", "Continue Reading"), L.T("insight.continueDesc", "Volumes you started and haven't finished. Last read first."),
            vols.Where(Reading.InProgress).OrderByDescending(i => db.UsageOf(i)?.LastPlayed ?? DateTime.MinValue)
                .Select(i => (i, L.F("insight.atPage", "page {0} of {1}", (db.UsageOf(i)?.LastPage ?? db.UsageOf(i)?.MaxPage ?? 0) + 1, i.Pages ?? 0)
                                + (Pct(i) is { Length: > 0 } p ? " · " + p : ""))));

        var tops = vols.Select(v => v.Series?.Top).OfType<SeriesNode>().Distinct().ToList();
        var shown = vols.ToHashSet();
        var next = new List<(MediaItem, string)>();
        var missing = new List<(MediaItem, string)>();
        foreach (var s in tops)
        {
            var order = Reading.InOrder(s);
            int lastDone = order.FindLastIndex(Reading.Finished);
            if (lastDone >= 0 && order.Skip(lastDone + 1).FirstOrDefault(v => !Reading.Finished(v)) is { } v && shown.Contains(v) && !Reading.InProgress(v))
                next.Add((v, L.F("insight.nextWhy", "{0}: {1} of {2} read", s.Name, order.Count(Reading.Finished), order.Count)));
            if (Reading.Missing(s) is { Count: > 0 } gaps && order.FirstOrDefault(shown.Contains) is { } first)
                missing.Add((first, L.F("insight.missingWhy", "{0}: no volume {1}", s.Name, string.Join(", ", gaps.Take(6)) + (gaps.Count > 6 ? "…" : ""))));
        }
        add("nextvol", "Read", L.T("insight.nextVolume", "Next Volume"), L.T("insight.nextVolumeDesc", "The volume after the last one you finished in a series."),
            next.OrderByDescending(x => db.UsageOf(x.Item1)?.LastPlayed ?? DateTime.MinValue));

        add("newvols", "Read", L.T("insight.newVolumes", "New Volumes"), L.T("insight.newVolumesDesc", "Added in the last 30 days and not read yet."),
            vols.Where(i => Reading.Unread(i) && db.AddedOf(i) is { } t && (now - t).TotalDays <= 30)
                .OrderByDescending(i => db.AddedOf(i)).Select(i => (i, L.F("insight.addedOn", "added {0:MMM d}", db.AddedOf(i)!.Value))));

        add("missing", "Read", L.T("insight.missing", "Missing Volumes"), L.T("insight.missingDesc", "Gaps in the volume numbers of a series."), missing);
    }
}
