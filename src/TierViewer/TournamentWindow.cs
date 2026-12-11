using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace TierViewer;

public enum TournamentMode { Random, Promotion, Relegation, Tags }

/// <summary>Two files side by side; pick the better one with ← / →. Shows wins and losses; tiers only change when you change them.</summary>
public sealed class TournamentWindow : Window
{
    readonly Library _library;
    readonly Tournament _t;
    readonly TournamentMode _mode;
    readonly Side[] _sides = new Side[2];
    readonly TextBlock _round = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly ProgressBar _progress = new() { Height = 8, Width = 320, Margin = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly Button _undo = new() { Content = "↑ Previous match", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 3, 10, 3) };
    readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly Grid _matchView = new();
    readonly Border _body = new() { Margin = new Thickness(16, 0, 16, 0) };
    int _audible;
    readonly Stack<double> _points = new();
    readonly Dictionary<MediaItem, string>? _labels;
    /// <summary>Tag vs tag shows "#tag · file"; other kinds just the file name.</summary>
    string Display(MediaItem item) => _labels?.GetValueOrDefault(item) is { } tag ? $"{tag}   ·   {item.Name}" : item.Name;
    readonly int _matchesTotal;
    int _played;

    sealed class Side
    {
        public required WindowsFormsHost Host;
        public required System.Windows.Forms.Panel Panel;
        public Mpv? Mpv;
        public readonly TextBlock Name = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        public readonly TextBlock Info = new() { Opacity = 0.7 };
        public readonly StackPanel Tiers = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        public readonly Button Pick = new() { FontSize = 16, Padding = new Thickness(0, 8, 0, 8), Margin = new Thickness(0, 8, 0, 0) };
        public MediaItem? Item;
    }

