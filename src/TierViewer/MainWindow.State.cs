using System.IO;
using System.Windows;

namespace TierViewer;

/// <summary>"Open as I left it": window place, volume, mute and the playlist layout from the last close.</summary>
public partial class MainWindow
{
    void RestorePanelState()
    {
        var s = Settings.Current.Playlist;
        if (s.Width >= 120) _playlistWidth = new GridLength(s.Width);
        PlaylistToggle.IsChecked = s.Visible;
        SetPanelVisible(s.Visible);
        Playlist.LoadState(s);
    }

    /// <summary>After start-up: put the playlist back in its own window if it was there.</summary>
    void RestoreDetached()
    {
        var s = Settings.Current.Playlist;
        if (!s.Detached || _playlistWindow != null) return;
        Detach();
        if (!s.Visible)
        {
            _playlistWindow?.Hide();
            PlaylistToggle.IsChecked = false;
        }
    }

    void ReopenLast()
    {
        if (!Modes.ReopenLast) return;
        var paths = Settings.Current.LastOpened.Where(p => Directory.Exists(p) || File.Exists(p)).ToList();
        if (paths.Count > 0) OpenPaths(paths, ask: false);
    }

    void SaveLastState()
    {
        var s = Settings.Current;
        s.Window = WindowPlacement.Get(this, _fullscreen ? _stateBeforeFullscreen == WindowState.Maximized : null) ?? s.Window;
        s.Volume = Math.Round(VolumeSlider.Value);
        try { if (_mpv?.GetString("mute") is { } m) s.Mute = m == "yes"; } catch { }

        var p = s.Playlist;
        double width = PlaylistColumn.Width.Value > 0 ? PlaylistColumn.Width.Value : _playlistWidth.Value;
        if (width >= 120) p.Width = Math.Round(width);
        p.Visible = PlaylistToggle.IsChecked == true;
        p.Detached = _playlistWindow != null;
        if (_playlistWindow != null) s.PlaylistWindow = WindowPlacement.Get(_playlistWindow) ?? s.PlaylistWindow;
        Playlist.SaveState(p);
        s.Save();
    }
}
