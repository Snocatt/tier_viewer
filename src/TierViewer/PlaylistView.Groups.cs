using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TierViewer;

/// <summary>Grouping by any column (the "More ▾" tab), group header totals, and saved views (columns + sort + grouping + filter).</summary>
public partial class PlaylistView
{
    // ---------------- grouping ----------------

    /// <summary>Show the list grouped this way: "tiers", "folders", "tags" or a groupable column id.</summary>
    void SetView(string view)
    {
        if (view == _view) { if (IsLoaded) Rebuild(); return; }
        _view = view;
        // Scope and hidden groups of another "More" grouping point at groups that no longer exist (spec: changing
        // the grouping clears them). Tier, folder and tag groups keep working in every view, so they stay.
        static bool Kept(string id) => id.StartsWith("tier:") || id.StartsWith("dir:") || id.StartsWith("tag:") || id == OnlyId;
        bool changed = false;
        foreach (var id in Scope.Keys.Where(k => !Kept(k)).ToList()) changed |= Scope.Remove(id);
        foreach (var id in Hidden.Keys.Where(k => !Kept(k)).ToList()) changed |= Hidden.Remove(id);
        if (IsLoaded) Rebuild();
        if (changed) SelectionRulesChanged?.Invoke();
    }

    /// <summary>Group by a column: tier / folder / tags pick their tab, other groupable columns the "More" tab.</summary>
    public void GroupByColumn(string colId)
    {
        if (PlaylistColumns.GroupView(colId) is not { } view) return;
        if (Tabs.Children.OfType<RadioButton>().FirstOrDefault(t => t != MoreTab && (t.Tag as string) == view) is { } tab)
        {
            tab.IsChecked = true;
            return;
        }
        MoreTab.Tag = view;
        MoreTab.Content = (PlaylistColumns.Get(view)?.Header ?? view) + " ▾";
        if (MoreTab.IsChecked == true) SetView(view); else MoreTab.IsChecked = true;
    }

    /// <summary>A click on "More ▾" opens the list of groupings instead of checking the tab.</summary>
    void MoreTab_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var menu = new ContextMenu { PlacementTarget = MoreTab, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        AddGroupingItems(menu.Items, moreOnly: true);
        menu.IsOpen = true;
    }

    /// <summary>"Group by" choices: the three tabs (unless <paramref name="moreOnly"/>), then every other groupable column.</summary>
    public void AddGroupingItems(ItemCollection items, bool moreOnly = false)
    {
        PlaylistColumns.SyncCategories();
        if (!moreOnly)
            foreach (var tab in Tabs.Children.OfType<RadioButton>().Where(t => t != MoreTab))
            {
                var t = tab;
                items.Add(Menus.Item(t.Content?.ToString() ?? "", () => t.IsChecked = true, t.IsChecked == true));
            }
        foreach (var def in PlaylistColumns.All.Where(d => PlaylistColumns.Grouping(d.Id) != null))
        {
            var id = def.Id;
            items.Add(Menus.Item(def.Header, () => GroupByColumn(id), _view == id));
        }
    }

    // ---------------- group totals ----------------

    /// <summary>Total time · total size · average Elo · average finish % of these items ("" when there is nothing to show).</summary>
    static string Summary(List<MediaItem> items, string lead)
    {
        var parts = new List<string>();
        double secs = items.Sum(i => i.Duration?.TotalSeconds ?? 0);
        if (secs >= 60) parts.Add(Hours(secs));
        long bytes = items.Where(i => !i.IsOnline).Sum(i => i.Size);
        if (bytes > 0) parts.Add(Bytes(bytes));
        var usage = items.Select(i => CentralDb.Current.UsageOf(i)).OfType<CentralDb.Usage>().ToList();
        if (usage.Select(u => u.Elo).OfType<double>().ToList() is { Count: > 0 } elo)
            parts.Add(L.F("list.sumElo", "Elo {0:0}", elo.Average()));
        if (usage.Select(u => u.FinishRate).OfType<double>().ToList() is { Count: > 0 } fin)
            parts.Add(L.F("list.sumFinish", "finish {0:0} %", fin.Average()));
        return parts.Count == 0 ? "" : lead + string.Join(" · ", parts);
    }

