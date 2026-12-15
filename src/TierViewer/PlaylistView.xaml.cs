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
    public bool Folded { get; init; }
    public bool Scoped { get; init; }
    public bool Dim { get; init; }
    /// <summary>Tier headers show a colored letter badge; Stars null = unrated.</summary>
    public bool IsTier { get; init; }
    public int? Stars { get; init; }
    public string Badge => Stars is { } s ? Config.ByStars(s)?.Label ?? "" : "?";
    public string Arrow => Folded ? "\uE76C" : "\uE70D"; // chevron right / down
    public bool IsHeader => GroupId != null && Item == null;

    // Watch and tournament numbers (central DB), for sorting out files that never get watched or always lose.
    CentralDb.Usage? Usage => Item != null ? CentralDb.Current.UsageOf(Item) : null;
    bool HasMatches => Usage is { } u && u.Wins + u.Losses > 0;
    public string PlaysText => Item == null ? "" : (Usage?.Plays ?? 0).ToString();
    public string WatchedText => Item == null ? "" : PlaylistView.Watched(Usage?.Seconds ?? 0);
    public string MarksText => Item != null && CentralDb.Current.MomentsOf(Item).Count is var n && n > 0 ? n.ToString() : "";
    public string WinsText => Item != null && HasMatches ? Usage!.Wins.ToString() : "";
    public string LossesText => Item != null && HasMatches ? Usage!.Losses.ToString() : "";
    public string WinRateText => Item != null && PlaylistView.WinRate(Item) is { } r ? $"{r:0}%" : "";
    public string SkipsText => Item != null && Usage is { Skips: > 0 } u ? u.Skips.ToString() : "";
    public string FinishText => Item != null && Usage?.FinishRate is { } f ? $"{f:0}%" : "";
    public string EloText => Item != null && Usage?.Elo is { } e ? e.ToString("0") : "";
    public string SubsText => Item == null ? "" : SubtitleInfo.Text(Item);
}

public sealed class RowStyleSelector : StyleSelector
{
    public Style? ItemStyle { get; set; }
    public Style? HeaderStyle { get; set; }
    public override Style? SelectStyle(object item, DependencyObject container) =>
        item is Row { IsHeader: true } ? HeaderStyle : ItemStyle;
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
    string _sortKey = "#";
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

    public PlaylistView()
    {
        InitializeComponent();
        AddColumnItems(ColumnMenu.Items);
        ColumnMenu.Opened += (_, _) => { ColumnMenu.Items.Clear(); AddColumnItems(ColumnMenu.Items); };
    }

    public bool IsDetached
    {
        set
        {
            DetachButton.Content = value ? "\uE944" : "\uE8A7"; // dock / open in new window
            DetachButton.ToolTip = value ? "Attach the playlist to the main window" : "Show the playlist in its own window";
        }
    }

    public Library? Library
    {
        get => _library;
        set
        {
            if (_library != null) Settings.Current.Playlist.Folded = _folded.ToList(); // carry folds to the next library
            _library = value;
            Scope.Clear();
            Hidden.Clear();
            _folded.Clear();
            foreach (var id in Settings.Current.Playlist.Folded) _folded.Add(id);
            Rebuild();
        }
    }

    public void CycleView()
    {
        var tabs = Tabs.Children.OfType<RadioButton>().ToList();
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
        IOrderedEnumerable<MediaItem> sorted = _sortKey switch
        {
            "Rating" => Order(items, i => -(i.Stars ?? Config.UnratedRank)),
            "Name" => Order(items, i => i.NameSortKey),
            "Tags" => Order(items, i => i.TagsText),
            "Subs" => Order(items, i => SubtitleInfo.Text(i)),
            "Time" => Order(items, i => i.Duration ?? TimeSpan.Zero),
            "Size" => Order(items, i => i.Size),
            "Modified" => Order(items, i => i.Modified),
            "Plays" => Order(items, i => CentralDb.Current.UsageOf(i)?.Plays ?? 0),
            "Watched" => Order(items, i => CentralDb.Current.UsageOf(i)?.Seconds ?? 0),
            "Marks" => Order(items, i => CentralDb.Current.MomentsOf(i).Count),
            "W" => Order(items, i => CentralDb.Current.UsageOf(i)?.Wins ?? 0),
            "L" => Order(items, i => CentralDb.Current.UsageOf(i)?.Losses ?? 0),
            // Files without matches go last either way.
            "Win %" => _sortDescending ? items.OrderByDescending(i => WinRate(i) ?? -1) : items.OrderBy(i => WinRate(i) ?? 101),
            "Skips" => Order(items, i => CentralDb.Current.UsageOf(i)?.Skips ?? 0),
            "Finish %" => _sortDescending ? items.OrderByDescending(i => CentralDb.Current.UsageOf(i)?.FinishRate ?? -1) : items.OrderBy(i => CentralDb.Current.UsageOf(i)?.FinishRate ?? 101),
            "Elo" => _sortDescending ? items.OrderByDescending(i => CentralDb.Current.UsageOf(i)?.Elo ?? -1) : items.OrderBy(i => CentralDb.Current.UsageOf(i)?.Elo ?? 99999),
            _ => Order(items, i => i.Number),
        };
        return sorted.ThenBy(i => i.Number);
    }

