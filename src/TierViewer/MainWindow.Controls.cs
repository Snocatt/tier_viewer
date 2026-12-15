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
                Child = _seekTipText,
            },
        };
        SeekSlider.MouseMove += (_, e) => ShowSeekTip(e);
        SeekSlider.MouseLeave += (_, _) => _seekTip.IsOpen = false;
    }

    void ShowSeekTip(MouseEventArgs e)
    {
        if (_seekTip == null || _seekTipText == null) return;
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
}
