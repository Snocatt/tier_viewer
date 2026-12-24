using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// Trophy Room: the Hall of Fame (files that held the top tier long enough or won a tournament; they stay for good),
/// the most watched tag of the week and month per tag category (with a one-click tournament), and this month's
/// promotions and demotions from the tier history.
/// </summary>
public sealed class TrophyRoomWindow : Window
{
    public const int HallOfFame = 0, Tags = 1, Moves = 2;

    readonly Library _library;
    readonly Action<string, List<MediaItem>> _tournament;
    readonly ContentControl _body = new();
    readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 12, 14, 8) };
    readonly Dictionary<string, MediaItem> _byId = new(StringComparer.Ordinal);
    readonly Brush _muted = (Brush)Application.Current.FindResource("MutedBrush");

    public TrophyRoomWindow(Library library, int page, Action<string, List<MediaItem>> tournament)
    {
        _library = library;
        _tournament = tournament;
        Title = L.T("trophyroom.Trophy Room", "Trophy Room");
        Width = 720;
        Height = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "TrophyRoom");
        ShowInTaskbar = false;
        Ui.Dress(this);

        foreach (var i in library.Items)
        {
            _byId[CentralDb.StatsId(i)] = i;
            _byId.TryAdd("key:" + i.Key, i);
        }
        Induct();

        string[] names = { L.T("trophyroom._1 Hall of Fame", "_1 Hall of Fame"), L.T("trophyroom._2 Tags of the week / month", "_2 Tags of the week / month"), L.T("trophyroom._3 Promotions and demotions", "_3 Promotions and demotions") };
        for (int n = 0; n < names.Length; n++)
        {
            int p = n;
            var b = new Button { Content = names[n], Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            b.Click += (_, _) => Show(p);
            _tabs.Children.Add(b);
        }
        var close = new Button { Content = L.T("trophyroom.Close", "Close"), IsCancel = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 8, 14, 14) };
        var root = new DockPanel();
        DockPanel.SetDock(_tabs, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(_tabs);
        root.Children.Add(close);
        root.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(14, 0, 14, 0) });
        Content = root;
        PreviewKeyDown += (_, e) =>
        {
            int k = e.Key switch { System.Windows.Input.Key.D1 or System.Windows.Input.Key.NumPad1 => 0, System.Windows.Input.Key.D2 or System.Windows.Input.Key.NumPad2 => 1, System.Windows.Input.Key.D3 or System.Windows.Input.Key.NumPad3 => 2, _ => -1 };
            if (k >= 0) { Show(k); e.Handled = true; }
        };
        Show(page);
    }

    /// <summary>Files that have held the top tier for the set number of days join the Hall of Fame.</summary>
    void Induct()
    {
        var top = Config.Tiers.OrderByDescending(t => t.Stars).FirstOrDefault();
        if (top == null) return;
        int days = Math.Max(1, Settings.Current.HallOfFameDays);
        bool any = false;
        foreach (var item in _library.Items.Where(i => i.Stars == top.Stars))
        {
            var last = CentralDb.Current.TierHistoryOf(item).LastOrDefault();
            if (last?.To == top.Folder && DateTime.UtcNow - last.At >= TimeSpan.FromDays(days))
                any |= CentralDb.Current.Induct(item, "s-tier", L.F("trophyroom.{} since {}", "{0} since {1:yyyy-MM-dd}", top.Label, last.At.ToLocalTime()));
        }
        if (any) CentralDb.Current.SaveIfChanged();
    }

    void Show(int page)
    {
        for (int i = 0; i < _tabs.Children.Count; i++)
            ((Button)_tabs.Children[i]).FontWeight = i == page ? FontWeights.Bold : FontWeights.Normal;
        _body.Content = page switch { Tags => TagsPage(), Moves => MovesPage(), _ => FamePage() };
    }

    static string TierLabel(string? folder) => folder == null ? L.T("trophyroom.Unrated", "Unrated") : Config.Tiers.FirstOrDefault(t => t.Folder == folder)?.Label ?? folder;
    static int Rank(string? folder) => Config.StarsOf(folder) ?? int.MinValue;

    UIElement FamePage()
    {
        var p = new StackPanel();
        var top = Config.Tiers.OrderByDescending(t => t.Stars).FirstOrDefault()?.Label ?? "S";
        p.Children.Add(Ui.Note(L.F("trophyroom.A file gets in by staying in {} for {} days or b", "A file gets in by staying in {0} for {1} days or by winning a tournament of 4 or more. Once in, it stays.", top, Settings.Current.HallOfFameDays)));
        var fame = CentralDb.Current.HallOfFame.OrderByDescending(f => f.Value.At).ToList();
        if (fame.Count == 0) p.Children.Add(Ui.Note(L.T("trophyroom.Nobody yet. Win a tournament, or keep a favourit", "Nobody yet. Win a tournament, or keep a favourite in the top tier.")));
        foreach (var (id, f) in fame)
        {
            var here = _byId.GetValueOrDefault(id);
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var icon = new TextBlock { Text = f.Why == "champion" ? "🏆" : "⭐", FontSize = 20, Width = 34, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = here?.Name ?? f.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            var why = f.Why == "champion" ? L.T("trophyroom.Tournament winner", "Tournament winner") + (f.Note != "" ? $" · {f.Note}" : "") : f.Note;
            text.Children.Add(new TextBlock
            {
                Text = L.F("trophyroom.{} · in since {}", "{0} · in since {1:yyyy-MM-dd}", why, f.At.ToLocalTime()) + (here == null ? L.T("trophyroom.· not in this library", " · not in this library") : here.TierLabel != "" ? L.F("trophyroom.· now {}", " · now {0}", here.TierLabel) : ""),
                Foreground = _muted,
            });
            row.Children.Add(text);
            p.Children.Add(row);
        }
        return p;
    }

    UIElement TagsPage()
    {
        var p = new StackPanel();
        p.Children.Add(Ui.Note(L.T("trophyroom.The most watched tag in each tag category, by wa", "The most watched tag in each tag category, by watch time recorded since this feature arrived. The button starts a tournament of that tag's files.")));
        Section(p, L.T("trophyroom.Tags of the week (last 7 days)", "Tags of the week (last 7 days)"), 7);
        Section(p, L.T("trophyroom.Tags of the month (last 30 days)", "Tags of the month (last 30 days)"), 30);
        return p;
    }

    void Section(StackPanel p, string title, int days)
    {
        p.Children.Add(Ui.Heading(title));
        var watched = CentralDb.Current.WatchedSince(DateTime.Now.Date.AddDays(1 - days));
        var perTag = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, s) in watched)
            if (_byId.GetValueOrDefault(id) is { } item)
                foreach (var t in item.Tags) perTag[t] = perTag.GetValueOrDefault(t) + s;
        if (perTag.Count == 0) { p.Children.Add(Ui.Note(L.T("trophyroom.Nothing watched with tags in this period yet.", "Nothing watched with tags in this period yet."))); return; }
        foreach (var group in perTag.GroupBy(kv => TagStyle.CategoryOf(kv.Key) ?? "Other").OrderBy(g => g.Key == "Other").ThenBy(g => g.Key))
        {
            var best = group.OrderByDescending(kv => kv.Value).First();
            var files = _library.Items.Where(i => i.Tags.Any(t => string.Equals(t, best.Key, StringComparison.OrdinalIgnoreCase))).ToList();
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var arena = new Button { Content = L.T("trophyroom.Tournament", "Tournament"), Padding = new Thickness(10, 2, 10, 2), IsEnabled = files.Count >= 2, ToolTip = files.Count < 2 ? L.T("trophyroom.Needs at least 2 files with this tag", "Needs at least 2 files with this tag") : null };
            arena.Click += (_, _) => { Close(); _tournament(L.F("trophyroom.Tag of the {}: #{}", "Tag of the {0}: #{1}", (days == 7 ? "week" : "month"), best.Key), files); };
            DockPanel.SetDock(arena, Dock.Right);
            row.Children.Add(arena);
            row.Children.Add(new TextBlock
            {
                Text = L.F("trophyroom.{}: #{} ({}, {} files)", "{0}:  #{1}   ({2}, {3} files)", group.Key, best.Key, (best.Value < 60 ? "under 1 min" : $"{best.Value / 60:0} min"), files.Count), VerticalAlignment = VerticalAlignment.Center,
            });
            p.Children.Add(row);
        }
    }

    UIElement MovesPage()
    {
        var p = new StackPanel();
        var start = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1).ToUniversalTime();
        p.Children.Add(Ui.Note(L.F("trophyroom.Net tier change of each file since {}, from the", "Net tier change of each file since {0:MMMM d}, from the tier history.", start.ToLocalTime())));
        var moves = new List<(MediaItem Item, string? From, string? To, DateTime At)>();
        foreach (var item in _library.Items)
        {
            var month = CentralDb.Current.TierHistoryOf(item).Where(c => c.At >= start).ToList();
            if (month.Count == 0 || month[0].From == month[^1].To) continue;
            moves.Add((item, month[0].From, month[^1].To, month[^1].At));
        }
        void List(string title, IEnumerable<(MediaItem Item, string? From, string? To, DateTime At)> rows)
        {
            p.Children.Add(Ui.Heading(title));
            int n = 0;
            foreach (var (item, from, to, at) in rows)
            {
                n++;
                p.Children.Add(new TextBlock { Text = $"{TierLabel(from)} → {TierLabel(to)}    {item.Name}    ({L.Day(at.ToLocalTime())})", TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 2) });
            }
            if (n == 0) p.Children.Add(Ui.Note(L.T("trophyroom.None this month.", "None this month.")));
        }
        List(L.T("trophyroom.Promotions", "Promotions"), moves.Where(m => Rank(m.To) > Rank(m.From)).OrderByDescending(m => Rank(m.To) - (long)Rank(m.From)).ThenByDescending(m => m.At));
        List(L.T("trophyroom.Demotions", "Demotions"), moves.Where(m => Rank(m.To) < Rank(m.From)).OrderBy(m => Rank(m.To) - (long)Rank(m.From)).ThenByDescending(m => m.At));
        return p;
    }
}
