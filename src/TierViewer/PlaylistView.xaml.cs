using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>One line of the list: a group header or an item.</summary>
public sealed class Row : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    /// <summary>Re-read every bound value (ratings, tags, play counts) without rebuilding the list.</summary>
    public void Refresh() => PropertyChanged?.Invoke(this, new(string.Empty));

    public MediaItem? Item { get; init; }
    public string? GroupId { get; init; }
    public string Label { get; init; } = "";
    public string Count { get; init; } = "";
    /// <summary>Totals after the count on a group header: " · 31 h · 212 GB · Elo 1584 · finish 71 %".</summary>
    public string Summary { get; init; } = "";
    public bool Folded { get; init; }
    public bool Scoped { get; init; }
    public bool Dim { get; init; }
    /// <summary>Tier headers show a colored letter badge; Stars null = unrated.</summary>
    public bool IsTier { get; init; }
    public int? Stars { get; init; }
    public string Badge => Stars is { } s ? Config.ByStars(s)?.Label ?? "" : "?";
    public string Arrow => Folded ? "\uE76C" : "\uE70D"; // chevron right / down
    public bool IsHeader => GroupId != null && Item == null && Series == null && Page == null;
    /// <summary>A comic series line (tiers view); its volumes follow it while it is open.</summary>
    public SeriesNode? Series { get; init; }
    public bool IsSeries => Series != null;
    /// <summary>Series line: the tier shown is the average of its rated volumes (dashed badge).</summary>
    public bool Estimated { get; init; }
    /// <summary>A volume shown under its open series line.</summary>
    public bool InSeries { get; init; }
    public string? Tip { get; init; }

    /// <summary>A picture of an opened folder volume (<see cref="Volume"/>), listed under it (PlaylistView.Pages.cs).</summary>
    public PageFile? Page { get; init; }
    public MediaItem? Volume { get; init; }
    public bool IsPage => Page != null;
    /// <summary>A folder volume: its row has an arrow that lists its pictures.</summary>
    public bool CanOpen => Item is { IsFolder: true };
    public bool PagesOpen { get; init; }
    public string PagesArrow => PagesOpen ? "\uE70D" : "\uE76C"; // chevron down / right
    bool _isShown;
    /// <summary>Picture row: the picture in the reader now.</summary>
    public bool IsShown
    {
        get => _isShown;
        set { if (_isShown != value) { _isShown = value; PropertyChanged?.Invoke(this, new(nameof(IsShown))); } }
    }

    /// <summary>Cell text of a registry column (PlaylistColumns); bound as <c>[id]</c>.</summary>
    [System.Runtime.CompilerServices.IndexerName("Cell")]
    public string this[string id] =>
        Page != null ? Page.Cell(id)
        : Item == null ? ""
        : id.StartsWith("tip:", StringComparison.Ordinal) ? PlaylistColumns.Get(id[4..])?.Tip?.Invoke(Item) ?? ""
        : PlaylistColumns.Get(id) is { } c ? c.Text(Item) : "";
}

public sealed class RowStyleSelector : StyleSelector
{
    public Style? ItemStyle { get; set; }
    public Style? HeaderStyle { get; set; }
    public Style? SeriesStyle { get; set; }
    public override Style? SelectStyle(object item, DependencyObject container) =>
        item is Row { IsHeader: true } ? HeaderStyle : item is Row { IsSeries: true } ? SeriesStyle : ItemStyle;
}

/// <summary>
/// The playlist: items grouped by tier, folder or tag. Playback follows the order shown here.
/// Groups can be chosen as the only ones to play ("scope") or hidden.
/// </summary>
public partial class PlaylistView : UserControl
{
    sealed record Group(string Id, string Label, List<MediaItem> Items, bool IsTier = false, int? Stars = null);

    Library? _library;
    string _view = "tiers";
    string _sortKey = "number";
    bool _sortDescending;
    string[] _filter = Array.Empty<string>();
    readonly HashSet<string> _folded = new();

    /// <summary>Group id -> label of the groups chosen to play. Empty = play everything.</summary>
    public Dictionary<string, string> Scope { get; } = new();
    /// <summary>Group id -> label of hidden groups.</summary>
    public Dictionary<string, string> Hidden { get; } = new();

    public event Action<MediaItem>? PlayRequested;
    public event Action? DetachToggleRequested;
    /// <summary>Scope or hidden groups changed.</summary>
    public event Action? SelectionRulesChanged;
    /// <summary>A command on an item from its menu: "rate:5", "rate:clear", "tag:&lt;name&gt;", "addtag".</summary>
    public event Action<IReadOnlyList<MediaItem>, string>? ItemCommand;
    /// <summary>The window adds its open items (files, folder, address, recent) to an empty-area menu.</summary>
    public event Action<ItemCollection>? OpenMenuRequested;

