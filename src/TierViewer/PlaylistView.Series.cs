using System.Windows.Controls;
using System.Windows.Input;

namespace TierViewer;

/// <summary>
/// Comic series in the tiers view (image viewer slice 7): a series with two or more volumes shows as one line in the
/// tier of the series (its own, else the average of its rated volumes) and opens to show its volumes.
/// Playback and the tier groups follow that place, so what plays is what is shown. View › "Series as one line" turns it off.
/// </summary>
public partial class PlaylistView
{
    /// <summary>Series lines are shown (tiers view, setting on).</summary>
    bool SeriesMode => _view == "tiers" && Settings.Current.SeriesCollapse && _library != null;

    // The list tier and size of each top series, worked out once per grouping (the average reads every volume).
    readonly Dictionary<SeriesNode, (int? Stars, bool Many)> _seriesInfo = new();

    (int? Stars, bool Many) SeriesInfo(SeriesNode top)
    {
        if (!_seriesInfo.TryGetValue(top, out var info))
            _seriesInfo[top] = info = (top.ListStars, top.AllVolumes.Skip(1).Any());
        return info;
    }

    /// <summary>The series line a volume is folded under (null: shown as a row of its own).</summary>
    SeriesNode? CollapsedTop(MediaItem item) =>
        SeriesMode && item.Series?.Top is { } top && SeriesInfo(top).Many ? top : null;

    /// <summary>The tier group an item is listed (and played) in: a volume of a series line goes with its series.</summary>
    int? TierOf(MediaItem item) => CollapsedTop(item) is { } top ? SeriesInfo(top).Stars : item.Stars;

    static string OpenId(SeriesNode s) => "open:" + s.Id;

    /// <summary>The rows of one group's items: series lines (and their volumes when open) and plain rows.</summary>
    void AddItemRows(List<Row> rows, string groupId, List<MediaItem> shown)
    {
        var done = new HashSet<SeriesNode>();
        foreach (var item in shown)
        {
            if (CollapsedTop(item) is not { } top)
            {
                AddItemRow(rows, new Row { Item = item, GroupId = groupId, Dim = !InScope(item), PagesOpen = _pagesOpen.Contains(item) });
                continue;
            }
            if (!done.Add(top)) continue;
            var vols = shown.Where(i => CollapsedTop(i) == top).ToList();
            bool open = _folded.Contains(OpenId(top));
            var (avg, rated, total) = top.Average();
            var tags = _library!.OwnSeriesTags(top);
            string tier = top.Stars is { } own ? L.F("series.tipOwn", "Series tier {0}", Config.ByStars(own)?.Label)
                : avg is { } a ? L.F("series.tipAverage", "Average of the rated volumes: {0} ({1} of {2} rated)", Config.ByStars(a)?.Label, rated, total)
                : L.T("series.tipNone", "No volume rated yet");
            rows.Add(new Row
            {
                Series = top, GroupId = groupId, Label = top.Name, Folded = !open, Stars = SeriesInfo(top).Stars,
                Estimated = top.Stars == null && avg != null, Dim = vols.All(v => !InScope(v)),
                Count = L.F("series.count", "({0} volumes · {1} rated)", total, rated),
                Summary = (tags.Count > 0 ? "  " + string.Join(" ", tags.Select(t => "#" + t)) : "") + Summary(vols, " · "),
                Tip = tier + "\n" + L.T("series.tipKeys", "1-5: rate the series · t: tag the series · →/←: open/close · Enter: read"),
            });
            if (open)
                foreach (var v in vols) AddItemRow(rows, new Row { Item = v, GroupId = groupId, Dim = !InScope(v), InSeries = true, PagesOpen = _pagesOpen.Contains(v) });
        }
    }

    /// <summary>The series line selected in the focused list (rating and tag keys then act on the series).</summary>
    public SeriesNode? FocusedSeries =>
        List.IsKeyboardFocusWithin && List.SelectedItems.Count == 1 && List.SelectedItem is Row { Series: { } s } ? s : null;

