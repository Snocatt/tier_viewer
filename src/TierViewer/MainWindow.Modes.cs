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

    // ---------------- the play modes, drawn in one place ----------------

    /// <summary>
    /// Random, repeat, unrated only and quick skim: the buttons in the control bar, their tooltips (with the current keys)
    /// and the badges next to the file name. Menu checks come from the command table when a menu opens.
    /// </summary>
    void UpdateModes()
    {
        RandomToggle.IsChecked = _random;
        RandomToggle.ToolTip = WithKey("Random: n and the end of a video jump to a random unplayed item", "random");

        var (icon, text) = RepeatLooks[(int)_repeat];
        RepeatIcon.Text = icon;
        RepeatBadge.Text = _repeat == RepeatMode.Group ? "G" : "";
        RepeatToggle.IsChecked = _repeat != RepeatMode.Off;
        RepeatToggle.ToolTip = WithKey($"{text}. Click: off → list → group → file", "repeat");

        UnratedToggle.IsChecked = _unratedOnly;
        UnratedToggle.ToolTip = WithKey("Unrated only: play files without a tier; rating one moves to the next", "unrated");
        UnratedBadge.Visibility = _unratedOnly ? Visibility.Visible : Visibility.Collapsed;

        SkimToggle.IsChecked = _skim;
        SkimToggle.ToolTip = WithKey("Quick skim: a few seconds at 5 points of each file, then the next", "skim");
        SkimBadge.Visibility = _skim ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- unrated only ----------------

    void SetUnratedOnly(bool on)
    {
        _unratedOnly = on;
        UpdateModes();
        if (!on) { Osd(L.T("main.modes.Unrated only: off", "Unrated only: off")); return; }
        int left = _library?.Items.Count(i => i.Stars == null && Playlist.InScope(i)) ?? 0;
        Osd(L.F("main.modes.Unrated only: {} to rate. Rating one moves to th", "Unrated only: {0} to rate. Rating one moves to the next", left));
        if (_current == null || _current.Stars != null) MoveToNextUnrated();
    }

    /// <summary>The current item got a tier: in "unrated only", go on to the next one after a moment.</summary>
    void AfterRating(MediaItem item)
    {
        if (RerateAfter(item)) return;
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
        Osd(L.T("main.modes.Everything here is rated", "Everything here is rated"));
    }

    void UnratedBadge_Click(object sender, MouseButtonEventArgs e) => RunCommand("unrated");

    // ---------------- undo history ----------------

    void ShowHistory()
    {
        if (_library == null) { Osd(L.T("main.modes.Open a folder first", "Open a folder first")); return; }
        new HistoryWindow(_library) { Owner = this }.ShowDialog();
    }


    // ---------------- tournament ----------------

    // ---------------- trophy room ----------------

    void ShowTrophyRoom(int page)
    {
        if (_library == null) { Osd(L.T("main.modes.Open a folder first", "Open a folder first")); return; }
        new TrophyRoomWindow(_library, page, (title, files) =>
        {
            var entries = files.OrderBy(_ => Random.Shared.Next()).Take(64).ToList();
            if (_mpv != null && !_paused && _current != null) try { _mpv.SetString("pause", "yes"); } catch { }
            new TournamentWindow(_library, entries, TournamentMode.Random, title) { Owner = this }.ShowDialog();
            Playlist.Rebuild();
            UpdateInfo();
        }) { Owner = this }.ShowDialog();
    }

    void StartTournament(TournamentMode start = TournamentMode.Random)
    {
        if (_library == null) { Osd(L.T("main.modes.Open a folder first", "Open a folder first")); return; }
        var choice = TournamentSetup.Ask(this, _library, start);
        if (choice == null) return;
        bool wasPlaying = _mpv != null && !_paused && _current != null;
        if (wasPlaying) try { _mpv!.SetString("pause", "yes"); } catch { }
        new TournamentWindow(_library, choice.Entries, choice.Mode, choice.Title, choice.Labels, comics: choice.Comics, record: choice.Record) { Owner = this }.ShowDialog();
        Playlist.Rebuild();
        UpdateInfo();
    }


    // ---------------- quick skim ----------------

    static readonly double[] SkimPoints = { 0.1, 0.3, 0.5, 0.7, 0.9 };
    int _skimStep;
    double _skimUntil = -1;

    void SetSkim(bool on)
    {
        _skim = on;
        UpdateModes();
        ResetSkim();
        if (ReaderOpen) Osd(on ? L.F("viewer.skimOn", "Quick skim: {0} pages of each volume", SkimPages) : L.T("viewer.skimOff", "Quick skim: off"));
        else Osd(on ? L.F("main.modes.Quick skim: {} s at 5 points of each file", "Quick skim: {0:0.#} s at 5 points of each file", Settings.Current.SkimSeconds) : L.T("main.modes.Quick skim: off", "Quick skim: off"));
    }

    void ResetSkim()
    {
        _skimStep = 0;
        _skimUntil = -1;
        if (_skim) SkimText.Text = L.T("main.modes.Skim", "Skim");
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
        SkimText.Text = L.F("main.modes.Skim {}/{}", "Skim {0}/{1}", _skimStep, SkimPoints.Length);
        try { _mpv.Command("seek", at.ToString("0.###", CultureInfo.InvariantCulture), "absolute+exact"); } catch { }
    }

    void SkimBadge_Click(object sender, MouseButtonEventArgs e) => RunCommand("skim");

    // ---------------- one-hand keys ----------------

    /// <summary>Home / End: the first or last playable file of the group the current file is in.</summary>
    void JumpInGroup(bool first)
    {
        if (_current == null || Playlist.GroupOf(_current) is not { } group) return;
        var ok = Playable();
        var items = Playlist.PlayOrder().Where(i => group.Items.Contains(i) && (ok(i) || i == _current)).ToList();
        if (items.Count == 0) return;
        var target = first ? items[0] : items[^1];
        if (target == _current) { Osd(first ? L.T("main.modes.Already the first file here", "Already the first file here") : L.T("main.modes.Already the last file here", "Already the last file here")); return; }
        Play(target);
    }

    /// <summary>Shift+↑ / Shift+↓: one tier up or down (unrated goes to the lowest tier).</summary>
    void StepTier(MediaItem? item, int delta)
    {
        if (_library == null || item == null) return;
        var stars = Config.Tiers.Select(t => t.Stars).OrderBy(s => s).ToList();
        int? next = item.Stars is not { } now
            ? (delta > 0 ? stars[0] : null)
            : delta > 0 ? stars.Where(s => s > now).Cast<int?>().Min() : stars.Where(s => s < now).Cast<int?>().Max();
        if (next == null) { Osd(item.Stars == null ? L.T("main.modes.Not rated yet", "Not rated yet") : delta > 0 ? L.T("main.modes.Already the top tier", "Already the top tier") : L.T("main.modes.Already the lowest tier", "Already the lowest tier")); return; }
        _library.Rate(item, next);
        AfterRating(item);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

    /// <summary>A Ctrl key pressed inside the video: right Ctrl may have its own command ("RCtrl+RIGHT").</summary>
    void RunCtrlKey(string ctrlKey)
    {
        const int VK_RCONTROL = 0xA3;
        bool right = GetAsyncKeyState(VK_RCONTROL) < 0;
        if (right && _keyMap.TryGetValue("R" + ctrlKey, out var rcmd)) RunCommand(rcmd);
        else if (_keyMap.TryGetValue(ctrlKey, out var cmd)) RunCommand(cmd);
    }

    // ---------------- quick tag pick (number pad /, then 1-9) ----------------

    List<string>? _tagPick;
    DateTime _tagPickUntil;

    /// <summary>Num /: show the 9 most used tags (this library first, then all libraries); the next digit toggles one on the playing file.</summary>
    void StartTagPick()
    {
        if (_library == null || _current == null) return;
        var global = _library.GlobalTagCounts();
        _tagPick = _library.TagCounts().Where(c => c.Count > 0 || global.GetValueOrDefault(TagDb.AsciiLower(c.Tag)) > 0).Take(9).Select(c => c.Tag).ToList();
        if (_tagPick.Count == 0) { _tagPick = null; Osd(L.T("main.modes.No tags yet (t adds one)", "No tags yet (t adds one)")); return; }
        _tagPickUntil = DateTime.Now.AddSeconds(5);
        Osd(L.T("main.modes.Tag:", "Tag:  ") + string.Join("   ", _tagPick.Select((t, i) => $"{i + 1} {(_current.Tags.Contains(t) ? "✓" : "")}{t}")) + L.T("main.modes.(Esc: cancel)", "   (Esc: cancel)"));
    }

    /// <summary>A digit while picking a tag. Returns true when it was used.</summary>
    bool TagPickDigit(int digit)
    {
        if (_tagPick == null) return false;
        var list = _tagPick;
        _tagPick = null;
        if (DateTime.Now > _tagPickUntil || _current == null || _library == null) return false;
        if (digit < 1 || digit > list.Count) { Osd(L.T("main.modes.No tag on that number", "No tag on that number")); return true; }
        _library.ToggleTag(_current, list[digit - 1]);
        return true;
    }

    static int? DigitOf(KeyEventArgs e) => e.Key switch
    {
        >= Key.NumPad0 and <= Key.NumPad9 => e.Key - Key.NumPad0,
        >= Key.D0 and <= Key.D9 when Keyboard.Modifiers == ModifierKeys.None => e.Key - Key.D0,
        _ => null,
    };
}
