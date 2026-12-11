using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>Rating workflows: "unrated only" (rating moves on) and quick skim.</summary>
public partial class MainWindow
{
    bool _unratedOnly, _skim, _paused;
    DispatcherTimer? _afterRating;

    // ---------------- unrated only ----------------

    void SetUnratedOnly(bool on)
    {
        _unratedOnly = on;
        UnratedMenu.IsChecked = on;
        UnratedBadge.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) { Osd("Unrated only: off"); return; }
        int left = _library?.Items.Count(i => i.Stars == null && Playlist.InScope(i)) ?? 0;
        Osd($"Unrated only: {left} to rate. Rating one moves to the next");
        if (_current == null || _current.Stars != null) MoveToNextUnrated();
    }

    /// <summary>The current item got a tier: in "unrated only", go on to the next one after a moment.</summary>
    void AfterRating(MediaItem item)
    {
        if (!_unratedOnly || item != _current) return;
        _afterRating?.Stop();
        _afterRating = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _afterRating.Tick += (_, _) =>
        {
            _afterRating?.Stop();
            if (_current == item && item.Stars != null) MoveToNextUnrated();
        };
        _afterRating.Start();
    }

    void MoveToNextUnrated()
    {
        if (_library == null) return;
        if (_random) { RandomJump(); return; }
        if (NextInOrder(+1) is { } next && next.Stars == null) { Play(next); return; }
        // Not after the current one: start again from the top.
        var first = Playlist.PlayOrder().FirstOrDefault(i => i.Stars == null && Playable()(i) && i != _current);
        if (first != null) { Play(first); return; }
        Osd("Everything here is rated");
    }

    void UnratedMenu_Click(object sender, RoutedEventArgs e) => RunCommand("unrated");
    void UnratedBadge_Click(object sender, MouseButtonEventArgs e) => RunCommand("unrated");

    // ---------------- undo history ----------------

    void ShowHistory()
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        new HistoryWindow(_library) { Owner = this }.ShowDialog();
    }

    void Undo_Click(object sender, RoutedEventArgs e) => RunCommand("undo");
    void Redo_Click(object sender, RoutedEventArgs e) => RunCommand("redo");
    void History_Click(object sender, RoutedEventArgs e) => RunCommand("history");

    // ---------------- tournament ----------------

    void StartTournament()
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        var choice = TournamentSetup.Ask(this, _library);
        if (choice == null) return;
        bool wasPlaying = _mpv != null && !_paused && _current != null;
        if (wasPlaying) try { _mpv!.SetString("pause", "yes"); } catch { }
        new TournamentWindow(_library, choice.Entries, choice.Mode, choice.Title) { Owner = this }.ShowDialog();
        Playlist.Rebuild();
        UpdateInfo();
    }

    void Tournament_Click(object sender, RoutedEventArgs e) => RunCommand("tournament");

    // ---------------- quick skim ----------------

    static readonly double[] SkimPoints = { 0.1, 0.3, 0.5, 0.7, 0.9 };
    int _skimStep;
    double _skimUntil = -1;

    void SetSkim(bool on)
    {
        _skim = on;
        SkimMenu.IsChecked = on;
        SkimBadge.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ResetSkim();
        Osd(on ? $"Quick skim: {Settings.Current.SkimSeconds:0.#} s at 5 points of each file" : "Quick skim: off");
    }

    void ResetSkim()
    {
        _skimStep = 0;
        _skimUntil = -1;
        if (_skim) SkimText.Text = "Skim";
    }

    /// <summary>Called from the UI timer: jump between the skim points, then on to the next file.</summary>
    void SkimTick()
    {
        if (!_skim || _current == null || _paused || _mpv == null) return;
        var seg = Math.Max(1, Settings.Current.SkimSeconds);
        if (_duration < seg * SkimPoints.Length * 1.5) return; // short file: just play it
        if (_skimUntil >= 0)
        {
            if (_timePos < _skimUntil) return;
            _skimUntil = -1;
        }
        if (_skimStep >= SkimPoints.Length) { _skimStep = 0; Advance(); return; }

        var at = SkimPoints[_skimStep] * _duration;
        _skimStep++;
        _skimUntil = at + seg;
        SkimText.Text = $"Skim {_skimStep}/{SkimPoints.Length}";
        try { _mpv.Command("seek", at.ToString("0.###", CultureInfo.InvariantCulture), "absolute+exact"); } catch { }
    }

    void SkimMenu_Click(object sender, RoutedEventArgs e) => RunCommand("skim");
    void SkimBadge_Click(object sender, MouseButtonEventArgs e) => RunCommand("skim");
}