    /// <summary>"(3 videos)", "(1 comic)" or, for a group holding both kinds, "(5 items)".</summary>
    static string CountLabel(IReadOnlyCollection<MediaItem> items)
    {
        int n = items.Count, comics = items.Count(i => i.Kind == MediaKind.Volume);
        if (comics == 0) return n == 1 ? L.T("list.count1", "(1 video)") : L.F("list.countN", "({0} videos)", n);
        if (comics == n) return n == 1 ? L.T("list.comic1", "(1 comic)") : L.F("list.comicN", "({0} comics)", n);
        return L.F("list.itemN", "({0} items)", n);
    }

    public PlaylistView()
    {
        InitializeComponent();
        BuildColumns();
        SetupCoverTips();
        MoreTab.Content = L.T("list.tabMore", "More") + " ▾";
        ColumnMenu.Opened += (_, _) => { ColumnMenu.Items.Clear(); AddColumnItems(ColumnMenu.Items, (ColumnMenu.PlacementTarget as GridViewColumnHeader)?.Column, ColumnMenu.PlacementTarget); };
    }

    public bool IsDetached
    {
        set
        {
            DetachButton.Content = value ? "\uE944" : "\uE8A7"; // dock / open in new window
            DetachButton.ToolTip = value ? L.T("playlistview.xaml.Attach the playlist to the main window", "Attach the playlist to the main window") : L.T("playlistview.xaml.Show the playlist in its own window", "Show the playlist in its own window");
        }
    }

    public Library? Library
    {
        get => _library;
        set
        {
            if (_library != null) Settings.Current.Playlist.Folded = _folded.ToList(); // carry folds to the next library
            _library = value;
            PlaylistColumns.Library = value;
            Scope.Clear();
            Hidden.Clear();
            _folded.Clear();
            ForgetPages();
            foreach (var id in Settings.Current.Playlist.Folded) _folded.Add(id);
            Rebuild();
        }
    }

    public void CycleView()
    {
        // v cycles the three tabs only; from a "More" grouping it goes back to Tiers.
        var tabs = Tabs.Children.OfType<RadioButton>().Where(t => t != MoreTab).ToList();
        int i = tabs.FindIndex(t => t.IsChecked == true);
        tabs[(i + 1) % tabs.Count].IsChecked = true;
    }

    /// <summary>/ : jump to the search box.</summary>
    public void FocusSearch()
    {
        Window.GetWindow(this)?.Activate();
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    // ---------------- groups ----------------

    /// <summary>The library's items in this list: online videos only when added to the list (the rest stay in the Streaming Center).</summary>
    public IEnumerable<MediaItem> Shown => (_library?.Items ?? new List<MediaItem>()).Where(i => i.Online is not { Listed: false });

    IEnumerable<MediaItem> SortedItems()
    {
        var items = Shown;
        if (PlaylistColumns.Get(_sortKey) is not { } col || _sortKey == "number")
            return _sortDescending ? items.OrderByDescending(i => i.Number) : items.OrderBy(i => i.Number);
        // Files without a value (no matches, no Elo…) go last in both directions; ties keep list order.
        var keyed = items.Select(i => (Item: i, Key: col.Sort(i))).ToList();
        var has = keyed.Where(x => x.Key != null);
        var sorted = _sortDescending ? has.OrderByDescending(x => x.Key, Comparer<IComparable?>.Default)
                                     : has.OrderBy(x => x.Key, Comparer<IComparable?>.Default);
        return sorted.ThenBy(x => x.Item.Number).Concat(keyed.Where(x => x.Key == null).OrderBy(x => x.Item.Number))
                     .Select(x => x.Item);
    }

    public static double? WinRate(MediaItem item) =>
        CentralDb.Current.UsageOf(item) is { } u && u.Wins + u.Losses > 0 ? 100.0 * u.Wins / (u.Wins + u.Losses) : null;

    public static string Watched(double seconds)
    {
        if (seconds < 1) return "";
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}m" : $"{t.Seconds}s";
    }

    // Groups are kept until the current burst of work ends (or the next Rebuild), so n/p, group jumps and
    // the rebuild that follows a rating sort the library once instead of several times.
    List<Group>? _groupCache;

