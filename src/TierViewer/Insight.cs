using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TierViewer;

/// <summary>One Insight group: files picked by a rule, each with a short reason ("21 plays").</summary>
public sealed record InsightGroup(string Id, string Section, string Title, string Description, List<(MediaItem Item, string Why)> Items);

/// <summary>A "next steps" card on the home screen: one thing worth doing now for one stage of the flow.</summary>
public sealed record HomeStep(string Stage, string Headline, string Hint, string Button, string Key, Action Run);

/// <summary>A tool tile at the bottom of the home screen.</summary>
public sealed record HomeTool(string Name, string Hint, string Key, Action Run);

/// <summary>Insight groups, built from play statistics, the tier history and the arena record (CentralDb).
/// Sections: Enjoy (gold), Rediscover (blue), Re-rate (orange). Empty groups are left out.</summary>
public static partial class Insight
{
    public static readonly (string Name, string Color)[] Sections = { ("Read", "#5FC48A"), ("Enjoy", "#D4A63F"), ("Rediscover", "#4A9EFF"), ("Re-rate", "#F08A3C") };

    public static List<InsightGroup> Build(IReadOnlyCollection<MediaItem> items)
    {
        var db = CentralDb.Current;
        int top = Config.Tiers.Count > 0 ? Config.Tiers.Max(t => t.Stars) : 5;
        var now = DateTime.Now;
        CentralDb.Usage? U(MediaItem i) => db.UsageOf(i);
        int Marks(MediaItem i) => db.MomentsOf(i).Count;
        static string Plays(int n) => n == 1 ? L.T("insight.1 play", "1 play") : L.F("insight.{} plays", "{0} plays", n);
        var groups = new List<InsightGroup>();
        void Add(string id, string section, string title, string desc, IEnumerable<(MediaItem, string)> list)
        {
            var l = list.ToList();
            if (l.Count > 0) groups.Add(new InsightGroup(id, section, title, desc, l));
        }

        AddReading(items, Add);

        // ---- Enjoy ----
        Add("favorites", "Enjoy", L.T("insight.Your Favorites", "Your Favorites"), L.T("insight.Played the most, watched to the end, or marked w", "Played the most, watched to the end, or marked with favourite moments."),
            items.Select(i => (i, u: U(i), m: Marks(i)))
                .Where(x => (x.u?.Plays ?? 0) >= 2 || x.m > 0)
                .OrderByDescending(x => (x.u?.Plays ?? 0) + 2 * (x.u?.Finished ?? 0) + 3 * x.m)
                .Select(x => (x.i, string.Join(" · ", new[] { (x.u?.Plays ?? 0) > 0 ? Plays(x.u!.Plays) : "", x.m > 0 ? (x.i.IsVolume ? (x.m == 1 ? L.T("insight.favPage1", "1 favourite page") : L.F("insight.favPages", "{0} favourite pages", x.m)) : L.F("insight.{} moment{}", "{0} moment{1}", x.m, (x.m == 1 ? "" : "s"))) : "" }.Where(s => s != "")))));

        var yearAgo = now.Date.AddYears(-1).ToString("yyyy-MM-dd");
        if (db.Daily.TryGetValue(yearAgo, out var day) && day.Count > 0)
            Add("onthisday", "Enjoy", L.T("insight.On This Day", "On This Day"), L.F("insight.What you watched on {}.", "What you watched on {0:MMMM d, yyyy}.", now.AddYears(-1)),
                items.Select(i => (i, s: day.GetValueOrDefault(CentralDb.StatsId(i)))).Where(x => x.s > 0)
                    .OrderByDescending(x => x.s).Select(x => (x.i, x.s < 60 ? L.T("insight.a year ago", "a year ago") : L.F("insight.a year ago · {} min", "a year ago · {0:0} min", x.s / 60))));

        // The same few for the whole day (seeded by the date), not played in the last week if possible.
        int seed = 17;
        foreach (var ch in now.ToString("yyyyMMdd")) seed = seed * 31 + ch;
        var rnd = new Random(seed);
        var fresh = items.Where(i => U(i)?.LastPlayed is not { } last || (now - last).TotalDays > 7).ToList();
        var pool = fresh.Count >= 5 ? fresh : items.ToList();
        Add("random", "Enjoy", L.T("insight.Random Pick", "Random Pick"), L.T("insight.A few random picks, new every day.", "A few random picks, new every day."),
            pool.OrderBy(i => i.Number).OrderBy(_ => rnd.Next()).Take(5).Select(i => (i, i.Stars == null ? L.T("list.unrated", "unrated") : L.F("insight.{} tier", "{0} tier", i.TierLabel))));

        // ---- Rediscover ----
        Add("gems", "Rediscover", L.T("insight.Forgotten Gems", "Forgotten Gems"), L.T("insight.Your top tiers, not played for over 2 months.", "Your top tiers, not played for over 2 months."),
            items.Where(i => i.Stars >= top - 1)
                .Select(i => (i, last: U(i)?.LastPlayed))
                .Where(x => x.last is not { } l || (now - l).TotalDays > 60)
                .OrderBy(x => x.last == null).ThenBy(x => x.last)
                .Select(x => (x.i, x.last is { } l ? L.F("insight.{} days ago", "{0:0} days ago", (now - l).TotalDays) : L.T("insight.not played here yet", "not played here yet"))));

        Add("never", "Rediscover", L.T("insight.Never Watched", "Never Watched"), L.T("insight.Never played in Tier Player yet. Newest first.", "Never played in Tier Player yet. Newest first."),
            items.Where(i => U(i) is not { } u || (u.Plays == 0 && u.Opens == 0 && u.Seconds < 1))
                .OrderByDescending(i => i.Modified)
                .Select(i => (i, L.F("insight.added", "added {0}", i.Modified.Year == now.Year ? L.Day(i.Modified) : L.Month(i.Modified)))));

        // ---- Re-rate ----
        Add("rising", "Re-rate", L.T("insight.Rising Stars", "Rising Stars"), L.T("insight.Not in the top tier, but you keep coming back. P", "Not in the top tier, but you keep coming back. Promote?"),
            items.Where(i => i.Stars != top && (U(i)?.Plays ?? 0) >= 3)
                .OrderByDescending(i => U(i)!.Plays).Select(i => (i, Plays(U(i)!.Plays))));

        var fading = items.Where(i => i.Stars == top && U(i) is { } u &&
                                      ((u.Opens >= 3 && u.FinishRate < 40) || (u.Skips >= 2 && u.Skips > u.Finished)))
            .ToList();
        Add("fading", "Re-rate", L.T("insight.Fading Stars", "Fading Stars"), L.T("insight.Top tier, but often left early or skipped. Still", "Top tier, but often left early or skipped. Still deserved?"),
            fading.OrderBy(i => U(i)!.FinishRate ?? 100).Select(i => (i, U(i)!.Opens >= 3 && U(i)!.FinishRate < 40
                ? L.F("insight.{}% completed", "{0:0}% completed", U(i)!.FinishRate) : L.F("insight.skipped {}×", "skipped {0}×", U(i)!.Skips))));

        Add("underdogs", "Re-rate", L.T("insight.Underdogs", "Underdogs"), L.T("insight.Low tier or unrated, but winning in the arena.", "Low tier or unrated, but winning in the arena."),
            items.Where(i => (i.Stars == null || i.Stars <= top - 2) && U(i) is { } u && u.Wins + u.Losses >= 3
                             && (PlaylistView.WinRate(i) >= 60 || u.Rating >= 1550))
                .OrderByDescending(i => U(i)!.Rating)
                .Select(i => (i, L.F("insight.win {}% · Elo {}", "win {0:0}% · Elo {1:0}", PlaylistView.WinRate(i), U(i)!.Rating))));

        var fadingSet = fading.ToHashSet();
        Add("skips", "Re-rate", L.T("insight.Skip Often", "Skip Often"), L.T("insight.Usually left within the first 10 seconds.", "Usually left within the first 10 seconds."),
            items.Where(i => !fadingSet.Contains(i) && U(i) is { } u && u.Skips >= 2 && u.Skips > u.Finished)
                .OrderByDescending(i => U(i)!.Skips).Select(i => (i, L.F("insight.skipped {}×", "skipped {0}×", U(i)!.Skips))));

        return groups;
    }

