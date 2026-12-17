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

/// <summary>Playlist placement: attached panel or its own window.</summary>
public partial class MainWindow
{
    // ---------------- playlist placement: attached panel or its own window ----------------

    void PlaylistToggle_Click(object sender, RoutedEventArgs e)
    {
        bool show = PlaylistToggle.IsChecked == true;
        if (_playlistWindow != null)
        {
            if (show) _playlistWindow.Show(); else _playlistWindow.Hide();
            return;
        }
        SetPanelVisible(show);
    }

    void SetPanelVisible(bool visible)
    {
        if (!visible && PlaylistColumn.Width.Value > 0) _playlistWidth = PlaylistColumn.Width;
        PlaylistColumn.Width = visible ? _playlistWidth : new GridLength(0);
        SplitterColumn.Width = new GridLength(visible ? 5 : 0);
        Splitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    void ToggleDetached()
    {
        if (_playlistWindow == null) Detach(); else Attach();
    }

    void Detach()
    {
        SetPanelVisible(false);
        MainGrid.Children.Remove(Playlist);
        _playlistWindow = new Window
        {
            Title = AppInfo.Name + L.T("main.panel.— Playlist", " — Playlist"),
            Content = Playlist,
            Width = Math.Max(_playlistWidth.Value, 400),
            Height = ActualHeight,
            Left = Left + ActualWidth,
            Top = Top,
            Background = Playlist.Background,
            Owner = this,
            ShowInTaskbar = false,
        };
        _playlistWindow.SourceInitialized += (w, _) => WindowPlacement.Apply((Window)w!, Settings.Current.PlaylistWindow);
        _playlistWindow.KeyDown += Window_KeyDown;
        _playlistWindow.PreviewKeyDown += Window_PreviewKeyDown;
        _playlistWindow.Closing += (_, _) => { if (_playlistWindow != null) Attach(fromClose: true); };
        Playlist.IsDetached = true;
        PlaylistToggle.IsChecked = true;
        _playlistWindow.Show();
    }

    void Attach(bool fromClose = false)
    {
        var window = _playlistWindow!;
        _playlistWindow = null;
        window.Content = null;
        if (!fromClose) window.Close();
        Grid.SetColumn(Playlist, 2);
        MainGrid.Children.Add(Playlist);
        Playlist.IsDetached = false;
        PlaylistToggle.IsChecked = true;
        SetPanelVisible(true);
    }
}