    List<Group> BuildGroups()
    {
        if (_groupCache != null) return _groupCache;
        _groupCache = MakeGroups();
        Dispatcher.BeginInvoke(() => _groupCache = null, System.Windows.Threading.DispatcherPriority.Background);
        return _groupCache;
    }

    List<Group> MakeGroups()
    {
        PlaylistColumns.ResetComputed();
        _seriesInfo.Clear();
        var items = SortedItems().ToList();
        var groups = new List<Group>();
        if (_library == null) return groups;

        switch (_view)
        {
            case "folders":
                foreach (var g in items.GroupBy(_library.RelativeFolder, StringComparer.OrdinalIgnoreCase)
                             .OrderBy(g => MediaItem.NaturalKey(g.Key), StringComparer.Ordinal))
                    groups.Add(new Group(FolderId(g.Key), g.Key == "" ? L.T("playlistview.xaml.(library folder)", "(library folder)") : g.Key, g.ToList()));
                break;

            case "tags":
                var byTag = new SortedDictionary<string, Group>(StringComparer.Ordinal);
                var untagged = new List<MediaItem>();
                foreach (var item in items)
                {
                    if (item.Tags.Count == 0) { untagged.Add(item); continue; }
                    foreach (var t in item.Tags)
                    {
                        var id = TagId(t);
                        if (!byTag.TryGetValue(id, out var g)) byTag[id] = g = new Group(id, "#" + t, new());
                        g.Items.Add(item);
                    }
                }
                groups.AddRange(byTag.Values);
                if (untagged.Count > 0) groups.Add(new Group("tag:", "(untagged)", untagged));
                break;

            default:
                if (Generic is { } by) { groups.AddRange(GenericGroups(items, by)); break; }
                foreach (var tier in Config.Tiers)
                {
                    var list = items.Where(i => TierOf(i) == tier.Stars).ToList();
                    if (list.Count > 0)
                        groups.Add(new Group(TierGroupId(tier.Stars), TierGroupLabel(tier.Stars), list, true, tier.Stars));
                }
                var unrated = items.Where(i => TierOf(i) == null).ToList();
                if (unrated.Count > 0) groups.Add(new Group(TierGroupId(null), TierGroupLabel(null), unrated, true));
                break;
        }
        return groups;
    }

    /// <summary>The "More" grouping (a column such as resolution or a tag category); null in the three tab views.</summary>
    Func<MediaItem, PlaylistColumns.GroupKey[]>? Generic =>
        _view is "tiers" or "folders" or "tags" ? null : PlaylistColumns.Grouping(_view);

    /// <summary>Group ids of the "More" grouping: <c>&lt;column id&gt;:&lt;value&gt;</c>; "" value = no value.</summary>
    IEnumerable<string> GenericIds(MediaItem item, Func<MediaItem, PlaylistColumns.GroupKey[]> by) =>
        by(item) is { Length: > 0 } keys ? keys.Select(k => _view + ":" + TagDb.AsciiLower(k.Value)).Distinct() : new[] { _view + ":" };

