using System.Globalization;
using System.IO;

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
/// <param name="Tip">Cell tooltip (bound as <c>[tip:id]</c>); null = none.</param>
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
    string? Template = null,
    Func<MediaItem, string>? Tip = null)
{
    /// <summary>Search word for number rules such as <c>plays&gt;=3</c>; null = not filterable by a rule.</summary>
    public string? Rule { get; init; }
    /// <summary>The value a rule compares; null = the rule doesn't apply to this item.</summary>
    public Func<MediaItem, double?>? Number { get; init; }
    /// <summary>Unit of the rule value for the help text ("min", "MB", "days ago"…), English.</summary>
    public string? Unit { get; init; }

    /// <summary>Header text, through the string system (tag category columns show the category as the user wrote it).</summary>
    public string Header => Id.StartsWith(PlaylistColumns.CategoryPrefix, StringComparison.Ordinal) ? En : L.T("col." + Id, En);
}

/// <summary>The column registry: every playlist column in its default order, then one column per tag category.</summary>
public static class PlaylistColumns
{
    static CentralDb.Usage? U(MediaItem i) => CentralDb.Current.UsageOf(i);
    static bool HasMatches(MediaItem i) => U(i) is { } u && u.Wins + u.Losses > 0;

    /// <summary>The open library (for the Folder column and the folder: search word); set by the playlist.</summary>
    public static Library? Library { get; set; }

    /// <summary>Number rule words per column id: word, value, unit. Every number/date column gets one here.</summary>
    static readonly Dictionary<string, (string Word, Func<MediaItem, double?> Value, string? Unit)> RuleOf = new()
    {
        ["plays"] = ("plays", i => U(i)?.Plays ?? 0, null),
        ["watched"] = ("watched", i => (U(i)?.Seconds ?? 0) / 60, "min"),
        ["marks"] = ("marks", i => CentralDb.Current.MomentsOf(i).Count, null),
        ["wins"] = ("w", i => U(i)?.Wins ?? 0, null),
        ["losses"] = ("l", i => U(i)?.Losses ?? 0, null),
        ["winrate"] = ("win", i => PlaylistView.WinRate(i), "%"),
        ["elo"] = ("elo", i => U(i)?.Rating ?? 1500, null),
        ["skips"] = ("skips", i => U(i)?.Skips ?? 0, null),
        ["finish"] = ("finish", i => U(i)?.FinishRate, "%"),
        ["lastplayed"] = ("days", i => U(i)?.LastPlayed is { } last ? (DateTime.Now - last).TotalDays : 100000, "days ago"),
        ["time"] = ("len", i => i.Duration?.TotalMinutes, "min"),
        ["size"] = ("size", i => i.Size / 1048576.0, "MB"),
        ["tiersince"] = ("tierdays", i => PlaylistView.TierDays(i, "tierdays"), "days"),
        ["opens"] = ("opens", i => U(i)?.Opens ?? 0, null),
        ["matches"] = ("matches", i => Matches(i), null),
        ["tagcount"] = ("tags", i => i.Tags.Count, null),
        ["created"] = ("created", i => i.IsOnline ? null : (DateTime.Now - i.Created).TotalDays, "days ago"),
        ["added"] = ("added", i => CentralDb.Current.AddedOf(i) is { } t ? (DateTime.Now - t).TotalDays : null, "days ago"),
        ["bitrate"] = ("mbps", i => Mbps(i), "Mbps"),
        ["resolution"] = ("res", i => Picture(i)?.Lines, "lines"),
        ["eloedge"] = ("edge", i => EloEdge(i), null),
        ["value"] = ("value", i => WatchPerGb(i), "h/GB"),
        ["trend"] = ("trend", i => TrendMinutes(i) ?? 0, "min"),
        ["pages"] = ("pages", i => i.IsVolume ? i.Pages : null, null),
        ["readpct"] = ("read", i => Reading.Percent(i), "%"),
    };

    static ColumnDef[] WithRules(ColumnDef[] cols) =>
        cols.Select(c => RuleOf.TryGetValue(c.Id, out var r) ? c with { Rule = r.Word, Number = r.Value, Unit = r.Unit } : c).ToArray();

