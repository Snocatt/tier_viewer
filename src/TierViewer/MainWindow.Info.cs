using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>The info area under the video: per-file numbers, tag chips with counts, inline tag input.</summary>
public partial class MainWindow
{
    public sealed record TagChip(string Tag, int Count);

    TagBox? _tagBox;

    void UpdateTagChips()
    {
        if (_current is not { } item || _library == null) { TagChips.ItemsSource = null; return; }
        TagChips.ItemsSource = item.Tags.Select(t => new TagChip(t, _library.TagCount(t))).ToList();
    }

    /// <summary>Only the core numbers (plays, favourite moments, win rate); the rest shows on hover.</summary>
    void UpdateFileStats()
    {
        FileStats.Children.Clear();
        if (_current is not { } item) { FileStats.Visibility = Visibility.Collapsed; return; }
        var u = CentralDb.Current.UsageOf(item);
        int moments = CentralDb.Current.MomentsOf(item).Count;
        var muted = (Brush)FindResource("MutedBrush");

        void Add(string icon, string text, Brush? iconBrush = null)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0) };
            panel.Children.Add(new TextBlock { Text = icon, Foreground = iconBrush ?? muted, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(new TextBlock { Text = text, Foreground = muted, VerticalAlignment = VerticalAlignment.Center });
            FileStats.Children.Add(panel);
        }

        int plays = u?.Plays ?? 0;
        int w = u?.Wins ?? 0, l = u?.Losses ?? 0;
        Add("▶", plays.ToString());
        Add("♥", moments.ToString(), moments > 0 ? new SolidColorBrush(Color.FromRgb(0xFF, 0x5F, 0xA8)) : null);
        if (w + l > 0) Add("⚔", $"{100.0 * w / (w + l):0}%");

        // Everything else on hover.
        var lines = new List<string>
        {
            $"Played {plays} times" + (u?.Seconds is > 0 and var s ? $", {WatchedText(s)} watched" : ""),
            $"Favourite moments: {moments}",
            w + l > 0 ? $"Tournaments: {w} wins, {l} losses ({100.0 * w / (w + l):0}%), Elo {u!.Rating:0}" : "Tournaments: none yet",
            u is { Opens: > 0 } o ? $"Opened {o.Opens} times: skipped {o.Skips}, watched to the end {o.FinishRate:0}%" : "Not opened yet",
            u?.LastPlayed is { } last ? $"Last played {Ago(last)} ({last:g})" : "Never played before",
        };
        if (MediaText.Text != "") lines.Add(MediaText.Text);
        FileStats.ToolTip = string.Join("\n", lines);
        FileStats.Background = Brushes.Transparent; // so the whole line shows the tooltip
        FileStats.Visibility = Visibility.Visible;
    }

    static string WatchedText(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}m" : $"{t.Seconds}s";
    }

    static string Ago(DateTime when)
    {
        var d = DateTime.Now - when;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} min ago";
        if (d.TotalDays < 1) return $"{(int)d.TotalHours} h ago";
        if (d.TotalDays < 2) return "yesterday";
        if (d.TotalDays < 60) return $"{(int)d.TotalDays} days ago";
        return when.ToString("d");
    }

    /// <summary>t or "+ Tag": type a tag right in the info area, with a dropdown of existing tags.</summary>
    void PromptTag(MediaItem item)
    {
        if (_library == null) return;
        if (!InfoPanel.IsVisible)
        {
            // Info area hidden (e.g. fullscreen without the controller): use the dialog.
            var text = Dialogs.AskTag(this, item.Name, _library.TagCounts(), item.Tags);
            if (!string.IsNullOrWhiteSpace(text)) _library.AddTags(item, text);
            return;
        }
        if (_tagBox == null)
        {
            _tagBox = new TagBox(() => _library?.TagCounts() ?? new(), () => _current?.Tags ?? Array.Empty<string>());
            _tagBox.Committed += text =>
            {
                if (_current != null) _library?.AddTags(_current, text);
                CloseTagInput();
            };
            _tagBox.Cancelled += CloseTagInput;
            _tagBox.LostKeyboardFocus += (_, e) =>
            {
                if (e.NewFocus is DependencyObject d && IsDescendant(_tagBox, d)) return;
                if (e.NewFocus is FrameworkElement { Parent: null }) return; // the dropdown's own window
                Dispatcher.BeginInvoke(() => { if (!_tagBox.IsKeyboardFocusWithin) CloseTagInput(); },
                    System.Windows.Threading.DispatcherPriority.Input);
            };
            TagInputHost.Content = _tagBox;
        }
        _tagBox.Text = "";
        TagInputHost.Visibility = Visibility.Visible;
        AddTagButton.Visibility = Visibility.Collapsed;
        Dispatcher.BeginInvoke(_tagBox.FocusInput, System.Windows.Threading.DispatcherPriority.Input);
    }

    void CloseTagInput()
    {
        TagInputHost.Visibility = Visibility.Collapsed;
        AddTagButton.Visibility = _current == null ? Visibility.Collapsed : Visibility.Visible;
        if (TagInputHost.IsKeyboardFocusWithin) VideoHost.Focus();
    }

    static bool IsDescendant(DependencyObject root, DependencyObject d)
    {
        for (var p = d; p != null; p = VisualTreeHelper.GetParent(p) ?? LogicalTreeHelper.GetParent(p))
            if (p == root) return true;
        return false;
    }

    void TagManager_Click(object sender, RoutedEventArgs e)
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        new TagManagerWindow(_library) { Owner = this }.ShowDialog();
    }
}