    public static double? WinRate(MediaItem item) =>
        CentralDb.Current.UsageOf(item) is { } u && u.Wins + u.Losses > 0 ? 100.0 * u.Wins / (u.Wins + u.Losses) : null;

    public static string Watched(double seconds)
    {
        if (seconds < 1) return "";
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}m" : $"{t.Seconds}s";
    }

    IOrderedEnumerable<MediaItem> Order<T>(IEnumerable<MediaItem> items, Func<MediaItem, T> key) =>
        _sortDescending ? items.OrderByDescending(key) : items.OrderBy(key);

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
        var items = SortedItems().ToList();
        var groups = new List<Group>();
        if (_library == null) return groups;

        switch (_view)
        {
            case "folders":
                foreach (var g in items.GroupBy(_library.RelativeFolder, StringComparer.OrdinalIgnoreCase)
                             .OrderBy(g => MediaItem.NaturalKey(g.Key), StringComparer.Ordinal))
                    groups.Add(new Group(FolderId(g.Key), g.Key == "" ? "(library folder)" : g.Key, g.ToList()));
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
                foreach (var tier in Config.Tiers)
                {
                    var list = items.Where(i => i.Stars == tier.Stars).ToList();
                    if (list.Count > 0)
                        groups.Add(new Group(TierGroupId(tier.Stars), TierGroupLabel(tier.Stars), list, true, tier.Stars));
                }
                var unrated = items.Where(i => i.Stars == null).ToList();
                if (unrated.Count > 0) groups.Add(new Group(TierGroupId(null), TierGroupLabel(null), unrated, true));
                break;
        }
        return groups;
    }

    /// <summary>Group id and label of a tier group (null = unrated), e.g. ("tier:5", "S-Tier").</summary>
    public static string TierGroupId(int? stars) => stars is { } s ? $"tier:{s}" : "tier:?";
    public static string TierGroupLabel(int? stars) =>
        stars is { } s ? $"{Config.ByStars(s)?.Label}-Tier" : "Unrated";

    static string TagId(string tag) => "tag:" + TagDb.AsciiLower(tag);
    static string FolderId(string rel) => "dir:" + TagDb.AsciiLower(rel);

    /// <summary>Every group (in any view) an item belongs to.</summary>
    IEnumerable<string> GroupIdsOf(MediaItem item)
    {
        yield return item.Stars is { } s ? $"tier:{s}" : "tier:?";
        if (_library != null) yield return FolderId(_library.RelativeFolder(item));
        if (item.Tags.Count == 0) yield return "tag:";
        foreach (var t in item.Tags) yield return TagId(t);
    }

    bool IsHidden(MediaItem item)
    {
        if (Hidden.Count == 0) return false;
        if (Hidden.ContainsKey(item.Stars is { } s ? $"tier:{s}" : "tier:?")) return true;
        if (_library != null && Hidden.ContainsKey(FolderId(_library.RelativeFolder(item)))) return true;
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
        var selected = List.SelectedItem as Row;
        var picked = List.SelectedItems.Cast<Row>().ToList();
        bool allPicked = picked.Count > 1 && picked.Count == List.Items.Count;
        _groupCache = null;
        var rows = new List<Row>();
        foreach (var g in BuildGroups())
        {
            if (Hidden.ContainsKey(g.Id)) continue;
            var shown = g.Items.Where(Matches).ToList();
            if (shown.Count == 0) continue; // the search leaves nothing in this group
            bool folded = _folded.Contains(g.Id);
            rows.Add(new Row { GroupId = g.Id, Label = g.Label, Count = $"({shown.Count} {(shown.Count == 1 ? "video" : "videos")})",
                               Folded = folded, Scoped = Scope.ContainsKey(g.Id), IsTier = g.IsTier, Stars = g.Stars });
            if (folded) continue;
            foreach (var item in shown)
                rows.Add(new Row { Item = item, GroupId = g.Id, Dim = !InScope(item) });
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
        }

        int count = Shown.Count();
        int matching = _filter.Length == 0 ? count : Shown.Count(Matches);
        HeaderText.Text = count == 0 ? "" : _filter.Length == 0 ? $"{count} items" : $"{matching} of {count}";
        HiddenButton.Content = $"Hidden ({Hidden.Count})";
        HiddenButton.Visibility = Hidden.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BuildTierChips();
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
                ToolTip = on ? $"Playing {label}. Click: play everything. Ctrl+click: remove it."
                             : $"Click: play only {label}. Ctrl+click: add it to the playing groups.",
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
        var row = (List.ItemsSource as List<Row>)?.FirstOrDefault(r => r.Item == item);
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

    static bool Same(Row a, Row b) => a.Item != null ? a.Item == b.Item : b.Item == null && a.GroupId == b.GroupId;

    static bool SameLayout(List<Row> a, List<Row> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            Row x = a[i], y = b[i];
            if (x.Item != y.Item || x.GroupId != y.GroupId || x.Label != y.Label || x.Count != y.Count || x.Folded != y.Folded
                || x.Scoped != y.Scoped || x.Dim != y.Dim || x.IsTier != y.IsTier || x.Stars != y.Stars) return false;
        }
        return true;
    }

    /// <summary>Select the new rows that match the rows selected before a rebuild.</summary>
    void Reselect(List<Row> rows, List<Row> picked)
    {
        var items = picked.Where(r => r.Item != null).Select(r => r.Item!).ToHashSet();
        var groups = picked.Where(r => r.IsHeader).Select(r => r.GroupId!).ToHashSet();
        foreach (var r in rows)
            if (r.Item != null ? items.Contains(r.Item) : r.IsHeader && groups.Contains(r.GroupId!))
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
        menu.Items.Add(MenuItem("Show all", () => { Hidden.Clear(); ScopeChanged(); }));
        menu.Items.Add(new Separator());
        foreach (var (id, label) in Hidden.ToList())
            menu.Items.Add(MenuItem("Show " + label, () => { Hidden.Remove(id); ScopeChanged(); }));
        menu.IsOpen = true;
    }

    // ---------------- mouse and keys ----------------

    Row? _dragAnchor;
    bool _dragging;
    Point _pressAt;        // where the press began, in list coordinates
    double _pressInRow;    // how far down the anchor row the press was, so the box follows it when the list scrolls
    Marquee? _marquee;

    void List_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // A plain press may start a drag selection.
        EndMarquee();
        _dragAnchor = Keyboard.Modifiers == ModifierKeys.None && e.ClickCount == 1 ? RowAt(e.OriginalSource) : null;
        _dragging = false;
        _pressAt = e.GetPosition(List);
        _pressInRow = _dragAnchor != null && List.ItemContainerGenerator.ContainerFromItem(_dragAnchor) is FrameworkElement c
            ? e.GetPosition(c).Y : 0;
        if (RowAt(e.OriginalSource) is not { IsHeader: true } header) return;

        if (e.OriginalSource is TextBlock { Tag: "fold" })
        {
            if (!_folded.Remove(header.GroupId!)) _folded.Add(header.GroupId!);
            Rebuild();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            ToggleScope(header);
            e.Handled = true;
        }
        else if (e.ClickCount == 2)
        {
            SetScopeOnly(header);
            e.Handled = true;
        }
    }

    /// <summary>Drag over rows with the left button held: select every row from where the press began.</summary>
    void List_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragAnchor == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _dragAnchor = null; EndMarquee(); return; }
        var pos = e.GetPosition(List);
        ShowMarquee(pos);
        // Near the top or bottom edge: scroll so the drag can go on past what's visible.
        if (FindScroller(List) is { } sv)
        {
            if (pos.Y < 4) sv.LineUp();
            else if (pos.Y > List.ActualHeight - 4) sv.LineDown();
        }
        if (RowAt(List.InputHitTest(pos)) is not { } over) return;
        if (!_dragging && over == _dragAnchor) return;
        if (List.ItemsSource is not List<Row> rows) return;
        int a = rows.IndexOf(_dragAnchor), b = rows.IndexOf(over);
        if (a < 0 || b < 0) return;
        _dragging = true;
        var want = rows.GetRange(Math.Min(a, b), Math.Abs(a - b) + 1);
        foreach (var r in List.SelectedItems.Cast<Row>().Except(want).ToList()) List.SelectedItems.Remove(r);
        foreach (var r in want) if (!List.SelectedItems.Contains(r)) List.SelectedItems.Add(r);
    }

    void List_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dragAnchor = null;
        EndMarquee();
    }

    /// <summary>Draw the selection box from the press point (it scrolls with its row) to the pointer.</summary>
    void ShowMarquee(Point pos)
    {
        if (_marquee == null && Math.Abs(pos.X - _pressAt.X) < SystemParameters.MinimumHorizontalDragDistance
                             && Math.Abs(pos.Y - _pressAt.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        double startY;
        if (List.ItemContainerGenerator.ContainerFromItem(_dragAnchor!) is FrameworkElement c && c.IsVisible)
            startY = c.TranslatePoint(new Point(0, _pressInRow), List).Y;
        else // the anchor row scrolled out of view: the box runs to the edge it went past
            startY = List.ItemsSource is List<Row> rows && RowAt(List.InputHitTest(pos)) is { } over
                     && rows.IndexOf(_dragAnchor!) > rows.IndexOf(over) ? List.ActualHeight : 0;
        double h = List.ActualHeight, w = List.ActualWidth;
        var a = new Point(Math.Clamp(_pressAt.X, 0, w), Math.Clamp(startY, 0, h));
        var b = new Point(Math.Clamp(pos.X, 0, w), Math.Clamp(pos.Y, 0, h));
        _marquee = Marquee.Show(List, _marquee, new Rect(a, b));
    }

    void EndMarquee()
    {
        _marquee?.Remove();
        _marquee = null;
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
        if (RowAt(e.OriginalSource) is { Item: { } item }) PlayRequested?.Invoke(item);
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
        if (row.Item != null) PlayRequested?.Invoke(row.Item);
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
        Rebuild();
        SelectionRulesChanged?.Invoke();
    }

    void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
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
        FoldersTab.Content = on ? "Sources" : "Folders";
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

    void Tab_Checked(object sender, RoutedEventArgs e)
    {
        _view = (sender as RadioButton)?.Tag as string ?? "tiers";
        if (IsLoaded) Rebuild();
    }

    void Header_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column.Header: string header }) return;
        // Click a title to sort, click it again to reverse.
        _sortDescending = _sortKey == header && !_sortDescending;
        _sortKey = header;
        Rebuild();
    }

    void DetachButton_Click(object sender, RoutedEventArgs e) => DetachToggleRequested?.Invoke();

    // ---------------- columns ----------------

    /// <summary>One check per column (Name is always shown), for the column-header menu and View › Columns.</summary>
    public void AddColumnItems(ItemCollection items)
    {
        var all = AllColumns;
        foreach (var col in all.Where(c => c != ColName))
        {
            bool shown = Grid.Columns.Contains(col);
            items.Add(Menus.Item((string)col.Header, () =>
            {
                if (shown) Grid.Columns.Remove(col);
                // Put it back at its usual position among the visible columns.
                else Grid.Columns.Insert(all.Take(Array.IndexOf(all, col)).Count(Grid.Columns.Contains), col);
            }, shown));
        }
    }

    GridViewColumn[] AllColumns => new[] { ColNumber, ColRating, ColName, ColTags, ColSubs, ColTime, ColSize, ColModified, ColPlays, ColWatched, ColMarks, ColWins, ColLosses, ColWinRate, ColElo, ColSkips, ColFinish };

    // ---------------- remembered layout ----------------

    /// <summary>View, sort, folded groups and columns as they were at the last close.</summary>
    public void LoadState(Settings.PlaylistState s)
    {
        if (Tabs.Children.OfType<RadioButton>().FirstOrDefault(t => (t.Tag as string) == s.View) is { } tab) tab.IsChecked = true;
        _sortKey = s.SortKey;
        _sortDescending = s.SortDescending;
        foreach (var col in AllColumns)
        {
            if (col.Header is not string h) continue;
            if (s.ColumnWidths.TryGetValue(h, out var w) && w >= 16) col.Width = w;
            // Subs is new (2026-12-15): hidden until the user turns it on.
            if (col != ColName && (s.HiddenColumns.Contains(h) || (col == ColSubs && !s.ColumnWidths.ContainsKey(h))))
            {
                Grid.Columns.Remove(col);
            }
        }
    }

    public void SaveState(Settings.PlaylistState s)
    {
        s.View = _view;
        s.SortKey = _sortKey;
        s.SortDescending = _sortDescending;
        if (_library != null) s.Folded = _folded.ToList();
        s.ColumnWidths = AllColumns.Where(c => c.Header is string && !double.IsNaN(c.Width))
            .ToDictionary(c => (string)c.Header, c => Math.Round(c.Width));
        s.HiddenColumns = AllColumns.Where(c => !Grid.Columns.Contains(c)).Select(c => (string)c.Header).ToList();
    }
}
