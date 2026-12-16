using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace TierViewer;

/// <summary>One-hand sorting (command "sort", key o): a numbered list of the visible columns at the list.
/// A digit sorts by that column, the same digit again reverses it, 0 = list order.</summary>
public partial class PlaylistView
{
    public void ShowSortMenu()
    {
        var anchor = List.IsVisible ? (System.Windows.UIElement)List : this;
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Relative, HorizontalOffset = 24, VerticalOffset = 8,
                                     FontFamily = List.FontFamily, FontSize = List.FontSize };
        menu.Items.Add(new MenuItem { Header = L.T("list.sortTitle", "Sort by (same number again: reverse)"), IsEnabled = false });
        int n = 0;
        foreach (var id in VisibleColumns.Where(id => id != "number"))
        {
            if (PlaylistColumns.Get(id) is not { } def) continue;
            string key = ++n <= 9 ? $"_{n}  " : "     ";
            bool on = _sortKey == id;
            var mi = new MenuItem
            {
                Header = key + def.Header.Replace("_", "__") + (on ? (_sortDescending ? "  ▼" : "  ▲") : ""),
                IsCheckable = on, IsChecked = on,
            };
            mi.Click += (_, _) => SortBy(id, toggle: true);
            menu.Items.Add(mi);
        }
        menu.Items.Add(new Separator());
        var order = new MenuItem { Header = "_0  " + L.T("list.sortListOrder", "List order"), IsCheckable = _sortKey == "number", IsChecked = _sortKey == "number" };
        order.Click += (_, _) => SortBy("number", toggle: false);
        menu.Items.Add(order);
        menu.IsOpen = true;
    }
}
