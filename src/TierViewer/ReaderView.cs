using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>
/// The comic reader's picture area. It takes the video's place in the main window (the video window is hidden:
/// WPF can't draw over it). It only shows what <see cref="MainWindow"/> gives it and reports clicks; page logic
/// lives in MainWindow.Viewer.cs. Pages sit in a scroll area: one or two side by side (sized by the fit mode), or
/// all of them top to bottom (vertical scroll for webtoons). A layer above the page is kept for later overlays.
/// </summary>
public sealed class ReaderView : UserControl
{
    readonly ScrollViewer _scroll = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
        Focusable = false, CanContentScroll = false, PanningMode = PanningMode.None,
    };
    readonly StackPanel _pages = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly List<Image> _images = new();
    readonly TextBlock _pageText = Label(HorizontalAlignment.Right, new Thickness(0, 0, 12, 8));
    readonly TextBlock _modeText = Label(HorizontalAlignment.Left, new Thickness(12, 0, 0, 8));
    readonly TextBlock _message = new()
    {
        Foreground = Brushes.Gray, FontSize = 15, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24),
        IsHitTestVisible = false,
    };
    readonly DispatcherTimer _modeTimer;
    bool _rtl, _strip;
    double _targetY = double.NaN, _targetX = double.NaN;

    static TextBlock Label(HorizontalAlignment side, Thickness margin) => new()
    {
        Foreground = Brushes.White, FontSize = 13,
        HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Bottom, Margin = margin, Padding = new Thickness(8, 2, 8, 2),
        Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x10, 0x10, 0x10)), IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };

    /// <summary>For later: drawings over the page (translation boxes and similar).</summary>
    public Canvas Overlay { get; } = new() { IsHitTestVisible = false };

    /// <summary>A click on the left (-1) or right (+1) half of the picture.</summary>
    public event Action<int>? Turn;
    public event Action? DoubleClicked;
    /// <summary>The mouse wheel: +1 down, -1 up.</summary>
    public event Action<int>? Wheel;
    /// <summary>Mouse back (-1) and forward (+1) buttons: previous / next volume.</summary>
    public event Action<int>? VolumeButton;
    /// <summary>The vertical scroll position changed (vertical scroll mode follows the page shown).</summary>
    public event Action? Scrolled;

    public ReaderView()
    {
        Background = Brushes.Black;
        Focusable = false;
        UseLayoutRounding = true;
        _scroll.Content = _pages;
        var grid = new Grid();
        grid.Children.Add(_scroll);
        grid.Children.Add(Overlay);
        grid.Children.Add(_message);
        grid.Children.Add(_modeText);
        grid.Children.Add(_pageText);
        Content = grid;
        _modeTimer = new DispatcherTimer(TimeSpan.FromSeconds(2.5), DispatcherPriority.Background,
            (_, _) => { _modeTimer!.Stop(); _modeText.Visibility = Visibility.Collapsed; }, Dispatcher);
        _scroll.ScrollChanged += (_, e) => { if (e.VerticalChange != 0 || e.ExtentHeightChange != 0) Scrolled?.Invoke(); };

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { DoubleClicked?.Invoke(); e.Handled = true; return; }
            Turn?.Invoke(e.GetPosition(this).X >= ActualWidth / 2 ? +1 : -1);
            e.Handled = true;
        };
        PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true; // the scroll area would scroll by itself
            if (Keyboard.Modifiers != ModifierKeys.None) return; // Ctrl+wheel: zoom, later
            Wheel?.Invoke(e.Delta < 0 ? +1 : -1);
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

    double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>The size of the picture area in device pixels (what pages are decoded to).</summary>
    public (int W, int H) DeviceSize()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        return ((int)Math.Ceiling(ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
    }

    Image ImageAt(int i)
    {
        while (_images.Count <= i)
        {
            var image = new Image { Stretch = Stretch.Fill, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            _images.Add(image);
        }
        return _images[i];
    }

    void UsePages(int count, Orientation orientation)
    {
        _pages.Orientation = orientation;
        while (_pages.Children.Count > count) _pages.Children.RemoveAt(_pages.Children.Count - 1);
        for (int i = 0; i < count; i++)
        {
            var image = ImageAt(i);
            if (_pages.Children.Count <= i) _pages.Children.Add(image);
        }
    }

    /// <summary>One or two pages side by side, given in screen order (left first), sized by <paramref name="fit"/>.
    /// Pages were decoded at least as big as they are shown, so they are only ever reduced here, except where
    /// <paramref name="enlarge"/> lets a small page grow to the window. <paramref name="from"/>: -1 shows the top
    /// (and the reading side) of a page that doesn't fit, +1 its bottom (turning back).</summary>
    public void ShowPaged(IReadOnlyList<BitmapSource?> pics, ReaderFit fit, bool enlarge, bool rtl, int from)
    {
        _strip = false;
        _rtl = rtl;
        StopScrolling();
        var shown = pics.Where(p => p != null).Cast<BitmapSource>().ToList();
        UsePages(shown.Count, Orientation.Horizontal);
        _pages.HorizontalAlignment = HorizontalAlignment.Center;
        _pages.VerticalAlignment = VerticalAlignment.Center;
        if (shown.Count == 0) return;
        double dpi = Dpi, areaW = Math.Max(ActualWidth, 1), areaH = Math.Max(ActualHeight, 1);
        double aspects = shown.Sum(p => (double)p.PixelWidth / Math.Max(p.PixelHeight, 1));
        double natural = shown.Min(p => p.PixelHeight / dpi); // the decoded size, the most a page shows without enlarging
        double height = fit switch
        {
            ReaderFit.Width => areaW / aspects,
            ReaderFit.Height => areaH,
            ReaderFit.Original => natural,
            _ => Math.Min(areaH, areaW / aspects),
        };
        if (!enlarge || fit == ReaderFit.Original) height = Math.Min(height, natural);
        for (int i = 0; i < shown.Count; i++)
        {
            var image = _images[i];
            image.Source = shown[i];
            image.Height = Math.Max(1, Math.Round(height * dpi) / dpi);
            image.Width = Math.Max(1, Math.Round(height * shown[i].PixelWidth / Math.Max(shown[i].PixelHeight, 1) * dpi) / dpi);
        }
        _pages.UpdateLayout();
        _scroll.UpdateLayout();
        _scroll.ScrollToVerticalOffset(from > 0 ? _scroll.ScrollableHeight : 0);
        // Wider than the window: start on the side the page is read from.
        _scroll.ScrollToHorizontalOffset(rtl == from < 0 ? _scroll.ScrollableWidth : 0);
    }

    /// <summary>Vertical scroll mode: <paramref name="count"/> page slots of <paramref name="width"/> joined top to bottom,
    /// each <paramref name="heightOf"/> tall until its picture comes (<see cref="SetStripPage"/>).</summary>
    public void ShowStrip(int count, double width, Func<int, double> heightOf)
    {
        _strip = true;
        _rtl = false;
        StopScrolling();
        UsePages(count, Orientation.Vertical);
        _pages.HorizontalAlignment = HorizontalAlignment.Center;
        _pages.VerticalAlignment = VerticalAlignment.Top;
        for (int i = 0; i < count; i++)
        {
            _images[i].Source = null;
            _images[i].Width = width;
            _images[i].Height = Math.Max(1, heightOf(i));
        }
        _pages.UpdateLayout();
        _scroll.UpdateLayout();
    }

    public void SetStripPage(int index, BitmapSource? page, double height)
    {
        if (!_strip || index >= _pages.Children.Count) return;
        var image = _images[index];
        // A page above the screen that changes height would push the page being read: keep it in place.
        double before = image.Height, top = StripTop(index);
        image.Source = page;
        image.Height = Math.Max(1, height);
        if (top + before <= _scroll.VerticalOffset && Math.Abs(height - before) > 0.5)
        {
            _scroll.UpdateLayout();
            ScrollYNow(_scroll.VerticalOffset + height - before);
        }
    }

    public double StripTop(int index)
    {
        double y = 0;
        for (int i = 0; i < index && i < _pages.Children.Count; i++) y += _images[i].Height;
        return y;
    }

    /// <summary>Vertical scroll mode: the page at the reading line (a third down the screen).</summary>
    public int StripPage()
    {
        double line = _scroll.VerticalOffset + ActualHeight / 3, y = 0;
        for (int i = 0; i < _pages.Children.Count; i++)
        {
            y += _images[i].Height;
            if (line < y) return i;
        }
        return Math.Max(_pages.Children.Count - 1, 0);
    }

    /// <summary>Vertical scroll mode: the pages on screen (first, last).</summary>
    public (int First, int Last) StripVisible()
    {
        double top = _scroll.VerticalOffset, bottom = top + ActualHeight, y = 0;
        int first = -1, last = -1;
        for (int i = 0; i < _pages.Children.Count; i++)
        {
            double h = _images[i].Height;
            if (y + h > top && y < bottom) { if (first < 0) first = i; last = i; }
            y += h;
            if (y >= bottom) break;
        }
        return first < 0 ? (0, 0) : (first, last);
    }

    public double VerticalOffset => _scroll.VerticalOffset;

    /// <summary>Scroll smoothly to <paramref name="y"/> (past the end: the end).</summary>
    public void ScrollToY(double y) => ScrollYTo(Math.Min(y, _scroll.ScrollableHeight));

    public void ScrollToPage(int index, bool smooth)
    {
        double y = Math.Min(StripTop(index), _scroll.ScrollableHeight);
        if (smooth) ScrollYTo(y); else ScrollYNow(y);
    }

    /// <summary>Is there more of the picture to scroll to in this direction (+1 down / along the reading direction)?</summary>
    public bool CanScroll(int dir)
    {
        double y = double.IsNaN(_targetY) ? _scroll.VerticalOffset : _targetY;
        if (_scroll.ScrollableHeight > 1) return dir > 0 ? y < _scroll.ScrollableHeight - 1 : y > 1;
        if (_strip || _scroll.ScrollableWidth <= 1) return false;
        double x = double.IsNaN(_targetX) ? _scroll.HorizontalOffset : _targetX;
        int along = _rtl ? -dir : dir;
        return along > 0 ? x < _scroll.ScrollableWidth - 1 : x > 1;
    }

    /// <summary>Scroll by a share of the screen, smoothly: down / up when the picture is taller than the window,
    /// else sideways along the reading direction.</summary>
    public void ScrollBy(int dir, double share)
    {
        if (_scroll.ScrollableHeight > 1 || _strip)
        {
            double from = double.IsNaN(_targetY) ? _scroll.VerticalOffset : _targetY;
            ScrollYTo(from + dir * share * ActualHeight);
        }
        else if (_scroll.ScrollableWidth > 1)
        {
            double from = double.IsNaN(_targetX) ? _scroll.HorizontalOffset : _targetX;
            _targetX = Math.Clamp(from + (_rtl ? -dir : dir) * share * ActualWidth, 0, _scroll.ScrollableWidth);
            StartScrolling();
        }
    }

    void ScrollYTo(double y)
    {
        _targetY = Math.Clamp(y, 0, _scroll.ScrollableHeight);
        StartScrolling();
    }

    void ScrollYNow(double y)
    {
        _targetY = double.NaN;
        _scroll.ScrollToVerticalOffset(Math.Clamp(y, 0, _scroll.ScrollableHeight));
    }

    bool _animating;

    void StartScrolling()
    {
        if (_animating) return;
        _animating = true;
        CompositionTarget.Rendering += Animate;
    }

    void StopScrolling()
    {
        _targetX = _targetY = double.NaN;
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= Animate;
    }

    /// <summary>Smooth scrolling: each frame moves a part of the way that is left.</summary>
    void Animate(object? sender, EventArgs e)
    {
        bool moving = false;
        if (!double.IsNaN(_targetY))
        {
            double d = _targetY - _scroll.VerticalOffset;
            if (Math.Abs(d) < 0.5) { _scroll.ScrollToVerticalOffset(_targetY); _targetY = double.NaN; }
            else { _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + d * 0.3); moving = true; }
        }
        if (!double.IsNaN(_targetX))
        {
            double d = _targetX - _scroll.HorizontalOffset;
            if (Math.Abs(d) < 0.5) { _scroll.ScrollToHorizontalOffset(_targetX); _targetX = double.NaN; }
            else { _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset + d * 0.3); moving = true; }
        }
        if (!moving) StopScrolling();
    }

    /// <summary>The page number (bottom right) and a message in the middle (null: none).</summary>
    public void ShowText(string pageText, string? message = null)
    {
        _pageText.Text = pageText;
        _pageText.Visibility = pageText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _message.Text = message ?? "";
        _message.Visibility = message != null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The view modes (bottom left), for a moment.</summary>
    public void ShowMode(string text)
    {
        _modeText.Text = text;
        _modeText.Visibility = Visibility.Visible;
        _modeTimer.Stop();
        _modeTimer.Start();
    }

    public void Clear()
    {
        StopScrolling();
        foreach (var image in _images) image.Source = null;
        _pages.Children.Clear();
        ShowText("");
    }
}