    /// <summary>One line for the folder-open nudge, e.g. "12 rising stars · 40 never watched".</summary>
    public static string Summary(List<InsightGroup> groups)
    {
        var parts = groups.Where(g => g.Section != "Enjoy").Take(3).Select(g => $"{g.Items.Count} {g.Title.ToLowerInvariant()}").ToList();
        return parts.Count == 0 ? "" : string.Join(" · ", parts);
    }
}

/// <summary>The Insight screen: large (cover cards, the home screen in the video area) or compact (rows, the side panel tab).</summary>
public sealed class InsightView : UserControl
{
    readonly bool _compact;
    readonly StackPanel _body = new();
    readonly HashSet<string> _expanded = new();
    int _generation;
    static readonly SemaphoreSlim Throttle = new(2);
    const int Shown = 5, CardWidth = 208, CoverHeight = 117;

    public event Action<InsightGroup, MediaItem?>? PlayRequested;
    public event Action<InsightGroup>? TournamentRequested;
    public event Action<InsightGroup>? RerateRequested;

    /// <summary>Hover preview for the cover cards (large view only); null = none.</summary>
    public CardPreview? Preview { get; set; }
    public void StopPreview() => Preview?.Stop();

    /// <summary>The hotkey shown in the hints ("i").</summary>
    public string HomeKey { get; set; } = "";

