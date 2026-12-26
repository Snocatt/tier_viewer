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

public partial class MainWindow : Window
{
    Mpv? _mpv;
    Library? _library;
    MediaItem? _current;
    Window? _playlistWindow;
    GridLength _playlistWidth = new(660);
    CancellationTokenSource? _durationScan;
    CancellationTokenSource? _fingerprintScan;

    // Random mode: items already played this round, and the items jumped away from (for p).
    bool _random;
    readonly HashSet<MediaItem> _seen = new();
    readonly List<MediaItem> _history = new();

    // Playback state from mpv. time-pos/duration arrive many times a second on mpv's thread;
    // a timer copies them to the UI a few times a second.
    double _timePos, _duration;
    bool _seeking, _volumeFromMpv, _fullscreen;
    WindowState _stateBeforeFullscreen;
    double? _videoW, _videoH, _fps;
    string? _codec, _channels;
    readonly DispatcherTimer _uiTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly Dictionary<string, string?> _startupValues = new();
    readonly List<(System.Windows.Controls.Primitives.ToggleButton Button, TextBlock Hint, int? Stars)> _segments = new();

    // Fullscreen controller: shown on mouse move or a key, hidden after a short idle time.
    static readonly TimeSpan OverlayIdle = TimeSpan.FromSeconds(2);
    FullscreenOverlay? _overlay;
    readonly DispatcherTimer _overlayTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    System.Drawing.Point _lastCursor;
    DateTime _lastActivity;
    Brush? _barBackground, _infoBackground;
    Thickness _infoBorder;

