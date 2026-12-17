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
    readonly Button _undo = new() { Content = L.T("tournament.↑ Previous match", "↑ Previous match"), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 3, 10, 3) };
    readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly Grid _matchView = new();
    readonly Border _body = new() { Margin = new Thickness(16, 0, 16, 0) };
    readonly TextBlock _status = new() { Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center, MinWidth = 220 };
    /// <summary>The side shown bright and with sound; the other is dimmed and muted.</summary>
    int _active;
    /// <summary>Auto switch is off (H), playback is paused (Space), or the mouse is resting on a side.</summary>
    bool _held, _paused, _hoverPin;
    DateTime _switchAt = DateTime.MaxValue;
    System.Drawing.Point _lastMouse;
    const double SwitchSeconds = 5, ShortClip = 20;
    /// <summary>A 60% black sheet drawn as an mpv OSD overlay; works for every video format (the brightness property skips RGB video).</summary>
    const string DimSheet = @"{\an7\pos(0,0)\bord0\shad0\1c&H000000&\1a&H60&\p1}m 0 0 l 1920 0 1920 1080 0 1080";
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
        public readonly Border Frame = new() { BorderThickness = new Thickness(3) };
        public FrameworkElement Column = null!;
        public MediaItem? Item;
        /// <summary>Highlight points in seconds; null for short clips (played whole) or unknown length (percent steps).</summary>
        public List<double>? Highlights;
        public int Next;
        public int Activations;
        // Comic entrants: pictures instead of video.
        public readonly Image Picture = new() { Stretch = Stretch.Uniform };
        public readonly TextBlock PageNote = new()
        {
            Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0)), Padding = new Thickness(8, 2, 8, 2),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6),
        };
        public Grid PictureBox = null!;
        public ComicEntry? Comic;
        public List<(MediaItem Vol, int Page)>? Pages;
        public int PageAt, Load;
    }

    readonly Dictionary<MediaItem, ComicEntry>? _comics;
    /// <summary>False for a page arena: wins and losses are not kept (pages have no record of their own).</summary>
    readonly bool _record;
    /// <summary>A comic entrant: given (series, page) or any volume.</summary>
    ComicEntry? ComicOf(MediaItem item) => _comics?.GetValueOrDefault(item) ?? (item.IsVolume ? new ComicEntry(item) : null);
    bool ComicMatch => _sides.Any(s => s.Comic != null);

    /// <summary>A tier button: a series entrant rates the series, a page entrant its volume.</summary>
    void RateEntry(MediaItem item, int? stars)
    {
        using (_library.Source("arena"))
        {
            if (_comics?.GetValueOrDefault(item) is { Series: { } s }) { _library.RateSeries(s, stars); item.Stars = s.ListStars; }
            else if (_comics?.GetValueOrDefault(item) is { Page: not null } p) { _library.Rate(p.Volume, stars); item.Stars = p.Volume.Stars; }
            else _library.Rate(item, stars);
        }
    }

    public TournamentWindow(Library library, List<MediaItem> entries, TournamentMode mode, string title, Dictionary<MediaItem, string>? labels = null,
        bool seeded = false, Dictionary<MediaItem, ComicEntry>? comics = null, bool record = true)
    {
        _comics = comics;
        _record = record;
        _labels = labels;
        _library = library;
        _mode = mode;
        _t = new Tournament(entries, seeded);
        _matchesTotal = Math.Max(1, entries.Count - 1);
        Title = L.F("tournament.Tournament · {}", "Tournament · {0}", title);
        Width = 1280;
        Height = 780;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "Tournament");
        Background = (Brush)Application.Current.FindResource("BgBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        _progress.Background = (Brush)Application.Current.FindResource("PanelBrush");
        _progress.Foreground = (Brush)Application.Current.FindResource("AccentBrush");
        _progress.BorderThickness = new Thickness(0);

        var header = new DockPanel { Margin = new Thickness(16, 12, 16, 10) };
        var end = new Button { Content = L.T("tournament.End", "End"), Padding = new Thickness(12, 3, 12, 3), ToolTip = L.T("tournament.Stop here (Esc)", "Stop here (Esc)") };
        end.Click += (_, _) => Close();
        _undo.Click += (_, _) => UndoPick();
        DockPanel.SetDock(end, Dock.Right);
        DockPanel.SetDock(_undo, Dock.Right);
        header.Children.Add(end);
        header.Children.Add(_undo);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(_round);
        left.Children.Add(_progress);
        left.Children.Add(_status);
        header.Children.Add(left);

        _matchView.ColumnDefinitions.Add(new ColumnDefinition());
        _matchView.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        _matchView.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 2; i++)
        {
            var panel = new System.Windows.Forms.Panel { BackColor = System.Drawing.Color.Black, Enabled = false };
            var side = new Side { Panel = panel, Host = new WindowsFormsHost { Child = panel } };
            int index = i;
            side.Pick.Content = i == 0 ? L.T("tournament.1 · This one", "1  ·  This one") : L.T("tournament.This one · 2", "This one  ·  2");
            side.Pick.Click += (_, _) => PickSide(index);
            var col = new DockPanel();
            var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            bottom.Children.Add(side.Name);
            bottom.Children.Add(side.Info);
            bottom.Children.Add(side.Tiers);
            bottom.Children.Add(side.Pick);
            DockPanel.SetDock(bottom, Dock.Bottom);
            col.Children.Add(bottom);
            side.PictureBox = new Grid { Background = Brushes.Black, Visibility = Visibility.Collapsed, Children = { side.Picture, side.PageNote } };
            side.Frame.Child = new Grid { Children = { side.Host, side.PictureBox } };
            col.Children.Add(side.Frame);
            side.Column = col;
            Grid.SetColumn(col, i * 2);
            _matchView.Children.Add(col);
            _sides[i] = side;
        }
        bool allComics = entries.All(e => ComicOf(e) != null);
        var hint = new TextBlock
        {
            Text = allComics ? L.T("arena.comicHint", "1 / 2 or Enter pick   ·   ← / → look at a side (again: next page)   ·   ↓ next page   ·   ↑ previous match")
                : L.T("tournament.1 / 2 or Enter pick · ← / → watch a side (again:", "1 / 2 or Enter pick   ·   ← / → watch a side (again: later highlight)   ·   ↓ later highlight   ·   H hold side   ·   Space pause   ·   ↑ previous match   ·   mouse over a side to watch it"),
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
            foreach (var s in _sides.Where(_ => !allComics))
            {
                s.Mpv = new Mpv(s.Panel.Handle);
                try { s.Mpv.SetString("loop-file", "inf"); } catch { }
            }
            _lastMouse = System.Windows.Forms.Cursor.Position;
            ShowMatch();
            _hover.Start();
        };
        _hover.Tick += (_, _) => { FollowMouse(); AutoSwitch(); };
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
            case Key.D1 or Key.NumPad1: PickSide(0); break;
            case Key.D2 or Key.NumPad2: PickSide(1); break;
            case Key.Enter or Key.W: PickSide(_active); break;
            case Key.L: PickSide(1 - _active); break;
            case Key.Left: Watch(0); break;
            case Key.Right: Watch(1); break;
            case Key.Tab: Watch(1 - _active); break;
            case Key.Down: Activate(_active, advance: true); break;
            case Key.Up: UndoPick(); break;
            case Key.H: _held = !_held; Activate(_active, advance: false); break;
            case Key.Space:
                _paused = !_paused;
                foreach (var s in _sides) try { s.Mpv?.SetString("pause", _paused ? "yes" : "no"); } catch { }
                Activate(_active, advance: false);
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
        _points.Push(_record ? CentralDb.Current.AddMatch(winner, loser) : 0);
        CentralDb.Current.SaveIfChanged();
        _played++;
        if (_t.Finished) ShowResult(); else ShowMatch();
    }

    void UndoPick()
    {
        if (!_t.CanUndo) return;
        _t.Undo();
        if (_t.LastUndone is { } m && _points.Count > 0)
        {
            double points = _points.Pop();
            if (_record) CentralDb.Current.UndoMatch(m.Winner, m.Loser, points);
        }
        CentralDb.Current.SaveIfChanged();
        _played = Math.Max(0, _played - 1);
        _body.Child = _matchView;
        ShowMatch();
    }

    void ShowMatch()
    {
        var (a, b) = _t.Pair;
        _round.Text = L.F("tournament.{} · match {} of {}", "{0}  ·  match {1} of {2}", _t.RoundName, _t.MatchNumber, _t.MatchesThisRound);
        _progress.Value = 100.0 * _played / _matchesTotal;
        _undo.IsEnabled = _t.CanUndo;
        Show(_sides[0], a);
        Show(_sides[1], b);
        Activate(0, advance: false);
    }

    void Show(Side side, MediaItem item)
    {
        UpdateInfo(side, item);
        if (side.Item == item) return;
        side.Item = item;
        side.Name.Text = Display(item);
        side.Comic = ComicOf(item);
        side.Host.Visibility = side.Comic == null ? Visibility.Visible : Visibility.Collapsed;
        side.PictureBox.Visibility = side.Comic == null ? Visibility.Collapsed : Visibility.Visible;
        if (side.Comic is { } comic)
        {
            try { side.Mpv?.Command("stop"); } catch { }
            side.Highlights = null;
            side.Pages = null;
            side.Picture.Source = null;
            side.PageNote.Text = "";
            int token = ++side.Load;
            _ = Task.Run(() => ComicArena.Highlights(comic)).ContinueWith(t =>
            {
                if (token != side.Load || t.IsFaulted) return;
                side.Pages = t.Result;
                ShowPage(side, 0);
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return;
        }
        side.Highlights = HighlightsOf(item);
        side.Next = 1;
        side.Activations = 0;
        try
        {
            // Both sides start on their first highlight; short clips play whole.
            if (side.Highlights is { } h) side.Mpv?.Play(item.FullPath, h.Count > 0 ? h[0] : null);
            else if (item.Duration == null) side.Mpv?.Command("loadfile", item.FullPath, "replace", "-1", "start=20%");
            else side.Mpv?.Play(item.FullPath);
            if (_paused) side.Mpv?.SetString("pause", "yes");
        }
        catch { }
    }

    /// <summary>Favourite moments (c) first, then evenly spaced points after them. Null: play whole (short) or use percents (unknown length).</summary>
    static List<double>? HighlightsOf(MediaItem item)
    {
        if (item.Duration?.TotalSeconds is not { } d || d <= ShortClip) return null;
        var list = CentralDb.Current.MomentsOf(item).Where(t => t >= 0 && t < d - 2).OrderBy(t => t).ToList();
        double after = list.Count > 0 ? list[^1] + 10 : 0;
        foreach (var f in new[] { 0.2, 0.4, 0.6, 0.8 })
            if (d * f >= after) list.Add(d * f);
        return list;
    }

    /// <summary>Show picture <paramref name="at"/> of a comic side (wraps around), decoded at about the side's size.</summary>
    void ShowPage(Side side, int at)
    {
        if (side.Pages is not { Count: > 0 } pages) return;
        side.PageAt = (at % pages.Count + pages.Count) % pages.Count;
        var (vol, page) = pages[side.PageAt];
        side.PageNote.Text = side.Comic?.Series != null ? $"{vol.Name}   {side.PageAt + 1} / {pages.Count}"
            : side.Comic?.Page != null ? L.F("arena.pageOf", "page {0}", page + 1)
            : page == (vol.CoverPage ?? 0) && side.PageAt == 0 ? L.T("arena.cover", "cover")
            : $"{L.F("arena.pageOf", "page {0}", page + 1)}   ({side.PageAt + 1} / {pages.Count})";
        var dpi = VisualTreeHelper.GetDpi(this);
        int box = (int)Math.Clamp(Math.Max(side.Frame.ActualWidth * dpi.DpiScaleX, side.Frame.ActualHeight * dpi.DpiScaleY), 600, 2400);
        int token = ++side.Load;
        _ = Task.Run(() => VolumeThumbs.DecodePage(vol, page, box)).ContinueWith(t =>
        {
            if (token == side.Load && !t.IsFaulted) side.Picture.Source = t.Result;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Jump the side to its next, later highlight (wraps around). Short clips are left playing.</summary>
    void NextHighlight(Side side)
    {
        if (side.Comic != null) { ShowPage(side, side.PageAt + 1); return; }
        try
        {
            if (side.Highlights is { Count: > 0 } h)
            {
                if (side.Next >= h.Count) side.Next = 0;
                side.Mpv?.Command("seek", h[side.Next++].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "absolute");
            }
            else if (side.Highlights == null && side.Item?.Duration == null)
            {
                int pct = 20 + 20 * (side.Next++ % 4);
                side.Mpv?.Command("seek", pct.ToString(), "absolute-percent");
            }
        }
        catch { }
    }

    /// <summary>← / →: watch that side. Pressing the side already watched moves it to a later highlight.</summary>
    void Watch(int index)
    {
        _hoverPin = false;
        Activate(index, advance: index == _active);
    }

    /// <summary>Make a side bright and audible, the other dimmed and muted, and restart the switch countdown.</summary>
    void Activate(int index, bool advance)
    {
        if (_sides[index].Item == null) return;
        _active = index;
        var side = _sides[index];
        if (advance) NextHighlight(side);
        side.Activations++;
        var accent = (Brush)Application.Current.FindResource("AccentBrush");
        for (int i = 0; i < 2; i++)
        {
            bool on = i == index;
            _sides[i].Frame.BorderBrush = on ? accent : Brushes.Transparent;
            _sides[i].PictureBox.Opacity = on ? 1 : 0.55;
            try
            {
                _sides[i].Mpv?.SetString("mute", on ? "no" : "yes");
                if (on) _sides[i].Mpv?.Command("osd-overlay", "1", "none", "");
                else _sides[i].Mpv?.Command("osd-overlay", "1", "ass-events", DimSheet, "1920", "1080");
            }
            catch { }
        }
        _switchAt = DateTime.Now.AddSeconds(SwitchSeconds);
        UpdateStatus();
    }

    /// <summary>Every 5 s the other side takes over; from its second turn on it jumps to a later highlight.</summary>
    void AutoSwitch()
    {
        if (_body.Child != _matchView) return;
        if (ComicMatch) { UpdateStatus(); return; } // pictures don't change by themselves
        if (!IsActive || _held || _paused || _hoverPin) { _switchAt = DateTime.Now.AddSeconds(SwitchSeconds); UpdateStatus(); return; }
        if (DateTime.Now >= _switchAt)
        {
            int other = 1 - _active;
            Activate(other, advance: _sides[other].Activations > 0);
        }
        else UpdateStatus();
    }

    void UpdateStatus()
    {
        string side = _active == 0 ? L.T("tournament.Left", "Left") : L.T("tournament.Right", "Right");
        _status.Text = ComicMatch ? (_active == 0 ? L.T("arena.left", "Left") : L.T("arena.right", "Right"))
            : _paused ? L.F("tournament.Paused · {}", "Paused · {0}", side)
            : _held ? L.F("tournament.Holding {} (H)", "Holding {0} (H)", side)
            : _hoverPin ? L.F("tournament.{} · mouse", "{0} · mouse", side)
            : L.F("tournament.{} · switch in {}s", "{0} · switch in {1:0}s", side, Math.Max(0, Math.Ceiling((_switchAt - DateTime.Now).TotalSeconds)));
    }

    void UpdateInfo(Side side, MediaItem item)
    {
        var (w, l) = _t.RecordOf(item);
        var len = ComicOf(item) is { } c ? ComicArena.Describe(c)
            : item.Duration is { } t ? (t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss")) : "?";
        side.Info.Text = L.F("tournament.{} · {} · this tournament {}W {}L", "{0}  ·  {1}  ·  this tournament {2}W {3}L", (item.Stars != null ? item.TierLabel + " tier" : "unrated"), len, w, l);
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
                ToolTip = on ? L.T("tournament.Current tier (click to clear)", "Current tier (click to clear)") : L.F("tournament.Change to {}", "Change to {0}", tier.Label),
                Focusable = false,
            };
            int stars = tier.Stars;
            b.Click += (_, _) =>
            {
                RateEntry(item, item.Stars == stars ? null : stars);
                after();
            };
            panel.Children.Add(b);
        }
    }

    /// <summary>Moving the mouse onto a side watches it and pauses auto switch; moving it off both sides resumes.
    /// A mouse that stays still is ignored, so keys keep working while it rests on a side.</summary>
    void FollowMouse()
    {
        if (!IsActive || _body.Child != _matchView) return;
        var p = System.Windows.Forms.Cursor.Position;
        if (p == _lastMouse) return;
        _lastMouse = p;
        for (int i = 0; i < 2; i++)
        {
            var col = _sides[i].Column;
            var tl = col.PointToScreen(new Point(0, 0));
            var br = col.PointToScreen(new Point(col.ActualWidth, col.ActualHeight));
            if (p.X >= tl.X && p.X <= br.X && p.Y >= tl.Y && p.Y <= br.Y)
            {
                bool was = _hoverPin;
                _hoverPin = true;
                if (i != _active) Activate(i, advance: false);
                else if (!was) UpdateStatus();
                return;
            }
        }
        if (_hoverPin) { _hoverPin = false; _switchAt = DateTime.Now.AddSeconds(SwitchSeconds); UpdateStatus(); }
    }

    // ---------------- result ----------------

    void ShowResult()
    {
        foreach (var s in _sides) { try { s.Mpv?.Command("stop"); } catch { } s.Item = null; }
        _round.Text = L.T("tournament.Result", "Result");
        _status.Text = "";
        _progress.Value = 100;
        _undo.IsEnabled = _t.CanUndo;

        var ranking = _t.Ranking();
        var list = new StackPanel();
        list.Children.Add(new TextBlock
        {
            Text = L.F("tournament.Winner: {}", "Winner: {0}", Display(_t.Champion!)), FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4),
        });
        // Winning a tournament of 4 or more puts the file in the Trophy Room's Hall of Fame for good.
        if (_record && ranking.Count >= 4 && CentralDb.Current.Induct(_t.Champion!, "champion", Title.Replace("Tournament · ", "")))
        {
            CentralDb.Current.SaveIfChanged();
            list.Children.Add(new TextBlock { Text = L.T("tournament.🏆 Enters the Hall of Fame (Trophy Room)", "🏆 Enters the Hall of Fame (Trophy Room)"), FontSize = 15, Foreground = Brushes.Gold, Margin = new Thickness(0, 0, 0, 6) });
        }
        list.Children.Add(new TextBlock
        {
            Text = _mode switch
            {
                TournamentMode.Promotion => L.T("tournament.Promotion match: the winner (and the finalist) m", "Promotion match: the winner (and the finalist) may deserve a higher tier."),
                TournamentMode.Relegation => L.T("tournament.Relegation match: files that lost their first ma", "Relegation match: files that lost their first match may deserve a lower tier."),
                TournamentMode.Tags => L.T("tournament.Tag vs tag: which tags you like most, by their b", "Tag vs tag: which tags you like most, by their best file. Per-tag numbers are in Statistics."),
                _ => L.T("tournament.Re-evaluation: does the order match your tiers?", "Re-evaluation: does the order match your tiers?"),
            } + L.T("tournament.Tiers change only when you click a tier button.", " Tiers change only when you click a tier button."),
            Opacity = 0.7, Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap,
        });

        var suggestions = new List<(Button Button, Action Apply)>();
        var head = Row(L.T("tournament.Name", "Name"), L.T("tournament.Reached", "Reached"), L.T("tournament.This tournament", "This tournament"), L.T("tournament.All time", "All time"), null);
        head.Opacity = 0.6;
        list.Children.Add(head);
        foreach (var (item, depth) in ranking)
        {
            string reached = depth < 0 ? "winner" : depth == 0 ? "final" : depth == 1 ? "semifinal" : depth == 2 ? "quarterfinal" : L.F("tournament.round of {}", "round of {0}", 1 << (depth + 1));
            var (w, l) = _t.RecordOf(item);
            var all = CentralDb.Current.UsageOf(item);
            var tiers = new StackPanel { Orientation = Orientation.Horizontal };
            void Refill() => FillTierButtons(tiers, item, Refill);
            Refill();
            if (Suggest(item, depth) is { } to && Config.ByStars(to) is { } tier)
            {
                bool up = to > item.Stars;
                var b = new Button
                {
                    Content = $"{(up ? "↑" : "↓")} {tier.Label}?", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(6, 1, 6, 1),
                    Foreground = Theme.TierBrush(to), Focusable = false,
                    ToolTip = up ? L.F("tournament.Beat a higher tier here. Click to move to {}.", "Beat a higher tier here. Click to move to {0}.", tier.Label) : L.F("tournament.Lost to a lower tier here. Click to move to {}.", "Lost to a lower tier here. Click to move to {0}.", tier.Label),
                };
                void Apply() { if (!b.IsEnabled) return; RateEntry(item, to); tiers.Children.Remove(b); Refill(); tiers.Children.Add(b); b.IsEnabled = false; }
                b.Click += (_, _) => Apply();
                tiers.Children.Add(b);
                suggestions.Add((b, Apply));
            }
            list.Children.Add(Row(Display(item), reached, $"{w}W {l}L", $"{all?.Wins ?? 0}W {all?.Losses ?? 0}L", tiers));
        }

        var close = new Button { Content = L.T("tournament.Close", "Close"), Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (suggestions.Count > 0)
        {
            var all = new Button
            {
                Content = L.F("tournament.Apply {} suggestion{}", "Apply {0} suggestion{1}", suggestions.Count, (suggestions.Count == 1 ? "" : "s")), Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(0, 12, 8, 0),
                ToolTip = L.T("tournament.Move every suggested file one tier, undone as on", "Move every suggested file one tier, undone as one step (u)"),
            };
            all.Click += (_, _) =>
            {
                var todo = suggestions.Where(s => s.Button.IsEnabled).ToList();
                if (todo.Count > 0) _library.Batch(L.T("tournament.Tournament suggestions", "Tournament suggestions"), () => { foreach (var s in todo) s.Apply(); });
                all.IsEnabled = false;
            };
            buttons.Children.Add(all);
        }
        close.Margin = new Thickness(0, 12, 0, 0);
        buttons.Children.Add(close);
        var panel = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        _body.Child = panel;
    }

    /// <summary>One tier up if the file beat a higher tier and never lost to a lower one; one tier down for the reverse.
    /// Promotion and relegation brackets also suggest their winners / first-round losers. Never applied without a click.</summary>
    int? Suggest(MediaItem item, int depth)
    {
        if (item.Stars is not { } stars) return null;
        bool beatHigher = _t.Matches.Any(m => m.Winner == item && m.Loser.Stars > stars);
        bool lostToLower = _t.Matches.Any(m => m.Loser == item && m.Winner.Stars is { } s && s < stars);
        int step = beatHigher && !lostToLower ? 1 : lostToLower && !beatHigher ? -1
            : _mode == TournamentMode.Promotion && depth <= 0 ? 1
            : _mode == TournamentMode.Relegation && depth == _t.Rounds - 1 && _t.Rounds > 1 ? -1 : 0;
        if (step == 0) return null;
        var order = Config.Tiers.Select(t => t.Stars).OrderBy(s => s).ToList();
        int i = order.IndexOf(stars) + step;
        return i >= 0 && i < order.Count ? order[i] : null;
    }

    static Grid Row(string name, string reached, string record, string allTime, FrameworkElement? tiers)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(120), new GridLength(130), new GridLength(110), new GridLength(290) })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        var cells = new FrameworkElement[]
        {
            new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = reached, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = record, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = allTime, VerticalAlignment = VerticalAlignment.Center },
            tiers ?? new TextBlock { Text = L.T("tournament.Tier", "Tier") },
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
        /// <summary>Comic series / page entrants: what each stand-in item is.</summary>
        public Dictionary<MediaItem, ComicEntry>? Comics { get; init; }
        public bool Record { get; init; } = true;
    }

    public static Choice? Ask(Window owner, Library library, TournamentMode start = TournamentMode.Random)
    {
        var w = new Window
        {
            Title = L.T("tournament.Tournament", "Tournament"), Owner = owner, Width = 480, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
            Background = (Brush)Application.Current.FindResource("PanelBrush"),
            Foreground = (Brush)Application.Current.FindResource("TextBrush"),
        };
        RadioButton Mode(string text, bool on) => new() { Content = text, IsChecked = on, Foreground = w.Foreground, Margin = new Thickness(0, 2, 0, 2) };
        var random = Mode(L.T("tournament.Random: any tier, to re-evaluate", "Random: any tier, to re-evaluate"), start == TournamentMode.Random);
        var promo = Mode(L.T("tournament.Promotion: inside one tier, who should move up", "Promotion: inside one tier, who should move up"), start == TournamentMode.Promotion);
        var releg = Mode(L.T("tournament.Relegation: inside one tier, who should move dow", "Relegation: inside one tier, who should move down"), start == TournamentMode.Relegation);
        var tagsMode = Mode(L.T("tournament.Tag vs tag: the best file of each tag stands for", "Tag vs tag: the best file of each tag stands for it"), start == TournamentMode.Tags);
        // Videos and comics never meet (spec): pick what the entrants are, when the library has comics.
        var kinds = new List<(ArenaKind Kind, string Label)>();
        if (library.Items.Any(i => !i.IsVolume)) kinds.Add((ArenaKind.Videos, L.T("arena.kindVideos", "Videos")));
        if (library.Items.Any(i => i.IsVolume))
        {
            kinds.Add((ArenaKind.Volumes, L.T("arena.kindVolumes", "Comic volumes")));
            if (ComicArena.SeriesIn(library.Items.Where(i => i.IsVolume)).Count >= 2) kinds.Add((ArenaKind.Series, L.T("arena.kindSeries", "Comic series (all volumes of a series as one)")));
            kinds.Add((ArenaKind.Pages, L.T("arena.kindPages", "Favourite pages (just for fun: no wins or losses kept)")));
        }
        if (kinds.Count == 0) kinds.Add((ArenaKind.Videos, L.T("arena.kindVideos", "Videos")));
        var kind = new ComboBox { Width = 380, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var k in kinds) kind.Items.Add(k.Label);
        kind.SelectedIndex = 0;
        ArenaKind Kind() => kinds[Math.Max(0, kind.SelectedIndex)].Kind;
        var tier = new ComboBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(22, 4, 0, 0) };
        foreach (var t in Config.Tiers) tier.Items.Add(t.Label);
        tier.SelectedIndex = 0;

        // Folders that hold files, plus the whole library.
        var folders = new List<(string Label, string Path)> { (L.T("tournament.Whole library", "Whole library"), library.Root) };
        foreach (var dir in library.Items.Where(i => !i.IsOnline).Select(i => Path.GetDirectoryName(i.FullPath)!).Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            if (!string.Equals(dir.TrimEnd('\\'), library.Root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                folders.Add((Path.GetRelativePath(library.Root, dir), dir));
        var folder = new ComboBox { Width = 380, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var f in folders) folder.Items.Add(f.Label);
        folder.SelectedIndex = 0;

        // Only files with this tag (any tag for "tag vs tag" picks the tags to enter instead).
        var tagCounts = library.TagCounts().Where(c => c.Count > 0).ToList();
        var tagFilter = new ComboBox { Width = 380, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        tagFilter.Items.Add(L.T("tournament.Any tag (or none)", "Any tag (or none)"));
        foreach (var c in tagCounts) tagFilter.Items.Add($"#{c.Tag}  ({c.Count})");
        tagFilter.SelectedIndex = 0;
        string? TagChoice() => tagFilter.SelectedIndex > 0 ? tagCounts[tagFilter.SelectedIndex - 1].Tag : null;

        var size = new ComboBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        var info = new TextBlock { Opacity = 0.7, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Content = L.T("tournament.Start", "Start"), IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };

        TournamentMode CurrentMode() => promo.IsChecked == true ? TournamentMode.Promotion : releg.IsChecked == true ? TournamentMode.Relegation
            : tagsMode.IsChecked == true && Kind() is ArenaKind.Videos or ArenaKind.Volumes ? TournamentMode.Tags : TournamentMode.Random;
        int? TierChoice() => CurrentMode() is TournamentMode.Random or TournamentMode.Tags ? null : Config.Tiers[Math.Max(0, tier.SelectedIndex)].Stars;
        List<SeriesNode> SeriesPool() => ComicArena.SeriesIn(Pool()).Where(s => TierChoice() is not { } st || s.ListStars == st).ToList();
        List<(MediaItem Vol, int Page)> PagePool() => Pool().SelectMany(v => ComicArena.FavouritePages(v).Select(p => (v, p))).ToList();
        int EntrantCount() => CurrentMode() == TournamentMode.Tags ? TagEntries(Pool(), out _).Count
            : Kind() == ArenaKind.Series ? SeriesPool().Count : Kind() == ArenaKind.Pages ? PagePool().Count : Pool().Count;
        // Tag vs tag: one file per tag (best tier, then best Elo, then random), each file used once.
        List<MediaItem> TagEntries(List<MediaItem> pool, out Dictionary<MediaItem, string> labels)
        {
            labels = new();
            var used = new HashSet<MediaItem>();
            foreach (var (tag, _) in tagCounts.OrderBy(_ => Random.Shared.Next()))
            {
                var best = pool.Where(i => !used.Contains(i) && i.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    .OrderByDescending(i => i.Stars ?? Config.UnratedRank).ThenByDescending(i => CentralDb.Current.UsageOf(i)?.Rating ?? 1500)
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
            int? stars = Kind() == ArenaKind.Series ? null : TierChoice(); // series: the series' tier counts, not the volume's
            bool comics = Kind() != ArenaKind.Videos;
            return library.Items.Where(i => i.FullPath.StartsWith(dir, StringComparison.OrdinalIgnoreCase) && i.IsVolume == comics
                                         && (File.Exists(i.FullPath) || Directory.Exists(i.FullPath))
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
            tagsMode.IsEnabled = Kind() is ArenaKind.Videos or ArenaKind.Volumes;
            int n = EntrantCount();
            var keep = size.SelectedItem as string;
            size.Items.Clear();
            for (int k = 128; k >= 2; k /= 2) if (k <= n) size.Items.Add(L.F("tournament.Round of {}", "Round of {0}", k));
            if (keep != null && size.Items.Contains(keep)) size.SelectedItem = keep;
            else if (size.Items.Count > 0) size.SelectedIndex = 0;
            info.Text = n < 2 ? (CurrentMode() == TournamentMode.Tags ? L.T("tournament.At least 2 tags with files are needed here.", "At least 2 tags with files are needed here.") : L.T("tournament.At least 2 files are needed here.", "At least 2 files are needed here."))
                : CurrentMode() == TournamentMode.Tags ? L.F("tournament.{} tags to draw from at random.", "{0} tags to draw from at random.", n)
                : Kind() == ArenaKind.Series ? L.F("arena.nSeries", "{0} series to draw from at random.", n)
                : Kind() == ArenaKind.Pages ? L.F("arena.nPages", "{0} favourite pages to draw from at random.", n)
                : Kind() == ArenaKind.Volumes ? L.F("arena.nVolumes", "{0} volumes to draw from at random.", n)
                : L.F("tournament.{} files to draw from at random.", "{0} files to draw from at random.", n);
            ok.IsEnabled = n >= 2;
            updating = false;
        }
        foreach (var r in new[] { random, promo, releg, tagsMode }) r.Checked += (_, _) => Update();
        tagFilter.SelectionChanged += (_, _) => Update();
        tier.SelectionChanged += (_, _) => Update();
        folder.SelectionChanged += (_, _) => Update();
        kind.SelectionChanged += (_, _) => Update();

        var cancel = new Button { Content = L.T("tournament.Cancel", "Cancel"), IsCancel = true, MinWidth = 90 };
        Choice? result = null;
        ok.Click += (_, _) =>
        {
            var pool = Pool();
            if (EntrantCount() < 2 || size.SelectedItem is not string s) return;
            int count = int.Parse(s.Replace("Round of ", ""));
            var mode = CurrentMode();
            var title = mode switch
            {
                TournamentMode.Random => "random",
                TournamentMode.Tags => L.T("tournament.tag vs tag", "tag vs tag"),
                _ => L.F("tournament.{} in {}", "{0} in {1}", (mode == TournamentMode.Promotion ? "promotion" : "relegation"), Config.Tiers[tier.SelectedIndex].Label),
            };
            if (mode != TournamentMode.Tags && TagChoice() is { } tg) title += $" · #{tg}";
            title += L.F("tournament.· {} · round of {}", " · {0} · round of {1}", folders[folder.SelectedIndex].Label, count);
            if (Kind() is not ArenaKind.Videos) title = kinds[kind.SelectedIndex].Label.Split(" (")[0] + " · " + title;
            if (Kind() == ArenaKind.Series)
            {
                var comics = new Dictionary<MediaItem, ComicEntry>();
                foreach (var sn in SeriesPool().OrderBy(_ => Random.Shared.Next()).Take(count))
                {
                    var (stand, entry) = ComicArena.ForSeries(sn);
                    comics[stand] = entry;
                }
                result = new Choice(comics.Keys.ToList(), mode, title) { Comics = comics };
            }
            else if (Kind() == ArenaKind.Pages)
            {
                var comics = new Dictionary<MediaItem, ComicEntry>();
                var labels = new Dictionary<MediaItem, string>();
                foreach (var (vol, page) in PagePool().OrderBy(_ => Random.Shared.Next()).Take(count))
                {
                    var (stand, entry) = ComicArena.ForPage(vol, page);
                    comics[stand] = entry;
                    labels[stand] = L.F("arena.pageOf", "page {0}", page);
                }
                result = new Choice(comics.Keys.ToList(), mode, title) { Comics = comics, Labels = labels, Record = false };
            }
            else if (mode == TournamentMode.Tags)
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
        if (kinds.Count > 1)
        {
            body.Children.Add(Label(L.T("arena.entrants", "Entrants")));
            body.Children.Add(kind);
        }
        body.Children.Add(Label(L.T("tournament.Kind", "Kind")));
        body.Children.Add(random);
        body.Children.Add(promo);
        body.Children.Add(releg);
        body.Children.Add(tagsMode);
        body.Children.Add(tier);
        body.Children.Add(Label(L.T("tournament.Files from (subfolders included)", "Files from (subfolders included)")));
        body.Children.Add(folder);
        body.Children.Add(Label(L.T("tournament.Only files with the tag", "Only files with the tag")));
        body.Children.Add(tagFilter);
        body.Children.Add(Label(L.T("tournament.Size", "Size")));
        body.Children.Add(size);
        body.Children.Add(info);
        body.Children.Add(new TextBlock
        {
            Text = L.T("tournament.Entries are drawn at random. The tournament coun", "Entries are drawn at random. The tournament counts wins and losses; it never changes tiers by itself."),
            Opacity = 0.6, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        });
        body.Children.Add(buttons);
        w.Content = body;
        Update();
        return w.ShowDialog() == true ? result : null;
    }
}
