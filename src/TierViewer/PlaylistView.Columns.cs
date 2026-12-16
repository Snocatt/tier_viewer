using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace TierViewer;

/// <summary>Columns from the registry (PlaylistColumns): building, sorting by a header, the chooser menu, layout memory.</summary>
public partial class PlaylistView
{
    /// <summary>Every registry column, made once; Grid.Columns holds the visible ones in display order.</summary>
    readonly Dictionary<string, GridViewColumn> _columns = new();

    void BuildColumns()
    {
        PlaylistColumns.SyncCategories();
        EnsureColumns();
        ShowColumns(PlaylistColumns.DefaultOrder());
    }

    /// <summary>A GridViewColumn for every registry column that has none yet.</summary>
    void EnsureColumns()
    {
        foreach (var def in PlaylistColumns.All)
        {
            if (_columns.ContainsKey(def.Id)) continue;
            var col = new GridViewColumn { Header = def.Header, Width = def.Width };
            if (def.Template != null) col.CellTemplate = (DataTemplate)FindResource(def.Template);
            else if (def.Tip != null) col.CellTemplate = TipCell(def.Id);
            else col.DisplayMemberBinding = new Binding(def.Bind ?? $"[{def.Id}]");
            _columns[def.Id] = col;
        }
    }

    /// <summary>Plain text with a tooltip (<c>[tip:id]</c>), trimmed like the other cells.</summary>
    static DataTemplate TipCell(string id)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"[{id}]"));
        text.SetBinding(FrameworkElement.ToolTipProperty, new Binding($"[tip:{id}]"));
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        return new DataTemplate { VisualTree = text };
    }

    /// <summary>Tag categories changed (added, renamed, removed): update the category columns. A visible column whose
    /// category was renamed (one gone, one new) keeps its place and width under the new name.</summary>
    void SyncCategoryColumns()
    {
        if (!PlaylistColumns.SyncCategories()) return;
        var gone = _columns.Keys.Where(id => PlaylistColumns.Get(id) == null).ToList();
        var fresh = PlaylistColumns.All.Select(d => d.Id).Where(id => !_columns.ContainsKey(id)).ToList();
        EnsureColumns();
        if (gone.Count == 1 && fresh.Count == 1)
        {
            var (old, now) = (_columns[gone[0]], _columns[fresh[0]]);
            now.Width = old.Width;
            int at = Grid.Columns.IndexOf(old);
            if (at >= 0) Grid.Columns[at] = now;
            if (_sortKey == gone[0]) _sortKey = fresh[0];
        }
        foreach (var id in gone)
        {
            Grid.Columns.Remove(_columns[id]);
            _columns.Remove(id);
            if (_sortKey == id) _sortKey = "number";
        }
        MarkSort();
    }

    string? IdOf(GridViewColumn? col) => col == null ? null : _columns.FirstOrDefault(kv => kv.Value == col).Key;

    /// <summary>Visible column ids in display order (after any header drags).</summary>
    public List<string> VisibleColumns => Grid.Columns.Select(c => IdOf(c)).OfType<string>().ToList();

    void ShowColumns(IEnumerable<string> ids)
    {
        Grid.Columns.Clear();
        foreach (var id in ids)
            if (_columns.TryGetValue(id, out var col) && !Grid.Columns.Contains(col)) Grid.Columns.Add(col);
        MarkSort();
    }

    // ---------------- sorting ----------------

    void Header_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column: { } col } || IdOf(col) is not { } id) return;
        SortBy(id, toggle: true);
    }

    /// <summary>Sort by a column id. <paramref name="toggle"/>: the same column again reverses it. "number" is list order.</summary>
    void SortBy(string id, bool toggle)
    {
        _sortDescending = id == "number" ? false
            : toggle && _sortKey == id ? !_sortDescending
            : PlaylistColumns.Get(id)?.DescFirst ?? false;
        _sortKey = id;
        Rebuild();
    }

    /// <summary>The arrow on the sorted column's header (none for list order).</summary>
    void MarkSort() =>
        ColumnSort.Mark(_columns.Values, _sortKey == "number" ? null : _columns.GetValueOrDefault(_sortKey), _sortDescending);

    // ---------------- chooser ----------------

    void ColumnsButton_Click(object sender, RoutedEventArgs e)
    {
        // The menu inherits font from its placement target; the "+" button uses the icon font, so take the list's text font.
        var menu = new ContextMenu
        {
            PlacementTarget = ColumnsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            FontFamily = List.FontFamily, FontSize = List.FontSize,
        };
        AddColumnItems(menu.Items);
        menu.IsOpen = true;
    }

    /// <summary>
    /// Ticks per section (Name is always shown), then sizing, reset and More columns. Used by the header right-click,
    /// the "+" button and View › Columns. <paramref name="clicked"/>: the header that was right-clicked, if any.
    /// </summary>
    public void AddColumnItems(ItemCollection items, GridViewColumn? clicked = null, UIElement? anchor = null)
    {
        SyncCategoryColumns();
        var visible = VisibleColumns;
        // Right-clicked header: filter by it, hide it.
        if (clicked != null && IdOf(clicked) is { } clickedId && PlaylistColumns.Get(clickedId) is { } clickedDef)
        {
            if (CanFilter(clickedDef))
                items.Add(Menus.Item(L.F("list.filterByMenu", "Filter by {0}…", clickedDef.Header),
                    () => FilterByColumn(clickedDef, anchor ?? List)));
            if (PlaylistColumns.GroupView(clickedId) is { } groupView)
                items.Add(Menus.Item(L.T("list.groupByColumn", "Group by this column"), () => GroupByColumn(clickedId), groupView == _view));
            if (clickedId != "name")
                items.Add(Menus.Item(L.F("list.hideColumn", "Hide {0}", clickedDef.Header), () => ToggleColumn(clickedId)));
            items.Add(new Separator());
        }
        // One submenu per section (with "shown / all") keeps the menu short however many columns exist (2026-12-16).
        // Ticks stay open on click so several columns can be switched in one go.
        foreach (var (group, en) in PlaylistColumns.Groups)
        {
            var defs = PlaylistColumns.All.Where(d => d.Group == group).ToList();
            if (defs.Count == 0) continue;
            string title = L.T("colgroup." + group, en);
            var sub = new MenuItem();
            void Count() => sub.Header = $"{title}   ({defs.Count(d => VisibleColumns.Contains(d.Id))}/{defs.Count})";
            Count();
            foreach (var def in defs)
            {
                var id = def.Id;
                MenuItem mi = null!;
                mi = Menus.Item(def.Header, () => { ToggleColumn(id); mi.IsChecked = VisibleColumns.Contains(id); Count(); },
                    visible.Contains(id), enabled: id != "name");
                mi.StaysOpenOnClick = true;
                sub.Items.Add(mi);
            }
            items.Add(sub);
        }
        items.Add(new Separator());
        if (clicked != null && IdOf(clicked) != null)
            items.Add(Menus.Item(L.T("list.sizeColumn", "Size this column to fit"), () => SizeToFit(clicked)));
        items.Add(Menus.Item(L.T("list.sizeAllColumns", "Size all columns to fit"), () => { foreach (var c in Grid.Columns) SizeToFit(c); }));
        items.Add(Menus.Item(L.T("list.resetColumns", "Reset columns"), ResetColumns));
        items.Add(Menus.Item(L.T("list.moreColumns", "More columns…"), MoreColumns));
        items.Add(new Separator());
        items.Add(Menus.Item(L.T("views.save", "Save this view…"), SaveViewAs));
    }


    void ToggleColumn(string id)
    {
        var col = _columns[id];
        if (Grid.Columns.Contains(col)) { Grid.Columns.Remove(col); return; }
        // Put it back after the nearest visible column that comes before it in the registry.
        var order = PlaylistColumns.All.Select(d => d.Id).ToList();
        int at = 0;
        for (int i = 0; i < Grid.Columns.Count; i++)
            if (IdOf(Grid.Columns[i]) is { } other && order.IndexOf(other) < order.IndexOf(id)) at = i + 1;
        Grid.Columns.Insert(at, col);
        MarkSort();
    }

    /// <summary>Fit the width to the rows shown now (virtualised lists only measure those), then keep it fixed.</summary>
    void SizeToFit(GridViewColumn col)
    {
        if (double.IsNaN(col.Width)) col.Width = col.ActualWidth;
        col.Width = double.NaN;
        Dispatcher.BeginInvoke(() => { if (double.IsNaN(col.Width)) col.Width = Math.Max(24, Math.Ceiling(col.ActualWidth)); },
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void ResetColumns()
    {
        foreach (var def in PlaylistColumns.All) if (_columns.TryGetValue(def.Id, out var c)) c.Width = def.Width;
        ShowColumns(PlaylistColumns.DefaultOrder());
    }

    void MoreColumns()
    {
        SyncCategoryColumns();
        var visible = VisibleColumns;
        var entries = visible.Concat(PlaylistColumns.All.Select(d => d.Id).Where(id => !visible.Contains(id)))
            .Select(id => new ColumnsWindow.Entry(id, PlaylistColumns.Get(id)!.Header, visible.Contains(id), ColWidth(id)))
            .ToList();
        var win = new ColumnsWindow(entries) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() != true) return;
        foreach (var e in win.Result) _columns[e.Id].Width = e.Width;
        ShowColumns(win.Result.Where(e => e.Visible).Select(e => e.Id));
    }

    double ColWidth(string id) => _columns[id] is var c && !double.IsNaN(c.Width) ? c.Width : Math.Round(c.ActualWidth);

    // ---------------- remembered layout ----------------

    /// <summary>View, sort, folded groups and columns as they were at the last close.</summary>
    public void LoadState(Settings.PlaylistState s)
    {
        PlaylistColumns.Migrate(s); // also reads the tag categories, which "More" groupings may name
        if (Tabs.Children.OfType<RadioButton>().FirstOrDefault(t => t != MoreTab && (t.Tag as string) == s.View) is { } tab) tab.IsChecked = true;
        else GroupByColumn(s.View);
        EnsureColumns();
        _sortKey = s.SortKey;
        _sortDescending = s.SortDescending;
        foreach (var (id, col) in _columns)
            if (s.ColumnWidths.TryGetValue(id, out var w) && w >= 16) col.Width = w;
        ShowColumns(s.Columns);
    }

    public void SaveState(Settings.PlaylistState s)
    {
        s.View = _view;
        s.SortKey = _sortKey;
        s.SortDescending = _sortDescending;
        if (_library != null) s.Folded = _folded.ToList();
        s.Columns = VisibleColumns;
        s.ColumnWidths = _columns.Keys.Select(id => (id, w: ColWidth(id))).Where(x => x.w >= 16)
            .ToDictionary(x => x.id, x => Math.Round(x.w));
    }
}
