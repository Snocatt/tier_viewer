using System.Windows;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>Insight: the home screen in the video area (nothing playing) and the compact tab in the side panel.</summary>
public partial class MainWindow
{
    InsightView? _home, _insightSide;
    bool _homeVisible, _pausedForHome;
    DispatcherTimer? _insightTimer;
    HashSet<MediaItem>? _rerate;
    string? _rerateLabel;

    void InitInsight()
    {
        _home = new InsightView(compact: false) { Visibility = Visibility.Collapsed, Preview = new CardPreview() };
        System.Windows.Controls.Grid.SetRow(_home, 0);
        System.Windows.Controls.Grid.SetColumn(_home, 0);
        MainGrid.Children.Add(_home);
        _insightSide = new InsightView(compact: true);
        Playlist.SetInsightContent(_insightSide);
        Playlist.InsightModeChanged += on => { if (on) RefreshInsight(); };
        foreach (var view in new[] { _home, _insightSide })
        {
            view.PlayRequested += PlayInsight;
            view.TournamentRequested += g => InsightTournament(g.Title, g.Items.Select(x => x.Item).ToList());
            view.RerateRequested += Rerate;
        }
    }

    /// <summary>The home screen replaces the video picture (the video window is hidden: WPF can't draw over it).</summary>
    void ShowHome(bool on)
    {
        if (_home == null) return;
        if (on && _library == null) return;
        _homeVisible = on;
        _home.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        VideoHost.Visibility = on ? Visibility.Hidden : Visibility.Visible;
        if (on) RefreshInsight();
    }

    /// <summary>The home key: show Insight over a playing video (pausing it), or go back to the video.</summary>
    void ToggleHome()
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        if (!_homeVisible)
        {
            _pausedForHome = _current != null && !_stopped && !_paused;
            if (_pausedForHome) TrySet("pause", "yes");
            ShowHome(true);
            return;
        }
        if (_current == null || _stopped) return; // nothing to go back to
        ShowHome(false);
        if (_pausedForHome) TrySet("pause", "no");
        _pausedForHome = false;
    }

    void PlayFirst()
    {
        if (_library == null) return;
        var order = Playlist.PlayOrder();
        if ((order.FirstOrDefault(Playlist.InScope) ?? order.FirstOrDefault()) is { } first) Play(first);
    }

    List<InsightGroup> InsightGroups() => Insight.Build(Playlist.Shown.ToList());

    void RefreshInsight()
    {
        if (_library == null) return;
        bool side = Playlist.InsightShown && Playlist.IsVisible;
        if (!_homeVisible && !side) return;
        var groups = InsightGroups();
        int files = Playlist.Shown.Count();
        _home!.HomeKey = Hotkeys.FirstKey("home");
        if (_homeVisible) _home.Show(groups, files, keepScroll: true);
        if (side) _insightSide!.Show(groups, files, keepScroll: true);
    }

    /// <summary>Library changed (rating, tags, moves): redraw what is showing, a moment later.</summary>
    void InsightChanged()
    {
        if (!_homeVisible && !Playlist.InsightShown) return;
        _insightTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => { _insightTimer!.Stop(); RefreshInsight(); }, Dispatcher);
        _insightTimer.Stop();
        _insightTimer.Start();
    }

    /// <summary>After a folder opens: home screen when nothing plays, and a one-line nudge.</summary>
    void AfterOpenInsight()
    {
        if (_library == null) return;
        if (_current == null) ShowHome(true);
        else if (Insight.Summary(InsightGroups()) is { Length: > 0 } summary)
        {
            var key = Hotkeys.FirstKey("home");
            Dispatcher.BeginInvoke(() => Osd($"Insight: {summary}{(key != "" ? $"  ({key})" : "")}"), DispatcherPriority.ApplicationIdle);
        }
    }

    void PlayInsight(InsightGroup g, MediaItem? item)
    {
        var items = g.Items.Select(x => x.Item).ToList();
        if (items.Count == 0) return;
        _rerate = null;
        Playlist.PlayOnly(items, g.Title);
        Play(item ?? items[0]);
    }

    void InsightTournament(string title, List<MediaItem> files)
    {
        if (_library == null || files.Count < 2) return;
        var entries = files.OrderBy(_ => Random.Shared.Next()).Take(64).ToList();
        if (_mpv != null && !_paused && _current != null && !_stopped) TrySet("pause", "yes");
        new TournamentWindow(_library, entries, TournamentMode.Random, title) { Owner = this }.ShowDialog();
        Playlist.Rebuild();
        UpdateInfo();
        RefreshInsight();
    }

    /// <summary>Re-rate: play the group one by one; rating a file moves on to the next one not yet re-rated.</summary>
    void Rerate(InsightGroup g)
    {
        var items = g.Items.Select(x => x.Item).ToList();
        if (items.Count == 0) return;
        _rerateLabel = "Re-rate: " + g.Title;
        Playlist.PlayOnly(items, _rerateLabel);
        _rerate = items.ToHashSet();
        Play(items[0]);
        Osd($"Re-rate {items.Count}: rating one moves on to the next");
    }

    /// <summary>Called after a rating: in re-rate, go on to the next file of the group. True when handled.</summary>
    bool RerateAfter(MediaItem item)
    {
        if (_rerate == null || item != _current) return false;
        if (Playlist.ScopeLabel != _rerateLabel) { _rerate = null; return false; }
        _rerate.Remove(item);
        _afterRating?.Stop();
        _afterRating = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _afterRating.Tick += (_, _) =>
        {
            _afterRating?.Stop();
            if (_current != item || _rerate == null) return;
            var next = Playlist.PlayOrder().FirstOrDefault(i => _rerate.Contains(i));
            if (next != null) Play(next);
            else { _rerate = null; Osd("Re-rate: done"); }
        };
        _afterRating.Start();
        return true;
    }
}