    /// <summary>Large view only: the "next steps" row at the top and the tools row at the bottom.</summary>
    public List<HomeStep> Steps { get; set; } = new();
    public List<HomeTool> Tools { get; set; } = new();

    /// <summary>The list has both videos and comics: a switch All / Videos / Comics shows at the top (Settings.InsightKind).</summary>
    public bool MixedKinds { get; set; }
    public event Action? KindChanged;

    UIElement KindSwitch()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, _compact ? 4 : 0, 0, _compact ? 2 : 8) };
        foreach (var (kind, label) in new[] { ("all", L.T("insight.kindAll", "All")), ("video", L.T("insight.kindVideos", "Videos")), ("comic", L.T("insight.kindComics", "Comics")) })
        {
            bool on = Settings.Current.InsightKind == kind;
            var b = new Button
            {
                Content = label, Style = (Style)Application.Current.FindResource("FlatButton"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0),
                BorderBrush = on ? Find("AccentBrush") : Find("BorderBrush"), BorderThickness = new Thickness(1), Focusable = false,
            };
            string k = kind;
            b.Click += (_, _) => { Settings.Current.InsightKind = k; Settings.Current.Save(); KindChanged?.Invoke(); };
            row.Children.Add(b);
        }
        return row;
    }

    public InsightView(bool compact)
    {
        _compact = compact;
        Background = compact ? Find("PanelBrush") : Find("BgBrush");
        Foreground = Find("TextBrush");
        Focusable = false;
        _body.Margin = compact ? new Thickness(14, 6, 10, 16) : new Thickness(36, 26, 24, 36);
        var scroll = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        scroll.ScrollChanged += (_, e) => { if (e.VerticalChange != 0) StopPreview(); };
        Content = scroll;
        IsVisibleChanged += (_, _) => { if (!IsVisible) StopPreview(); };
    }

    static Brush Find(string key) => (Brush)Application.Current.FindResource(key);
    static SolidColorBrush Hex(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    List<InsightGroup> _groups = new();

    void Render()
    {
        StopPreview();
        var groups = _groups;
        int fileCount = _fileCount;
        _generation++;
        _body.Children.Clear();
        if (!_compact)
        {
            _body.Children.Add(new TextBlock { Text = L.T("insight.Insight", "Insight"), FontSize = 30, FontWeight = FontWeights.SemiBold });
            var hint = L.F("insight.{} files. Click a cover to play its group from t", "{0} files. Click a cover to play its group from there.", fileCount);
            if (HomeKey != "") hint += L.F("insight.{} opens this screen again.", "  {0} opens this screen again.", HomeKey);
            _body.Children.Add(new TextBlock { Text = hint, Foreground = Find("MutedBrush"), FontSize = 14, Margin = new Thickness(0, 2, 0, 8), TextWrapping = TextWrapping.Wrap });
            if (MixedKinds) _body.Children.Add(KindSwitch());
            if (Steps.Count > 0)
            {
                _body.Children.Add(Heading(L.T("insight.NEXT STEPS", "NEXT STEPS"), Find("AccentBrush")));
                var row = new UniformGrid { Rows = 1, Columns = Steps.Count, Margin = new Thickness(0, 6, 0, 0) };
                foreach (var s in Steps) row.Children.Add(Tile(s.Stage.ToUpperInvariant(), s.Headline, s.Hint, $"{s.Button}{(s.Key != "" ? " · " + s.Key : "")}", s.Run));
                _body.Children.Add(row);
            }
        }
        if (_compact && MixedKinds) _body.Children.Add(KindSwitch());
        if (groups.Count == 0)
            _body.Children.Add(new TextBlock { Text = L.T("insight.Nothing to show yet. Play a few files and come b", "Nothing to show yet. Play a few files and come back."), Foreground = Find("MutedBrush"), Margin = new Thickness(0, 12, 0, 0) });
        foreach (var (section, color) in Insight.Sections)
        {
            var list = groups.Where(g => g.Section == section).ToList();
            if (list.Count == 0) continue;
            var brush = Hex(color);
            _body.Children.Add(Heading(L.T("insight.section." + section, section).ToUpperInvariant(), brush));
            foreach (var g in list) _body.Children.Add(GroupBox(g, brush));
        }
        if (!_compact && Tools.Count > 0)
        {
            _body.Children.Add(Heading(L.T("insight.TOOLS", "TOOLS"), Find("MutedBrush")));
            var row = new UniformGrid { Columns = Math.Min(Tools.Count, 3), Margin = new Thickness(0, 6, 0, 0) };
            foreach (var t in Tools) row.Children.Add(Tile(null, t.Name, t.Hint, t.Key, t.Run));
            _body.Children.Add(row);
        }
    }

    UIElement Heading(string text, Brush brush)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, _compact ? 14 : 26, 0, 2) };
        head.Children.Add(new Border { Width = 4, Height = _compact ? 14 : 18, Background = brush, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 8, 0) });
        head.Children.Add(new TextBlock { Text = text, Foreground = brush, FontWeight = FontWeights.Bold, FontSize = _compact ? 12 : 14, VerticalAlignment = VerticalAlignment.Center });
        return head;
    }

    /// <summary>A clickable card for a next step or a tool: small stage label, headline, hint, action and key.</summary>
    static UIElement Tile(string? stage, string headline, string hint, string action, Action run)
    {
        var text = new StackPanel();
        if (stage != null) text.Children.Add(new TextBlock { Text = stage, Foreground = Find("AccentBrush"), FontSize = 11, FontWeight = FontWeights.Bold });
        text.Children.Add(new TextBlock { Text = headline, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) });
        text.Children.Add(new TextBlock { Text = hint, Foreground = Find("MutedBrush"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        if (action != "") text.Children.Add(new TextBlock { Text = action, Foreground = Find("AccentBrush"), FontSize = 12.5, Margin = new Thickness(0, 6, 0, 0) });
        var card = new Border
        {
            Child = text, Background = Find("CardBrush"), BorderBrush = Find("BorderBrush"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 9, 12, 10), Margin = new Thickness(0, 0, 10, 10), Cursor = Cursors.Hand,
        };
        card.MouseEnter += (_, _) => card.Background = Find("HoverBrush");
        card.MouseLeave += (_, _) => card.Background = Find("CardBrush");
        card.MouseLeftButtonUp += (_, _) => run();
        return card;
    }

    UIElement GroupBox(InsightGroup g, Brush accent)
    {
        var box = new StackPanel { Margin = new Thickness(0, _compact ? 8 : 14, 0, 0), Background = Brushes.Transparent };
        var header = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Hidden };
        DockPanel.SetDock(buttons, Dock.Right);
        Button Btn(string text, string tip, Action click, bool enabled = true)
        {
            var b = new Button
            {
                Content = text, ToolTip = tip, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(_compact ? 6 : 10, 1, _compact ? 6 : 10, 1),
                Style = (Style)Application.Current.FindResource("FlatButton"), IsEnabled = enabled, Focusable = false,
            };
            b.Click += (_, _) => click();
            return b;
        }
        buttons.Children.Add(Btn(L.T("insight.▶ Play", "▶ Play"), L.T("insight.Play only this group", "Play only this group"), () => PlayRequested?.Invoke(g, null)));
        buttons.Children.Add(Btn(L.T("insight.Tournament", "Tournament"), g.Items.Count < 2 ? L.T("insight.Needs at least 2 files", "Needs at least 2 files") : L.T("insight.A tournament with these files", "A tournament with these files"), () => TournamentRequested?.Invoke(g), g.Items.Count >= 2));
        buttons.Children.Add(Btn(L.T("insight.Re-rate", "Re-rate"), L.T("insight.Play these one by one: rating one moves on to th", "Play these one by one: rating one moves on to the next"), () => RerateRequested?.Invoke(g)));
        header.Children.Add(buttons);
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = _compact ? 14 : 18, FontWeight = FontWeights.SemiBold };
        title.Inlines.Add(new System.Windows.Documents.Run(g.Title));
        title.Inlines.Add(new System.Windows.Documents.Run($" · {g.Items.Count}") { Foreground = Find("MutedBrush"), FontWeight = FontWeights.Normal });
        header.Children.Add(title);
        box.Children.Add(header);
        box.Children.Add(new TextBlock { Text = g.Description, Foreground = Find("MutedBrush"), FontSize = _compact ? 11.5 : 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 6) });
        box.MouseEnter += (_, _) => buttons.Visibility = Visibility.Visible;
        box.MouseLeave += (_, _) => buttons.Visibility = Visibility.Hidden;

        bool all = _expanded.Contains(g.Id);
        var shown = all ? g.Items : g.Items.Take(Shown).ToList();
        Panel items = _compact ? new StackPanel() : new WrapPanel();
        foreach (var (item, why) in shown) items.Children.Add(_compact ? Row(g, item, why) : Card(g, item, why, accent));
        box.Children.Add(items);
        if (g.Items.Count > Shown)
        {
            var more = new TextBlock
            {
                Text = all ? L.T("insight.Show fewer ▴", "Show fewer ▴") : L.F("insight.Show all {} ▾", "Show all {0} ▾", g.Items.Count), Foreground = accent, Cursor = Cursors.Hand,
                Margin = new Thickness(0, 4, 0, 0), FontSize = _compact ? 12 : 13, HorizontalAlignment = HorizontalAlignment.Left,
            };
            more.MouseLeftButtonUp += (_, _) => { if (!_expanded.Remove(g.Id)) _expanded.Add(g.Id); Render(); };
            box.Children.Add(more);
        }
        return box;
    }

    int _fileCount;
    public void Show(List<InsightGroup> groups, int fileCount, bool keepScroll = false)
    {
        _fileCount = fileCount;
        var sv = (ScrollViewer)Content;
        double at = sv.VerticalOffset;
        _groups = groups;
        Render();
        if (keepScroll) sv.ScrollToVerticalOffset(at);
    }

    static Border TierBadge(MediaItem item, double size) => new()
    {
        Background = Theme.TierBrush(item.Stars), CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 0, 5, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = item.Stars == null ? "–" : item.TierLabel, FontWeight = FontWeights.Bold, FontSize = size, Foreground = Find("BgBrush") },
    };

    UIElement Row(InsightGroup g, MediaItem item, string why)
    {
        var row = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 1, 0, 1), ToolTip = item.Name };
        var reason = new TextBlock { Text = why, Foreground = Find("MutedBrush"), FontSize = 11.5, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(reason, Dock.Right);
        row.Children.Add(reason);
        var badge = TierBadge(item, 11);
        badge.Margin = new Thickness(0, 0, 8, 0);
        badge.MinWidth = 20;
        DockPanel.SetDock(badge, Dock.Left);
        row.Children.Add(badge);
        row.Children.Add(new TextBlock { Text = item.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0, 3, 0, 3) });
        row.MouseEnter += (_, _) => row.Background = Find("HoverBrush");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, _) => PlayRequested?.Invoke(g, item);
        return row;
    }

    /// <summary>A card without pictures (Preferences: file names only): tier, reason and length on top, the name below.</summary>
    UIElement NameCard(InsightGroup g, MediaItem item, string why, Brush accent)
    {
        var top = new DockPanel { Margin = new Thickness(8, 8, 8, 0) };
        var badge = TierBadge(item, 12);
        badge.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(badge, Dock.Left);
        top.Children.Add(badge);
        if (item.DurationText != "")
        {
            var len = new TextBlock { Text = item.DurationText, Foreground = Find("MutedBrush"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(len, Dock.Right);
            top.Children.Add(len);
        }
        top.Children.Add(new TextBlock { Text = why, Foreground = Find("MutedBrush"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        var stack = new StackPanel();
        stack.Children.Add(top);
        stack.Children.Add(new TextBlock
        {
            Text = item.Name, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Height = 40, FontSize = 14,
            Margin = new Thickness(8, 6, 8, 8), ToolTip = item.Name,
        });
        var card = new Border
        {
            Width = CardWidth + 2, Margin = new Thickness(0, 0, 14, 14), Background = Find("PanelBrush"), BorderBrush = Find("BorderBrush"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand, Child = stack,
        };
        card.MouseEnter += (_, _) => card.BorderBrush = accent;
        card.MouseLeave += (_, _) => card.BorderBrush = Find("BorderBrush");
        card.MouseLeftButtonUp += (_, _) => PlayRequested?.Invoke(g, item);
        return card;
    }

    UIElement Card(InsightGroup g, MediaItem item, string why, Brush accent)
    {
        if (!Modes.Thumbnails) return NameCard(g, item, why, accent);
        var cover = new Image { Stretch = Stretch.UniformToFill, Width = CardWidth, Height = CoverHeight };
        var coverBox = new Grid { Width = CardWidth, Height = CoverHeight, Background = Find("CardBrush"), ClipToBounds = true };
        coverBox.Children.Add(new TextBlock
        {
            Text = item.Stars == null ? "?" : item.TierLabel, FontSize = 40, FontWeight = FontWeights.Bold, Opacity = 0.25,
            Foreground = Theme.TierBrush(item.Stars), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        coverBox.Children.Add(cover);
        var badge = TierBadge(item, 12);
        badge.HorizontalAlignment = HorizontalAlignment.Left;
        badge.VerticalAlignment = VerticalAlignment.Top;
        badge.Margin = new Thickness(6);
        coverBox.Children.Add(badge);
        coverBox.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x0F, 0x14, 0x1C)), CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 1, 6, 2),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6),
            Child = new TextBlock { Text = why, FontSize = 12, Foreground = Brushes.White },
        });
        if (item.DurationText != "")
            coverBox.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x0F, 0x14, 0x1C)), CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 1, 5, 2),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6),
                Child = new TextBlock { Text = item.DurationText, FontSize = 11, Foreground = Brushes.White },
            });
        var stack = new StackPanel();
        stack.Children.Add(coverBox);
        stack.Children.Add(new TextBlock
        {
            Text = item.Name, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 38, FontSize = 13,
            Margin = new Thickness(8, 6, 8, 8), ToolTip = item.Name,
        });
        var card = new Border
        {
            Width = CardWidth + 2, Margin = new Thickness(0, 0, 14, 14), Background = Find("PanelBrush"), BorderBrush = Find("BorderBrush"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand, Child = stack, ClipToBounds = true,
        };
        card.MouseEnter += (_, _) => card.BorderBrush = accent;
        card.MouseLeave += (_, _) => card.BorderBrush = Find("BorderBrush");
        card.MouseLeftButtonUp += (_, _) => PlayRequested?.Invoke(g, item);
        card.MouseEnter += (_, _) => Preview?.Enter(card, coverBox, item, () => PlayRequested?.Invoke(g, item));
        card.MouseLeave += (_, _) => Preview?.Leave(card);
        LoadCover(item, cover);
        return card;
    }

    /// <summary>Cover picture: the online thumbnail, else the first favourite-moment picture, else the Windows thumbnail.</summary>
    void LoadCover(MediaItem item, Image target)
    {
        if (item.IsOnline)
        {
            if (item.CoverUrl == "") return;
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.UriSource = new Uri(item.CoverUrl);
                b.DecodePixelWidth = CardWidth;
                b.EndInit();
                target.Source = b;
            }
            catch { }
            return;
        }
        if (item.IsVolume)
        {
            // A comic volume: its first page, whole (a cover is taller than the card).
            target.Stretch = Stretch.Uniform;
            var key = VolumeThumbs.Key(item, 0, 256);
            if (VolumeThumbs.TryCached(key, out var cached)) { target.Source = cached; return; }
            int g = _generation;
            _ = Task.Run(() =>
            {
                if (g != _generation) return;
                var p = VolumeThumbs.Cover(item, 256);
                if (p != null) Dispatcher.BeginInvoke(() => target.Source = p);
            });
            return;
        }
        var moments = CentralDb.Current.MomentsOf(item);
        if (moments.Count > 0 && MainWindow.MomentFile(item, moments[0]) is var file && File.Exists(file))
        {
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.UriSource = new Uri(file);
                b.DecodePixelWidth = CardWidth;
                b.EndInit();
                target.Source = b;
                return;
            }
            catch { }
        }
        if (ShellThumb.TryCached(item.FullPath, out var pic)) { target.Source = pic; return; }
        int gen = _generation;
        var path = item.FullPath;
        _ = Task.Run(() =>
        {
            Throttle.Wait();
            BitmapSource? p;
            try { if (gen != _generation) return; p = ShellThumb.Get(path, 256); }
            finally { Throttle.Release(); }
            if (p != null) Dispatcher.BeginInvoke(() => target.Source = p);
        });
    }
}