    static readonly ColumnDef[] Fixed = WithRules(new ColumnDef[]
    {
        new("number", "#", "file", 52, true, i => i.Number, i => i.Number.ToString("00"), Template: "NumberCell"),
        new("tier", L.T("playlistcolumns.Rating", "Rating"), "rating", 64, true, i => -(i.Stars ?? Config.UnratedRank), i => i.RatingText, Template: "TierCell"),
        new("name", L.T("playlistcolumns.Name", "Name"), "file", 200, true, i => i.NameSortKey, i => i.Name, Bind: "Item.Name"),
        new("tags", L.T("playlistcolumns.Tags", "Tags"), "tags", 80, true, i => i.TagsText, i => i.TagsText, Bind: "Item.TagsText"),
        new("subs", L.T("playlistcolumns.Subs", "Subs"), "file", 64, false, i => SubtitleInfo.Text(i), i => SubtitleInfo.Text(i)),
        new("time", L.T("playlistcolumns.Time", "Time"), "file", 60, true, i => i.Duration ?? TimeSpan.Zero, i => i.DurationText, true, Bind: "Item.DurationText"),
        new("size", L.T("playlistcolumns.Size", "Size"), "file", 72, true, i => i.Size, i => i.SizeText, true, Bind: "Item.SizeText"),
        new("modified", L.T("playlistcolumns.Modified", "Modified"), "file", 100, true, i => i.Modified, i => Date(i.Modified), true),
        new("plays", L.T("playlistcolumns.Plays", "Plays"), "watching", 46, true, i => U(i)?.Plays ?? 0, i => (U(i)?.Plays ?? 0).ToString(), true),
        new("watched", L.T("playlistcolumns.Watched", "Watched"), "watching", 64, true, i => U(i)?.Seconds ?? 0, i => PlaylistView.Watched(U(i)?.Seconds ?? 0), true),
        new("marks", L.T("playlistcolumns.Marks", "Marks"), "watching", 48, true, i => CentralDb.Current.MomentsOf(i).Count,
            i => CentralDb.Current.MomentsOf(i).Count is var n && n > 0 ? n.ToString() : "", true),
        new("wins", "W", "arena", 34, true, i => U(i)?.Wins ?? 0, i => HasMatches(i) ? U(i)!.Wins.ToString() : "", true),
        new("losses", "L", "arena", 34, true, i => U(i)?.Losses ?? 0, i => HasMatches(i) ? U(i)!.Losses.ToString() : "", true),
        new("winrate", L.T("playlistcolumns.Win %", "Win %"), "arena", 52, true, i => PlaylistView.WinRate(i), i => PlaylistView.WinRate(i) is { } r ? $"{r:0}%" : "", true),
        new("elo", L.T("playlistcolumns.Elo", "Elo"), "arena", 46, true, i => U(i)?.Elo, i => U(i)?.Elo is { } e ? e.ToString("0") : "", true),
        new("skips", L.T("playlistcolumns.Skips", "Skips"), "watching", 44, true, i => U(i)?.Skips ?? 0, i => U(i) is { Skips: > 0 } u ? u.Skips.ToString() : "", true),
        new("finish", L.T("playlistcolumns.Finish %", "Finish %"), "watching", 60, true, i => U(i)?.FinishRate, i => U(i)?.FinishRate is { } f ? $"{f:0}%" : "", true),
        new("pages", L.T("playlistcolumns.Pages", "Pages"), "watching", 52, false, i => i.IsVolume ? i.Pages : null, i => i.IsVolume && i.Pages is { } p ? p.ToString() : "", true),
        new("readpct", L.T("playlistcolumns.Read %", "Read %"), "watching", 56, false, i => Reading.Percent(i), i => Reading.Percent(i) is { } r ? $"{r:0}%" : "", true,
            Tip: i => i.IsVolume ? L.F("list.readTip", "{0} of {1} pages read", Reading.PagesRead(i), i.Pages ?? 0) : ""),

        // Off by default (2026-12-16): from data the app already has, plus Date added and Resolution.
        new("added", L.T("playlistcolumns.Date added", "Date added"), "file", 96, false, i => CentralDb.Current.AddedOf(i), i => CentralDb.Current.AddedOf(i) is { } t ? Date(t) : "", true,
            Tip: i => CentralDb.Current.AddedOf(i) is { } t ? t.ToString("g") : ""),
        new("created", L.T("playlistcolumns.Created", "Created"), "file", 96, false, i => i.IsOnline ? null : i.Created, i => i.IsOnline ? "" : Date(i.Created), true,
            Tip: i => i.IsOnline ? "" : i.Created.ToString("g")),
        new("resolution", L.T("playlistcolumns.Resolution", "Resolution"), "file", 72, false, i => Picture(i)?.Lines, i => Picture(i) is { } p ? Lines(p) : "", true,
            Tip: i => Picture(i) is { } p ? $"{p.W} × {p.H}" + (p.Fps > 0 ? L.F("playlistcolumns., {} fps", ", {0:0.##} fps", p.Fps) : "") : ""),
        new("bitrate", L.T("playlistcolumns.Bitrate", "Bitrate"), "file", 72, false, i => Mbps(i), i => Mbps(i) is { } m ? (m < 1 ? L.F("playlistcolumns.{} Mbps", "{0:0.00} Mbps", m) : L.F("playlistcolumns.{} Mbps", "{0:0.0} Mbps", m)) : "", true),
        new("ext", L.T("playlistcolumns.Type", "Type"), "file", 52, false, i => Ext(i), i => Ext(i)),
        new("folder", L.T("playlistcolumns.Folder", "Folder"), "file", 140, false, i => Folder(i), i => Folder(i), Tip: i => Folder(i)),
        new("path", L.T("playlistcolumns.Path", "Path"), "file", 220, false, i => i.FullPath, i => i.FullPath, Tip: i => i.FullPath),
        new("tiersince", L.T("playlistcolumns.In tier since", "In tier since"), "rating", 90, false, i => LastChange(i)?.At, i => LastChange(i) is { } c ? Ago(c.At) : "", true,
            Tip: i => LastChange(i) is { } c ? c.At.ToLocalTime().ToString("g") : ""),
        new("tiermove", L.T("playlistcolumns.Last move", "Last move"), "rating", 80, false, i => LastMove(i)?.At,
            i => LastMove(i) is { } m ? (m.Up ? "↑ " : "↓ ") + Ago(m.At) : "", true,
            Tip: i => LastMove(i) is { } m ? m.At.ToLocalTime().ToString("g") : ""),
        new("lastplayed", L.T("playlistcolumns.Last played", "Last played"), "watching", 90, false, i => U(i)?.LastPlayed, i => U(i)?.LastPlayed is { } t ? Ago(t.ToUniversalTime()) : "", true,
            Tip: i => U(i)?.LastPlayed is { } t ? t.ToString("g") : ""),
        new("opens", L.T("playlistcolumns.Opens", "Opens"), "watching", 48, false, i => U(i)?.Opens ?? 0, i => U(i) is { Opens: > 0 } u ? u.Opens.ToString() : "", true),
        new("matches", L.T("playlistcolumns.Matches", "Matches"), "arena", 58, false, i => Matches(i), i => Matches(i) is var n && n > 0 ? n.ToString() : "", true),
        new("tagcount", L.T("playlistcolumns.Tag count", "Tag count"), "tags", 64, false, i => i.Tags.Count, i => i.Tags.Count > 0 ? i.Tags.Count.ToString() : "", true),
        new("channel", L.T("playlistcolumns.Channel", "Channel"), "online", 120, false, i => i.IsOnline ? i.Channel : null, i => i.Channel),

        // Computed (slice 14): hidden by default.
        new("eloedge", L.T("playlistcolumns.Elo vs tier", "Elo vs tier"), "arena", 74, false, i => EloEdge(i), i => EloEdge(i) is { } d ? d.ToString("+0;-0;0") : "", true,
            Tip: i => EloEdge(i) is { } d ? L.F("list.eloEdgeTip", "Elo {0:0}, its tier averages {1:0}. Above 0: better than its tier.",
                                                U(i)!.Rating, U(i)!.Rating - d) : ""),
        new("value", L.T("playlistcolumns.Watch / GB", "Watch / GB"), "watching", 76, false, i => WatchPerGb(i),
            i => WatchPerGb(i) is { } v ? (v < 10 ? v.ToString("0.00") : v.ToString("0")) : "", true,
            Tip: i => WatchPerGb(i) is { } v ? L.F("list.valueTip", "{0:0.##} hours watched per GB on disk", v) : ""),
        new("trend", L.T("playlistcolumns.Trend", "Trend"), "watching", 70, false, i => TrendMinutes(i), TrendText, true,
            Tip: i => TrendMinutes(i) is { } m ? L.F("list.trendTip", "Last 30 days: {0:0} min · the 30 days before: {1:0} min", m, PrevMinutes(i)) : ""),
    });