    static string Hours(double secs)
    {
        double h = secs / 3600;
        return h < 1 ? L.F("list.sumMin", "{0:0} min", secs / 60) : L.F("list.sumHours", "{0} h", h < 10 ? h.ToString("0.#") : h.ToString("0"));
    }

    static string Bytes(long b)
    {
        double gb = b / 1073741824.0;
        return b < 1048576 ? L.T("playlistview.groups.< 1 MB", "< 1 MB") : gb < 1 ? L.F("playlistview.groups.{} MB", "{0:0} MB", b / 1048576.0) : gb < 10 ? L.F("playlistview.groups.{} GB", "{0:0.#} GB", gb) : L.F("playlistview.groups.{} GB", "{0:0} GB", gb);
    }

    // ---------------- saved views ----------------

    /// <summary>Name of the view applied last (ticked in the lists); null = the user's own layout.</summary>
    string? _activeView;

    Settings.SavedView CaptureView(string name)
    {
        var cols = VisibleColumns;
        return new Settings.SavedView
        {
            Name = name, Columns = cols, Widths = cols.ToDictionary(id => id, id => Math.Round(ColWidth(id))),
            SortKey = _sortKey, SortDescending = _sortDescending, Group = _view, Filter = FilterText.Trim(),
        };
    }

    /// <summary>Columns, widths, sort, grouping and filter in one step. The layout before the first view is kept to go back to.</summary>
    public void ApplyView(Settings.SavedView v)
    {
        Settings.Current.DefaultView ??= CaptureView("");
        SetLayout(v);
        _activeView = v.Name;
        Settings.Current.Save();
    }

    /// <summary>Back to the layout from before the first view was applied.</summary>
    public void RestoreDefaultView()
    {
        if (Settings.Current.DefaultView is not { } d) return;
        SetLayout(d);
        Settings.Current.DefaultView = null;
        _activeView = null;
        Settings.Current.Save();
    }

    void SetLayout(Settings.SavedView v)
    {
        SyncCategoryColumns();
        foreach (var (id, w) in v.Widths)
            if (_columns.TryGetValue(id, out var col) && w >= 16) col.Width = w;
        var ids = v.Columns.Where(_columns.ContainsKey).ToList();
        if (!ids.Contains("name")) ids.Insert(Math.Min(2, ids.Count), "name");
        ShowColumns(ids);
        _sortKey = PlaylistColumns.Get(v.SortKey) != null ? v.SortKey : "number";
        _sortDescending = v.SortDescending;
        if (PlaylistColumns.GroupView(v.Group) is { } g && g == v.Group && g is not ("tiers" or "folders" or "tags")) GroupByColumn(g);
        else if (Tabs.Children.OfType<RadioButton>().FirstOrDefault(t => t != MoreTab && (t.Tag as string) == v.Group) is { } tab)
            tab.IsChecked = true;
        if (FilterText.Trim() != v.Filter) FilterText = v.Filter; // rebuilds
        Rebuild();
    }

    /// <summary>Ask for a name and save the current layout as a view (same name replaces it).</summary>
    public void SaveViewAs()
    {
        var name = Dialogs.AskText(Window.GetWindow(this), L.T("views.saveTitle", "Save this view"),
            L.T("views.savePrompt", "Name for this view.\nIt keeps the columns, sort, grouping and filter."), _activeView ?? "");
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        var views = Settings.Current.Views;
        int at = views.FindIndex(v => v.Name == name);
        var view = CaptureView(name);
        if (at >= 0) views[at] = view; else views.Add(view);
        Settings.Current.StarterViewsOffered = true;
        _activeView = name;
        Settings.Current.Save();
    }