    /// <summary>Where to start reading a series: its first volume not read to the end, else its first.</summary>
    static MediaItem? StartOf(SeriesNode s)
    {
        var all = s.AllVolumes.ToList();
        return all.FirstOrDefault(v => CentralDb.Current.UsageOf(v) is not { Finished: > 0 }) ?? all.FirstOrDefault();
    }

    void ToggleSeries(SeriesNode s, bool? open = null)
    {
        bool isOpen = _folded.Contains(OpenId(s));
        if (open == isOpen) return;
        if (isOpen) _folded.Remove(OpenId(s)); else _folded.Add(OpenId(s));
        Rebuild();
        if ((List.ItemsSource as List<Row>)?.FirstOrDefault(r => r.Series == s) is { } again) SelectAndFocus(again);
    }

    /// <summary>Mouse on a series line: the arrow opens/closes it, a double-click reads it. True when handled.</summary>
    bool SeriesMouseDown(Row row, MouseButtonEventArgs e)
    {
        if (row.Series is not { } s) return false;
        if (e.OriginalSource is System.Windows.Controls.TextBlock { Tag: "fold" }) { _press = null; ToggleSeries(s); return true; }
        if (e.ClickCount == 2) { if (StartOf(s) is { } v) PlayRequested?.Invoke(v); return true; }
        return false;
    }

    /// <summary>← / → on a series line opens / closes it; ← on a volume under it goes to the line. True when handled.</summary>
    bool SeriesKey(Row row, Key key)
    {
        var rows = (List<Row>)List.ItemsSource;
        if (row.Series is { } s)
        {
            if (key == Key.Right) ToggleSeries(s, open: true);
            else if (_folded.Contains(OpenId(s))) ToggleSeries(s, open: false);
            else if (rows.LastOrDefault(r => r.IsHeader && r.GroupId == row.GroupId && rows.IndexOf(r) < rows.IndexOf(row)) is { } header)
                SelectAndFocus(header);
            return true;
        }
        if (row.InSeries && key == Key.Left)
        {
            if (rows.LastOrDefault(r => r.IsSeries && rows.IndexOf(r) < rows.IndexOf(row)) is { } line) SelectAndFocus(line);
            return true;
        }
        return false;
    }

    /// <summary>Right-click menu of a series line.</summary>
    void BuildSeriesMenu(ContextMenu menu, SeriesNode s)
    {
        var lib = _library!;
        menu.Items.Add(Menus.Item(L.T("series.read", "Read (first volume not finished)"), () => { if (StartOf(s) is { } v) PlayRequested?.Invoke(v); }));
        menu.Items.Add(Menus.Item(_folded.Contains(OpenId(s)) ? L.T("series.close", "Close the series line") : L.T("series.open", "Show the volumes"),
            () => ToggleSeries(s)));
        menu.Items.Add(new Separator());
        var rate = new MenuItem { Header = L.T("series.rate", "Rate the series") };
        foreach (var t in Config.Tiers.OrderByDescending(t => t.Stars))
        {
            var tier = t;
            rate.Items.Add(Menus.Item($"{tier.Label}  {Config.StarsText(tier.Stars)}", () => lib.RateSeries(s, tier.Stars), s.Stars == tier.Stars));
        }
        if (s.Stars != null) rate.Items.Add(Menus.Item(L.T("series.clear", "Clear the series rating"), () => lib.RateSeries(s, null)));
        menu.Items.Add(rate);
        foreach (var part in s.SelfAndParts)
        {
            var p = part;
            var label = p == s ? L.T("series.addTag", "Add a tag to the series…") : L.F("series.addPartTag", "Add a tag to {0}…", p.Path);
            menu.Items.Add(Menus.Item(label, () => AskSeriesTag(p)));
        }
        var own = s.SelfAndParts.SelectMany(p => lib.OwnSeriesTags(p).Select(t => (p, t))).ToList();
        if (own.Count > 0)
        {
            var remove = new MenuItem { Header = L.T("series.removeTag", "Remove a series tag") };
            foreach (var (p, t) in own)
            {
                var (part, tag) = (p, t);
                remove.Items.Add(Menus.Item(part == s ? "#" + tag : $"#{tag}  ({part.Path})", () => lib.ToggleSeriesTag(part, tag)));
            }
            menu.Items.Add(remove);
        }
        menu.Items.Add(new Separator());
        if (ArtistSearch.Menu(lib.SeriesTags(s).Concat(s.AllVolumes.SelectMany(v => v.Tags))) is { } artist) menu.Items.Add(artist);
        menu.Items.Add(Menus.Item(L.T("series.explorer", "Open the series folder"), () =>
            System.Diagnostics.Process.Start("explorer.exe", "\"" + s.Dir + "\"")));
        menu.Items.Add(Menus.Item(L.T("series.history", "Series tier history"), () =>
            MessageBoxHistory(s)));
        menu.Items.Add(Menus.Item(L.T("unit.mergeSeries", "Read the series folder as one volume (sub-folders as chapters)"), () => UnitRequested?.Invoke(s.Dir, FolderUnits.Merged)));
    }

