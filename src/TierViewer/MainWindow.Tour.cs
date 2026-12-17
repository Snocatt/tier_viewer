using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>The short first-run guide: one speech bubble at a time over the video area. Each step waits for the
/// person to actually do the thing (play, rate, tag, find a command; for comics turn a page and change the view),
/// then a short "Nice" and the next bubble. Started from the welcome window or Help › Guided tour; skippable.</summary>
public partial class MainWindow
{
    enum TourStep { Open, Play, Read, Page, View, Rate, Tag, Find, Done }

    List<TourStep>? _tour;
    int _tourAt;
    Popup? _tourPopup;
    Border _tourBubble = null!;
    TextBlock _tourCount = null!, _tourText = null!, _tourCheer = null!;
    Button _tourAction = null!, _tourSkip = null!;
    DispatcherTimer? _tourTimer;
    const double TourWidth = 440;

    bool TourOn => _tour != null;

    void StartTour()
    {
        BuildTourPopup();
        _tour = new() { TourStep.Open };
        _tourAt = 0;
        if (_library is { Items.Count: > 0 }) PlanTour();
        ShowTourStep();
    }

    /// <summary>After a folder is open: the video steps or, for a folder of comics / pictures only, the reader steps.
    /// The open step stays first so the count reads "2 / 6" and so on.</summary>
    void PlanTour()
    {
        bool comic = ReaderOpen || (_library!.Items.Count > 0 && _library.Items.All(i => i.IsVolume));
        _tour = comic
            ? new() { TourStep.Open, TourStep.Read, TourStep.Page, TourStep.View, TourStep.Rate, TourStep.Find, TourStep.Done }
            : new() { TourStep.Open, TourStep.Play, TourStep.Rate, TourStep.Tag, TourStep.Find, TourStep.Done };
        _tourAt = 1;
        // Already playing or reading (a file was opened directly, or "play at once" is on).
        if (_tour[1] == TourStep.Play && _current != null && !ReaderOpen) _tourAt = 2;
        if (_tour[1] == TourStep.Read && ReaderOpen) _tourAt = 2;
    }

    /// <summary>Something happened that a step may be waiting for: open, play, read, page, view, rate, tag, finder.</summary>
    void TourSaw(string what)
    {
        if (_tour == null) return;
        var step = _tour[_tourAt];
        bool match = step switch
        {
            TourStep.Open => what == "open" && _library is { Items.Count: > 0 },
            TourStep.Play => what == "play",
            TourStep.Read => what == "read",
            TourStep.Page => what == "page",
            TourStep.View => what == "view",
            TourStep.Rate => what == "rate",
            TourStep.Tag => what == "tag",
            TourStep.Find => what == "finder",
            _ => false,
        };
        if (!match) return;
        if (step == TourStep.Open) PlanTour(); else _tourAt++;
        Cheer();
    }

    void EndTour()
    {
        _tour = null;
        _tourTimer?.Stop();
        if (_tourPopup != null) _tourPopup.IsOpen = false;
    }

    // ---------------- the bubble ----------------