    public TournamentWindow(Library library, List<MediaItem> entries, TournamentMode mode, string title, Dictionary<MediaItem, string>? labels = null)
    {
        _labels = labels;
        _library = library;
        _mode = mode;
        _t = new Tournament(entries);
        _matchesTotal = Math.Max(1, entries.Count - 1);
        Title = $"Tournament · {title}";
        Width = 1280;
        Height = 780;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("BgBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        _progress.Background = (Brush)Application.Current.FindResource("PanelBrush");
        _progress.Foreground = (Brush)Application.Current.FindResource("AccentBrush");
        _progress.BorderThickness = new Thickness(0);

        var header = new DockPanel { Margin = new Thickness(16, 12, 16, 10) };
        var end = new Button { Content = "End", Padding = new Thickness(12, 3, 12, 3), ToolTip = "Stop here (Esc)" };
        end.Click += (_, _) => Close();
        _undo.Click += (_, _) => UndoPick();
        DockPanel.SetDock(end, Dock.Right);
        DockPanel.SetDock(_undo, Dock.Right);
        header.Children.Add(end);
        header.Children.Add(_undo);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(_round);
        left.Children.Add(_progress);
        header.Children.Add(left);

        _matchView.ColumnDefinitions.Add(new ColumnDefinition());
        _matchView.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        _matchView.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 2; i++)
        {
            var panel = new System.Windows.Forms.Panel { BackColor = System.Drawing.Color.Black, Enabled = false };
            var side = new Side { Panel = panel, Host = new WindowsFormsHost { Child = panel } };
            int index = i;
            side.Pick.Content = i == 0 ? "←  This one" : "This one  →";
            side.Pick.Click += (_, _) => PickSide(index);
            var col = new DockPanel();
            var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            bottom.Children.Add(side.Name);
            bottom.Children.Add(side.Info);
            bottom.Children.Add(side.Tiers);
            bottom.Children.Add(side.Pick);
            DockPanel.SetDock(bottom, Dock.Bottom);
            col.Children.Add(bottom);
            col.Children.Add(side.Host);
            Grid.SetColumn(col, i * 2);
            _matchView.Children.Add(col);
            _sides[i] = side;
        }
        var hint = new TextBlock
        {
            Text = "← / → pick   ·   ↑ previous match   ·   Space pause   ·   sound plays on the side under the mouse   ·   tier buttons change a tier right away",
            Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 12),
        };

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(hint, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(hint);
        _body.Child = _matchView;
        root.Children.Add(_body);
        Content = root;

        Loaded += (_, _) =>
        {
            foreach (var s in _sides)
            {
                s.Mpv = new Mpv(s.Panel.Handle);
                try { s.Mpv.SetString("loop-file", "inf"); } catch { }
            }
            ShowMatch();
            _hover.Start();
        };
        _hover.Tick += (_, _) => FollowMouseForSound();
        PreviewKeyDown += OnKey;
        Closed += (_, _) =>
        {
            _hover.Stop();
            foreach (var s in _sides) s.Mpv?.Dispose();
            CentralDb.Current.SaveIfChanged();
        };
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left: PickSide(0); break;
            case Key.Right: PickSide(1); break;
            case Key.Up: UndoPick(); break;
            case Key.Space:
                foreach (var s in _sides) try { s.Mpv?.Command("cycle", "pause"); } catch { }
                break;
            case Key.Escape: Close(); break;
            default: return;
        }
        e.Handled = true;
    }

    void PickSide(int index)
    {
        if (_t.Finished || _sides[index].Item is not { } winner || _sides[1 - index].Item is not { } loser) return;
        _t.Pick(winner);
        _points.Push(CentralDb.Current.AddMatch(winner, loser));
        CentralDb.Current.SaveIfChanged();
        _played++;
        if (_t.Finished) ShowResult(); else ShowMatch();
    }

    void UndoPick()
    {
        if (!_t.CanUndo) return;
        _t.Undo();
        if (_t.LastUndone is { } m && _points.Count > 0) CentralDb.Current.UndoMatch(m.Winner, m.Loser, _points.Pop());
        CentralDb.Current.SaveIfChanged();
        _played = Math.Max(0, _played - 1);
        _body.Child = _matchView;
        ShowMatch();
    }

    void ShowMatch()
    {
        var (a, b) = _t.Pair;
        _round.Text = $"{_t.RoundName}  ·  match {_t.MatchNumber} of {_t.MatchesThisRound}";
        _progress.Value = 100.0 * _played / _matchesTotal;
        _undo.IsEnabled = _t.CanUndo;
        Show(_sides[0], a);
        Show(_sides[1], b);
        SetAudible(_audible);
    }

    void Show(Side side, MediaItem item)
    {
        UpdateInfo(side, item);
        if (side.Item == item) return;
        side.Item = item;
        side.Name.Text = Display(item);
        try
        {
            // Start a little in, past intros and black frames.
            var start = item.Duration?.TotalSeconds is > 30 and var d ? d * 0.1 : (double?)null;
            side.Mpv?.Play(item.FullPath, start);
        }
        catch { }
    }

    void UpdateInfo(Side side, MediaItem item)
    {
        var (w, l) = _t.RecordOf(item);
        var len = item.Duration is { } t ? (t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss")) : "?";
        side.Info.Text = $"{(item.Stars != null ? item.TierLabel + " tier" : "unrated")}  ·  {len}  ·  this tournament {w}W {l}L";
        FillTierButtons(side.Tiers, item, () => UpdateInfo(side, item));
    }

    /// <summary>S A B C D buttons: change the file's tier right away (the tournament itself never does).</summary>
    void FillTierButtons(Panel panel, MediaItem item, Action after)
    {
        panel.Children.Clear();
        foreach (var tier in Config.Tiers)
        {
            bool on = item.Stars == tier.Stars;
            var b = new Button
            {
                Content = tier.Label, MinWidth = 34, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(6, 1, 6, 1),
                Foreground = on ? Brushes.Black : Theme.TierBrush(tier.Stars),
                Background = on ? Theme.TierBrush(tier.Stars) : Brushes.Transparent,
                ToolTip = on ? "Current tier (click to clear)" : $"Change to {tier.Label}",
                Focusable = false,
            };
            int stars = tier.Stars;
            b.Click += (_, _) =>
            {
                _library.Rate(item, item.Stars == stars ? null : stars);
                after();
            };
            panel.Children.Add(b);
        }
    }

    void FollowMouseForSound()
    {
        if (!IsActive || _body.Child != _matchView) return;
        var p = System.Windows.Forms.Cursor.Position;
        for (int i = 0; i < 2; i++)
        {
            var col = (FrameworkElement)_sides[i].Host.Parent;
            var tl = col.PointToScreen(new Point(0, 0));
            var br = col.PointToScreen(new Point(col.ActualWidth, col.ActualHeight));
            if (p.X >= tl.X && p.X <= br.X && p.Y >= tl.Y && p.Y <= br.Y) { if (i != _audible) SetAudible(i); return; }
        }
    }

    void SetAudible(int index)
    {
        _audible = index;
        for (int i = 0; i < 2; i++)
            try { _sides[i].Mpv?.SetString("mute", i == index ? "no" : "yes"); } catch { }
    }

    // ---------------- result ----------------

    void ShowResult()
    {
        foreach (var s in _sides) { try { s.Mpv?.Command("stop"); } catch { } s.Item = null; }
        _round.Text = "Result";
        _progress.Value = 100;
        _undo.IsEnabled = _t.CanUndo;

        var ranking = _t.Ranking();
        var list = new StackPanel();
        list.Children.Add(new TextBlock
        {
            Text = $"Winner: {Display(_t.Champion!)}", FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4),
        });
        list.Children.Add(new TextBlock
        {
            Text = _mode switch
            {
                TournamentMode.Promotion => "Promotion match: the winner (and the finalist) may deserve a higher tier.",
                TournamentMode.Relegation => "Relegation match: files that lost their first match may deserve a lower tier.",
                TournamentMode.Tags => "Tag vs tag: which tags you like most, by their best file. Per-tag numbers are in Statistics.",
                _ => "Re-evaluation: does the order match your tiers?",
            } + " Tiers change only when you click a tier button.",
            Opacity = 0.7, Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap,
        });

        var head = Row("Name", "Reached", "This tournament", "All time", null);
        head.Opacity = 0.6;
        list.Children.Add(head);
        foreach (var (item, depth) in ranking)
        {
            string reached = depth < 0 ? "winner" : depth == 0 ? "final" : depth == 1 ? "semifinal" : depth == 2 ? "quarterfinal" : $"round of {1 << (depth + 1)}";
            var (w, l) = _t.RecordOf(item);
            var all = CentralDb.Current.UsageOf(item);
            bool candidate = _mode switch
            {
                TournamentMode.Promotion => depth <= 0,
                TournamentMode.Relegation => depth == _t.Rounds - 1 && _t.Rounds > 1,
                _ => false,
            };
            var tiers = new StackPanel { Orientation = Orientation.Horizontal };
            void Refill() => FillTierButtons(tiers, item, Refill);
            Refill();
            var row = Row(Display(item) + (candidate ? (_mode == TournamentMode.Promotion ? "   ↑ candidate" : "   ↓ candidate") : ""),
                          reached, $"{w}W {l}L", $"{all?.Wins ?? 0}W {all?.Losses ?? 0}L", tiers);
            list.Children.Add(row);
        }

        var close = new Button { Content = "Close", Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        close.Click += (_, _) => Close();
        var panel = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(close, Dock.Bottom);
        panel.Children.Add(close);
        panel.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        _body.Child = panel;
    }

    static Grid Row(string name, string reached, string record, string allTime, FrameworkElement? tiers)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(120), new GridLength(130), new GridLength(110), new GridLength(220) })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        var cells = new FrameworkElement[]
        {
            new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = reached, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = record, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = allTime, VerticalAlignment = VerticalAlignment.Center },
            tiers ?? new TextBlock { Text = "Tier" },
        };
        for (int c = 0; c < cells.Length; c++) { Grid.SetColumn(cells[c], c); g.Children.Add(cells[c]); }
        return g;
    }
}