    public MainWindow()
    {
        PageDecoder.Mark("window: begin");
        InitializeComponent();
        PageDecoder.Mark("window: layout file read");
        BuildMenuBar();
        Config.Apply(Settings.Current);
        Loaded += OnLoaded;
        Closed += OnClosed;
        SourceInitialized += (_, _) => WindowPlacement.Apply(this, Settings.Current.Window);
        Closing += (_, _) => SaveLastState();
        RestorePanelState();
        InitInsight();
        InitStart();

        Playlist.PlayRequested += Play;
        Playlist.PageRequested += OpenPage;
        Playlist.PagesTrashRequested += TrashPages;
        Playlist.DetachToggleRequested += ToggleDetached;
        Playlist.SelectionRulesChanged += UpdateBadges;
        Playlist.FilterMenuRequested += ShowFilterMenu;
        Playlist.SaveFilterRequested += SaveCollection;
        Playlist.OpenMenuRequested += AddOpenItems;
        Playlist.UnitRequested += ChangeUnit;
        Playlist.ItemCommand += (items, cmd) =>
        {
            if (cmd == "subtitles") QueueSubtitles(items);
            else if (cmd == "delsubs") DeleteSubtitles(items);
            else if (items.Count == 1 && !IsListOnlyCommand(cmd)) RunCommand(cmd, items[0]);
            else RunOnMany(items, cmd);
        };

        _uiTimer.Tick += (_, _) => { UpdateTime(); TrackWatching(); SkimTick(); };
        _overlayTimer.Tick += (_, _) => OverlayTick();
        SizeChanged += (_, _) => { if (_fullscreen) Dispatcher.BeginInvoke(PlaceOverlay, DispatcherPriority.Loaded); };
        // Slider marks clicks handled once it has moved, so listen to handled events too.
        SeekSlider.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, _) =>
        {
            _seeking = true;
            Seek(SeekSlider.Value, exact: false);
        }), handledEventsToo: true);
        SeekSlider.AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, _) => EndSeek()), handledEventsToo: true);
        SeekSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => EndSeek()), handledEventsToo: true);
        SeekSlider.ValueChanged += (_, e) => { if (_seeking) Seek(e.NewValue, exact: false); };
        VolumeSlider.ValueChanged += (_, e) =>
        {
            if (!_volumeFromMpv) TrySet("volume", e.NewValue.ToString("0", CultureInfo.InvariantCulture));
        };
        BuildTierSegments();
        SetupSeekHover();
        PageDecoder.Mark("window: first half built");

        // The video area is a native (WinForms) window, so WPF drag events never reach it.
        VideoPanel.DragEnter += (_, e) =>
            e.Effect = e.Data?.GetDataPresent(WinForms.DataFormats.FileDrop) == true || e.Data?.GetDataPresent(WinForms.DataFormats.UnicodeText) == true
                ? WinForms.DragDropEffects.Copy : WinForms.DragDropEffects.None;
        VideoPanel.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(WinForms.DataFormats.FileDrop) is string[] paths) OpenPaths(paths);
            else if (AddressIn(e.Data?.GetData(WinForms.DataFormats.UnicodeText) as string) is { } url) OpenAddress(url);
        };
        // mpv's embedded window doesn't receive mouse input, so the host panel gets the clicks.
        VideoPanel.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left) RunCommand("fullscreen");
        };
        // Drag on the video (not fullscreen): move the whole window, like dragging the title bar.
        // Starts only after the mouse moves past the system drag distance, so clicks and double-clicks still work.
        System.Drawing.Point? pressAt = null;
        VideoPanel.MouseDown += (_, e) => pressAt = e.Button == WinForms.MouseButtons.Left && e.Clicks == 1 ? e.Location : null;
        VideoPanel.MouseUp += (_, _) => pressAt = null;
        VideoPanel.MouseMove += (_, e) =>
        {
            if (pressAt is not { } p0 || e.Button != WinForms.MouseButtons.Left || _fullscreen) return;
            var d = WinForms.SystemInformation.DragSize;
            if (Math.Abs(e.X - p0.X) < d.Width && Math.Abs(e.Y - p0.Y) < d.Height) return;
            pressAt = null;
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            WindowDrag.ReleaseCapture();
            WindowDrag.SendMessage(hwnd, 0x00A1 /* WM_NCLBUTTONDOWN */, (IntPtr)2 /* HTCAPTION */, IntPtr.Zero);
        };
        // Wheel over the video: volume. Wheel messages go to the focused window, not the one under
        // the mouse, so catch them on the thread's message queue.
        System.Windows.Interop.ComponentDispatcher.ThreadFilterMessage += (ref System.Windows.Interop.MSG msg, ref bool handled) =>
        {
            const int WM_MOUSEWHEEL = 0x020A;
            if (handled || msg.message != WM_MOUSEWHEEL || !IsLoaded || !VideoHost.IsVisible) return;
            if (_overlay is { IsMouseOver: true }) return; // over the fullscreen controls
            // A dialog (tag search, preferences…) may sit over the video: its wheel is its own.
            foreach (Window w in Application.Current.Windows)
                if (w != this && w != _overlay && w.IsActive) return;
            var p = WinForms.Cursor.Position;
            var topLeft = VideoHost.PointToScreen(new Point(0, 0));
            var bottomRight = VideoHost.PointToScreen(new Point(VideoHost.ActualWidth, VideoHost.ActualHeight));
            if (p.X < topLeft.X || p.X >= bottomRight.X || p.Y < topLeft.Y || p.Y >= bottomRight.Y) return;
            int delta = (short)((msg.wParam.ToInt64() >> 16) & 0xFFFF);
            int steps = Math.Max(1, Math.Abs(delta) / 120); // one wheel notch = 120
            try { _mpv?.Command("add", "volume", ((delta > 0 ? 5 : -5) * steps).ToString()); } catch { }
            if (_fullscreen) ShowOverlay();
            handled = true;
        };
        // Wheel click: play / pause.
        VideoPanel.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Middle) RunCommand("pause");
            else if (e.Button == WinForms.MouseButtons.Right)
            {
                if (_current == null) ShowEmptyVideoMenu(); else ShowVideoContextMenu();
            }
        };
    }

    // ---------------- info bar ----------------

    void UpdateInfo()
    {
        var item = _current;
        FileNameText.Text = item?.Name ?? (_library is { Items.Count: > 0 } ? L.T("main.xaml.Nothing playing: pick a video from the list", "Nothing playing: pick a video from the list")
            : L.T("main.nothingOpen", "Nothing is open yet"));
        TierBadge.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        if (item != null)
        {
            var tierColor = Theme.TierBrush(item.Stars);
            TierBadge.Background = new SolidColorBrush(((SolidColorBrush)tierColor).Color) { Opacity = 0.16 };
            TierBadge.BorderBrush = tierColor;
            TierBadge.ToolTip = item.Stars != null ? item.RatingText : L.F("main.xaml.Not rated yet (1–{})", "Not rated yet (1–{0})", Config.Tiers.Max(t => t.Key));
            TierBadgeText.Text = item.Stars != null ? L.F("main.xaml.{} TIER", "{0} TIER", item.TierLabel) : L.T("main.xaml.UNRATED", "UNRATED");
            TierBadgeText.Foreground = item.Stars != null ? tierColor : (Brush)FindResource("TextBrush");
        }
        UpdateTierSegments();
        UpdateTagChips();
        UpdateFileStats();
        AddTagButton.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        UpdateMediaText();
    }

    /// <summary>"1920×1080 • 30 fps • H264 • Stereo • 1.2 GB"</summary>
    void UpdateMediaText()
    {
        if (_current == null) { MediaText.Text = ""; return; }
        var parts = new List<string>();
        if (_videoW is { } w && _videoH is { } h) parts.Add($"{w:0}×{h:0}");
        if (_fps is { } fps && fps > 0) parts.Add(L.F("main.xaml.{} fps", "{0:0.##} fps", fps));
        if (!string.IsNullOrEmpty(_codec)) parts.Add(_codec.ToUpperInvariant());
        if (!string.IsNullOrEmpty(_channels)) parts.Add(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(_channels));
        parts.Add(_current.SizeText);
        MediaText.Text = string.Join("  •  ", parts);
        UpdateFileStats();
    }

    void UpdateBadges()
    {
        ScopeBadge.Visibility = Playlist.Scope.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ScopeText.Text = L.T("main.xaml.Only:", "Only: ") + Playlist.ScopeLabel;
        ScopeBadge.ToolTip = L.T("main.xaml.Playing only:", "Playing only: ") + Playlist.ScopeLabel;
        // Key hints follow the user's current shortcuts.
        HintPrev.Text = Hotkeys.FirstKey("prev");
        HintPlay.Text = Hotkeys.FirstKey("pause");
        HintStop.Text = Hotkeys.FirstKey("stop");
        HintNext.Text = Hotkeys.FirstKey("next");
        HintMoment.Text = Hotkeys.FirstKey("moment");
        FindHint.Text = Hotkeys.All().FirstOrDefault(c => c.Id == "finder") is { } finder &&
            Hotkeys.KeysFor(finder).Select(Hotkeys.Display).FirstOrDefault(k => k.StartsWith("Ctrl")) is { } ctrl ? ctrl : Hotkeys.FirstKey("finder");
        PrevButton.ToolTip = WithKey("Previous", "prev");
        PlayPauseButton.ToolTip = WithKey("Play / pause", "pause");
        StopButton.ToolTip = WithKey("Stop: clear the screen", "stop");
        NextButton.ToolTip = WithKey("Next", "next");
        VolumeIcon.ToolTip = WithKey("Mute on / off", "mute");
        FullscreenButton.ToolTip = WithKey("Fullscreen", "fullscreen");
        PlaylistToggle.ToolTip = L.T("main.xaml.Show / hide the playlist", "Show / hide the playlist");
        SpeedButton.ToolTip = L.F("main.xaml.Playback speed. {} slower, {} faster. Click: nor", "Playback speed. {0} slower, {1} faster. Click: normal speed ({2})", Hotkeys.FirstKey("speed:down"), Hotkeys.FirstKey("speed:up"), Hotkeys.FirstKey("speed:reset"));
        CcButton.ToolTip = L.T("main.xaml.Subtitles: tracks, show, load, AI subtitles", "Subtitles: tracks, show, load, AI subtitles") + (Hotkeys.FirstKey("sub:next") is { Length: > 0 } x ? L.F("main.xaml.({}: next track)", "  ({0}: next track)", x) : "");
        UpdateModes();
        foreach (var (_, hint, stars) in _segments)
            hint.Text = Hotkeys.FirstKey(stars is { } s ? $"rate:{s}" : "rate:clear");
        UpdateTierSegments();
    }

    /// <summary>Lights the segment of the playing video's tier (Unrated when it has none).</summary>
    void UpdateTierSegments()
    {
        foreach (var (button, _, stars) in _segments)
        {
            bool on = _current != null && _current.Stars == stars;
            button.IsChecked = on;
            button.Foreground = on ? Theme.TierBrush(stars) : (Brush)FindResource("MutedBrush");
        }
    }

    /// <summary>S A B C D Unrated under the video: the playing video's tier is lit; a click rates it.
    /// Playing only some tiers is done with the tier chips above the list.</summary>
    void BuildTierSegments()
    {
        var style = (Style)FindResource("SegmentButton");
        _segments.Clear();
        TierSegments.Children.Clear();
        foreach (var stars in Config.Tiers.Select(t => (int?)t.Stars).Append(null))
        {
            var hint = new TextBlock { Style = (Style)FindResource("KeyHint") };
            var button = new System.Windows.Controls.Primitives.ToggleButton
            {
                Style = style,
                Content = new StackPanel { Children = { new TextBlock { Text = stars is { } s ? Config.ByStars(s)!.Label : L.T("main.xaml.Unrated", "Unrated"), HorizontalAlignment = HorizontalAlignment.Center }, hint } },
                ToolTip = stars is { } t ? L.F("main.xaml.Rate the playing video {}", "Rate the playing video {0}", Config.ByStars(t)!.Label) : L.T("main.xaml.Clear the playing video's rating", "Clear the playing video's rating"),
            };
            button.Click += (_, _) =>
            {
                if (_current != null) RunCommand(stars is { } r ? $"rate:{r}" : "rate:clear");
                UpdateTierSegments(); // a click must not leave the toggle flipped on its own
            };
            _segments.Add((button, hint, stars));
            TierSegments.Children.Add(button);
        }
        UpdateBadges();
    }
}
