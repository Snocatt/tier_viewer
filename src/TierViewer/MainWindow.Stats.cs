using System.Diagnostics;
using System.Windows;
using System.Windows.Input;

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

    void ExportImage_Click(object sender, RoutedEventArgs e)
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export tier list image",
            FileName = System.IO.Path.GetFileName(_library.Root.TrimEnd('\\')) + " tier list.png",
            Filter = "PNG image|*.png",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dialog.ShowDialog(this) != true) return;
        Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        try
        {
            TierListImage.Save(_library, dialog.FileName, includeUnrated: false);
            Osd("Saved: " + System.IO.Path.GetFileName(dialog.FileName));
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) { Osd("Could not save the image: " + ex.Message); }
        finally { Mouse.OverrideCursor = null; }
    }

    void Duplicates_Click(object sender, RoutedEventArgs e)
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        new DuplicatesWindow(_library, item => RemoveItem(item, trash: true)) { Owner = this }.ShowDialog();
    }

    void RenameTier_Click(object sender, RoutedEventArgs e)
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        new RenameWindow(_library) { Owner = this }.ShowDialog();
    }

    void Stats_Click(object sender, RoutedEventArgs e)
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        FlushWatch();
        new StatsWindow(_library) { Owner = this }.ShowDialog();
    }
}
