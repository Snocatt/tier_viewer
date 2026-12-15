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

/// <summary>Fullscreen controller.</summary>
public partial class MainWindow
{
    // ---------------- fullscreen controller ----------------

    /// <summary>The control bar and the file info move into the overlay, so there is one implementation of each.</summary>
    void MovePanelsToOverlay()
    {
        _overlay ??= CreateOverlay();
        _barBackground = ControlBar.Background;
        _infoBackground = InfoPanel.Background;
        _infoBorder = InfoPanel.BorderThickness;
        MainGrid.Children.Remove(ControlBar);
        MainGrid.Children.Remove(InfoPanel);
        ControlBar.Background = InfoPanel.Background = Brushes.Transparent;
        InfoPanel.BorderThickness = new Thickness(0);
        InfoPanel.HorizontalAlignment = HorizontalAlignment.Left;
        _overlay.SetPanels(InfoPanel, ControlBar);
    }

    void MovePanelsBack()
    {
        if (_overlay == null) return;
        _overlay.Hide();
        _overlay.SetPanels(null, null);
        ControlBar.Background = _barBackground;
        InfoPanel.Background = _infoBackground;
        InfoPanel.BorderThickness = _infoBorder;
        InfoPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
        InfoPanel.MaxWidth = double.PositiveInfinity;
        Grid.SetRow(ControlBar, 1);
        Grid.SetRow(InfoPanel, 2);
        MainGrid.Children.Add(ControlBar);
        MainGrid.Children.Add(InfoPanel);
    }

    FullscreenOverlay CreateOverlay()
    {
        var overlay = new FullscreenOverlay(this);
        // Keys pressed while a control in the overlay has focus still reach the shortcuts.
        overlay.KeyDown += Window_KeyDown;
        overlay.PreviewKeyDown += Window_PreviewKeyDown;
        overlay.MouseMove += (_, _) => _lastActivity = DateTime.Now;
        return overlay;
    }

    /// <summary>Lay the overlay over the video area (the playlist may be showing beside it).</summary>
    void PlaceOverlay()
    {
        if (_overlay == null || !_fullscreen || PresentationSource.FromVisual(VideoHost) is not { } source) return;
        var fromDevice = source.CompositionTarget!.TransformFromDevice;
        var topLeft = fromDevice.Transform(VideoHost.PointToScreen(new Point(0, 0)));
        var bottomRight = fromDevice.Transform(VideoHost.PointToScreen(new Point(VideoHost.ActualWidth, VideoHost.ActualHeight)));
        _overlay.Cover(new Rect(topLeft, bottomRight));
    }

    /// <summary>Mouse movement or a key: show the controls and restart the idle clock.</summary>
    void ShowOverlay()
    {
        if (!_fullscreen || _overlay == null) return;
        _lastActivity = DateTime.Now;
        if (_overlay.IsVisible) return;
        PlaceOverlay();
        SetVideoCursorHidden(false);
        _overlay.Show();
    }

    readonly VideoCursor _videoCursor = new();

    System.Windows.Forms.Cursor? _blankCursor;

    void SetVideoCursorHidden(bool hidden)
    {
        if (hidden == _videoCursor.Hidden) return;
        _blankCursor ??= new System.Windows.Forms.Cursor(_videoCursor.Blank);
        VideoPanel.Cursor = hidden ? _blankCursor : System.Windows.Forms.Cursors.Default;
        _videoCursor.Set(VideoPanel.Handle, hidden);
    }

    /// <summary>Only over the video itself, and never while a menu or another window (dialog) is in front.</summary>
    bool CanHideVideoCursor(System.Drawing.Point p)
    {
        if (!_fullscreen || Mouse.Captured != null || _seeking) return false;
        foreach (Window w in Application.Current.Windows)
            if (w != this && w != _overlay && w.IsActive) return false;
        var topLeft = VideoHost.PointToScreen(new Point(0, 0));
        var bottomRight = VideoHost.PointToScreen(new Point(VideoHost.ActualWidth, VideoHost.ActualHeight));
        return p.X >= topLeft.X && p.X < bottomRight.X && p.Y >= topLeft.Y && p.Y < bottomRight.Y;
    }

    void OverlayTick()
    {
        var cursor = WinForms.Cursor.Position;
        if (cursor != _lastCursor)
        {
            _lastCursor = cursor;
            SetVideoCursorHidden(false);
            ShowOverlay();
            return;
        }
        if (_overlay is not { IsVisible: true })
        {
            // Controls are hidden: the pointer goes with them while it rests over the video.
            SetVideoCursorHidden(CanHideVideoCursor(cursor));
            return;
        }
        // Stay while the mouse is on the controls, a slider is dragged or a menu is open.
        bool busy = _overlay.IsMouseOver || Mouse.Captured != null || _seeking;
        if (!busy && DateTime.Now - _lastActivity > OverlayIdle)
        {
            _overlay.Hide();
            // Hand the keyboard back to the main window if the overlay had it.
            if (!IsActive) Activate();
        }
    }

}
