using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TierViewer;

/// <summary>One line of the list: a group header or an item.</summary>
public sealed class Row
{
    public MediaItem? Item { get; init; }
    public string? GroupId { get; init; }
    public string Label { get; init; } = "";
    public string Count { get; init; } = "";
    public bool Folded { get; init; }
    public bool Scoped { get; init; }
    public bool Dim { get; init; }
    public string Arrow => Folded ? "▸" : "▾";
    public bool IsHeader => GroupId != null && Item == null;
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
    sealed record Group(string Id, string Label, List<MediaItem> Items);

    Library? _library;
    string _view = "tiers";
    string _sortKey = "#";
    bool _sortDescending;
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
    public event Action<MediaItem, string>? ItemCommand;

    public PlaylistView()
    {
        InitializeComponent();
        BuildColumnMenu();
    }

    public bool IsDetached { set => DetachButton.Content = value ? "Attach" : "Detach"; }

    public Library? Library
    {
        get => _library;
        set
        {
            _library = value;
            Scope.Clear();
            Hidden.Clear();
            _folded.Clear();
            Rebuild();
        }
    }

    public void CycleView() => ViewBox.SelectedIndex = (ViewBox.SelectedIndex + 1) % ViewBox.Items.Count;

    // ---------------- groups ----------------

    IEnumerable<MediaItem> SortedItems()
    {
        var items = _library?.Items ?? new List<MediaItem>();
        IOrderedEnumerable<MediaItem> sorted = _sortKey switch
        {
            "Rating" => Order(items, i => -(i.Stars ?? 0)),
            "Name" => Order(items, i => i.NameSortKey),
            "Tags" => Order(items, i => i.TagsText),
            "Time" => Order(items, i => i.Duration ?? TimeSpan.Zero),
            "Size" => Order(items, i => i.Size),
            "Modified" => Order(items, i => i.Modified),
            _ => Order(items, i => i.Number),
        };
        return sorted.ThenBy(i => i.Number);
    }

    IOrderedEnumerable<MediaItem> Order<T>(IEnumerable<MediaItem> items, Func<MediaItem, T> key) =>
        _sortDescending ? items.OrderByDescending(key) : items.OrderBy(key);

