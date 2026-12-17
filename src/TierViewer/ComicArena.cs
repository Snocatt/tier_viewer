namespace TierViewer;

/// <summary>What a comic Arena entrant stands for: a volume, a whole series (first volume shown) or one favourite page.</summary>
/// <param name="Page">0-based page for a page entrant.</param>
public sealed record ComicEntry(MediaItem Volume, SeriesNode? Series = null, int? Page = null);

/// <summary>What a tournament is run between.</summary>
public enum ArenaKind { Videos, Volumes, Series, Pages }

/// <summary>
/// Image viewer slice 13, comic Arena: volumes, series or favourite pages as tournament entrants. A series or a page
/// enters as a stand-in item whose stats id is "series:key" / "&lt;volume id&gt;#p&lt;n&gt;", so wins, Elo and the Hall of
/// Fame need nothing new. Tiers still only change when a tier button is clicked.
/// </summary>
public static class ComicArena
{
    /// <summary>The series that collapse into one line (top series with 2+ volumes) among these volumes.</summary>
    public static List<SeriesNode> SeriesIn(IEnumerable<MediaItem> volumes) =>
        volumes.Where(v => v.Series != null).Select(v => v.Series!.Top).Distinct()
            .Where(s => s.AllVolumes.Skip(1).Any()).ToList();

    public static (MediaItem Stand, ComicEntry Entry) ForSeries(SeriesNode s)
    {
        var first = Reading.InOrder(s).FirstOrDefault() ?? s.AllVolumes.First();
        var stand = MediaItem.ForFolder(0, s.Dir);
        stand.Fingerprint = s.Id;
        stand.Stars = s.ListStars;
        return (stand, new ComicEntry(first, s));
    }

    /// <summary>Favourite pages of a volume (1-based), as the reader keeps them.</summary>
    public static List<int> FavouritePages(MediaItem vol) =>
        CentralDb.Current.MomentsOf(vol).Select(m => (int)Math.Round(m)).Where(p => p >= 1).Distinct().OrderBy(p => p).ToList();

    public static (MediaItem Stand, ComicEntry Entry) ForPage(MediaItem vol, int page)
    {
        var stand = MediaItem.For(0, vol.FullPath);
        stand.Fingerprint = CentralDb.StatsId(vol) + "#p" + page;
        stand.Stars = vol.Stars;
        return (stand, new ComicEntry(vol, null, page - 1));
    }

    /// <summary>
    /// The pictures a side shows, in order (← / → again moves on): a page entrant its page; a series the covers of its
    /// volumes in reading order; a volume its cover, its favourite pages, then 20/40/60/80 % in. Reads the disk.
    /// </summary>
    public static List<(MediaItem Vol, int Page)> Highlights(ComicEntry c)
    {
        if (c.Page is { } p) return new() { (c.Volume, p) };
        if (c.Series is { } s) return Reading.InOrder(s).Take(24).Select(v => (v, v.CoverPage ?? 0)).ToList();
        var vol = c.Volume;
        var list = new List<int> { vol.CoverPage ?? 0 };
        list.AddRange(FavouritePages(vol).Select(x => x - 1));
        int count = VolumeThumbs.PageCount(vol);
        foreach (var f in new[] { 0.2, 0.4, 0.6, 0.8 }) if (count > 5) list.Add((int)(count * f));
        return list.Where(x => count == 0 || x < count).Distinct().Select(x => (vol, x)).ToList();
    }

    /// <summary>"12 p", "5 volumes" or "page 23".</summary>
    public static string Describe(ComicEntry c) =>
        c.Page is { } p ? L.F("arena.pageOf", "page {0}", p + 1)
        : c.Series is { } s ? L.F("arena.volumes", "{0} volumes", s.AllVolumes.Count())
        : c.Volume.Pages is { } n ? L.F("arena.pages", "{0} p", n) : L.T("arena.volume", "volume");
}