/// <summary>Before a tournament: kind, folder, tier and bracket size (up to a round of 128).</summary>
public static class TournamentSetup
{
    public sealed record Choice(List<MediaItem> Entries, TournamentMode Mode, string Title)
    {
        /// <summary>Tag vs tag: the tag each file stands for.</summary>
        public Dictionary<MediaItem, string>? Labels { get; init; }
    }

    public static Choice? Ask(Window owner, Library library, TournamentMode start = TournamentMode.Random)
    {
        var w = new Window
        {
            Title = "Tournament", Owner = owner, Width = 480, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
            Background = (Brush)Application.Current.FindResource("PanelBrush"),
            Foreground = (Brush)Application.Current.FindResource("TextBrush"),
        };
        RadioButton Mode(string text, bool on) => new() { Content = text, IsChecked = on, Foreground = w.Foreground, Margin = new Thickness(0, 2, 0, 2) };
        var random = Mode("Random: any tier, to re-evaluate", start == TournamentMode.Random);
        var promo = Mode("Promotion: inside one tier, who should move up", start == TournamentMode.Promotion);
        var releg = Mode("Relegation: inside one tier, who should move down", start == TournamentMode.Relegation);
        var tagsMode = Mode("Tag vs tag: the best file of each tag stands for it", start == TournamentMode.Tags);
        var tier = new ComboBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(22, 4, 0, 0) };
        foreach (var t in Config.Tiers) tier.Items.Add(t.Label);
        tier.SelectedIndex = 0;