    // ---------------- computed columns (slice 14) ----------------
    // Tier averages and the 60-day watch sums are made once per list rebuild (ResetComputed), not per cell.

    static Dictionary<int, double>? _tierElo;
    static (Dictionary<string, double> Last, Dictionary<string, double> Prev)? _trend;

    /// <summary>Forget the cached tier averages and watch sums; the playlist calls this when it rebuilds.</summary>
    public static void ResetComputed() { _tierElo = null; _trend = null; }

    static Dictionary<int, double> TierElo() => _tierElo ??=
        (Library?.Items ?? Enumerable.Empty<MediaItem>()).Select(i => (Item: i, Elo: U(i)?.Elo)).Where(x => x.Elo != null)
            .GroupBy(x => x.Item.Stars ?? int.MinValue).ToDictionary(g => g.Key, g => g.Average(x => x.Elo!.Value));

    /// <summary>The file's Elo minus its tier's average Elo; needs 3+ matches.</summary>
    public static double? EloEdge(MediaItem i) =>
        Matches(i) >= 3 && U(i)?.Elo is { } e && TierElo().TryGetValue(i.Stars ?? int.MinValue, out var avg) ? e - avg : null;

    /// <summary>Hours watched per GB on disk (files only).</summary>
    public static double? WatchPerGb(MediaItem i) =>
        i.IsOnline || i.Size <= 0 ? null : (U(i)?.Seconds ?? 0) / 3600 / (i.Size / 1073741824.0);

