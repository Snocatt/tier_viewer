global using static TierViewer.Menus;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>The one helper that makes a menu entry, for the menu bar and every right-click menu.</summary>
public static class Menus
{
    /// <param name="key">A command id: the entry shows that command's current key.</param>
    /// <param name="gesture">Key text to show as it is, for entries that are not commands ("Enter", "Del").</param>
    /// <param name="icon">An icon element, or a glyph the caller turned into one.</param>
    /// <param name="accessKey">Keep "_x" in the header as the menu's access key instead of showing it.</param>
    public static MenuItem Item(string header, Action click, bool isChecked = false, bool enabled = true,
        string? key = null, string? gesture = null, object? icon = null, string? tip = null, bool accessKey = false)
    {
        var mi = new MenuItem
        {
            Header = accessKey ? header : header.Replace("_", "__"), IsChecked = isChecked, IsEnabled = enabled, Icon = icon, ToolTip = tip,
            InputGestureText = key != null ? Hotkeys.FirstKey(key) : gesture ?? "",
        };
        mi.Click += (_, _) => click();
        return mi;
    }
}
