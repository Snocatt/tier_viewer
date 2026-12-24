using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace TierViewer;

/// <summary>Control bar extras: key names in tooltips, mute by the speaker icon, the time display,
/// the seek bar's hover time and the emergency key.</summary>
public partial class MainWindow
{
    /// <summary>"Next (n)": a tooltip with the command's current first key, if it has one.</summary>
    static string WithKey(string text, string command) =>
        Hotkeys.FirstKey(command) is { Length: > 0 } key ? $"{text} ({key})" : text;

    void VolumeIcon_Click(object sender, MouseButtonEventArgs e) => TryCycle("mute");

    void TimeText_Click(object sender, MouseButtonEventArgs e)
    {
        Settings.Current.ShowRemaining = !Settings.Current.ShowRemaining;
        Settings.Current.Save();
        UpdateTime();
    }

    /// <summary>The window title while a file plays: its name only when the mode allows (the taskbar shows the title).</summary>
    string PlayingTitle(MediaItem item) => Modes.TitleShowsName ? $"{AppInfo.Name} — {item.Name}" : AppInfo.Name;

    bool _bossHidden;

    /// <summary>Boss key: pause, mute, leave fullscreen, blank the window (so the taskbar preview shows nothing)
    /// and minimize. Coming back shows the window again, still paused and muted.</summary>
    void Panic()
    {
        if (_current != null && !_stopped && !_paused) TrySet("pause", "yes");
        TrySet("mute", "yes");
        if (_fullscreen) SetFullscreen(false);
        _playlistWindow?.Hide();
        if (_playlistWindow != null) PlaylistToggle.IsChecked = false;
        if (Content is UIElement root) root.Visibility = Visibility.Hidden;
        Title = AppInfo.Name;
        _bossHidden = true;
        // Minimize once the blank window has been drawn, so the taskbar keeps the blank picture.
        Dispatcher.BeginInvoke(() => WindowState = WindowState.Minimized, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (!_bossHidden || WindowState == WindowState.Minimized) return;
        _bossHidden = false;
        if (Content is UIElement root) root.Visibility = Visibility.Visible;
        if (_current != null && !_stopped) Title = PlayingTitle(_current);
    }

    // ---------------- seek bar: the time under the mouse ----------------

    Popup? _seekTip;
    TextBlock? _seekTipText;
    System.Windows.Controls.Image? _seekTipImage; // the comic reader: the page under the mouse
    int _seekTipPage = -1;

    void SetupSeekHover()
    {
        _seekTipText = new TextBlock { FontSize = 12, Foreground = (System.Windows.Media.Brush)FindResource("TextBrush") };
        _seekTip = new Popup
        {
            PlacementTarget = SeekSlider,
            Placement = PlacementMode.Relative,
            AllowsTransparency = true,
            IsHitTestVisible = false,
            Child = new Border
            {
                Background = (System.Windows.Media.Brush)FindResource("CardBrush"),
                BorderBrush = (System.Windows.Media.Brush)FindResource("BorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Child = new StackPanel { Children = { (_seekTipImage = new System.Windows.Controls.Image { MaxWidth = 150, MaxHeight = 210, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 4) }), _seekTipText } },
            },
        };
        SeekSlider.MouseMove += (_, e) => ShowSeekTip(e);
        SeekSlider.MouseLeave += (_, _) => { _seekTip.IsOpen = false; _seekTipPage = -1; };
    }

    void ShowSeekTip(MouseEventArgs e)
    {
        if (_seekTip == null || _seekTipText == null) return;
        if (ReaderOpen && _pages.Count > 0) { ShowPageTip(e); return; }
        if (_seekTipImage != null) _seekTipImage.Visibility = Visibility.Collapsed;
        if (_current == null || _duration <= 0 || SeekSlider.Template.FindName("PART_Track", SeekSlider) is not System.Windows.Controls.Primitives.Track track)
        {
            _seekTip.IsOpen = false;
            return;
        }
        double seconds = Math.Clamp(track.ValueFromPoint(e.GetPosition(track)), 0, _duration);
        _seekTipText.Text = FormatTime(seconds, _duration);
        _seekTip.Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _seekTip.Child.DesiredSize;
        _seekTip.HorizontalOffset = e.GetPosition(SeekSlider).X - size.Width / 2;
        _seekTip.VerticalOffset = -size.Height - 4;
        _seekTip.IsOpen = true;
    }

    /// <summary>The page slider: the page under the mouse, its number and picture.</summary>
    void ShowPageTip(MouseEventArgs e)
    {
        if (_seekTip == null || _seekTipText == null || _seekTipImage == null ||
            SeekSlider.Template.FindName("PART_Track", SeekSlider) is not System.Windows.Controls.Primitives.Track track) return;
        int page = (int)Math.Round(Math.Clamp(track.ValueFromPoint(e.GetPosition(track)), 0, _pages.Count - 1));
        _seekTipText.Text = L.F("viewer.pageOf", "{0} / {1}", page + 1, _pages.Count);
        if (page != _seekTipPage)
        {
            _seekTipPage = page;
            var task = ThumbTask(page);
            if (task.IsCompletedSuccessfully) SetTipPicture(task.Result);
            else task.ContinueWith(t => Dispatcher.BeginInvoke(() => { if (_seekTipPage == page) SetTipPicture(t.IsCompletedSuccessfully ? t.Result : null); }));
        }
        PlaceTip(e);
    }

    void SetTipPicture(System.Windows.Media.Imaging.BitmapSource? pic)
    {
        if (_seekTipImage == null) return;
        _seekTipImage.Source = pic;
        _seekTipImage.Visibility = pic != null ? Visibility.Visible : Visibility.Collapsed;
    }

    void PlaceTip(MouseEventArgs e)
    {
        _seekTip!.Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _seekTip.Child.DesiredSize;
        _seekTip.HorizontalOffset = e.GetPosition(SeekSlider).X - size.Width / 2;
        _seekTip.VerticalOffset = -size.Height - 4;
        _seekTip.IsOpen = true;
    }

    // ---------------- control bar layout ----------------

    void ControlRow_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutControlBar();

    bool _controlsStacked;

    /// <summary>
    /// The transport buttons and the right group (volume, play modes, tiers) share one row while both fit.
    /// In a narrow video area the right group gets its own row, where it wraps, so nothing is cut off.
    /// </summary>
    void LayoutControlBar()
    {
        // The room there really is: the row itself can be arranged wider than the bar and be cut off.
        double room = ControlBar.ActualWidth - ControlBar.Padding.Left - ControlBar.Padding.Right;
        if (room <= 0) return;
        // Natural widths: both panels measure their children with unlimited width.
        double right = 0;
        foreach (UIElement child in ControlRight.Children) right += child.DesiredSize.Width;
        bool stack = ControlLeft.DesiredSize.Width + right + ControlEnd.DesiredSize.Width + (_controlsStacked ? 17 : 0) + 8 > room; // 17: the hidden divider
        if (stack != _controlsStacked)
        {
            _controlsStacked = stack;
            Grid.SetRow(ControlRight, stack ? 1 : 0);
            Grid.SetColumn(ControlRight, stack ? 0 : 1);
            Grid.SetColumnSpan(ControlRight, stack ? 3 : 1);
            ControlEndLine.Visibility = stack ? Visibility.Collapsed : Visibility.Visible;
            ControlRight.HorizontalAlignment = stack ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            ControlRight.Margin = new Thickness(0, stack ? 6 : 0, 0, 0);
        }
        ControlRight.MaxWidth = stack ? room : double.PositiveInfinity;
    }
}