    List<Group> BuildGroups()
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
                        groups.Add(new Group($"tier:{tier.Stars}", $"{Config.StarsText(tier.Stars)}   {tier.Label}", list));
                }
                var unrated = items.Where(i => i.Stars == null).ToList();
                if (unrated.Count > 0) groups.Add(new Group("tier:?", "(unrated)", unrated));
                break;
        }
        return groups;
    }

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
        !IsHidden(item) && (Scope.Count == 0 || GroupIdsOf(item).Any(Scope.ContainsKey));

    public string ScopeLabel => string.Join(" + ", Scope.Values);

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
        var rows = new List<Row>();
        foreach (var g in BuildGroups())
        {
            if (Hidden.ContainsKey(g.Id)) continue;
            bool folded = _folded.Contains(g.Id);
            rows.Add(new Row { GroupId = g.Id, Label = g.Label, Count = g.Items.Count.ToString(),
                               Folded = folded, Scoped = Scope.ContainsKey(g.Id) });
            if (folded) continue;
            foreach (var item in g.Items)
                rows.Add(new Row { Item = item, GroupId = g.Id, Dim = !InScope(item) });
        }
        List.ItemsSource = rows;

        var again = selected == null ? null :
            rows.FirstOrDefault(r => selected.Item != null ? r.Item == selected.Item : r.IsHeader && r.GroupId == selected.GroupId);
        if (again != null) List.SelectedItem = again;

        int count = _library?.Items.Count ?? 0;
        HeaderText.Text = count == 0 ? "Playlist" : $"{count} items";
        HiddenButton.Content = $"Hidden ({Hidden.Count})";
        HiddenButton.Visibility = Hidden.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowCurrent(MediaItem item)
    {
        if (_library != null) foreach (var i in _library.Items) i.IsPlaying = ReferenceEquals(i, item);
        var row = (List.ItemsSource as List<Row>)?.FirstOrDefault(r => r.Item == item);
        if (row == null) return;
        List.SelectedItem = row;
        List.ScrollIntoView(row);
    }

    MediaItem? SelectedItem => (List.SelectedItem as Row)?.Item;

    // ---------------- scope and hidden groups ----------------

    void SetScopeOnly(Row header)
    {
        bool alone = Scope.Count == 1 && Scope.ContainsKey(header.GroupId!);
        Scope.Clear();
        if (!alone) Scope[header.GroupId!] = header.Label;
        ScopeChanged();
    }

    void ToggleScope(Row header)
    {
        if (!Scope.Remove(header.GroupId!)) Scope[header.GroupId!] = header.Label;
        ScopeChanged();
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

    void List_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement fe || fe.DataContext is not Row { IsHeader: true } header) return;

        if (fe is TextBlock { Tag: "fold" })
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

    void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is Row { Item: { } item }) PlayRequested?.Invoke(item);
    }

    void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || List.SelectedItem is not Row row) return;
        if (row.Item != null) PlayRequested?.Invoke(row.Item);
        else SetScopeOnly(row);
        e.Handled = true;
    }

    void ViewBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _view = (ViewBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "tiers";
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

    // ---------------- menus ----------------

    void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = List.ContextMenu!;
        menu.Items.Clear();
        var row = (e.OriginalSource as FrameworkElement)?.DataContext as Row;
        if (row == null || _library == null) { e.Handled = true; return; }
        List.SelectedItem = row;

        if (row.IsHeader)
        {
            bool alone = Scope.Count == 1 && Scope.ContainsKey(row.GroupId!);
            menu.Items.Add(MenuItem(alone ? "Play everything" : "Play only this group", () => SetScopeOnly(row)));
            menu.Items.Add(MenuItem(Scope.ContainsKey(row.GroupId!) ? "Remove from playing groups" : "Add to playing groups (Ctrl+click)",
                () => ToggleScope(row)));
            if (Scope.Count > 0 && !alone) menu.Items.Add(MenuItem("Play everything", ClearScope));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("Hide this group", () => Hide(row)));
            menu.Items.Add(MenuItem(row.Folded ? "Unfold" : "Fold", () =>
            {
                if (!_folded.Remove(row.GroupId!)) _folded.Add(row.GroupId!);
                Rebuild();
            }));
            return;
        }

        var item = row.Item!;
        menu.Items.Add(MenuItem("Play", () => PlayRequested?.Invoke(item)));
        menu.Items.Add(new Separator());

        var rate = new MenuItem { Header = "Rate" };
        foreach (var tier in Config.Tiers)
        {
            var mi = MenuItem($"{tier.Label}   {Config.StarsText(tier.Stars)}   ({tier.Stars})",
                () => ItemCommand?.Invoke(item, $"rate:{tier.Stars}"));
            mi.IsChecked = item.Stars == tier.Stars;
            rate.Items.Add(mi);
        }
        rate.Items.Add(new Separator());
        rate.Items.Add(MenuItem("Clear rating   (0)", () => ItemCommand?.Invoke(item, "rate:clear")));
        menu.Items.Add(rate);

        var tags = new MenuItem { Header = "Tags" };
        foreach (var tag in _library.Db.KnownTags())
        {
            var key = Config.TagKeys.FirstOrDefault(k => k.Tag == tag).Key;
            var mi = MenuItem(key != null ? $"{tag}   ({key})" : tag, () => ItemCommand?.Invoke(item, "tag:" + tag));
            mi.IsChecked = item.Tags.Any(t => TagDb.AsciiLower(t) == TagDb.AsciiLower(tag));
            tags.Items.Add(mi);
        }
        tags.Items.Add(new Separator());
        tags.Items.Add(MenuItem("Add tag...   (t)", () => ItemCommand?.Invoke(item, "addtag")));
        menu.Items.Add(tags);

        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("Show in Explorer", () =>
            Process.Start("explorer.exe", $"/select,\"{item.FullPath}\"")));
    }

    static MenuItem MenuItem(string header, Action action)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (_, _) => action();
        return mi;
    }

    // ---------------- columns ----------------

    void BuildColumnMenu()
    {
        var all = new[] { ColNumber, ColRating, ColName, ColTags, ColTime, ColSize, ColModified };
        foreach (var col in all)
        {
            if (col == ColName) continue; // always shown
            var mi = new MenuItem { Header = col.Header, IsCheckable = true, IsChecked = true };
            mi.Click += (_, _) =>
            {
                if (mi.IsChecked)
                {
                    // Put it back at its usual position among the visible columns.
                    int index = all.Take(Array.IndexOf(all, col)).Count(Grid.Columns.Contains);
                    Grid.Columns.Insert(index, col);
                }
                else Grid.Columns.Remove(col);
            };
            ColumnMenu.Items.Add(mi);
        }
    }
}
