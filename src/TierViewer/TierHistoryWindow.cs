using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>One file's tier changes as a timeline (B → A → S), then each change with its date and source.</summary>
public sealed class TierHistoryWindow : Window
{
    public TierHistoryWindow(MediaItem item)
    {
        Title = "Tier history · " + item.Name;
        Width = 520;
        Height = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "TierHistory");
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("PanelBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        var muted = (Brush)Application.Current.FindResource("MutedBrush");

        var changes = CentralDb.Current.TierHistoryOf(item);
        var chain = new WrapPanel { Margin = new Thickness(14, 14, 14, 6) };
        var list = new StackPanel { Margin = new Thickness(14, 6, 14, 0) };
        if (changes.Count == 0)
        {
            chain.Children.Add(Badge(item.Stars is { } s ? Config.ByStars(s)?.Folder : null));
            list.Children.Add(new TextBlock
            {
                Text = "No tier changes recorded yet. Changes are recorded from now on, whatever changes them (rating keys, arena, undo, moving the file into another tier folder).",
                TextWrapping = TextWrapping.Wrap, Foreground = muted,
            });
        }
        else
        {
            chain.Children.Add(Badge(changes[0].From));
            foreach (var c in changes)
            {
                chain.Children.Add(new TextBlock { Text = "→", Foreground = muted, FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) });
                chain.Children.Add(Badge(c.To));
            }
            var last = changes[^1];
            list.Children.Add(new TextBlock
            {
                Text = $"{Label(last.To)} since {last.At.ToLocalTime():yyyy-MM-dd} ({Days(last.At)})",
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8),
            });
            foreach (var c in Enumerable.Reverse(changes))
                list.Children.Add(new TextBlock
                {
                    Text = $"{c.At.ToLocalTime():yyyy-MM-dd HH:mm}    {Label(c.From)} → {Label(c.To)}    {SourceText(c.Src)}",
                    Margin = new Thickness(0, 2, 0, 2),
                });
        }

        var close = new Button { Content = "Close", IsCancel = true, IsDefault = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 8, 14, 14) };
        var root = new DockPanel();
        DockPanel.SetDock(chain, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(chain);
        root.Children.Add(close);
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }

    static string Days(DateTime at)
    {
        int d = (int)(DateTime.UtcNow - at).TotalDays;
        return d == 0 ? "today" : d == 1 ? "1 day" : $"{d} days";
    }

    static string Label(string? folder) => folder == null ? "Unrated" : Config.Tiers.FirstOrDefault(t => t.Folder == folder)?.Label ?? folder;

    static string SourceText(string src) => src switch
    {
        "manual" => "rated",
        "arena" => "arena result",
        "undo" => "undo / redo",
        "cleanup" => "clean-up filter",
        "duplicates" => "duplicates",
        "tier deleted" => "tier deleted",
        "outside" => "moved outside the app",
        _ => src,
    };

    static Border Badge(string? folder)
    {
        var tier = folder == null ? null : Config.Tiers.FirstOrDefault(t => t.Folder == folder);
        return new Border
        {
            Background = Theme.TierBrush(tier?.Stars),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(0, 2, 0, 2),
            Child = new TextBlock { Text = Label(folder), FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Brushes.Black },
        };
    }
}
