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
            view.KindChanged += RefreshInsight;
        }
    }

    /// <summary>The home screen replaces the video picture (the video window is hidden: WPF can't draw over it).</summary>
    void ShowHome(bool on)
    {
        if (_home == null) return;
        if (on && _library == null) return;
        _homeVisible = on;
        _home.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        VideoHost.Visibility = on || ReaderOpen ? Visibility.Hidden : Visibility.Visible;
        if (on) RefreshInsight();
    }

    /// <summary>The home key: show Insight over a playing video (pausing it), or go back to the video.</summary>
    void ToggleHome()
    {
        if (_library == null) { Osd(L.T("main.insight.Open a folder first", "Open a folder first")); return; }
        if (!_homeVisible)
        {
            _pausedForHome = _current != null && !_stopped && !_paused;
            if (_pausedForHome) TrySet("pause", "yes");
            ShowHome(true);
            return;
        }
        if (ReaderOpen) { ShowHome(false); return; } // back to the page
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

    List<InsightGroup> InsightGroups()
    {
        var items = Playlist.Shown.ToList();
        bool mixed = items.Any(i => i.IsVolume) && items.Any(i => !i.IsVolume);
        if (_home != null) _home.MixedKinds = mixed;
        if (_insightSide != null) _insightSide.MixedKinds = mixed;
        if (mixed && Settings.Current.InsightKind != "all")
            items = items.Where(i => i.IsVolume == (Settings.Current.InsightKind == "comic")).ToList();
        return Insight.Build(items);
    }

    void RefreshInsight()
    {
        if (_library == null) return;
        bool side = Playlist.InsightShown && Playlist.IsVisible;
        if (!_homeVisible && !side) return;
        var groups = InsightGroups();
        int files = Playlist.Shown.Count();
        _home!.HomeKey = Hotkeys.FirstKey("home");
        if (_homeVisible)
        {
            _home.Steps = HomeSteps();
            _home.Tools = HomeTools();
            _home.Show(groups, files, keepScroll: true);
        }
        if (side) _insightSide!.Show(groups, files, keepScroll: true);
    }

    /// <summary>Home "next steps": one thing per flow stage, counted with the list's own filter words
    /// (unrated, untagged, tier) and the tag clean-up finder. A stage with nothing to do is left out.</summary>
    List<HomeStep> HomeSteps()
    {
        var shown = Playlist.Shown.ToList();
        var steps = new List<HomeStep>();
        int unrated = PlaylistView.CountMatching(shown, "unrated");
        if (unrated > 0)
            steps.Add(new(L.T("main.insight.Rate", "Rate"), L.F("main.insight.{} unrated", "{0} unrated", unrated), L.T("main.insight.Play them in a row. Rating one moves to the next", "Play them in a row. Rating one moves to the next."), L.T("main.insight.Start", "Start"),
                Hotkeys.FirstKey("unrated"), () => { if (!_unratedOnly) RunCommand("unrated"); }));
        var untagged = shown.Where(i => PlaylistView.WordMatches(i, "untagged")).ToList();
        if (untagged.Count > 0)
            steps.Add(new(L.T("main.insight.Tag", "Tag"), L.F("main.insight.{} {} no tags", "{0} {1} no tags", untagged.Count, (untagged.Count == 1 ? "file has" : "files have")), L.T("main.insight.Look them up online one by one.", "Look them up online one by one."), L.T("main.insight.Look up", "Look up"),
                "", () => LookUpTagsBatch(untagged)));
        if (_library != null && TagClusters.Find(_library) is { Count: > 0 } clusters)
            steps.Add(new(L.T("main.insight.Organize", "Organize"), L.F("main.insight.{} {} of similar tags", "{0} {1} of similar tags", clusters.Count, (clusters.Count == 1 ? "group" : "groups")),
                string.Join(" / ", clusters[0].Others.Select(m => m.Tag).Prepend(clusters[0].Target).Take(3)) + (clusters.Count > 1 ? L.T("main.insight.and others.", " and others.") : "."),
                L.T("main.insight.Clean up", "Clean up"), Hotkeys.FirstKey("tagcleanup"), () => RunCommand("tagcleanup")));
        if (Config.Tiers.Count > 0 && Config.ByStars(Config.Tiers.Max(t => t.Stars)) is { } top
            && PlaylistView.CountMatching(shown, top.Label + "-tier") >= 2)
        {
            var best = shown.Where(i => PlaylistView.WordMatches(i, top.Label + "-tier")).ToList();
            steps.Add(new(L.T("main.insight.Enjoy", "Enjoy"), L.F("main.insight.{} tier has {} files", "{0} tier has {1} files", top.Label, best.Count), L.T("main.insight.Find the best one with a tournament.", "Find the best one with a tournament."), L.T("main.insight.Tournament", "Tournament"),
                Hotkeys.FirstKey("tournament"), () => InsightTournament(L.F("main.insight.{} tier", "{0} tier", top.Label), best)));
        }
        return steps;
    }

    /// <summary>Home tools row: the doors to the bigger windows (not shown while playing).</summary>
    List<HomeTool> HomeTools()
    {
        HomeTool T(string name, string hint, string id) => new(name, hint, Hotkeys.FirstKey(id), () => RunCommand(id));
        int waiting = SubtitleQueue.Read().Items.Count(i => i.State is "waiting" or "working");
        return new()
        {
            T(L.T("main.insight.Arena", "Arena"), L.T("main.insight.Pick the better of two", "Pick the better of two"), "tournament"),
            T(L.T("main.insight.Trophy Room", "Trophy Room"), L.T("main.insight.Hall of Fame, tags of the week", "Hall of Fame, tags of the week"), "trophy"),
            T(L.T("main.insight.Streaming Center", "Streaming Center"), L.T("main.insight.YouTube lists, rated like files", "YouTube lists, rated like files"), "streaming"),
            new(L.T("main.insight.✦ AI subtitles", "✦ AI subtitles"), L.T("main.insight.Make subtitles for videos", "Make subtitles for videos"), waiting > 0 ? L.F("main.insight.{} waiting", "{0} waiting", waiting) : "", ShowSubtitleHelper),
            T(L.T("main.insight.Clean-up", "Clean-up"), L.T("main.insight.Filters, collections, duplicates", "Filters, collections, duplicates"), "filters"),
            T(L.T("main.insight.Reorganize folders", "Reorganize folders"), L.T("main.insight.By tier, tag, year", "By tier, tag, year"), "reorganize"),
        };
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
            Dispatcher.BeginInvoke(() => Osd(L.F("main.insight.Insight: {}{}", "Insight: {0}{1}", summary, (key != "" ? $"  ({key})" : ""))), DispatcherPriority.ApplicationIdle);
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
        _rerateLabel = L.T("main.insight.Re-rate:", "Re-rate: ") + g.Title;
        Playlist.PlayOnly(items, _rerateLabel);
        _rerate = items.ToHashSet();
        Play(items[0]);
        Osd(L.F("main.insight.Re-rate {}: rating one moves on to the next", "Re-rate {0}: rating one moves on to the next", items.Count));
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
            else { _rerate = null; Osd(L.T("main.insight.Re-rate: done", "Re-rate: done")); }
        };
        _afterRating.Start();
        return true;
    }
}
