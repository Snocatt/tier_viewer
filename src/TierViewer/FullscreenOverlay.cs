using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// The fullscreen controller: a borderless, transparent window laid over the video.
/// WPF can't draw on top of the native video window (the "airspace" problem), so the
/// main window's own control bar and info panel are moved in here while fullscreen.
/// </summary>
public sealed class FullscreenOverlay : Window
{
    static readonly Color Edge = Color.FromArgb(0xCC, 0x0F, 0x14, 0x1C); // #0F141C at 80%
    static readonly Color Clear = Color.FromArgb(0x00, 0x0F, 0x14, 0x1C);

    readonly Border _top;
    readonly Border _bottom;

    public FullscreenOverlay(Window owner)
    {
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false; // keys keep going to the video
        Title = AppInfo.Name + L.T("fullscreenoverlay.controls", " controls");

        // Fully transparent pixels let clicks through to the video, so only the bars catch the mouse.
        _top = new Border
        {
            VerticalAlignment = VerticalAlignment.Top,
            Padding = new Thickness(0, 0, 0, 48),
            Background = new LinearGradientBrush(Edge, Clear, 90),
        };
        _bottom = new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Padding = new Thickness(0, 56, 0, 0),
            Background = new LinearGradientBrush(Clear, Edge, 90),
        };
        Content = new Grid { Children = { _top, _bottom } };
    }

    /// <summary>The panels shown at the top (file info) and bottom (controls).</summary>
    public void SetPanels(FrameworkElement? top, FrameworkElement? bottom)
    {
        _top.Child = top;
        _bottom.Child = bottom;
    }

    /// <summary>Cover this screen rectangle (in device-independent pixels).</summary>
    public void Cover(Rect area)
    {
        Left = area.Left;
        Top = area.Top;
        Width = area.Width;
        Height = area.Height;
        if (_top.Child is FrameworkElement info) info.MaxWidth = Math.Max(area.Width * 0.6, 300);
    }
}
