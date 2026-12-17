using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// One screen: how the library is spread over the tiers, the tags you like most, and how many files each
/// clean-up preset finds (press its number to show them in the list).
/// </summary>
public sealed class DashboardWindow : Window
{
    readonly Brush _muted = (Brush)Application.Current.FindResource("MutedBrush");
    readonly List<(string Name, string Query)> _presets;
    readonly Action<string> _apply;

    public DashboardWindow(Library library, IEnumerable<(string Name, string Query)> presets, Action<string> applyFilter)
    {
        _presets = presets.ToList();
        _apply = applyFilter;
        Title = L.T("dashboard.Dashboard", "Dashboard");
        Width = 900;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "Dashboard");
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("BgBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");

        var items = library.Items;
        var central = CentralDb.Current;
        var grid = new Grid { Margin = new Thickness(18) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(18) });
        grid.RowDefinitions.Add(new RowDefinition());

        // Headline numbers.
        double secs = items.Sum(i => central.UsageOf(i)?.Seconds ?? 0);
        int rated = items.Count(i => i.Stars != null);
        var head = new WrapPanel();
        void Big(string value, string label)
        {
            var p = new StackPanel { Margin = new Thickness(0, 0, 36, 0) };
            p.Children.Add(new TextBlock { Text = value, FontSize = 26, FontWeight = FontWeights.SemiBold });
            p.Children.Add(new TextBlock { Text = label, Foreground = _muted });
            head.Children.Add(p);
        }
        Big(items.Count.ToString(), "files");
        Big(items.Count == 0 ? "–" : $"{100.0 * rated / items.Count:0}%", "rated");
        Big(TimeSpan.FromSeconds(secs).TotalHours >= 1 ? $"{TimeSpan.FromSeconds(secs).TotalHours:0.#} h" : L.F("dashboard.{} min", "{0:0} min", secs / 60), "watched");
        Big(items.Sum(i => central.MomentsOf(i).Count).ToString(), L.T("dashboard.favourite moments", "favourite moments"));
        Big(items.Sum(i => central.UsageOf(i)?.Wins ?? 0).ToString(), L.T("dashboard.tournament matches", "tournament matches"));
        Grid.SetColumnSpan(head, 3);
        grid.Children.Add(head);

        // Tier distribution.
        var tiers = Card(L.T("dashboard.Tiers", "Tiers"));
        int max = Math.Max(1, Config.Tiers.Select(t => items.Count(i => i.Stars == t.Stars)).DefaultIfEmpty(0).Max());
        max = Math.Max(max, items.Count(i => i.Stars == null));
        foreach (var t in Config.Tiers.OrderByDescending(t => t.Stars))
            tiers.Children.Add(Bar(t.Label, items.Count(i => i.Stars == t.Stars), max, Theme.TierBrush(t.Stars)));
        tiers.Children.Add(Bar("?", items.Count(i => i.Stars == null), max, Theme.TierBrush(null)));
        Place(grid, tiers.Parent as Border, 2, 0);

        // Right column: favourite tags, then clean-up candidates.
        var right = new StackPanel();
        var tags = Card(L.T("dashboard.Favourite tags (by time watched)", "Favourite tags (by time watched)"), right);
        var tagStats = items.SelectMany(i => i.Tags.Select(t => (Tag: TagDb.AsciiLower(t), Item: i))).GroupBy(x => x.Tag)
            .Select(g =>
            {
                var files = g.Select(x => x.Item).Distinct().ToList();
                int w = files.Sum(i => central.UsageOf(i)?.Wins ?? 0), l = files.Sum(i => central.UsageOf(i)?.Losses ?? 0);
                return (Tag: g.Key, Files: files.Count, Secs: files.Sum(i => central.UsageOf(i)?.Seconds ?? 0),
                        Win: w + l > 0 ? L.F("dashboard.{}% wins", "{0:0}% wins", 100.0 * w / (w + l)) : "");
            })
            .OrderByDescending(x => x.Secs).ThenByDescending(x => x.Files).Take(6).ToList();
        double tagMax = Math.Max(1, tagStats.Select(x => x.Secs).DefaultIfEmpty(0).Max());
        foreach (var x in tagStats)
            tags.Children.Add(Bar("#" + x.Tag, x.Secs, tagMax, TagStyle.ColorOf(x.Tag) ?? (Brush)Application.Current.FindResource("AccentBrush"),
                L.F("dashboard.{} · {} files {}", "{0}  ·  {1} files  {2}", (x.Secs >= 3600 ? $"{x.Secs / 3600:0.#} h" : $"{x.Secs / 60:0} min"), x.Files, x.Win), labelWidth: 120));
        if (tagStats.Count == 0) tags.Children.Add(new TextBlock { Text = L.T("dashboard.No tags yet.", "No tags yet."), Foreground = _muted });

        var clean = Card(L.T("dashboard.Clean-up candidates (press the number to list th", "Clean-up candidates (press the number to list them)"), right);
        int n = 0;
        foreach (var (name, query) in _presets)
        {
            int count = items.Count(i => query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => PlaylistView.WordMatches(i, w)));
            string key = ++n <= 9 ? n.ToString() : n == 10 ? "0" : "";
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            var c = new TextBlock { Text = count.ToString(), FontWeight = FontWeights.SemiBold, Foreground = count > 0 ? Foreground : _muted };
            DockPanel.SetDock(c, Dock.Right);
            row.Children.Add(c);
            row.Children.Add(new TextBlock { Text = $"{key}   {name}" });
            string q = query;
            row.MouseLeftButtonUp += (_, _) => Pick(q);
            clean.Children.Add(row);
        }
        Place(grid, right, 2, 2);

        var scroll = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Content = scroll;
        PreviewKeyDown += (_, e) =>
        {
            int? d = e.Key switch { >= Key.D0 and <= Key.D9 => e.Key - Key.D0, >= Key.NumPad0 and <= Key.NumPad9 => e.Key - Key.NumPad0, _ => null };
            if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
            if (d is not { } digit) return;
            int index = digit == 0 ? 9 : digit - 1;
            if (index < _presets.Count) { Pick(_presets[index].Query); e.Handled = true; }
        };
    }

    void Pick(string query)
    {
        _apply(query);
        Close();
    }

    StackPanel Card(string title, Panel? into = null)
    {
        var inner = new StackPanel();
        inner.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        var border = new Border
        {
            Child = inner, Background = (Brush)Application.Current.FindResource("PanelBrush"), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 18), VerticalAlignment = VerticalAlignment.Top,
        };
        into?.Children.Add(border);
        return inner;
    }

    static void Place(Grid grid, UIElement? element, int row, int column)
    {
        if (element == null) return;
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    FrameworkElement Bar(string label, double value, double max, Brush color, string? text = null, double labelWidth = 34)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(text == null ? 40 : 190) });
        var name = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Foreground = color, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        g.Children.Add(name);
        var track = new Grid();
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, value / max), GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1 - value / max), GridUnitType.Star) });
        var fill = new Border { Background = color, CornerRadius = new CornerRadius(3), Height = 16, Opacity = 0.85 };
        track.Children.Add(fill);
        var caption = new TextBlock { Text = text ?? value.ToString("0"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = _muted, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(caption, 2);
        g.Children.Add(caption);
        Grid.SetColumn(track, 1);
        g.Children.Add(track);
        return g;
    }
}