    void BuildTourPopup()
    {
        if (_tourPopup != null) return;
        _tourCount = new TextBlock { Foreground = Ui.Res("AccentBrush"), FontWeight = FontWeights.SemiBold, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        _tourSkip = new Button { Content = L.T("tour.skip", "Skip guide"), Style = (Style)FindResource("FlatButton"), Focusable = false, Padding = new Thickness(6, 1, 6, 1) };
        _tourSkip.Click += (_, _) => EndTour();
        var top = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(_tourSkip, Dock.Right);
        top.Children.Add(_tourSkip);
        top.Children.Add(_tourCount);
        _tourText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 15, Foreground = Ui.Res("TextBrush"), Margin = new Thickness(0, 6, 0, 0), LineHeight = 22 };
        _tourCheer = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("AccentBrush"), HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 4) };
        _tourAction = new Button { Focusable = false, Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Left };
        _tourAction.Click += (_, _) => TourAction();
        var body = new StackPanel();
        body.Children.Add(top);
        body.Children.Add(_tourText);
        body.Children.Add(_tourCheer);
        body.Children.Add(_tourAction);
        _tourBubble = new Border
        {
            Width = TourWidth, Child = body, Padding = new Thickness(16, 10, 12, 14), CornerRadius = new CornerRadius(10),
            Background = Ui.Res("CardBrush"), BorderBrush = Ui.Res("AccentBrush"), BorderThickness = new Thickness(1.5),
            Margin = new Thickness(12), // room for the shadow
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.5 },
        };
        _tourPopup = new Popup
        {
            Child = _tourBubble, AllowsTransparency = true, StaysOpen = true, Placement = PlacementMode.Relative,
            PlacementTarget = VideoHost, PopupAnimation = PopupAnimation.Fade,
        };
        // A popup floats above every window: hide it while Tier Player is in the background or minimised.
        Activated += (_, _) => { if (TourOn) PlaceTour(); };
        Deactivated += (_, _) => { if (_tourPopup != null) _tourPopup.IsOpen = false; };
        LocationChanged += (_, _) => { if (TourOn && IsActive) PlaceTour(); };
        VideoHost.SizeChanged += (_, _) => { if (TourOn && IsActive) PlaceTour(); };
        _tourBubble.SizeChanged += (_, _) => { if (TourOn && IsActive) PlaceTour(); };
    }

    /// <summary>Bottom centre of the video area, just above the control bar.</summary>
    void PlaceTour()
    {
        if (_tourPopup == null || WindowState == WindowState.Minimized) return;
        double h = _tourBubble.ActualHeight > 0 ? _tourBubble.ActualHeight + 24 : 160;
        _tourPopup.IsOpen = false;
        _tourPopup.HorizontalOffset = Math.Max(0, (VideoHost.ActualWidth - TourWidth - 24) / 2);
        _tourPopup.VerticalOffset = Math.Max(0, VideoHost.ActualHeight - h - 8);
        _tourPopup.IsOpen = true;
    }

    void ShowTourStep()
    {
        if (_tour == null) return;
        var step = _tour[_tourAt];
        int shown = _tour.Count - 1; // "Done" isn't counted
        _tourCount.Text = step == TourStep.Done ? "" : step == TourStep.Open ? L.T("tour.start", "Getting started") : L.F("tour.count", "{0} / {1}", _tourAt + 1, shown);
        _tourCheer.Visibility = Visibility.Collapsed;
        _tourText.Visibility = Visibility.Visible;
        _tourText.Text = TourText(step);
        var action = step switch
        {
            TourStep.Open => L.T("tour.openFolder", "Open folder…"),
            TourStep.Done => L.T("tour.close", "Got it"),
            _ => null,
        };
        _tourAction.Content = action;
        _tourAction.Visibility = action != null ? Visibility.Visible : Visibility.Collapsed;
        _tourSkip.Visibility = step == TourStep.Done ? Visibility.Collapsed : Visibility.Visible;
        if (IsActive) PlaceTour();
    }

    static string TourKey(string command, string fallback) =>
        Hotkeys.FirstKey(command) is { Length: > 0 } k ? (k.Length > 1 && !k.Contains('+') ? k[0] + k[1..].ToLowerInvariant() : k) : fallback;

    string TourText(TourStep step)
    {
        int max = Config.Tiers.Max(t => t.Key);
        return step switch
        {
            TourStep.Open => L.T("tour.open", "Drag a folder with videos or comics onto this window. It becomes your practice ground; nothing is moved or changed."),
            TourStep.Play => L.T("tour.play", "Pick a video: double-click it in the list, or click a cover."),
            TourStep.Read => L.T("tour.read", "Pick a book: double-click it in the list, or click a cover."),
            TourStep.Page => L.T("tour.page", "Turn a page: → or ←, Space, or click the right or left side of the page."),
            TourStep.View => L.F("tour.view", "Press {0} to switch between 1 page, 2 pages and vertical scroll.", TourKey("view:layout", "d")),
            TourStep.Rate => L.F("tour.rate", "Now rate it: press a number from 1 to {0}. {0} is the S tier, 1 is D. You can change it any time.", max),
            TourStep.Tag => L.F("tour.tag", "Give it a tag: press {0}, type a word (say \"funny\") and press Enter.", TourKey("addtag", "t")),
            TourStep.Find => L.F("tour.find", "Last one. Forgot a key? Press {0} and type what you want, like \"random\".", TourKey("finder", "Tab")),
            _ => L.T("tour.done", "That's it! Play only the tiers you like from the list's group headers. Help › Guided tour shows this again."),
        };
    }

    /// <summary>A short "Nice!" in the bubble, then the next step.</summary>
    void Cheer()
    {
        _tourTimer?.Stop();
        _tourText.Visibility = Visibility.Collapsed;
        _tourAction.Visibility = Visibility.Collapsed;
        string[] words = { L.T("tour.nice", "✓ Nice!"), L.T("tour.good", "✓ Good!"), L.T("tour.great", "✓ Great!") };
        _tourCheer.Text = words[_tourAt % words.Length];
        _tourCheer.Visibility = Visibility.Visible;
        _tourTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _tourTimer.Tick += (_, _) => { _tourTimer.Stop(); ShowTourStep(); };
        _tourTimer.Start();
    }

    void TourAction()
    {
        if (_tour == null) return;
        if (_tour[_tourAt] == TourStep.Done) EndTour();
        else if (_tour[_tourAt] == TourStep.Open) RunCommand("openfolder");
    }
}