    static (Dictionary<string, double> Last, Dictionary<string, double> Prev) Trend()
    {
        if (_trend is { } t) return t;
        var today = DateTime.Today;
        var last = CentralDb.Current.WatchedSince(today.AddDays(-29));
        var prev = CentralDb.Current.WatchedSince(today.AddDays(-59));
        foreach (var (id, s) in last) prev[id] = prev.GetValueOrDefault(id) - s;
        _trend = (last, prev);
        return _trend.Value;
    }

    /// <summary>Minutes watched in the last 30 days; null = not watched in the last 60.</summary>
    public static double? TrendMinutes(MediaItem i)
    {
        var (last, prev) = Trend();
        var id = CentralDb.StatsId(i);
        return last.TryGetValue(id, out var s) ? s / 60 : prev.ContainsKey(id) ? 0 : null;
    }

    static double PrevMinutes(MediaItem i) => Trend().Prev.GetValueOrDefault(CentralDb.StatsId(i)) / 60;

    static string TrendText(MediaItem i)
    {
        if (TrendMinutes(i) is not { } now) return "";
        double before = PrevMinutes(i);
        string arrow = Math.Abs(now - before) < 1 ? "–" : now > before ? "↑" : "↓";
        return $"{arrow} {now:0}m";
    }

    // ---------------- grouping by a column (slice 12) ----------------

    /// <summary>One group an item falls in: value (made into the stable id), label shown, order (ordinal; "" none sorts last).</summary>
    public readonly record struct GroupKey(string Value, string Label, string Order);

    static GroupKey[] One(string value, string label, string order) => new[] { new GroupKey(value, label, order) };

