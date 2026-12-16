using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TierViewer;

/// <summary>
/// The comic reader's picture area. It takes the video's place in the main window (the video window is hidden:
/// WPF can't draw over it). It only shows what <see cref="MainWindow"/> gives it and reports clicks; page logic
/// lives in MainWindow.Viewer.cs. A layer above the page is kept for later overlays (translation boxes).
/// </summary>
public sealed class ReaderView : UserControl
{
    readonly Image _image = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _pageText = new()
    {
        Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), FontSize = 13,
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 12, 8), Padding = new Thickness(8, 2, 8, 2),
        Background = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)), IsHitTestVisible = false,
    };
    readonly TextBlock _message = new()
    {
        Foreground = Brushes.Gray, FontSize = 15, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24),
        IsHitTestVisible = false,
    };

    /// <summary>For later: drawings over the page (translation boxes and similar).</summary>
    public Canvas Overlay { get; } = new() { IsHitTestVisible = false };

    /// <summary>A click on the left (-1) or right (+1) half of the picture.</summary>
    public event Action<int>? Turn;
    public event Action? DoubleClicked;
    /// <summary>The mouse wheel: +1 down (next page), -1 up.</summary>
    public event Action<int>? Wheel;
    /// <summary>Mouse back (-1) and forward (+1) buttons: previous / next volume.</summary>
    public event Action<int>? VolumeButton;

    public ReaderView()
    {
        Background = Brushes.Black;
        Focusable = false;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        UseLayoutRounding = true;
        var grid = new Grid();
        grid.Children.Add(_image);
        grid.Children.Add(Overlay);
        grid.Children.Add(_message);
        grid.Children.Add(_pageText);
        Content = grid;

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { DoubleClicked?.Invoke(); e.Handled = true; return; }
            Turn?.Invoke(e.GetPosition(this).X >= ActualWidth / 2 ? +1 : -1);
            e.Handled = true;
        };
        MouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None) return; // Ctrl+wheel: zoom, later
            Wheel?.Invoke(e.Delta < 0 ? +1 : -1);
            e.Handled = true;
        };
        MouseDown += (_, e) =>
        {
            if (e.ChangedButton is MouseButton.XButton1 or MouseButton.XButton2)
            {
                VolumeButton?.Invoke(e.ChangedButton == MouseButton.XButton2 ? +1 : -1);
                e.Handled = true;
            }
        };
    }

    /// <summary>The size of the picture area in device pixels (what pages are decoded to).</summary>
    public (int W, int H) DeviceSize()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        return ((int)Math.Ceiling(ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
    }

    public void Show(BitmapSource? page, string pageText, string? message = null)
    {
        // Fit to the window. Pages were decoded to this size, so large pages show about 1:1; small ones grow.
        _image.Source = page;
        _pageText.Text = pageText;
        _pageText.Visibility = pageText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _message.Text = message ?? "";
        _message.Visibility = message != null ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Clear() => Show(null, "");
}