    /// <summary>t on a series line (or the menu): ask for tags for the series or a part.</summary>
    public void AskSeriesTag(SeriesNode s)
    {
        if (_library == null) return;
        var text = Dialogs.AskTag(System.Windows.Window.GetWindow(this), s.Path, _library.TagCounts(), _library.OwnSeriesTags(s));
        if (!string.IsNullOrWhiteSpace(text)) _library.AddSeriesTags(s, text);
    }

    void MessageBoxHistory(SeriesNode s)
    {
        var list = CentralDb.Current.TierHistory.GetValueOrDefault(s.Id) ?? new();
        string T(string? f) => f == null ? "–" : Config.Tiers.FirstOrDefault(t => t.Folder == f)?.Label ?? f;
        var text = list.Count == 0 ? L.T("series.noHistory", "No tier changes recorded for this series yet.")
            : string.Join("\n", list.Select(c => $"{c.At.ToLocalTime():yyyy-MM-dd HH:mm}   {T(c.From)} → {T(c.To)}"));
        System.Windows.MessageBox.Show(System.Windows.Window.GetWindow(this), text, s.Path);
    }
}

public partial class PlaylistView
{
    /// <summary>A folder's rating unit should change (folder, FolderUnits value or null = normal). MainWindow saves it and opens the list again.</summary>
    public event Action<string, string?>? UnitRequested;

    /// <summary>Right-click entries that change how a volume's folder is rated (image viewer slice 11).</summary>
    void AddUnitItems(System.Windows.Controls.ContextMenu menu, MediaItem item)
    {
        if (_library == null) return;
        var parent = System.IO.Path.GetDirectoryName(item.FullPath);
        bool parentInside = parent != null && !string.Equals(parent.TrimEnd('\\'), _library.Root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            && parent.StartsWith(_library.Root, StringComparison.OrdinalIgnoreCase);
        if (item.IsPicture)
        {
            if (parent != null)
                menu.Items.Add(Menus.Item(L.T("unit.pictureBack", "Read this folder as one volume again"), () => UnitRequested?.Invoke(parent, null)));
            return;
        }
        if (item.IsFolder && FolderUnits.Of(item.FullPath) == FolderUnits.Merged)
        {
            menu.Items.Add(Menus.Item(L.T("unit.split", "Split into its sub-folders again"), () => UnitRequested?.Invoke(item.FullPath, null)));
            return;
        }
        if (item.IsFolder)
        {
            menu.Items.Add(Menus.Item(L.T("unit.images", "Rate this folder's pictures one by one"), () => UnitRequested?.Invoke(item.FullPath, FolderUnits.Images)));
            if (System.IO.Directory.EnumerateDirectories(item.FullPath).Any())
                menu.Items.Add(Menus.Item(L.T("unit.mergeSelf", "Join with its sub-folders into one volume"), () => UnitRequested?.Invoke(item.FullPath, FolderUnits.Merged)));
        }
        if (parentInside)
            menu.Items.Add(Menus.Item(L.F("unit.mergeParent", "Read \"{0}\" as one volume (sub-folders as chapters)", System.IO.Path.GetFileName(parent)),
                () => UnitRequested?.Invoke(parent!, FolderUnits.Merged)));
    }
}
