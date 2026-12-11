using System.Diagnostics;
using System.Windows;

namespace TierViewer;

/// <summary>Watch tracking (plays and time watched per file) and the Statistics window.</summary>
public partial class MainWindow
{
    readonly Stopwatch _watchClock = new();
    MediaItem? _watchItem;
    double _watchSeconds, _lastTickPos = -1;

    /// <summary>Called from the UI timer: count real time while the position moves.</summary>
    void TrackWatching()
    {
        var elapsed = _watchClock.Elapsed.TotalSeconds;
        _watchClock.Restart();
        if (_current == null) return;
        if (_watchItem != _current) { FlushWatch(); _watchItem = _current; }
        bool moving = Math.Abs(_timePos - _lastTickPos) > 0.001;
        _lastTickPos = _timePos;
        if (moving && elapsed < 2) _watchSeconds += elapsed; // ignore gaps (sleep, dragged window)
    }

    /// <summary>Store what was watched of the previous item. A play counts after 30 s or a third of it.</summary>
    void FlushWatch()
    {
        if (_watchItem != null && _watchSeconds >= 1)
        {
            var length = _watchItem.Duration?.TotalSeconds ?? 0;
            bool play = _watchSeconds >= 30 || (length > 0 && _watchSeconds >= length / 3);
            CentralDb.Current.AddWatch(_watchItem, _watchSeconds, play);
            CentralDb.Current.SaveIfChanged();
        }
        _watchItem = null;
        _watchSeconds = 0;
        _lastTickPos = -1;
    }

    void Stats_Click(object sender, RoutedEventArgs e)
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        FlushWatch();
        new StatsWindow(_library) { Owner = this }.ShowDialog();
    }
}
