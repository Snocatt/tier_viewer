using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>Library statistics: tiers, unrated, length, and what gets watched (plays and time).</summary>
public sealed class StatsWindow : Window
{
    readonly Brush _muted = (Brush)Application.Current.FindResource("MutedBrush");

    public StatsWindow(Library library)
    {
        Title = "Statistics";
        Width = 720;
        Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "Stats");
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("PanelBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");

        var central = CentralDb.Current;
        var items = library.Items;
        var usage = items.ToDictionary(i => i, i => central.UsageOf(i));
        int Plays(MediaItem i) => usage[i]?.Plays ?? 0;
        double Watched(MediaItem i) => usage[i]?.Seconds ?? 0;
        int Moments(MediaItem i) => central.MomentsOf(i).Count;
        double Length(IEnumerable<MediaItem> list) => list.Sum(i => i.Duration?.TotalSeconds ?? 0);

        var body = new StackPanel { Margin = new Thickness(18, 6, 18, 18) };
        int rated = items.Count(i => i.Stars != null);

        body.Children.Add(Heading("Library"));
        body.Children.Add(Table(new[] { "", "" }, new[]
        {
            new[] { "Files", items.Count.ToString() },
            new[] { "Rated / unrated", $"{rated} / {items.Count - rated}" },
            new[] { "Total length", Time(Length(items)) },
            new[] { "Time watched", Time(items.Sum(Watched)) },
            new[] { "Plays", items.Sum(Plays).ToString() },
            new[] { "Favourite moments (c)", items.Sum(Moments).ToString() },
        }, header: false));

        body.Children.Add(Heading("By tier"));
        var tierRows = new List<string[]>();
        foreach (var tier in Config.Tiers)
            tierRows.Add(TierRow($"{tier.Label}  {Config.StarsText(tier.Stars)}", items.Where(i => i.Stars == tier.Stars).ToList()));
        tierRows.Add(TierRow("Unrated", items.Where(i => i.Stars == null).ToList()));
        body.Children.Add(Table(new[] { "Tier", "Files", "Length", "Plays", "Watched", "Moments", "Plays / file" }, tierRows));
        body.Children.Add(Note("Plays per file shows which tiers you actually come back to."));

        body.Children.Add(Heading("Most played"));
        body.Children.Add(Table(new[] { "Name", "Tier", "Plays", "Watched" },
            items.Where(i => Plays(i) > 0).OrderByDescending(Plays).ThenByDescending(Watched).Take(10)
                 .Select(i => new[] { i.Name, i.TierLabel, Plays(i).ToString(), Time(Watched(i)) }).ToList()));

        body.Children.Add(Heading("Most favourite moments"));
        body.Children.Add(Table(new[] { "Name", "Tier", "Moments", "Plays" },
            items.Where(i => Moments(i) > 0).OrderByDescending(Moments).ThenByDescending(Plays).Take(10)
                 .Select(i => new[] { i.Name, i.TierLabel, Moments(i).ToString(), Plays(i).ToString() }).ToList()));

        body.Children.Add(Heading("Tournament record"));
        body.Children.Add(Table(new[] { "Name", "Tier", "Wins", "Losses" },
            items.Where(i => (usage[i]?.Wins ?? 0) + (usage[i]?.Losses ?? 0) > 0)
                 .OrderByDescending(i => usage[i]!.Wins).ThenBy(i => usage[i]!.Losses).Take(10)
                 .Select(i => new[] { i.Name, i.TierLabel, usage[i]!.Wins.ToString(), usage[i]!.Losses.ToString() }).ToList()));

        body.Children.Add(Heading("Tags"));
        var tagRows = items.SelectMany(i => i.Tags.Select(t => (Tag: TagDb.AsciiLower(t), Item: i)))
            .GroupBy(x => x.Tag)
            .Select(g =>
            {
                var files = g.Select(x => x.Item).Distinct().ToList();
                var rated = files.Where(i => i.Stars != null).ToList();
                int w = files.Sum(i => usage[i]?.Wins ?? 0), l = files.Sum(i => usage[i]?.Losses ?? 0);
                return (g.Key, Files: files.Count, Secs: files.Sum(Watched), Marks: files.Sum(i => central.MomentsOf(i).Count),
                        AvgTier: rated.Count > 0 ? rated.Average(i => i.Stars!.Value) : (double?)null,
                        Win: w + l > 0 ? 100.0 * w / (w + l) : (double?)null);
            })
            .OrderByDescending(x => x.Secs).ThenByDescending(x => x.Files).Take(15)
            .Select(x => new[]
            {
                "#" + x.Key, x.Files.ToString(), x.AvgTier is { } a ? AvgTierText(a) : "–", Time(x.Secs), x.Marks.ToString(),
                x.Win is { } r ? $"{r:0}%" : "–",
            }).ToList();
        body.Children.Add(Table(new[] { "Tag", "Files", "Avg tier", "Watched", "Marks", "Win %" }, tagRows));
        body.Children.Add(Note("Avg tier: the average rating of the tag's rated files, shown as the nearest tier (S+ / A- … for in-between)."));

        body.Children.Add(Heading("Rated but never played here"));
        var never = items.Where(i => i.Stars != null && Plays(i) == 0).Take(10).Select(i => new[] { i.Name, i.TierLabel }).ToList();
        body.Children.Add(Table(new[] { "Name", "Tier" }, never));
        body.Children.Add(Note("Plays and watch time are counted from now on. A play counts after 30 seconds or a third of the file."));

        var close = new Button { Content = "Close", IsCancel = true, IsDefault = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 8, 18, 14) };
        var root = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        string[] TierRow(string label, List<MediaItem> list)
        {
            int plays = list.Sum(Plays);
            return new[] { label, list.Count.ToString(), Time(Length(list)), plays.ToString(), Time(list.Sum(Watched)), list.Sum(Moments).ToString(),
                           list.Count == 0 ? "–" : (plays / (double)list.Count).ToString("0.0") };
        }
    }

    static string Time(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : t.TotalMinutes >= 1 ? $"{t.Minutes}m {t.Seconds:00}s" : $"{t.Seconds}s";
    }

    static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6),
    };

    TextBlock Note(string text) => new()
    {
        Text = text, Foreground = _muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
    };

    FrameworkElement Table(string[] columns, IList<string[]> rows, bool header = true)
    {
        if (rows.Count == 0) return Note("Nothing yet.");
        var grid = new Grid();
        for (int c = 0; c < columns.Length; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = c == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        int r = 0;
        void AddRow(string[] cells, bool isHeader)
        {
            grid.RowDefinitions.Add(new RowDefinition());
            for (int c = 0; c < cells.Length; c++)
            {
                var tb = new TextBlock
                {
                    Text = cells[c], Margin = new Thickness(c == 0 ? 0 : 18, 2, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = c == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                };
                if (isHeader) tb.Foreground = _muted;
                Grid.SetRow(tb, r);
                Grid.SetColumn(tb, c);
                grid.Children.Add(tb);
            }
            r++;
        }
        if (header) AddRow(columns, true);
        foreach (var row in rows) AddRow(row, false);
        return grid;
    }

    /// <summary>An average star count as a tier label: "A" when close, "A+" / "A-" in between.</summary>
    static string AvgTierText(double stars)
    {
        int near = (int)Math.Round(stars);
        var label = Config.ByStars(Math.Clamp(near, Config.Tiers.Min(t => t.Stars), Config.MaxStars))?.Label ?? near.ToString();
        double diff = stars - near;
        return label + (diff > 0.2 ? "+" : diff < -0.2 ? "-" : "") + $"  ({stars:0.0}★)";
    }
}
