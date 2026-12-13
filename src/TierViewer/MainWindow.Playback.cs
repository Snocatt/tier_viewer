using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace TierViewer;

/// <summary>Playback order: next/previous, scope, history and end of file.</summary>
public partial class MainWindow
{
    // ---------------- playback order ----------------

    /// <summary>Stopped: nothing loaded, the screen is clear; play / pause starts the same item again.</summary>
    bool _stopped;

    void Stop()
    {
        if (_mpv == null || _current == null || _stopped) return;
        RememberPosition();
        FlushWatch();
        try { _mpv.Command("stop"); } catch { }
        _stopped = true;
        _timePos = 0;
        PlayPauseButton.Content = ""; // play
        UpdateTime();
        StatusText.Text = "Stopped";
        if (_library != null)
        {
            // The file is free now: moves waiting for it can run.
            _library.Playing = null;
            _library.ProcessPending();
        }
        ShowHome(true);
    }

    void ResumeAfterStop()
    {
        if (_current is { } item && _library != null && _library.Items.Contains(item))
        {
            TrySet("pause", "no"); // start playing even if it was paused before the stop
            Play(item);
            PlayPauseButton.Content = "\uE769"; // pause
        }
        else _stopped = false;
    }

    void Play(MediaItem item)
    {
        if (_mpv == null || _library == null) return;
        if (!_stopped) RememberPosition(); // after Stop it was saved already
        if (_homeVisible) ShowHome(false);
        _stopped = false;
        double? start = Settings.Current.Resume ? (item.Fingerprint is { } fpk ? Settings.Current.GetPosition(fpk) : null) ?? Settings.Current.GetPosition(item.Key) : null;
        _current = item;
        _library.Playing = item;
        ResetSkim();
        DrawMoments();
        _timePos = 0;
        _duration = item.Duration?.TotalSeconds ?? 0;
        _videoW = _videoH = _fps = null;
        _codec = _channels = null;
        if (item.IsOnline) ApplyStreamFormat();
        _mpv.Play(item.FullPath, start);
        if (start is { } resumeAt) Osd("Resumed at " + FormatTime(resumeAt, _duration));
        Playlist.ShowCurrent(item);
        Title = $"{AppInfo.Name} — {item.Name}";
        UpdateInfo();
        // The previous file is closing now; moves waiting for it can run (they retry while it's locked).
        _library.ProcessPending();
    }

    /// <summary>n / p: next or previous playable item in the order shown, or random mode's pick.</summary>
    void Step(int delta)
    {
        if (_random)
        {
            if (delta > 0) RandomJump(); else RandomBack();
            return;
        }
        if (NextInOrder(delta) is { } next) Play(next);
    }

    /// <summary>Items n/p, random and end-of-file may land on: the selection, and in group repeat only the current group.</summary>
    Func<MediaItem, bool> Playable()
    {
        var inner = PlayableBase();
        return _unratedOnly ? i => inner(i) && (i.Stars == null || i == _current) : inner;
    }

    Func<MediaItem, bool> PlayableBase()
    {
        if (_repeat == RepeatMode.Group && _current != null && Playlist.GroupOf(_current) is { } group)
            return i => group.Items.Contains(i) && Playlist.InScope(i);
        return Playlist.InScope;
    }

    MediaItem? NextInOrder(int delta)
    {
        var order = Playlist.PlayOrder();
        if (order.Count == 0) return null;
        var ok = Playable();
        bool wrap = _repeat is RepeatMode.All or RepeatMode.Group;
        int start = _current == null ? (delta > 0 ? -1 : order.Count) : order.IndexOf(_current);
        for (int step = 1; step <= order.Count; step++)
        {
            int i = start + step * delta;
            if (wrap) i = ((i % order.Count) + order.Count) % order.Count;
            else if (i < 0 || i >= order.Count) return null;
            if (ok(order[i])) return order[i];
        }
        return null;
    }

    /// <summary>The current file ended.</summary>
    void Advance()
    {
        if (_repeat == RepeatMode.One && _current != null) { Play(_current); return; }
        if (_random) { RandomJump(); return; }
        if (NextInOrder(+1) is { } next) { Play(next); return; }
        _mpv?.Command("stop");
        if (_library != null) { _library.Playing = null; _library.ProcessPending(); }
        Osd("End of " + (Playlist.Scope.Count > 0 ? Playlist.ScopeLabel : "playlist"));
        _stopped = true; // play starts the last file again
        PlayPauseButton.Content = "\uE768";
        ShowHome(true);
    }

    void SetRandom(bool on)
    {
        _random = on;
        _seen.Clear();
        _history.Clear();
        RandomToggle.IsChecked = on;
        RandomMenu.IsChecked = on;
        UpdateBadges();
        Osd(on ? "Random: on" : "Random: off");
    }

    void RandomToggle_Click(object sender, RoutedEventArgs e) => SetRandom(RandomToggle.IsChecked == true);

    RepeatMode _repeat = Settings.Current.Repeat;

    static readonly (string Icon, string Text)[] RepeatLooks =
    {
        ("", "Repeat: off"),
        ("", "Repeat: the whole list"),
        ("", "Repeat: this group"),
        ("", "Repeat: this file"),
    };

    void SetRepeat(RepeatMode mode, bool announce = true)
    {
        _repeat = mode;
        var (icon, text) = RepeatLooks[(int)mode];
        RepeatIcon.Text = icon;
        RepeatBadge.Text = mode == RepeatMode.Group ? "G" : "";
        RepeatToggle.IsChecked = mode != RepeatMode.Off;
        RepeatToggle.ToolTip = $"{text}  (click{(Hotkeys.FirstKey("repeat") is { Length: > 0 } k ? " or " + k : "")}: off → list → group → file)";
        RepeatMenu.Header = text;
        if (!announce) return;
        if (mode == RepeatMode.Group && _current != null && Playlist.GroupOf(_current) is { } g) text += $" ({g.Label})";
        Osd(text);
        Settings.Current.Repeat = mode;
        Settings.Current.Save();
    }

    void CycleRepeat() => SetRepeat((RepeatMode)(((int)_repeat + 1) % 4));

    void Repeat_Click(object sender, RoutedEventArgs e) => CycleRepeat();

    /// <summary>Jump to an item not played yet this round, never the current one.</summary>
    void RandomJump()
    {
        var ok = Playable();
        var candidates = Playlist.PlayOrder().Where(i => i != _current && ok(i)).ToList();
        var pool = candidates.Where(i => !_seen.Contains(i)).ToList();
        if (pool.Count == 0)
        {
            _seen.Clear(); // everything had a turn: start a new round
            pool = candidates;
        }
        if (pool.Count == 0) { Osd("Random: nothing else to play"); return; }

        var pick = pool[Random.Shared.Next(pool.Count)];
        if (_current != null) { _seen.Add(_current); _history.Add(_current); }
        _seen.Add(pick);
        Play(pick);
    }

    /// <summary>Random mode p: back to the item played before this one.</summary>
    void RandomBack()
    {
        while (_history.Count > 0)
        {
            var item = _history[^1];
            _history.RemoveAt(_history.Count - 1);
            if (_library?.Items.Contains(item) == true) { Play(item); return; }
        }
        Osd("Nothing earlier in this random run");
    }

}