    List<Group> GenericGroups(List<MediaItem> items, Func<MediaItem, PlaylistColumns.GroupKey[]> by)
    {
        var map = new Dictionary<string, (Group G, string Order)>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var keys = by(item);
            if (keys.Length == 0)
                keys = new[] { new PlaylistColumns.GroupKey("", L.T("list.groupNone", "(none)"), "\uffff") };
            foreach (var k in keys)
            {
                var id = _view + ":" + TagDb.AsciiLower(k.Value);
                if (!map.TryGetValue(id, out var g)) map[id] = g = (new Group(id, k.Label, new()), k.Order);
                if (g.G.Items.Count == 0 || g.G.Items[^1] != item) g.G.Items.Add(item);
            }
        }
        return map.Values.OrderBy(x => x.Order, StringComparer.Ordinal).ThenBy(x => x.G.Label, StringComparer.CurrentCultureIgnoreCase)
                  .Select(x => x.G).ToList();
    }

    /// <summary>Group id and label of a tier group (null = unrated), e.g. ("tier:5", "S-Tier").</summary>
    public static string TierGroupId(int? stars) => stars is { } s ? $"tier:{s}" : "tier:?";
    public static string TierGroupLabel(int? stars) =>
        stars is { } s ? L.F("playlistview.xaml.{}-Tier", "{0}-Tier", Config.ByStars(s)?.Label) : L.T("playlistview.xaml.Unrated", "Unrated");

    static string TagId(string tag) => "tag:" + TagDb.AsciiLower(tag);
    static string FolderId(string rel) => "dir:" + TagDb.AsciiLower(rel);

    /// <summary>Every group (in any view) an item belongs to.</summary>
    IEnumerable<string> GroupIdsOf(MediaItem item)
    {
        yield return TierGroupId(TierOf(item));
        if (_library != null) yield return FolderId(_library.RelativeFolder(item));
        if (item.Tags.Count == 0) yield return "tag:";
        foreach (var t in item.Tags) yield return TagId(t);
        if (Generic is { } by) foreach (var id in GenericIds(item, by)) yield return id;
    }

    bool IsHidden(MediaItem item)
    {
        if (Hidden.Count == 0) return false;
        if (Hidden.ContainsKey(TierGroupId(TierOf(item)))) return true;
        if (_library != null && Hidden.ContainsKey(FolderId(_library.RelativeFolder(item)))) return true;
        if (Generic is { } by && GenericIds(item, by).All(Hidden.ContainsKey)) return true;
        if (item.Tags.Count == 0) return Hidden.ContainsKey("tag:");
        return item.Tags.All(t => Hidden.ContainsKey(TagId(t)));
    }

    /// <summary>Whether n/p, random and end-of-video may land on this item.</summary>
    public bool InScope(MediaItem item) =>
        Matches(item) && !IsHidden(item) && (Scope.Count == 0 || GroupIdsOf(item).Any(Scope.ContainsKey)
            || (_only != null && Scope.ContainsKey(OnlyId) && _only.Contains(item)));

    const string OnlyId = "only:list";
    HashSet<MediaItem>? _only;

    /// <summary>Play only these items (a Streaming Center list), shown as one playing group called <paramref name="label"/>.</summary>
    public void PlayOnly(IEnumerable<MediaItem> items, string label)
    {
        _only = items.ToHashSet();
        Scope.Clear();
        Scope[OnlyId] = label;
        ScopeChanged();
    }

    public string ScopeLabel => string.Join(" + ", Scope.Values);

    /// <summary>The group the item sits in, in the current view (tier, folder or tag).</summary>
    public (string Label, HashSet<MediaItem> Items)? GroupOf(MediaItem item) =>
        BuildGroups().FirstOrDefault(g => g.Items.Contains(item)) is { } g ? (g.Label, g.Items.ToHashSet()) : null;

    /// <summary>All items in the order shown (folded and hidden groups included), each once.</summary>
    public List<MediaItem> PlayOrder()
    {
        var seen = new HashSet<MediaItem>();
        var order = new List<MediaItem>();
        foreach (var g in BuildGroups())
            foreach (var item in g.Items)
                if (seen.Add(item)) order.Add(item);
        return order;
    }

    // ---------------- rows ----------------

    public void Rebuild()
    {
        SyncCategoryColumns();
        RebuildRows();
    }

    void RebuildRows()
    {
        var selected = List.SelectedItem as Row;
        var picked = List.SelectedItems.Cast<Row>().ToList();
        bool hadFocus = List.IsKeyboardFocusWithin;
        bool allPicked = picked.Count > 1 && picked.Count == List.Items.Count;
        _groupCache = null;
        var rows = new List<Row>();
        foreach (var g in BuildGroups())
        {
            if (Hidden.ContainsKey(g.Id)) continue;
            var shown = g.Items.Where(Matches).ToList();
            if (shown.Count == 0) continue; // the search leaves nothing in this group
            bool folded = _folded.Contains(g.Id);
            rows.Add(new Row { GroupId = g.Id, Label = g.Label, Count = CountLabel(shown),
                               Summary = Summary(shown, " · "),
                               Folded = folded, Scoped = Scope.ContainsKey(g.Id), IsTier = g.IsTier, Stars = g.Stars });
            if (folded) continue;
            AddItemRows(rows, g.Id, shown);
        }
        if (List.ItemsSource is List<Row> old && SameLayout(old, rows))
        {
            // Nothing moved: refresh the rows in place, which keeps selection, scroll and row containers.
            foreach (var r in old) r.Refresh();
        }
        else
        {
            List.ItemsSource = rows;
            if (allPicked) List.SelectAll();
            else if (picked.Count > 1) Reselect(rows, picked);
            else if (selected != null && rows.FirstOrDefault(r => Same(r, selected)) is { } again) List.SelectedItem = again;
            // New rows mean new row containers: the focused one is gone, so keys would no longer reach the list.
            if (hadFocus) Dispatcher.BeginInvoke(KeepListFocus, System.Windows.Threading.DispatcherPriority.Loaded);
        }

        int count = Shown.Count();
        int matching = _filter.Length == 0 ? count : Shown.Count(Matches);
        _countText = count == 0 ? "" : _filter.Length == 0 ? L.F("list.count", "{0} items", count) : L.F("list.matching", "{0} of {1}", matching, count);
        UpdateHeaderText();
        HeaderText.ToolTip = Summary(Shown.Where(Matches).ToList(), "") is { Length: > 0 } total
            ? L.F("list.totalsTip", "Shown: {0}", total) : null;
        HiddenButton.Content = L.F("playlistview.xaml.Hidden ({})", "Hidden ({0})", Hidden.Count);
        HiddenButton.Visibility = Hidden.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BuildTierChips();
        MarkSort();
    }

    /// <summary>One chip per tier (S first): dot, label and count; lit while that tier is in the playing scope.</summary>
    void BuildTierChips()
    {
        TierChips.Children.Clear();
        if (_library == null || _library.Items.Count == 0) { TierChips.Visibility = Visibility.Collapsed; return; }
        TierChips.Visibility = Visibility.Visible;
        var muted = (Brush)FindResource("MutedBrush");
        foreach (var tier in Config.Tiers.OrderByDescending(t => t.Stars))
        {
            int stars = tier.Stars;
            string id = TierGroupId(stars), label = TierGroupLabel(stars);
            var color = Theme.TierBrush(stars);
            bool on = Scope.ContainsKey(id);
            int n = Shown.Count(i => i.Stars == stars);
            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
            text.Inlines.Add(new System.Windows.Documents.Run("● ") { Foreground = color, FontSize = 10 });
            text.Inlines.Add(new System.Windows.Documents.Run(tier.Label) { Foreground = color, FontWeight = FontWeights.SemiBold });
            text.Inlines.Add(new System.Windows.Documents.Run(" " + n) { Foreground = muted, FontSize = 12 });
            var tint = new Border { CornerRadius = new CornerRadius(5), Background = color, Opacity = on ? 0.22 : 0 };
            var chip = new Border
            {
                CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 0),
                BorderBrush = on ? color : (Brush)FindResource("BorderBrush"), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                ToolTip = on ? L.F("playlistview.xaml.Playing {}. Click: play everything. Ctrl+click:", "Playing {0}. Click: play everything. Ctrl+click: remove it.", label)
                             : L.F("playlistview.xaml.Click: play only {}. Ctrl+click: add it to the p", "Click: play only {0}. Ctrl+click: add it to the playing groups.", label),
                Child = new Grid { Children = { tint, new Border { Padding = new Thickness(9, 3, 10, 4), Child = text } } },
            };
            chip.MouseEnter += (_, _) => { if (!on) tint.Opacity = 0.1; };
            chip.MouseLeave += (_, _) => { if (!on) tint.Opacity = 0; };
            chip.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) ToggleScope(id, label);
                else ScopeOnly(id, label);
            };
            TierChips.Children.Add(chip);
        }
    }

    public void ShowCurrent(MediaItem item)
    {
        if (_library != null) foreach (var i in _library.Items) i.IsPlaying = ReferenceEquals(i, item);
        if (List.SelectedItems.Count > 1) return; // keep a multi-selection the user is working on
        var rows = List.ItemsSource as List<Row>;
        // A folder volume with its pictures listed: the one being shown.
        var row = rows?.FirstOrDefault(r => r.IsShown && r.Volume == item) ?? rows?.FirstOrDefault(r => r.Item == item);
        if (row == null) return;
        List.SelectedItem = row;
        List.ScrollIntoView(row);
    }

    MediaItem? SelectedItem => (List.SelectedItem as Row)?.Item;

    /// <summary>The selected item, but only while the list has the keyboard focus.</summary>
    public MediaItem? FocusedItem => List.IsKeyboardFocusWithin ? SelectedItem : null;

    /// <summary>The selected files (not group headers), in list order.</summary>
    public List<MediaItem> SelectedFiles()
    {
        var picked = List.SelectedItems.Cast<Row>().Where(r => r.Item != null).ToHashSet();
        return ((List.ItemsSource as List<Row>) ?? new()).Where(picked.Contains).Select(r => r.Item!).Distinct().ToList();
    }

    /// <summary>Two or more selected files while the list has the keyboard focus (else empty).</summary>
    public List<MediaItem> FocusedFiles() =>
        List.IsKeyboardFocusWithin && SelectedFiles() is { Count: > 1 } files ? files : new();

    /// <summary>
    /// While the focused list's selection holds a group header or a comic series line: every file those rows stand
    /// for (shown by the filter), plus any files selected beside them, in list order. Null when no such row is
    /// selected, so Del / Shift+Del then act on the files as before.
    /// </summary>
    public List<MediaItem>? FocusedGroupFiles()
    {
        if (!List.IsKeyboardFocusWithin) return null;
        var rows = List.SelectedItems.Cast<Row>().ToList();
        if (!rows.Any(r => r.IsHeader || r.IsSeries)) return null;
        var want = new HashSet<MediaItem>();
        var groups = BuildGroups();
        foreach (var r in rows)
        {
            if (r.Item != null) want.Add(r.Item);
            else if (r.Series is { } s) want.UnionWith(s.AllVolumes.Where(Matches));
            else if (r.IsHeader && groups.FirstOrDefault(g => g.Id == r.GroupId) is { } g) want.UnionWith(g.Items.Where(Matches));
        }
        // List order: the play order covers folded groups too; anything left (out of scope) goes last.
        var order = PlayOrder();
        return order.Where(want.Contains).Concat(want.Except(order)).Distinct().ToList();
    }

    static bool Same(Row a, Row b) => a.Page != null || b.Page != null ? a.Page?.Path == b.Page?.Path && a.GroupId == b.GroupId : a.Item != null ? a.Item == b.Item : b.Item == null && a.GroupId == b.GroupId && a.Series == b.Series;

    static bool SameLayout(List<Row> a, List<Row> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            Row x = a[i], y = b[i];
            if (x.Item != y.Item || x.Page != y.Page || x.PagesOpen != y.PagesOpen || x.GroupId != y.GroupId || x.Label != y.Label || x.Count != y.Count || x.Summary != y.Summary || x.Folded != y.Folded
                || x.Scoped != y.Scoped || x.Dim != y.Dim || x.IsTier != y.IsTier || x.Stars != y.Stars
                || x.Series != y.Series || x.Estimated != y.Estimated || x.InSeries != y.InSeries || x.Tip != y.Tip) return false;
        }
        return true;
    }

    /// <summary>Select the new rows that match the rows selected before a rebuild.</summary>
    void Reselect(List<Row> rows, List<Row> picked)
    {
        var items = picked.Where(r => r.Item != null).Select(r => r.Item!).ToHashSet();
        var groups = picked.Where(r => r.IsHeader).Select(r => r.GroupId!).ToHashSet();
        var pages = picked.Where(r => r.Page != null).Select(r => (r.GroupId, r.Page!.Path)).ToHashSet();
        foreach (var r in rows)
            if (r.Page != null ? pages.Contains((r.GroupId, r.Page.Path)) : r.Item != null ? items.Contains(r.Item) : r.IsHeader && groups.Contains(r.GroupId!))
                List.SelectedItems.Add(r);
    }

    /// <summary>Ctrl+A: select every row and put the keyboard focus in the list.</summary>
    public void SelectAll()
    {
        if (List.Items.Count == 0) return;
        if (!List.IsKeyboardFocusWithin)
        {
            // Focus first: a row taking the focus can reset the selection to itself.
            List.UpdateLayout();
            var row = List.SelectedItem ?? List.Items[0];
            if (List.ItemContainerGenerator.ContainerFromItem(row) is ListViewItem item) item.Focus(); else List.Focus();
        }
        List.SelectAll();
    }

    // ---------------- scope and hidden groups ----------------

    void SetScopeOnly(Row header) => ScopeOnly(header.GroupId!, header.Label);
    void ToggleScope(Row header) => ToggleScope(header.GroupId!, header.Label);

    /// <summary>Play only this group; if it already is the only one, play everything again.</summary>
    public void ScopeOnly(string id, string label)
    {
        bool alone = Scope.Count == 1 && Scope.ContainsKey(id);
        Scope.Clear();
        if (!alone) Scope[id] = label;
        ScopeChanged();
        PlayIntoScope();
    }

    /// <summary>Add the group to the playing groups, or take it out.</summary>
    public void ToggleScope(string id, string label)
    {
        if (!Scope.Remove(id)) Scope[id] = label;
        ScopeChanged();
        PlayIntoScope();
    }

    /// <summary>If what's playing is outside the chosen groups, start their first item.</summary>
    void PlayIntoScope()
    {
        if (Scope.Count == 0 || _library == null) return;
        var playing = _library.Items.FirstOrDefault(i => i.IsPlaying);
        if (playing != null && InScope(playing)) return;
        if (PlayOrder().FirstOrDefault(InScope) is { } first) PlayRequested?.Invoke(first);
    }

    public void ClearScope()
    {
        Scope.Clear();
        ScopeChanged();
    }

    void Hide(Row header)
    {
        Hidden[header.GroupId!] = header.Label;
        Scope.Remove(header.GroupId!);
        ScopeChanged();
    }

    void ScopeChanged()
    {
        if (!Scope.ContainsKey(OnlyId)) _only = null;
        Rebuild();
        SelectionRulesChanged?.Invoke();
    }

    void HiddenButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = HiddenButton };
        menu.Items.Add(MenuItem(L.T("playlistview.xaml.Show all", "Show all"), () => { Hidden.Clear(); ScopeChanged(); }));
        menu.Items.Add(new Separator());
        foreach (var (id, label) in Hidden.ToList())
            menu.Items.Add(MenuItem(L.T("playlistview.xaml.Show", "Show ") + label, () => { Hidden.Remove(id); ScopeChanged(); }));
        menu.IsOpen = true;
    }

    // ---------------- mouse and keys ----------------

    void List_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1) BeginPress(e); // may become a selection box (PlaylistView.Selection.cs)
        if (RowAt(e.OriginalSource) is { IsSeries: true } line) { if (SeriesMouseDown(line, e)) e.Handled = true; return; }
        if (PagesMouseDown(e)) { e.Handled = true; return; }
        if (RowAt(e.OriginalSource) is not { IsHeader: true } header) return;

        if (e.OriginalSource is TextBlock { Tag: "fold" })
        {
            _press = null;
            if (!_folded.Remove(header.GroupId!)) _folded.Add(header.GroupId!);
            Rebuild();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            _press = null;
            ToggleScope(header);
            e.Handled = true;
        }
        else if (e.ClickCount == 2)
        {
            SetScopeOnly(header);
            e.Handled = true;
        }
    }

    static ScrollViewer? FindScroller(DependencyObject d)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            if (child is ScrollViewer sv) return sv;
            if (FindScroller(child) is { } found) return found;
        }
        return null;
    }

    void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is TextBlock { Tag: "fold" }) return;
        var row = RowAt(e.OriginalSource);
        if (row is { Page: { } page, Volume: { } volume }) PageRequested?.Invoke(volume, page.Path);
        else if (row is { Item: { } item }) PlayRequested?.Invoke(item);
    }

    /// <summary>
    /// The row under a mouse event's source. The source can be a text Run inside a header
    /// (not a FrameworkElement, so it has no DataContext); walk up to the list item instead.
    /// </summary>
    Row? RowAt(object? source)
    {
        for (var d = source as DependencyObject; d != null && d != List;
             d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                 ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ListViewItem { Content: Row row }) return row;
        return null;
    }

    /// <summary>
    /// Like a tree view: → unfolds the selected group, ← folds it (on a file, ← jumps to its group).
    /// The keys stay in the list, so they don't seek the video.
    /// </summary>
    void List_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right) || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        if (List.SelectedItems.Count > 1) { FoldSelected(fold: e.Key == Key.Left); return; }
        if (List.SelectedItem is not Row row || row.GroupId == null) return;
        if (PagesKey(row, e.Key) || SeriesKey(row, e.Key)) return;
        var rows = (List<Row>)List.ItemsSource;
        var header = row.IsHeader ? row : rows.LastOrDefault(r => r.IsHeader && r.GroupId == row.GroupId
                                                                  && rows.IndexOf(r) < rows.IndexOf(row));
        if (header == null) return;

        bool folded = _folded.Contains(header.GroupId!);
        if (e.Key == Key.Left && !row.IsHeader) { SelectAndFocus(header); return; } // file → its group
        if (e.Key == Key.Right && !row.IsHeader) return;
        if (e.Key == Key.Left == folded) return; // already folded / unfolded
        if (folded) _folded.Remove(header.GroupId!); else _folded.Add(header.GroupId!);
        Rebuild();
        if ((List.ItemsSource as List<Row>)?.FirstOrDefault(r => r.IsHeader && r.GroupId == header.GroupId) is { } again)
            SelectAndFocus(again);
    }

    /// <summary>
    /// ← / → with several rows selected: fold or unfold every group they touch
    /// (Ctrl+A, then ← folds them all). Those groups stay selected, so the other key undoes it.
    /// </summary>
    void FoldSelected(bool fold)
    {
        var groups = List.SelectedItems.Cast<Row>().Where(r => r.GroupId != null).Select(r => r.GroupId!).ToHashSet();
        if (groups.Count == 0) return;
        foreach (var g in groups) if (fold) _folded.Add(g); else _folded.Remove(g);
        Rebuild();
        var rows = (List<Row>)List.ItemsSource;
        var mine = rows.Where(r => r.GroupId != null && groups.Contains(r.GroupId)).ToList();
        if (mine.Count == 0) return;
        // Focus first: a row taking the focus can reset the selection to itself.
        var first = mine[0];
        List.ScrollIntoView(first);
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromItem(first) as ListViewItem)?.Focus();
        if (mine.Count == rows.Count) List.SelectAll();
        else
        {
            List.SelectedItems.Clear();
            foreach (var r in mine) List.SelectedItems.Add(r);
        }
    }

    void SelectAndFocus(Row row)
    {
        List.SelectedItem = row;
        List.ScrollIntoView(row);
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromItem(row) as ListViewItem)?.Focus();
    }

    void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || List.SelectedItem is not Row row) return;
        if (row.Series is { } series) { if (StartOf(series) is { } first) PlayRequested?.Invoke(first); }
        else if (row is { Page: { } page, Volume: { } volume }) PageRequested?.Invoke(volume, page.Path);
        else if (row.Item != null) PlayRequested?.Invoke(row.Item);
        else SetScopeOnly(row);
        e.Handled = true;
    }

    // ---------------- search ----------------

    /// <summary>
    /// Every word must match (AND). Words:
    ///   name or tag text, a tier ("S", "s-tier"), "?" / "unrated", "untagged", "no:actor" (no tag in that category),
    ///   "#tag" (exact tag), "a|b" (either), "-word" (not),
    ///   numbers: plays, watched (minutes), marks, w, l, win (%), elo, skips, finish (%), days (since last played),
    ///   len (minutes), size (MB), up / down / tierdays (days since promoted / demoted / since the current tier)
    ///   with &lt; &gt; = &lt;= &gt;=, e.g. "win&lt;40 plays&gt;2".
    /// Items that don't match are left out of the list and of play.
    /// </summary>
    bool Matches(MediaItem item)
    {
        foreach (var word in _filter)
            if (!WordMatches(item, word)) return false;
        return true;
    }

    /// <summary>The library's hold folder (files set aside before deleting), for the word "held".</summary>
    public static string? HoldDir;

    /// <summary>The search / filter text.</summary>
    public string FilterText { get => SearchBox.Text; set { SearchBox.Text = value; SearchBox.CaretIndex = value.Length; } }

    /// <summary>Files that match the filter (shown or folded; hidden groups left out).</summary>
    public List<MediaItem> MatchingItems() => PlayOrder().Where(i => Matches(i) && !IsHidden(i)).ToList();

    public event Action<FrameworkElement>? FilterMenuRequested;
    void FilterButton_Click(object sender, RoutedEventArgs e) => FilterMenuRequested?.Invoke((FrameworkElement)sender);
    public void OpenFilterMenu() => FilterMenuRequested?.Invoke(FilterButton);
    public FrameworkElement FilterAnchor => FilterButton;

    void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _filter = SearchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        BuildFilterChips();
        UpdateTagSuggestions();
        Rebuild();
        SelectionRulesChanged?.Invoke();
    }

    void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (TagSuggestionKey(e.Key)) { e.Handled = true; return; }
        if (e.Key == Key.Escape) SearchBox.Clear();
        if (e.Key is Key.Escape or Key.Enter or Key.Down)
        {
            List.Focus();
            if (List.SelectedItem == null && List.Items.Count > 0) List.SelectedIndex = 0;
            e.Handled = true;
        }
    }

    /// <summary>Show whether the streaming library is the open one (its folders are sources: playlists, channels).</summary>
    public void ShowStreaming(bool on)
    {
        FoldersTab.Content = on ? L.T("playlistview.xaml.Sources", "Sources") : L.T("playlistview.xaml.Folders", "Folders");
    }

    /// <summary>Insight tab chosen or left (the main window fills <see cref="InsightHost"/>).</summary>
    public event Action<bool>? InsightModeChanged;
    public bool InsightShown => InsightMode.IsChecked == true;
    public void SetInsightContent(UIElement content) => InsightHost.Content = content;
    public void ShowInsight(bool on) { if (on) InsightMode.IsChecked = true; else PlaylistMode.IsChecked = true; }

    void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded && sender == PlaylistMode) return;
        bool on = sender == InsightMode;
        InsightHost.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        PlaylistContent.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        InsightModeChanged?.Invoke(on);
    }

    void Tab_Checked(object sender, RoutedEventArgs e) => SetView((sender as RadioButton)?.Tag as string is { Length: > 0 } v ? v : "tiers");

    void DetachButton_Click(object sender, RoutedEventArgs e) => DetachToggleRequested?.Invoke();
}