        // Folders that hold files, plus the whole library.
        var folders = new List<(string Label, string Path)> { ("Whole library", library.Root) };
        foreach (var dir in library.Items.Select(i => Path.GetDirectoryName(i.FullPath)!).Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            if (!string.Equals(dir.TrimEnd('\\'), library.Root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                folders.Add((Path.GetRelativePath(library.Root, dir), dir));
        var folder = new ComboBox { Width = 380, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var f in folders) folder.Items.Add(f.Label);
        folder.SelectedIndex = 0;

        // Only files with this tag (any tag for "tag vs tag" picks the tags to enter instead).
        var tagCounts = library.TagCounts().Where(c => c.Count > 0).ToList();
        var tagFilter = new ComboBox { Width = 380, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        tagFilter.Items.Add("Any tag (or none)");
        foreach (var c in tagCounts) tagFilter.Items.Add($"#{c.Tag}  ({c.Count})");
        tagFilter.SelectedIndex = 0;
        string? TagChoice() => tagFilter.SelectedIndex > 0 ? tagCounts[tagFilter.SelectedIndex - 1].Tag : null;

        var size = new ComboBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        var info = new TextBlock { Opacity = 0.7, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Content = "Start", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };

        TournamentMode CurrentMode() => promo.IsChecked == true ? TournamentMode.Promotion : releg.IsChecked == true ? TournamentMode.Relegation
            : tagsMode.IsChecked == true ? TournamentMode.Tags : TournamentMode.Random;
        // Tag vs tag: one file per tag (best tier, then best Elo, then random), each file used once.
        List<MediaItem> TagEntries(List<MediaItem> pool, out Dictionary<MediaItem, string> labels)
        {
            labels = new();
            var used = new HashSet<MediaItem>();
            foreach (var (tag, _) in tagCounts.OrderBy(_ => Random.Shared.Next()))
            {
                var best = pool.Where(i => !used.Contains(i) && i.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    .OrderByDescending(i => i.Stars ?? 0).ThenByDescending(i => CentralDb.Current.UsageOf(i)?.Rating ?? 1500)
                    .ThenBy(_ => Random.Shared.Next()).FirstOrDefault();
                if (best == null) continue;
                used.Add(best);
                labels[best] = "#" + tag;
            }
            return labels.Keys.ToList();
        }
        List<MediaItem> Pool()
        {
            var dir = folders[Math.Max(0, folder.SelectedIndex)].Path.TrimEnd('\\') + "\\";
            int? stars = CurrentMode() is TournamentMode.Random or TournamentMode.Tags ? null : Config.Tiers[Math.Max(0, tier.SelectedIndex)].Stars;
            return library.Items.Where(i => i.FullPath.StartsWith(dir, StringComparison.OrdinalIgnoreCase) && File.Exists(i.FullPath)
                                         && (stars == null || i.Stars == stars)
                                         && (TagChoice() is not { } t || i.Tags.Contains(t, StringComparer.OrdinalIgnoreCase))).ToList();
        }
        bool updating = false;
        void Update()
        {
            if (updating) return;
            updating = true;
            tier.IsEnabled = CurrentMode() is TournamentMode.Promotion or TournamentMode.Relegation;
            tagFilter.IsEnabled = CurrentMode() != TournamentMode.Tags;
            int n = CurrentMode() == TournamentMode.Tags ? TagEntries(Pool(), out _).Count : Pool().Count;
            var keep = size.SelectedItem as string;
            size.Items.Clear();
            for (int k = 128; k >= 2; k /= 2) if (k <= n) size.Items.Add($"Round of {k}");
            if (keep != null && size.Items.Contains(keep)) size.SelectedItem = keep;
            else if (size.Items.Count > 0) size.SelectedIndex = 0;
            info.Text = n < 2 ? (CurrentMode() == TournamentMode.Tags ? "At least 2 tags with files are needed here." : "At least 2 files are needed here.")
                : CurrentMode() == TournamentMode.Tags ? $"{n} tags to draw from at random." : $"{n} files to draw from at random.";
            ok.IsEnabled = n >= 2;
            updating = false;
        }
        foreach (var r in new[] { random, promo, releg, tagsMode }) r.Checked += (_, _) => Update();
        tagFilter.SelectionChanged += (_, _) => Update();
        tier.SelectionChanged += (_, _) => Update();
        folder.SelectionChanged += (_, _) => Update();

        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        Choice? result = null;
        ok.Click += (_, _) =>
        {
            var pool = Pool();
            if (pool.Count < 2 || size.SelectedItem is not string s) return;
            int count = int.Parse(s.Replace("Round of ", ""));
            var mode = CurrentMode();
            var title = mode switch
            {
                TournamentMode.Random => "random",
                TournamentMode.Tags => "tag vs tag",
                _ => $"{(mode == TournamentMode.Promotion ? "promotion" : "relegation")} in {Config.Tiers[tier.SelectedIndex].Label}",
            };
            if (mode != TournamentMode.Tags && TagChoice() is { } tg) title += $" · #{tg}";
            title += $" · {folders[folder.SelectedIndex].Label} · round of {count}";
            if (mode == TournamentMode.Tags)
            {
                var entries = TagEntries(pool, out var labels).Take(count).ToList();
                result = new Choice(entries, mode, title) { Labels = labels };
            }
            else result = new Choice(pool.OrderBy(_ => Random.Shared.Next()).Take(count).ToList(), mode, title);
            w.DialogResult = true;
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        TextBlock Label(string t) => new() { Text = t, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 0) };
        var body = new StackPanel { Margin = new Thickness(16, 4, 16, 16) };
        body.Children.Add(Label("Kind"));
        body.Children.Add(random);
        body.Children.Add(promo);
        body.Children.Add(releg);
        body.Children.Add(tagsMode);
        body.Children.Add(tier);
        body.Children.Add(Label("Files from (subfolders included)"));
        body.Children.Add(folder);
        body.Children.Add(Label("Only files with the tag"));
        body.Children.Add(tagFilter);
        body.Children.Add(Label("Size"));
        body.Children.Add(size);
        body.Children.Add(info);
        body.Children.Add(new TextBlock
        {
            Text = "Entries are drawn at random. The tournament counts wins and losses; it never changes tiers by itself.",
            Opacity = 0.6, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        });
        body.Children.Add(buttons);
        w.Content = body;
        Update();
        return w.ShowDialog() == true ? result : null;
    }
}
