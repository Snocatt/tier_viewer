using System.Globalization;

namespace TierViewer;

/// <summary>
/// One playlist column. <see cref="Id"/> is stable and never translated: settings (order, widths, sort) use it.
/// </summary>
/// <param name="Group">Chooser section: file | rating | watching | arena | tags | online.</param>
/// <param name="Sort">Sort value; null = no value, always sorted last in both directions.</param>
/// <param name="Text">Cell text ("" for no value).</param>
/// <param name="DescFirst">The first click sorts largest/newest first.</param>
/// <param name="Bind">Binding path on the row for cells that must follow live item changes (e.g. "Item.DurationText");
/// null = the row indexer <c>[id]</c>, refreshed by <see cref="Row.Refresh"/>.</param>
/// <param name="Template">Resource key of a DataTemplate in PlaylistView.xaml for special cells.</param>
public sealed record ColumnDef(
    string Id,
    string En,
    string Group,
    double Width,
    bool Default,
    Func<MediaItem, IComparable?> Sort,
    Func<MediaItem, string> Text,
    bool DescFirst = false,
    string? Bind = null,
    string? Template = null)
{
    /// <summary>Header text, through the string system.</summary>
    public string Header => L.T("col." + Id, En);
}

/// <summary>The column registry: every playlist column in its default order.</summary>
public static class PlaylistColumns
{
    static CentralDb.Usage? U(MediaItem i) => CentralDb.Current.UsageOf(i);
    static bool HasMatches(MediaItem i) => U(i) is { } u && u.Wins + u.Losses > 0;

    public static readonly IReadOnlyList<ColumnDef> All = new ColumnDef[]
    {
        new("number", "#", "file", 52, true, i => i.Number, i => i.Number.ToString("00"), Template: "NumberCell"),
        new("tier", "Rating", "rating", 64, true, i => -(i.Stars ?? Config.UnratedRank), i => i.RatingText, Template: "TierCell"),
        new("name", "Name", "file", 200, true, i => i.NameSortKey, i => i.Name, Bind: "Item.Name"),
        new("tags", "Tags", "tags", 80, true, i => i.TagsText, i => i.TagsText, Bind: "Item.TagsText"),
        new("subs", "Subs", "file", 64, false, i => SubtitleInfo.Text(i), i => SubtitleInfo.Text(i)),
        new("time", "Time", "file", 60, true, i => i.Duration ?? TimeSpan.Zero, i => i.DurationText, true, Bind: "Item.DurationText"),
        new("size", "Size", "file", 72, true, i => i.Size, i => i.SizeText, true, Bind: "Item.SizeText"),
        new("modified", "Modified", "file", 100, true, i => i.Modified,
            i => i.Modified.ToString("MMM dd, yyyy", CultureInfo.InvariantCulture), true),
        new("plays", "Plays", "watching", 46, true, i => U(i)?.Plays ?? 0, i => (U(i)?.Plays ?? 0).ToString(), true),
        new("watched", "Watched", "watching", 64, true, i => U(i)?.Seconds ?? 0, i => PlaylistView.Watched(U(i)?.Seconds ?? 0), true),
        new("marks", "Marks", "watching", 48, true, i => CentralDb.Current.MomentsOf(i).Count,
            i => CentralDb.Current.MomentsOf(i).Count is var n && n > 0 ? n.ToString() : "", true),
        new("wins", "W", "arena", 34, true, i => U(i)?.Wins ?? 0, i => HasMatches(i) ? U(i)!.Wins.ToString() : "", true),
        new("losses", "L", "arena", 34, true, i => U(i)?.Losses ?? 0, i => HasMatches(i) ? U(i)!.Losses.ToString() : "", true),
        new("winrate", "Win %", "arena", 52, true, i => PlaylistView.WinRate(i), i => PlaylistView.WinRate(i) is { } r ? $"{r:0}%" : "", true),
        new("elo", "Elo", "arena", 46, true, i => U(i)?.Elo, i => U(i)?.Elo is { } e ? e.ToString("0") : "", true),
        new("skips", "Skips", "watching", 44, true, i => U(i)?.Skips ?? 0, i => U(i) is { Skips: > 0 } u ? u.Skips.ToString() : "", true),
        new("finish", "Finish %", "watching", 60, true, i => U(i)?.FinishRate, i => U(i)?.FinishRate is { } f ? $"{f:0}%" : "", true),
    };

    static readonly Dictionary<string, ColumnDef> ById = All.ToDictionary(c => c.Id);

    public static ColumnDef? Get(string id) => ById.GetValueOrDefault(id);

    /// <summary>Chooser sections in order, with their titles.</summary>
    public static readonly (string Id, string En)[] Groups =
        { ("file", "File"), ("rating", "Rating"), ("watching", "Watching"), ("arena", "Arena"), ("tags", "Tags"), ("online", "Online") };

    /// <summary>Visible ids for a fresh install.</summary>
    public static List<string> DefaultOrder() => All.Where(c => c.Default).Select(c => c.Id).ToList();

    /// <summary>Old settings stored header text; map it to ids (2026-12-16).</summary>
    static readonly Dictionary<string, string> OldHeaders = new()
    {
        ["#"] = "number", ["Rating"] = "tier", ["Name"] = "name", ["Tags"] = "tags", ["Subs"] = "subs", ["Time"] = "time",
        ["Size"] = "size", ["Modified"] = "modified", ["Plays"] = "plays", ["Watched"] = "watched", ["Marks"] = "marks",
        ["W"] = "wins", ["L"] = "losses", ["Win %"] = "winrate", ["Elo"] = "elo", ["Skips"] = "skips", ["Finish %"] = "finish",
    };

    /// <summary>An id, or an old header text turned into its id; null if unknown.</summary>
    public static string? IdOf(string? key) =>
        key == null ? null : ById.ContainsKey(key) ? key : OldHeaders.GetValueOrDefault(key);

    /// <summary>
    /// Move old header-keyed settings to ids: visible order from HiddenColumns, widths and sort key renamed.
    /// Runs once; afterwards <c>Columns</c> is set and HiddenColumns is no longer read.
    /// </summary>
    public static void Migrate(Settings.PlaylistState s)
    {
        if (s.Columns.Count == 0)
        {
            // Subs (2026-12-15) stayed hidden until the user turned it on, which also saved its width.
            s.Columns = All.Where(c => c.Id == "name" || !(s.HiddenColumns.Any(h => IdOf(h) == c.Id)
                                       || (c.Id == "subs" && !s.ColumnWidths.ContainsKey("Subs") && !s.ColumnWidths.ContainsKey("subs"))))
                           .Select(c => c.Id).ToList();
        }
        s.Columns = s.Columns.Where(id => ById.ContainsKey(id)).Distinct().ToList();
        if (!s.Columns.Contains("name")) s.Columns.Insert(Math.Min(2, s.Columns.Count), "name");

        var widths = new Dictionary<string, double>();
        foreach (var (k, w) in s.ColumnWidths)
            if (IdOf(k) is { } id && (k == id || !widths.ContainsKey(id))) widths[id] = w;
        s.ColumnWidths = widths;

        s.SortKey = IdOf(s.SortKey) ?? "number";
    }
}