    /// <summary>The three starter views (offered once, never forced): Clean-up, Arena, Catalogue.</summary>
    public void AddStarterViews()
    {
        var cats = PlaylistColumns.All.Where(c => c.Id.StartsWith(PlaylistColumns.CategoryPrefix, StringComparison.Ordinal)).Select(c => c.Id);
        Settings.SavedView Make(string name, IEnumerable<string> cols, string sort, bool desc) => new()
        {
            Name = name, Columns = cols.ToList(), Widths = new(), SortKey = sort, SortDescending = desc, Group = "tiers", Filter = "",
        };
        var add = new[]
        {
            Make(L.T("views.cleanup", "Clean-up"), new[] { "number", "tier", "name", "size", "lastplayed", "finish", "value" }, "value", false),
            Make(L.T("views.arena", "Arena"), new[] { "number", "tier", "name", "elo", "wins", "losses", "winrate", "eloedge" }, "eloedge", true),
            Make(L.T("views.catalogue", "Catalogue"),
                new[] { "number", "tier", "name" }.Concat(cats).Concat(new[] { "resolution", "added", "time" }), "added", true),
        };
        foreach (var v in add)
            if (!Settings.Current.Views.Any(x => x.Name == v.Name)) Settings.Current.Views.Add(v);
        Settings.Current.StarterViewsOffered = true;
        Settings.Current.Save();
    }

    /// <summary>
    /// Saved views as menu entries numbered from <paramref name="number"/> (digits pick them while the menu is open),
    /// then Save this view…, Back to my default view and the one-time starter offer.
    /// </summary>
    public void AddViewItems(ItemCollection items, int number = 1)
    {
        foreach (var v in Settings.Current.Views)
        {
            var view = v;
            string key = number <= 9 ? $"_{number} " : "";
            number++;
            var mi = Menus.Item(key + view.Name.Replace("_", "__"), () => ApplyView(view), _activeView == view.Name,
                tip: ViewTip(view), accessKey: true);
            items.Add(mi);
        }
        if (Settings.Current.Views.Count == 0 && !Settings.Current.StarterViewsOffered)
        {
            items.Add(Menus.Item(L.T("views.starters", "Add starter views: Clean-up, Arena, Catalogue"), AddStarterViews));
            items.Add(Menus.Item(L.T("views.noStarters", "No starter views, thanks"), () =>
            {
                Settings.Current.StarterViewsOffered = true;
                Settings.Current.Save();
            }));
        }
        items.Add(Menus.Item(L.T("views.save", "Save this view…"), SaveViewAs));
        if (Settings.Current.DefaultView != null)
            items.Add(Menus.Item(L.T("views.back", "Back to my default view"), RestoreDefaultView));
        if (Settings.Current.Views.Count > 0)
        {
            var del = new MenuItem { Header = L.T("views.delete", "Delete a view") };
            foreach (var v in Settings.Current.Views.ToList())
            {
                var view = v;
                del.Items.Add(Menus.Item(view.Name, () =>
                {
                    Settings.Current.Views.Remove(view);
                    if (_activeView == view.Name) _activeView = null;
                    Settings.Current.Save();
                }));
            }
            items.Add(del);
        }
    }

    static string ViewTip(Settings.SavedView v)
    {
        string cols = string.Join(", ", v.Columns.Select(id => PlaylistColumns.Get(id)?.Header).OfType<string>());
        string group = v.Group switch
        {
            "tiers" => L.T("list.tabTiers", "Tiers"), "folders" => L.T("list.tabFolders", "Folders"), "tags" => L.T("list.tabTags", "Tags"),
            _ => PlaylistColumns.Get(v.Group)?.Header ?? v.Group,
        };
        string sort = PlaylistColumns.Get(v.SortKey)?.Header ?? "#";
        return L.F("views.tip", "Columns: {0}\nGrouped by: {1} · sorted by: {2}{3}", cols, group, sort,
            v.Filter.Length > 0 ? "\n" + L.F("views.tipFilter", "Filter: {0}", v.Filter) : "");
    }
}
