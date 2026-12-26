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
    // Picture adjustments shown on screen only: rotation and mirroring turn the whole page area.
    readonly RotateTransform _rotate = new();
    readonly ScaleTransform _mirror = new();
    // The magnifier (held z): a round lens that shows the picture under the mouse enlarged.
    const double LensSize = 340, LensPower = 2.5;
    readonly Border _lens = new()
    {
        Width = LensSize, Height = LensSize, CornerRadius = new CornerRadius(LensSize / 2), BorderThickness = new Thickness(3),
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50)), IsHitTestVisible = false,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 0.8 },
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed,
    };
    readonly VisualBrush _lensBrush;
    // Dragging the picture: a press that moves more than a few pixels pans instead of turning the page.
    Point? _down;
    Point _last;
    bool _dragged;
    string _background = "black";
    bool _edgePending;
    readonly Grid _root = new();
    UIElement? _gridHost;
    // Selecting a part of a page: a drag on a page that fits the window (or any drag with Shift or the select tool).
    bool _selecting;
    readonly System.Windows.Shapes.Rectangle _selBox = new()
    {
        Stroke = new SolidColorBrush(Color.FromRgb(0x2F, 0x80, 0xFF)), StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 3, 2 },
        Fill = new SolidColorBrush(Color.FromArgb(0x40, 0x2F, 0x80, 0xFF)), IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed,
    };
    readonly StackPanel _selBar = new()
    {
        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x20, 0x20, 0x20)), Visibility = Visibility.Collapsed,
    };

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
    /// <summary>Ctrl+wheel: zoom in (+1) or out (-1) at the mouse.</summary>
    public event Action<int, Point>? ZoomWheel;
    /// <summary>The middle mouse button (next fit mode).</summary>
    public event Action? MiddleClicked;

    /// <summary>How much the pages are enlarged over their fit size (1: as the fit mode lays them out).</summary>
    public double Zoom { get; private set; } = 1;
    /// <summary>Rotation in degrees (0, 90, 180, 270), applied to the whole page area.</summary>
    public int Rotation { get; private set; }
    public bool Mirrored { get; private set; }
    public bool LensOn => _lens.Visibility == Visibility.Visible;
    bool Turned => Rotation % 180 != 0;

    /// <summary>When a menu (right-click menu or a menu bar list) last closed. The click that closes a menu also
    /// reaches the page; it must not act on it.</summary>
    static long _menuClosedAt;
    static int _menusOpen;

    static ReaderView()
    {
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((_, _) => _menusOpen++));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.ClosedEvent, new RoutedEventHandler((_, _) => MenuClosed()));
        EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuOpenedEvent, new RoutedEventHandler((s, e) => { if (e.OriginalSource == s) _menusOpen++; }));
        EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuClosedEvent, new RoutedEventHandler((s, e) => { if (e.OriginalSource == s) MenuClosed(); }));
    }

    static void MenuClosed() { _menusOpen = Math.Max(0, _menusOpen - 1); _menuClosedAt = Environment.TickCount64; }

    /// <summary>A menu is open, or closed so recently that this click is the one that closed it.</summary>
    static bool ClickClosesMenu => _menusOpen > 0 || Environment.TickCount64 - _menuClosedAt < 300;

    public ReaderView()
    {
        Background = Brushes.Black;
        Focusable = false;
        UseLayoutRounding = true;
        _scroll.Content = _pages;
        _pages.LayoutTransform = new TransformGroup { Children = { _mirror, _rotate } };
        _lensBrush = new VisualBrush(_scroll) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(_lensBrush, BitmapScalingMode.HighQuality);
        _lens.Background = _lensBrush;
        var grid = _root;
        grid.Children.Add(_scroll);
        grid.Children.Add(Overlay);
        grid.Children.Add(_message);
        grid.Children.Add(_modeText);
        grid.Children.Add(_pageText);
        grid.Children.Add(_lens);
        grid.Children.Add(_selBox);
        grid.Children.Add(_selBar);
        _selBar.MouseLeftButtonDown += (_, e) => e.Handled = true; // a press between the buttons does nothing
        _selBar.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Content = grid;
        _modeTimer = new DispatcherTimer(TimeSpan.FromSeconds(2.5), DispatcherPriority.Background,
            (_, _) => { _modeTimer!.Stop(); _modeText.Visibility = Visibility.Collapsed; }, Dispatcher);
        _scroll.ScrollChanged += (_, e) =>
        {
            // The selection is drawn on the screen: anything that moves the pages takes it away.
            if (e.VerticalChange != 0 || e.HorizontalChange != 0 || e.ExtentHeightChange != 0 || e.ExtentWidthChange != 0) ClearSelection();
            if (e.VerticalChange != 0 || e.ExtentHeightChange != 0) Scrolled?.Invoke();
        };
        SizeChanged += (_, _) => ClearSelection();

        MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            // (A count left over by a menu that never reported closing costs one click at most.)
            if (ClickClosesMenu) { _menusOpen = 0; _menuClosedAt = Environment.TickCount64; _down = null; return; }
            if (e.ClickCount == 2) { _down = null; ClearSelection(); DoubleClicked?.Invoke(); return; }
            _down = _last = e.GetPosition(this);
            _dragged = false;
            // Drag selects where there is nothing to pan; Shift or the select tool selects always.
            _selecting = SelectTool || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
                || (_scroll.ScrollableWidth < 1 && _scroll.ScrollableHeight < 1);
            CaptureMouse();
        };
        MouseMove += (_, e) =>
        {
            var p = e.GetPosition(this);
            if (LensOn) PlaceLens(p);
            if (_down is not { } down || e.LeftButton != MouseButtonState.Pressed) return;
            if (!_dragged && (p - down).Length > 6)
            {
                _dragged = true;
                StopScrolling();
                if (_selecting) ClearSelection(); else Cursor = Cursors.SizeAll;
            }
            if (_dragged && _selecting) DrawSelection(new Rect(down, p));
            else if (_dragged)
            {
                _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - (p.X - _last.X));
                _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - (p.Y - _last.Y));
            }
            _last = p;
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (_down is not { } down) return;
            _down = null;
            ReleaseMouseCapture();
            e.Handled = true;
            if (_dragged && _selecting) { FinishSelection(); return; }
            if (_dragged) { Cursor = LensOn ? Cursors.None : null; return; }
            // A click with a selection shown only takes the selection away.
            if (HasSelection) { ClearSelection(); return; }
            Turn?.Invoke(down.X >= ActualWidth / 2 ? +1 : -1);
        };
        PreviewMouseWheel += (_, e) =>
        {
            if (_gridHost != null) return; // the page grid scrolls itself
            e.Handled = true; // the scroll area would scroll by itself
            if (Keyboard.Modifiers == ModifierKeys.Control) { ZoomWheel?.Invoke(e.Delta > 0 ? +1 : -1, e.GetPosition(this)); return; }
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            Wheel?.Invoke(e.Delta < 0 ? +1 : -1);
        };
        MouseDown += (_, e) =>
        {
            if (e.ChangedButton is MouseButton.XButton1 or MouseButton.XButton2)
            {
                VolumeButton?.Invoke(e.ChangedButton == MouseButton.XButton2 ? +1 : -1);
                e.Handled = true;
            }
            else if (e.ChangedButton == MouseButton.Middle) { MiddleClicked?.Invoke(); e.Handled = true; }
        };
    }

    /// <summary>Show a layer over the pages (the page grid), or take it away (null).</summary>
    UIElement? _cardHost;

    /// <summary>The rating card over the pages (null: none).</summary>
    public void ShowCard(UIElement? card)
    {
        if (_cardHost != null) _root.Children.Remove(_cardHost);
        _cardHost = card;
        if (card != null) _root.Children.Add(card);
    }

    public void ShowGrid(UIElement? layer)
    {
        if (_gridHost != null) _root.Children.Remove(_gridHost);
        _gridHost = layer;
        if (layer != null) _root.Children.Add(layer);
    }

    // ---------------- zoom, rotation, magnifier, background ----------------

    /// <summary>Enlarge the pages to <paramref name="zoom"/> times their fit size, keeping the picture under
    /// <paramref name="at"/> (default: the middle of the screen) where it is.</summary>
    public void SetZoom(double zoom, Point? at = null)
    {
        if (Math.Abs(zoom - Zoom) < 1e-6 || _pages.Children.Count == 0) { Zoom = zoom; return; }
        StopScrolling();
        var anchor = at ?? new Point(ActualWidth / 2, ActualHeight / 2);
        var before = PagesBounds();
        double fx = before.Width > 0 ? (anchor.X - before.X) / before.Width : 0.5;
        double fy = before.Height > 0 ? (anchor.Y - before.Y) / before.Height : 0.5;
        double ratio = zoom / Zoom;
        Zoom = zoom;
        foreach (var image in _pages.Children.OfType<Image>())
        {
            image.Width = Math.Max(1, image.Width * ratio);
            image.Height = Math.Max(1, image.Height * ratio);
        }
        _scroll.UpdateLayout();
        var after = PagesBounds();
        _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset + (after.X + fx * after.Width - anchor.X));
        _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + (after.Y + fy * after.Height - anchor.Y));
    }

    /// <summary>Forget the zoom without laying out (the next <see cref="ShowPaged"/> lays out at fit size).</summary>
    public void ResetZoom() => Zoom = 1;

    Rect PagesBounds() =>
        _pages.ActualWidth > 0 ? _pages.TransformToAncestor(this).TransformBounds(new Rect(0, 0, _pages.ActualWidth, _pages.ActualHeight)) : Rect.Empty;

    /// <summary>Turn the page area by <paramref name="rotation"/> degrees and mirror it left to right.</summary>
    public void SetTurn(int rotation, bool mirrored)
    {
        ClearSelection();
        Rotation = ((rotation % 360) + 360) % 360;
        Mirrored = mirrored;
        _rotate.Angle = Rotation;
        _mirror.ScaleX = mirrored ? -1 : 1;
    }

    /// <summary>Show or hide the magnifier at the mouse.</summary>
    public void ShowLens(bool on)
    {
        if (on == LensOn) return;
        _lens.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (_down == null) Cursor = on ? Cursors.None : null;
        if (on)
        {
            var p = Mouse.GetPosition(this);
            if (p.X < 0 || p.Y < 0 || p.X > ActualWidth || p.Y > ActualHeight) p = new Point(ActualWidth / 2, ActualHeight / 2);
            PlaceLens(p);
        }
    }

    void PlaceLens(Point p)
    {
        _lens.Margin = new Thickness(p.X - LensSize / 2, p.Y - LensSize / 2, 0, 0);
        double side = LensSize / LensPower;
        _lensBrush.Viewbox = new Rect(p.X - side / 2, p.Y - side / 2, side, side);
    }

    /// <summary>The colour behind the pages: black, gray, white or edge (the average colour of the page's border).</summary>
    public void SetBackground(string mode)
    {
        _background = mode;
        Background = mode switch { "gray" => new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)), "white" => Brushes.White, _ => Brushes.Black };
        if (mode == "edge")
        {
            var shown = _pages.Children.OfType<Image>().Select(i => i.Source).OfType<BitmapSource>().ToList();
            if (shown.Count > 0) Background = new SolidColorBrush(EdgeColor(shown));
            else _edgePending = true;
        }
    }

    void UpdateEdge(IEnumerable<BitmapSource> pics)
    {
        _edgePending = false;
        var list = pics.ToList();
        if (_background == "edge" && list.Count > 0) Background = new SolidColorBrush(EdgeColor(list));
    }

    /// <summary>The average colour of the outer rows and columns of the pages.</summary>
    static Color EdgeColor(List<BitmapSource> pics)
    {
        long r = 0, g = 0, b = 0, n = 0;
        foreach (var pic in pics)
        {
            BitmapSource src = pic.Format == PixelFormats.Bgra32 ? pic : new FormatConvertedBitmap(pic, PixelFormats.Bgra32, null, 0);
            int w = src.PixelWidth, h = src.PixelHeight;
            if (w < 1 || h < 1) continue;
            foreach (var rect in new[] { new Int32Rect(0, 0, w, 1), new Int32Rect(0, h - 1, w, 1), new Int32Rect(0, 0, 1, h), new Int32Rect(w - 1, 0, 1, h) })
            {
                var buf = new byte[rect.Width * rect.Height * 4];
                try { src.CopyPixels(rect, buf, rect.Width * 4, 0); } catch (Exception) { continue; }
                for (int i = 0; i < buf.Length; i += 4) { b += buf[i]; g += buf[i + 1]; r += buf[i + 2]; n++; }
            }
        }
        return n == 0 ? Colors.Black : Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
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

    System.Windows.Threading.DispatcherTimer? _animTimer;
    AnimationPlayer? _anim;

    /// <summary>Plays a moving picture in a loop in a page slot. Stops with the next page shown. The player is closed here,
    /// also when it can't be shown.</summary>
    public void Animate(int slot, AnimationPlayer player)
    {
        StopAnimation();
        if (_strip || slot >= _images.Count) { player.Dispose(); return; }
        _anim = player;
        var image = _images[slot];
        WriteableBitmap? screen = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double due = 0; // when the next frame is to show, on the clock
        int shown = 0;
        var timer = _animTimer = new(System.Windows.Threading.DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(1) };
        timer.Tick += (_, _) =>
        {
            // Nobody sees it (another view, a minimized window): wait, and read nothing.
            if (!IsVisible || Window.GetWindow(this)?.WindowState == WindowState.Minimized)
            {
                timer.Interval = TimeSpan.FromMilliseconds(250);
                due = clock.Elapsed.TotalMilliseconds;
                return;
            }
            double now = clock.Elapsed.TotalMilliseconds;
            AnimationPlayer.Frame? frame = null;
            while (now >= due - 2 && player.TryTake(out var next))
            {
                if (frame != null) player.Return(frame); // late: this one's time is over already
                frame = next;
                due += next.Delay;
            }
            if (frame != null)
            {
                bool first = screen == null;
                screen ??= new WriteableBitmap(player.Width, player.Height, 96, 96, PixelFormats.Pbgra32, null);
                screen.WritePixels(new Int32Rect(0, 0, player.Width, player.Height), frame.Pixels, player.Width * 4, 0);
                player.Return(frame);
                if (first)
                {
                    image.Source = screen;
                    due = now + frame.Delay;
                    PageDecoder.Log("animation\tmoving");
                }
                if (++shown % 100 == 0) PageDecoder.Log($"animation\t{shown} frames shown in {now:0} ms");
            }
            else if (player.Ended) { StopAnimation(); return; }
            // Reading can't keep up: play slower instead of rushing through what comes later.
            if (now > due + 100) due = now;
            timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, due - clock.Elapsed.TotalMilliseconds));
        };
        timer.Start();
    }

    public void StopAnimation()
    {
        _animTimer?.Stop();
        _animTimer = null;
        _anim?.Dispose();
        _anim = null;
    }

    /// <summary>One or two pages side by side, given in screen order (left first), sized by <paramref name="fit"/>.
    /// Pages were decoded at least as big as they are shown, so they are only ever reduced here, except where
    /// <paramref name="enlarge"/> lets a small page grow to the window. <paramref name="from"/>: -1 shows the top
    /// (and the reading side) of a page that doesn't fit, +1 its bottom (turning back), 0 keeps the part shown now
    /// (the same pages decoded again, sharper). Turned a quarter, the fit mode reads the window sideways; the zoom
    /// enlarges the result.</summary>
    public void ShowPaged(IReadOnlyList<BitmapSource?> pics, ReaderFit fit, bool enlarge, bool rtl, int from)
    {
        ClearSelection();
        StopAnimation();
        _strip = false;
        _rtl = rtl;
        StopScrolling();
        var shown = pics.Where(p => p != null).Cast<BitmapSource>().ToList();
        // Keeping the place: the point in the middle of the screen, as a share of the pages.
        var before = PagesBounds();
        double fx = 0.5, fy = 0.5;
        if (from == 0 && before.Width > 0)
        {
            fx = (ActualWidth / 2 - before.X) / before.Width;
            fy = (ActualHeight / 2 - before.Y) / before.Height;
        }
        UsePages(shown.Count, Orientation.Horizontal);
        _pages.HorizontalAlignment = HorizontalAlignment.Center;
        _pages.VerticalAlignment = VerticalAlignment.Center;
        if (shown.Count == 0) return;
        UpdateEdge(shown);
        double dpi = Dpi, areaW = Math.Max(ActualWidth, 1), areaH = Math.Max(ActualHeight, 1);
        if (Turned) (areaW, areaH) = (areaH, areaW);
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
        height *= Zoom;
        for (int i = 0; i < shown.Count; i++)
        {
            var image = _images[i];
            image.Source = shown[i];
            image.Height = Math.Max(1, Math.Round(height * dpi) / dpi);
            image.Width = Math.Max(1, Math.Round(height * shown[i].PixelWidth / Math.Max(shown[i].PixelHeight, 1) * dpi) / dpi);
        }
        _pages.UpdateLayout();
        _scroll.UpdateLayout();
        if (from == 0)
        {
            var after = PagesBounds();
            _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset + (after.X + fx * after.Width - ActualWidth / 2));
            _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + (after.Y + fy * after.Height - ActualHeight / 2));
            return;
        }
        _scroll.ScrollToVerticalOffset(from > 0 ? _scroll.ScrollableHeight : 0);
        // Wider than the window: start on the side the page is read from.
        _scroll.ScrollToHorizontalOffset(rtl == from < 0 ? _scroll.ScrollableWidth : 0);
    }

    /// <summary>Vertical scroll mode: <paramref name="count"/> page slots of <paramref name="width"/> joined top to bottom,
    /// each <paramref name="heightOf"/> tall until its picture comes (<see cref="SetStripPage"/>).</summary>
    public void ShowStrip(int count, double width, Func<int, double> heightOf)
    {
        ClearSelection();
        StopAnimation();
        _strip = true;
        _rtl = false;
        StopScrolling();
        UsePages(count, Orientation.Vertical);
        _pages.HorizontalAlignment = HorizontalAlignment.Center;
        _pages.VerticalAlignment = VerticalAlignment.Top;
        _edgePending = true;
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
        if (_edgePending && page != null) UpdateEdge(new[] { page });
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

    /// <summary>Scroll to <paramref name="y"/> at once.</summary>
    public void JumpToY(double y) => ScrollYNow(y);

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

    /// <summary>Auto-scroll step (slideshow in vertical scroll): moves dy at once unless a smooth scroll is under way.
    /// False at the bottom.</summary>
    public bool Creep(double dy)
    {
        if (!double.IsNaN(_targetY)) return true;
        if (_scroll.VerticalOffset >= _scroll.ScrollableHeight - 0.5) return false;
        ScrollYNow(_scroll.VerticalOffset + dy);
        return true;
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

    // ---------------- selecting a part of a page ----------------

    /// <summary>The select tool: every drag selects (else a drag on a page bigger than the window pans).</summary>
    public bool SelectTool { get; set; }
    public bool HasSelection => _selBox.Visibility == Visibility.Visible && _selection.Width > 0;
    Rect _selection;
    /// <summary>A part of a page was selected; the owner fills the bar with <see cref="SetSelectionActions"/>.</summary>
    public event Action? Selected;

    void DrawSelection(Rect r)
    {
        var pages = PagesBounds();
        r.Intersect(pages.IsEmpty ? new Rect(0, 0, ActualWidth, ActualHeight) : pages);
        if (r.IsEmpty) { _selBox.Visibility = Visibility.Collapsed; return; }
        _selection = r;
        _selBox.Margin = new Thickness(r.X, r.Y, 0, 0);
        _selBox.Width = r.Width;
        _selBox.Height = r.Height;
        _selBox.Visibility = Visibility.Visible;
    }

    void FinishSelection()
    {
        if (!HasSelection || _selection.Width < 8 || _selection.Height < 8) { ClearSelection(); return; }
        Selected?.Invoke();
    }

    /// <summary>The buttons shown under the selection.</summary>
    public void SetSelectionActions(IEnumerable<(string Text, string Tip, Action Run)> actions)
    {
        _selBar.Children.Clear();
        foreach (var (text, tip, run) in actions)
        {
            var button = new Button
            {
                Content = text, ToolTip = tip, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(2), Focusable = false,
                Foreground = Brushes.White, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand,
            };
            button.Click += (_, _) => run();
            _selBar.Children.Add(button);
        }
        _selBar.Visibility = Visibility.Visible;
        _selBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _selBar.DesiredSize;
        double x = Math.Clamp(_selection.X, 0, Math.Max(0, ActualWidth - size.Width));
        double y = _selection.Bottom + 6 + size.Height <= ActualHeight ? _selection.Bottom + 6 : Math.Max(0, _selection.Y - size.Height - 6);
        _selBar.Margin = new Thickness(x, y, 0, 0);
    }

    public void ClearSelection()
    {
        if (_selBox.Visibility == Visibility.Collapsed && _selBar.Visibility == Visibility.Collapsed) return;
        _selBox.Visibility = Visibility.Collapsed;
        _selBar.Visibility = Visibility.Collapsed;
        _selection = Rect.Empty;
    }

    /// <summary>The selection on the page it covers most: the picture slot (screen order, or the page index in vertical
    /// scroll) and the part as shares (0-1) of that picture, before rotation and mirroring.</summary>
    public (int Slot, Rect Part)? SelectionOnPage()
    {
        if (!HasSelection) return null;
        (int Slot, Rect Part)? best = null;
        double bestArea = 0;
        for (int i = 0; i < _pages.Children.Count; i++)
        {
            if (_pages.Children[i] is not Image image || image.Source == null || image.ActualWidth <= 0) continue;
            var toScreen = image.TransformToAncestor(this);
            var bounds = toScreen.TransformBounds(new Rect(0, 0, image.ActualWidth, image.ActualHeight));
            var hit = Rect.Intersect(bounds, _selection);
            if (hit.IsEmpty || hit.Width * hit.Height <= bestArea) continue;
            if (toScreen.Inverse is not { } back) continue;
            var local = back.TransformBounds(hit);
            local.Intersect(new Rect(0, 0, image.ActualWidth, image.ActualHeight));
            if (local.IsEmpty) continue;
            bestArea = hit.Width * hit.Height;
            best = (i, new Rect(local.X / image.ActualWidth, local.Y / image.ActualHeight,
                local.Width / image.ActualWidth, local.Height / image.ActualHeight));
        }
        return best;
    }

    /// <summary>The zoom that makes the selection fill the window, and its middle (for <see cref="SetZoom"/>).</summary>
    public (double Zoom, Point Middle)? SelectionZoom()
    {
        if (!HasSelection) return null;
        double f = Math.Min(ActualWidth / _selection.Width, ActualHeight / _selection.Height);
        var middle = new Point(_selection.X + _selection.Width / 2, _selection.Y + _selection.Height / 2);
        return (Zoom * f, middle);
    }

    /// <summary>Scroll so that <paramref name="p"/> (a point on the screen) comes to the middle.</summary>
    public void CenterOn(Point p)
    {
        _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset + p.X - ActualWidth / 2);
        _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + p.Y - ActualHeight / 2);
    }

    public void Clear()
    {
        ClearSelection();
        StopScrolling();
        StopAnimation();
        ShowLens(false);
        foreach (var image in _images) image.Source = null;
        _pages.Children.Clear();
        ShowText("");
    }
}
