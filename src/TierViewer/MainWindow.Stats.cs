using System.Diagnostics;
using System.Windows;
using System.Windows.Input;

namespace TierViewer;

/// <summary>Watch tracking (plays and time watched per file) and the Statistics window.</summary>
public partial class MainWindow
{
    readonly Stopwatch _watchClock = new();
    MediaItem? _watchItem;
    double _watchSeconds, _lastTickPos = -1, _watchFurthest;

    /// <summary>Called from the UI timer: count real time while the position moves.</summary>
    void TrackWatching()
    {
        var elapsed = _watchClock.Elapsed.TotalSeconds;
        _watchClock.Restart();
        if (_current == null || _current.IsVolume) return; // reading time is counted by the reader
        if (_watchItem != _current) { FlushWatch(); _watchItem = _current; }
        bool moving = Math.Abs(_timePos - _lastTickPos) > 0.001;
        _lastTickPos = _timePos;
        if (_watchItem == _current) _watchFurthest = Math.Max(_watchFurthest, _timePos);
        if (moving && elapsed < 2) _watchSeconds += elapsed; // ignore gaps (sleep, dragged window)
    }

    /// <summary>Store what was watched of the previous item. A play counts after 30 s or a third of it.</summary>
    void FlushWatch()
    {
        if (_watchItem != null)
        {
            var length = _watchItem.Duration?.TotalSeconds ?? 0;
            if (_watchSeconds >= 1)
            {
                bool play = _watchSeconds >= 30 || (length > 0 && _watchSeconds >= length / 3);
                CentralDb.Current.AddWatch(_watchItem, _watchSeconds, play);
            }
            // Skip: left within 10 s (files long enough to judge). Finished: reached 90 %.
            bool finished = length > 0 && _watchFurthest >= length * 0.9;
            bool skipped = !finished && length > 20 && _watchSeconds < 10;
            if (!_skim) CentralDb.Current.AddSession(_watchItem, skipped, finished);
            CentralDb.Current.SaveIfChanged();
        }
        _watchFurthest = 0;
        _watchItem = null;
        _watchSeconds = 0;
        _lastTickPos = -1;
    }

    void ShowCoverBoard()
    {
        if (_library == null) { Osd(L.T("osd.openFolderFirst", "Open a folder first")); return; }
        if (_mpv != null && !_paused && _current != null) try { _mpv.SetString("pause", "yes"); } catch { }
        MediaItem? open = null;
        new CoverBoardWindow(_library, item => open = item) { Owner = this }.ShowDialog();
        Playlist.Rebuild();
        UpdateInfo();
        if (open != null) Play(open);
    }

    void ExportImage()
    {
        if (_library == null) { Osd(L.T("main.stats.Open a folder first", "Open a folder first")); return; }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("main.stats.Export tier list image", "Export tier list image"),
            FileName = System.IO.Path.GetFileName(_library.Root.TrimEnd('\\')) + L.T("main.stats.tier list.png", " tier list.png"),
            Filter = "PNG image|*.png",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dialog.ShowDialog(this) != true) return;
        Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        try
        {
            TierListImage.Save(_library, dialog.FileName, includeUnrated: false);
            Osd(L.T("main.stats.Saved:", "Saved: ") + System.IO.Path.GetFileName(dialog.FileName));
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) { Osd(L.T("main.stats.Could not save the image:", "Could not save the image: ") + ex.Message); }
        finally { Mouse.OverrideCursor = null; }
    }

    void ShowDuplicates()
    {
        if (_library == null) { Osd(L.T("main.stats.Open a folder first", "Open a folder first")); return; }
        new DuplicatesWindow(_library, item => RemoveItem(item, trash: true)) { Owner = this }.ShowDialog();
    }

    void RenameTier()
    {
        if (_library == null) { Osd(L.T("main.stats.Open a folder first", "Open a folder first")); return; }
        new RenameWindow(_library) { Owner = this }.ShowDialog();
    }

    void ShowStats()
    {
        if (_library == null) { Osd(L.T("main.stats.Open a folder first", "Open a folder first")); return; }
        FlushWatch();
        new StatsWindow(_library) { Owner = this }.ShowDialog();
    }
}
