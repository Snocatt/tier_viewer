using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace TierViewer;

/// <summary>
/// The activity chip at the right of the menu bar: work running in the background (AI subtitles, downloads).
/// Each kind of work sets or clears its own line; the chip shows the oldest one and how many more run.
/// Also the CC button of the control bar.
/// </summary>
public partial class MainWindow
{
    readonly List<(string Id, string Text, string Tip, Action? Click)> _activities = new();

    /// <summary>Show (text) or clear (null) one background job. A click on the chip runs the oldest job's click.</summary>
    void SetActivity(string id, string? text, string tip = "", Action? click = null)
    {
        int at = _activities.FindIndex(a => a.Id == id);
        if (text == null) { if (at >= 0) _activities.RemoveAt(at); }
        else if (at >= 0) _activities[at] = (id, text, tip, click);
        else _activities.Add((id, text, tip, click));

        if (_activities.Count == 0) { ActivityChip.Visibility = Visibility.Collapsed; return; }
        ActivityChip.Content = _activities[0].Text + (_activities.Count > 1 ? L.F("main.activity.+{} more", "   +{0} more", _activities.Count - 1) : "");
        ActivityChip.ToolTip = string.Join("\n\n", _activities.Select(a => a.Tip == "" ? a.Text : a.Text + "\n" + a.Tip));
        ActivityChip.Visibility = Visibility.Visible;
    }

    void ActivityChip_Click(object sender, RoutedEventArgs e)
    {
        if (_activities.Count > 0) _activities[0].Click?.Invoke();
    }

    /// <summary>CC: the Subtitles menu, opened above the button.</summary>
    void CcButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = CcButton, Placement = PlacementMode.Top };
        FillMenu(menu.Items, MenuLayout.First(m => m.Header == "_Subtitles").Items);
        menu.IsOpen = true;
    }
}