    static GroupKey[] Month(DateTime? local) => local is { } t
        ? One(t.ToString("yyyy-MM"), t.ToString("MMMM yyyy", CultureInfo.InvariantCulture), (999999 - (t.Year * 100 + t.Month)).ToString("D6"))
        : Array.Empty<GroupKey>();

    /// <summary>Columns the list can be grouped by, besides tier / folder / tags (the three tabs). Tag category
    /// columns group too (<see cref="Grouping"/>). Items with no value go to a "(none)" group.</summary>
    static readonly Dictionary<string, Func<MediaItem, GroupKey[]>> GroupBy = new()
    {
        ["resolution"] = i => Picture(i)?.Lines is not { } l ? Array.Empty<GroupKey>()
            : l >= 2000 ? One("4k", "4K", "1") : l >= 1400 ? One("1440", "1440p", "2") : l >= 1000 ? One("1080", "1080p", "3")
            : l >= 700 ? One("720", "720p", "4") : One("lower", L.T("group.lower", "Lower"), "5"),
        ["ext"] = i => Ext(i) is { Length: > 0 } e ? One(e, e.ToUpperInvariant(), e) : Array.Empty<GroupKey>(),
        ["channel"] = i => i.IsOnline && i.Channel.Length > 0 ? One(i.Channel, i.Channel, i.Channel.ToLowerInvariant()) : Array.Empty<GroupKey>(),
        ["added"] = i => Month(CentralDb.Current.AddedOf(i)),
        ["created"] = i => i.IsOnline ? Array.Empty<GroupKey>() : Month(i.Created),
        ["modified"] = i => Month(i.Modified),
        ["tiersince"] = i => Month(LastChange(i)?.At.ToLocalTime()),
        ["lastplayed"] = i => (U(i)?.LastPlayed is { } t ? (DateTime.Now - t).TotalDays : -1) switch
        {
            < 0 => One("never", L.T("group.never", "Never played"), "5"),
            < 7 => One("week", L.T("group.week", "This week"), "1"),
            < 30 => One("month", L.T("group.month", "This month"), "2"),
            < 91 => One("3months", L.T("group.3months", "Last 3 months"), "3"),
            _ => One("older", L.T("group.older", "Older"), "4"),
        },
    };

    /// <summary>How to group by this column id; null = not groupable this way (tier, folder, tags are the tabs).</summary>
    public static Func<MediaItem, GroupKey[]>? Grouping(string id)
    {
        if (GroupBy.TryGetValue(id, out var f)) return f;
        if (!id.StartsWith(CategoryPrefix, StringComparison.Ordinal) || Get(id) is not { } col) return null;
        string name = col.En;
        return i => i.Tags.Where(t => string.Equals(TagStyle.CategoryOf(t)?.Trim(), name, StringComparison.OrdinalIgnoreCase))
                          .Select(t => new GroupKey(t, t, t.ToLowerInvariant())).ToArray();
    }

    /// <summary>The tab view a column stands for ("tiers", "folders", "tags"), else the column id when it can group.</summary>
    public static string? GroupView(string id) => id switch
    {
        "tier" => "tiers", "folder" => "folders", "tags" => "tags",
        _ => Grouping(id) != null ? id : null,
    };

    // ---------------- values shared with the search words ----------------

    public static string Date(DateTime t) => t.ToString("MMM dd, yyyy", CultureInfo.InvariantCulture);

    /// <summary>"today", "3 d ago", then a date (<paramref name="utc"/> is a UTC time).</summary>
    static string Ago(DateTime utc)
    {
        var days = (DateTime.UtcNow - utc).TotalDays;
        return days < 1 ? L.T("list.today", "today") : days < 60 ? L.F("list.daysAgo", "{0} d ago", (int)days) : Date(utc.ToLocalTime());
    }

    public static CentralDb.Picture? Picture(MediaItem i) => CentralDb.Current.PictureOf(i) is { W: > 0, H: > 0 } p ? p : null;

    static string Lines(CentralDb.Picture p) => p.Lines >= 2160 && p.Lines < 2400 ? "4K" : $"{p.Lines}p";

    /// <summary>Average bitrate in Mbps: size ÷ play time (files only).</summary>
    public static double? Mbps(MediaItem i) =>
        i.IsOnline || i.Duration is not { TotalSeconds: > 1 } d ? null : i.Size * 8 / d.TotalSeconds / 1_000_000;

    public static string Ext(MediaItem i) => i.IsOnline ? "" : Path.GetExtension(i.FullPath).TrimStart('.').ToLowerInvariant();

    public static string Folder(MediaItem i) => Library?.RelativeFolder(i) ?? Path.GetDirectoryName(i.FullPath) ?? "";

    public static int Matches(MediaItem i) => U(i) is { } u ? u.Wins + u.Losses : 0;

    /// <summary>The change that gave the item its current tier.</summary>
    public static CentralDb.TierChange? LastChange(MediaItem i) => CentralDb.Current.TierHistoryOf(i).LastOrDefault();

    static int Rank(string? folder) => Config.StarsOf(folder) ?? int.MinValue;

    /// <summary>The last promotion or demotion (UTC time).</summary>
    public static (bool Up, DateTime At)? LastMove(MediaItem i) =>
        CentralDb.Current.TierHistoryOf(i).LastOrDefault(c => Rank(c.To) != Rank(c.From)) is { } c ? (Rank(c.To) > Rank(c.From), c.At) : null;

    // ---------------- tag category columns ----------------

    public const string CategoryPrefix = "cat:";

    static IReadOnlyList<ColumnDef> _all = Fixed;
    static Dictionary<string, ColumnDef> ById = Fixed.ToDictionary(c => c.Id);
    static string _categories = "";

    /// <summary>Every column: the fixed ones, then one per tag category in use. Call <see cref="SyncCategories"/> first
    /// where categories may have changed.</summary>
    public static IReadOnlyList<ColumnDef> All => _all;

    /// <summary>Category names in use (as first written), sorted.</summary>
    static List<string> Categories() =>
        Settings.Current.TagCategories.Values.Where(v => !string.IsNullOrWhiteSpace(v))
            .GroupBy(v => v.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => g.Key)
            .OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Rebuild the category columns when categories were added, removed or renamed. Returns whether they changed.</summary>
    public static bool SyncCategories()
    {
        var names = Categories();
        var sig = string.Join("\n", names);
        if (sig == _categories) return false;
        _categories = sig;
        _all = Fixed.Concat(names.Select(CategoryColumn)).ToList();
        ById = _all.ToDictionary(c => c.Id);
        return true;
    }

    static ColumnDef CategoryColumn(string name)
    {
        IEnumerable<string> In(MediaItem i) =>
            i.Tags.Where(t => string.Equals(TagStyle.CategoryOf(t)?.Trim(), name, StringComparison.OrdinalIgnoreCase));
        return new ColumnDef(CategoryPrefix + name.ToLowerInvariant(), name, "tags", 110, false,
            i => In(i).FirstOrDefault(), i => string.Join(", ", In(i)), Tip: i => string.Join(", ", In(i)));
    }

    public static ColumnDef? Get(string id) => ById.GetValueOrDefault(id);

    /// <summary>Chooser sections in order, with their titles.</summary>
    public static readonly (string Id, string En)[] Groups =
        { ("file", L.T("playlistcolumns.File", "File")), ("rating", L.T("playlistcolumns.Rating", "Rating")), ("watching", L.T("playlistcolumns.Watching", "Watching")), ("arena", L.T("playlistcolumns.Arena", "Arena")), ("tags", L.T("playlistcolumns.Tags", "Tags")), ("online", L.T("playlistcolumns.Online", "Online")) };

    /// <summary>Visible ids for a fresh install.</summary>
    public static List<string> DefaultOrder() => Fixed.Where(c => c.Default).Select(c => c.Id).ToList();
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
        SyncCategories();
        if (s.Columns.Count == 0)
        {
            // Subs (2026-12-15) stayed hidden until the user turned it on, which also saved its width.
            s.Columns = All.Where(c => c.Id == "name" || (c.Default || c.Id == "subs") && !(s.HiddenColumns.Any(h => IdOf(h) == c.Id)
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
