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
        InitializeComponent();
        Config.Apply(Settings.Current);
        Loaded += OnLoaded;
        Closed += OnClosed;

        Playlist.PlayRequested += Play;
        Playlist.DetachToggleRequested += ToggleDetached;
        Playlist.SelectionRulesChanged += UpdateBadges;
        Playlist.FilterMenuRequested += ShowFilterMenu;
        Playlist.ItemCommand += (items, cmd) =>
        {
            if (items.Count == 1 && !IsListOnlyCommand(cmd)) RunCommand(cmd, items[0]);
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

        // The video area is a native (WinForms) window, so WPF drag events never reach it.
        VideoPanel.DragEnter += (_, e) =>
            e.Effect = e.Data?.GetDataPresent(WinForms.DataFormats.FileDrop) == true
                ? WinForms.DragDropEffects.Copy : WinForms.DragDropEffects.None;
        VideoPanel.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(WinForms.DataFormats.FileDrop) is string[] paths) OpenPaths(paths);
        };
        // mpv's embedded window doesn't receive mouse input, so the host panel gets the clicks.
        VideoPanel.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left) RunCommand("fullscreen");
        };
        // Wheel over the video: volume. Wheel messages go to the focused window, not the one under
        // the mouse, so catch them on the thread's message queue.
        System.Windows.Interop.ComponentDispatcher.ThreadFilterMessage += (ref System.Windows.Interop.MSG msg, ref bool handled) =>
        {
            const int WM_MOUSEWHEEL = 0x020A;
            if (handled || msg.message != WM_MOUSEWHEEL || !IsLoaded || !VideoHost.IsVisible) return;
            if (_overlay is { IsMouseOver: true }) return; // over the fullscreen controls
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
        };
    }

    // ---------------- keys ----------------

    /// <summary>Key -> command. The same keys work in the video (via mpv) and in the playlist.</summary>
    Dictionary<string, string> _keyMap = new();
    readonly HashSet<string> _boundKeys = new(StringComparer.Ordinal);

    /// <summary>A menu entry tagged "key:&lt;command&gt;" with no handler of its own runs that command.</summary>
    void Command_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && tag.StartsWith("key:")) RunCommand(tag[4..]);
    }

    /// <summary>Tiers menu: one entry per configured tier under Rate.</summary>
    void TiersMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != sender) return;
        RateMenu.Items.Clear();
        foreach (var t in Config.Tiers)
        {
            var mi = new MenuItem { Header = $"Rate {t.Label}", Tag = $"key:rate:{t.Stars}", InputGestureText = Hotkeys.FirstKey($"rate:{t.Stars}") };
            mi.Click += Command_Click;
            RateMenu.Items.Add(mi);
        }
    }

    /// <summary>Menu entries tagged "key:<command>" show that command's current key.</summary>
    static void ShowMenuKeys(ItemCollection items)
    {
        foreach (var mi in items.OfType<MenuItem>())
        {
            if (mi.Tag is string tag && tag.StartsWith("key:")) mi.InputGestureText = Hotkeys.FirstKey(tag[4..]);
            ShowMenuKeys(mi.Items);
        }
    }

    /// <summary>(Re)bind every shortcut from the preferences, in mpv and for the window.</summary>
    void ApplyHotkeys()
    {
        ShowMenuKeys(MainMenu.Items);
        _keyMap = Hotkeys.Map();
        if (_mpv == null) return;
        foreach (var old in _boundKeys.Where(k => !_keyMap.ContainsKey(k)).ToList())
        {
            try { _mpv.Command("keybind", old, "ignore"); } catch { }
            _boundKeys.Remove(old);
        }
        foreach (var (key, cmd) in _keyMap)
        {
            // mpv has no right-Ctrl modifier: bind the plain Ctrl key and decide when it arrives.
            var mpvKey = key.StartsWith("RCtrl+") ? key[1..] : key;
            var message = key.StartsWith("RCtrl+") || _keyMap.ContainsKey("R" + key) ? "tv key:" + mpvKey : "tv " + cmd;
            try { _mpv.BindKey(mpvKey, message); _boundKeys.Add(mpvKey); } catch { /* a name mpv doesn't know */ }
        }
        // Digits that aren't shortcuts still reach us (for the quick tag pick).
        for (int n = 1; n <= 9; n++)
            foreach (var name in new[] { n.ToString(), "KP" + n })
                if (!_keyMap.ContainsKey(name))
                    try { _mpv.BindKey(name, "tv digit:" + n); _boundKeys.Add(name); } catch { }
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _mpv = new Mpv(VideoPanel.Handle);
            _mpv.FileEnded += () => Dispatcher.BeginInvoke(Advance);
            _mpv.ScriptMessage += args => Dispatcher.BeginInvoke(() =>
            {
                if (args.Length == 2 && args[0] == "tv" && args[1].StartsWith("key:")) RunCtrlKey(args[1][4..]);
                else if (args.Length == 2 && args[0] == "tv") RunCommand(args[1]);
            });
            ApplyHotkeys();
            _mpv.BindKey("NEXT", "tv next"); // media keys
            _mpv.BindKey("PREV", "tv prev");

            foreach (var prop in ResetProps) _startupValues[prop] = _mpv.GetString(prop);
            _mpv.PropertyChanged += OnMpvProperty;
            _mpv.Observe("time-pos", Mpv.Kind.Double);
            _mpv.Observe("duration", Mpv.Kind.Double);
            _mpv.Observe("pause", Mpv.Kind.Flag);
            _mpv.Observe("mute", Mpv.Kind.Flag);
            _mpv.Observe("volume", Mpv.Kind.Double);
            _mpv.Observe("speed", Mpv.Kind.Double);
            _mpv.Observe("width", Mpv.Kind.Double);
            _mpv.Observe("height", Mpv.Kind.Double);
            _mpv.Observe("container-fps", Mpv.Kind.Double);
            _mpv.Observe("video-format", Mpv.Kind.String);
            _mpv.Observe("audio-params/hr-channels", Mpv.Kind.String);
            _uiTimer.Start();
            SetRepeat(_repeat, announce: false);
            TrySet("cursor-autohide", ((int)OverlayIdle.TotalMilliseconds).ToString()); // hide with the controls
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not start mpv: " + ex.Message;
            return;
        }

        // Folders/files passed on the command line (or dropped onto the exe/shortcut) open right away.
        var args = Environment.GetCommandLineArgs().Skip(1).Concat(_shellPaths).ToArray();
        _shellPaths.Clear();
        if (args.Length > 0) OpenPaths(args);
    }

    readonly List<string> _shellPaths = new();
    DispatcherTimer? _shellTimer;

    /// <summary>Paths from a later launch of the exe. Explorer starts one launch per selected file,
    /// so paths arriving close together open as one list.</summary>
    public void OpenFromShell(string[] paths)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (paths.Length == 0) return;
        _shellPaths.AddRange(paths);
        if (_mpv == null) return; // OnLoaded opens them
        _shellTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Normal, (_, _) =>
        {
            _shellTimer!.Stop();
            var batch = _shellPaths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            _shellPaths.Clear();
            if (batch.Length > 0) OpenPaths(batch);
        }, Dispatcher);
        _shellTimer.Stop();
        _shellTimer.Start();
    }

    void OnClosed(object? sender, EventArgs e)
    {
        _durationScan?.Cancel();
        _fingerprintScan?.Cancel();
        RememberPosition();
        FlushWatch();
        _mpv?.Dispose();
        if (_library != null)
        {
            // The last file is free now: run moves that were waiting for it.
            _library.Playing = null;
            _library.ProcessPending();
            _library.SaveMetaIfChanged();
        }
    }

    /// <summary>The play / pause key works everywhere (not just in the video), except while typing.</summary>
    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBoxBase or ComboBox { IsEditable: true }) return;
        // Play / pause and the file-jump keys win over a focused list or button.
        var cmd = Lookup(e);
        if (cmd is not ("pause" or "next" or "prev" or "group:first" or "group:last")) return;
        RunCommand(cmd); // before a focused list or button takes the key
        e.Handled = true;
    }

    string? Lookup(KeyEventArgs e)
    {
        foreach (var name in Hotkeys.Names(e))
            if (_keyMap.TryGetValue(name, out var cmd)) return cmd;
        return null;
    }

    void Window_KeyDown(object sender, KeyEventArgs e)
    {
        // Typing into a text box is not a command.
        if (Keyboard.FocusedElement is TextBoxBase or ComboBox { IsEditable: true }) return;
        if (_tagPick != null && DigitOf(e) is { } d) { RunCommand("digit:" + d); e.Handled = true; return; }
        if (_tagPick != null && e.Key == Key.Escape) { _tagPick = null; Osd("Tag pick cancelled"); e.Handled = true; return; }
        // Arrow keys still move through the list when it has focus.
        if (e.Key is Key.Up or Key.Down && Keyboard.FocusedElement is ListViewItem or ListView) return;
        if (Lookup(e) is { } cmd)
        {
            RunCommand(cmd);
            e.Handled = true;
        }
    }

    // ---------------- commands ----------------

    /// <summary>Run a command on an item (default: the one playing).</summary>
    void RunCommand(string cmd, MediaItem? target = null)
    {
        // Several files selected in the focused list: rating, tag and remove keys act on all of them.
        if (target == null && _tagPick == null && IsItemCommand(cmd) && Playlist.FocusedFiles() is { Count: > 1 } many)
        {
            RunOnMany(many, cmd);
            return;
        }
        var item = target ?? (cmd is "remove" or "trash" ? Playlist.FocusedItem : null) ?? _current;
        // Picking a tag (Num /): a digit picks, anything else cancels.
        if (_tagPick != null && cmd != "tagpick")
        {
            int? digit = cmd.StartsWith("digit:") ? int.Parse(cmd[6..]) : cmd.StartsWith("rate:") && int.TryParse(cmd[5..], out var r) ? r : null;
            if (digit != null && TagPickDigit(digit.Value)) return;
            _tagPick = null;
        }
        if (cmd.StartsWith("digit:")) return;
        // In fullscreen any shortcut brings the controls back, e.g. to show a new rating.
        if (_fullscreen && cmd is not ("fullscreen" or "exitfs")) ShowOverlay();
        switch (cmd)
        {
            case "next": Step(+1); return;
            case "prev": Step(-1); return;
            case "random": SetRandom(!_random); return;
            case "unrated": SetUnratedOnly(!_unratedOnly); return;
            case "skim": SetSkim(!_skim); return;
            case "repeat": CycleRepeat(); return;
            case "view": Playlist.CycleView(); return;
            case "undo":
                if (_library?.Undo() is { } undone) Playlist.ShowCurrent(_current ?? undone);
                return;
            case "redo":
                if (_library?.Redo() is { } redone) Playlist.ShowCurrent(_current ?? redone);
                return;
            case "history": ShowHistory(); return;
            case "moment": AddMoment(); return;
            case "moment:remove": RemoveNearestMoment(); return;
            case "tournament": StartTournament(); return;
            case "tournament:tags": StartTournament(TournamentMode.Tags); return;
            case "move": _library?.ToggleMoveOnRate(); return;
            case "import": ImportFolderTags(); return;
            case "reorganize": Reorganize(); return;
            case "fullscreen": SetFullscreen(!_fullscreen); return;
            case "exitfs": SetFullscreen(false); return;
            case "search": Playlist.FocusSearch(); return;
            case "selectall": Playlist.SelectAll(); return;
            case "reset": ResetSettings(); return;
            case "prefs": OpenPreferences(); return;
            case "shortcuts": ShowShortcuts(); return;
            case "pause": _mpv?.Command("cycle", "pause"); return;
            case "speed:up": StepSpeed(+1); return;
            case "speed:down": StepSpeed(-1); return;
            case "speed:reset": TrySet("speed", "1"); Osd("Speed: 1\u00D7"); return;
            case "frame:next": try { _mpv?.Command("frame-step"); } catch { } return;
            case "frame:prev": try { _mpv?.Command("frame-back-step"); } catch { } return;
            case "seek:back": SeekBy(-Settings.Current.SeekStep); return;
            case "seek:fwd": SeekBy(Settings.Current.SeekStep); return;
            case "seek:back-long": SeekBy(-Settings.Current.SeekStepLong); return;
            case "seek:fwd-long": SeekBy(Settings.Current.SeekStepLong); return;
            case "seek:back-huge": SeekBy(-Settings.Current.SeekStepHuge); return;
            case "seek:fwd-huge": SeekBy(Settings.Current.SeekStepHuge); return;
            case "volume:up": VolumeSlider.Value = Math.Min(VolumeSlider.Maximum, VolumeSlider.Value + 5); Osd($"Volume {VolumeSlider.Value:0}"); return;
            case "volume:down": VolumeSlider.Value = Math.Max(0, VolumeSlider.Value - 5); Osd($"Volume {VolumeSlider.Value:0}"); return;
            case "filters": Playlist.OpenFilterMenu(); return;
            case "dashboard": ShowDashboard(); return;
            case "tagpick": StartTagPick(); return;
            case "group:first": JumpInGroup(first: true); return;
            case "group:last": JumpInGroup(first: false); return;
            case "rate:up": StepTier(item, +1); return;
            case "rate:down": StepTier(item, -1); return;
        }
        if (_library == null || item == null) { Osd("Play something first"); return; }

        if (cmd == "rate:clear") _library.Rate(item, null);
        else if (cmd.StartsWith("rate:")) _library.Rate(item, int.Parse(cmd[5..]));
        if (cmd.StartsWith("rate:") && cmd != "rate:clear") AfterRating(item);
        else if (cmd.StartsWith("tag:")) _library.ToggleTag(item, cmd[4..]);
        else if (cmd == "addtag") PromptTag(item);
        else if (cmd == "remove") RemoveItem(item, trash: false);
        else if (cmd == "trash") RemoveItem(item, trash: true);
    }

    /// <summary>Commands only the list menu sends; they always go through <see cref="RunOnMany"/>.</summary>
    static bool IsListOnlyCommand(string cmd) => cmd is "hold" or "unhold" || cmd.StartsWith("untag:");

    static bool IsItemCommand(string cmd) =>
        cmd.StartsWith("rate:") || cmd.StartsWith("tag:") || cmd is "addtag" or "remove" or "trash";

    /// <summary>A rating, tag or remove command on several selected files, undone as one step.</summary>
    void RunOnMany(IReadOnlyList<MediaItem> items, string cmd)
    {
        if (_library == null || items.Count == 0) return;
        var lib = _library;
        switch (cmd)
        {
            case "hold":
                var free = items.Where(i => !PlaylistView.WordMatches(i, "held")).ToList();
                if (free.Count > 0) lib.MoveToFolder(free, HoldDir!, "Moved to hold folder");
                return;
            case "unhold":
                foreach (var g in items.Where(i => PlaylistView.WordMatches(i, "held")).GroupBy(lib.HomeFolder))
                    lib.MoveToFolder(g.ToList(), g.Key, "Returned from hold folder");
                return;
            case "remove": RemoveItems(items, trash: false); return;
            case "trash":
                if (MessageBox.Show(this, $"Move {items.Count} files to the Recycle Bin?", AppInfo.Name,
                        MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                    RemoveItems(items, trash: true);
                return;
            case "addtag":
                var text = Dialogs.AskTag(this, $"{items.Count} files", lib.TagCounts(), Array.Empty<string>());
                if (!string.IsNullOrWhiteSpace(text)) lib.Batch("Add tag", () => { foreach (var i in items) lib.AddTags(i, text); });
                return;
        }
        if (cmd.StartsWith("untag:"))
        {
            var tag = cmd[6..];
            lib.Batch("Remove tag " + tag, () =>
            {
                foreach (var i in items)
                    if (i.Tags.Any(t => TagDb.AsciiLower(t) == TagDb.AsciiLower(tag))) lib.ToggleTag(i, tag);
            });
            return;
        }
        if (cmd.StartsWith("tag:"))
        {
            // All have it: take it off all. Otherwise add it where it's missing.
            var tag = cmd[4..];
            bool all = items.All(i => i.Tags.Any(t => TagDb.AsciiLower(t) == TagDb.AsciiLower(tag)));
            lib.Batch(all ? "Remove tag " + tag : "Add tag " + tag, () =>
            {
                foreach (var i in items)
                    if (all == i.Tags.Any(t => TagDb.AsciiLower(t) == TagDb.AsciiLower(tag))) lib.ToggleTag(i, tag);
            });
            return;
        }
        if (cmd is "rate:up" or "rate:down")
        {
            int delta = cmd == "rate:up" ? +1 : -1;
            var stars = Config.Tiers.Select(t => t.Stars).OrderBy(s => s).ToList();
            lib.Batch(delta > 0 ? "One tier up" : "One tier down", () =>
            {
                foreach (var i in items)
                {
                    int? next = i.Stars is not { } now ? (delta > 0 ? stars[0] : null)
                        : delta > 0 ? stars.Where(s => s > now).Cast<int?>().Min() : stars.Where(s => s < now).Cast<int?>().Max();
                    if (next != null) lib.Rate(i, next);
                }
            });
            return;
        }
        if (cmd == "rate:clear") lib.Batch("Clear rating", () => { foreach (var i in items) lib.Rate(i, null); });
        else if (cmd.StartsWith("rate:") && int.TryParse(cmd[5..], out var n))
            lib.Batch("Rate " + (Config.ByStars(n)?.Label ?? n.ToString()), () => { foreach (var i in items) lib.Rate(i, n); });
    }

    /// <summary>Del: take the item out of the list. Shift+Del: also send the file to the Recycle Bin.</summary>
    void RemoveItem(MediaItem item, bool trash) => RemoveItems(new[] { item }, trash);

    async void RemoveItems(IReadOnlyList<MediaItem> items, bool trash)
    {
        if (_library == null) return;
        var lib = _library;
        bool playing = _current != null && items.Contains(_current);
        MediaItem? next = null;
        if (playing)
        {
            // The next file in the list order that isn't being removed.
            var order = Playlist.PlayOrder();
            int at = order.IndexOf(_current!);
            next = order.Skip(at + 1).Concat(order.Take(Math.Max(at, 0))).FirstOrDefault(i => !items.Contains(i));
            // Let go of the file before it moves.
            try { _mpv?.Command("stop"); } catch { }
            _current = null;
            lib.Playing = null;
        }

        var removed = new List<MediaItem>();
        string? error = null;
        foreach (var item in items)
        {
            if (trash)
            {
                string? fail = null;
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    try
                    {
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(item.FullPath,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                        fail = null;
                        break;
                    }
                    catch (Exception ex) { fail = ex.Message; await Task.Delay(200); }
                }
                if (fail != null) { error = fail; continue; }
            }
            removed.Add(item);
        }

        // The rating stays in the database, so a file restored from the Recycle Bin keeps it.
        lib.Batch(trash ? "Recycle Bin" : "Remove from the list", () => { foreach (var i in removed) lib.Remove(i); });
        var what = removed.Count == 1 ? removed[0].Name : $"{removed.Count} files";
        Osd(error != null && removed.Count == 0 ? "Could not move to the Recycle Bin: " + error
            : (trash ? "Moved to the Recycle Bin: " : "Removed from the list: ") + what
              + (error != null ? $"  ({items.Count - removed.Count} failed: {error})" : ""));
        if (playing)
        {
            // A file that could not go to the Recycle Bin is still here: keep playing it.
            var failed = items.FirstOrDefault(i => !removed.Contains(i) && lib.Items.Contains(i));
            if (failed != null && items.Count == 1) Play(failed);
            else if (next != null && lib.Items.Contains(next)) Play(next);
            else { UpdateInfo(); Title = AppInfo.Name; }
        }
    }

    void Osd(string text)
    {
        StatusText.Text = text.Replace('\n', ' ');
        try { _mpv?.Command("show-text", text, "2000"); } catch (InvalidOperationException) { }
    }

    // ---------------- opening ----------------

    void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a video folder" };
        if (dialog.ShowDialog(this) == true) OpenPaths([dialog.FolderName]);
    }

    void FileMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != sender) return; // ignore the recent submenu opening
        RecentMenu.Items.Clear();
        foreach (var path in Settings.Current.Recent)
        {
            var exists = Directory.Exists(path) || File.Exists(path);
            var mi = new MenuItem { Header = path.Replace("_", "__"), IsEnabled = exists, ToolTip = exists ? null : "Not found" };
            mi.Click += (_, _) => OpenPaths([path]);
            RecentMenu.Items.Add(mi);
        }
        if (RecentMenu.Items.Count > 0)
        {
            RecentMenu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "Clear the list" };
            clear.Click += (_, _) => { Settings.Current.Recent.Clear(); Settings.Current.Save(); };
            RecentMenu.Items.Add(clear);
        }
        RecentMenu.IsEnabled = RecentMenu.Items.Count > 0;
    }

    void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) OpenPaths(paths);
    }

    /// <summary>Open any mix of folders (scanned recursively) and media files, and start playing.</summary>
    void OpenPaths(IReadOnlyList<string> paths)
    {
        if (_mpv == null) return;
        var library = Library.Open(paths);
        if (library == null)
        {
            StatusText.Text = $"No videos found in {(paths.Count == 1 ? paths[0] : $"{paths.Count} items")}";
            return;
        }

        Settings.Current.AddRecent(paths);
        if (_library != null) { _library.Playing = null; _library.ProcessPending(); _library.SaveMetaIfChanged(); }
        _library = library;
        _library.Message += Osd;
        _library.Changed += OnLibraryChanged;
        PlaylistView.HoldDir = HoldDir;
        _current = null;
        _seen.Clear();
        _history.Clear();

        Playlist.Library = _library;
        MoveToggle.IsChecked = _library.Db.MoveOnRate;
        StatusText.Text = _library.Root;
        UpdateBadges();
        Activate();

        var order = Playlist.PlayOrder();
        var first = order.FirstOrDefault(Playlist.InScope) ?? order[0];
        Play(first);
        LoadDurations(_library);
        LoadFingerprints(_library);
        OfferFolderTags(_library);
    }

    void OnLibraryChanged()
    {
        Playlist.Rebuild();
        if (_current != null) Playlist.ShowCurrent(_current);
        MoveToggle.IsChecked = _library?.Db.MoveOnRate == true;
        UpdateInfo();
    }

    /// <summary>Content fingerprints: cached by path, size and time, else read in the background.</summary>
    void LoadFingerprints(Library library)
    {
        _fingerprintScan?.Cancel();
        var cts = _fingerprintScan = new CancellationTokenSource();
        var central = CentralDb.Current;
        var known = new List<(MediaItem Item, string Fp)>();
        var missing = new List<(MediaItem Item, string Path, long Size, DateTime Modified)>();
        foreach (var item in library.Items)
        {
            if (item.Fingerprint != null) continue;
            var info = new FileInfo(item.FullPath);
            if (!info.Exists) continue;
            if (central.CachedFingerprint(item.FullPath, info.Length, info.LastWriteTimeUtc) is { } fp) known.Add((item, fp));
            else missing.Add((item, item.FullPath, info.Length, info.LastWriteTimeUtc));
        }
        if (missing.Count == 0) { library.ApplyFingerprints(known); return; }

        // Applied all together at the end, so identical copies are compared with each other.
        Task.Run(() =>
        {
            var computed = new List<(MediaItem Item, string Path, long Size, DateTime Modified, string Fp)>();
            foreach (var (item, path, size, modified) in missing)
            {
                if (cts.IsCancellationRequested) return;
                if (Fingerprint.Compute(path) is { } fp) computed.Add((item, path, size, modified, fp));
            }
            Dispatcher.BeginInvoke(() =>
            {
                if (cts.IsCancellationRequested) return;
                foreach (var c in computed) central.RememberFingerprint(c.Path, c.Size, c.Modified, c.Fp);
                library.ApplyFingerprints(known.Concat(computed.Select(c => (c.Item, c.Fp))));
            });
        });
    }

    /// <summary>Play times: cached in the database, else read from Windows in the background.</summary>
    void LoadDurations(Library library)
    {
        _durationScan?.Cancel();
        var cts = _durationScan = new CancellationTokenSource();
        var missing = new List<MediaItem>();
        foreach (var item in library.Items)
        {
            if (library.CachedSeconds(item) is { } secs) item.Duration = TimeSpan.FromSeconds(secs);
            else missing.Add(item);
        }
        if (missing.Count == 0) return;

        Task.Run(() =>
        {
            var found = new List<(MediaItem, TimeSpan)>();
            foreach (var item in missing)
            {
                if (cts.IsCancellationRequested) return;
                if (ShellDuration.Get(item.FullPath) is { } d) found.Add((item, d));
            }
            Dispatcher.BeginInvoke(() =>
            {
                if (cts.IsCancellationRequested) return;
                foreach (var (item, d) in found)
                {
                    item.Duration = d;
                    library.CacheSeconds(item, d.TotalSeconds);
                }
                library.SaveMetaIfChanged();
            });
        });
    }

    // ---------------- playback order ----------------

    void Play(MediaItem item)
    {
        if (_mpv == null || _library == null) return;
        RememberPosition();
        double? start = Settings.Current.Resume ? (item.Fingerprint is { } fpk ? Settings.Current.GetPosition(fpk) : null) ?? Settings.Current.GetPosition(item.Key) : null;
        _current = item;
        _library.Playing = item;
        ResetSkim();
        DrawMoments();
        _timePos = 0;
        _duration = item.Duration?.TotalSeconds ?? 0;
        _videoW = _videoH = _fps = null;
        _codec = _channels = null;
        _mpv.Play(item.FullPath, start);
        if (start is { } resumeAt) Osd("Resumed at " + FormatTime(resumeAt, _duration));
        Playlist.ShowCurrent(item);
        Title = $"{AppInfo.Name} — {item.Name}";
        UpdateInfo();
        // The previous file is closing now; moves waiting for it can run (they retry while it's locked).
        _library.ProcessPending();
    }

    /// <summary>n / p: next or previous playable item in the order shown, or random mode's pick.</summary>
    void Step(int delta)
    {
        if (_random)
        {
            if (delta > 0) RandomJump(); else RandomBack();
            return;
        }
        if (NextInOrder(delta) is { } next) Play(next);
    }

    /// <summary>Items n/p, random and end-of-file may land on: the selection, and in group repeat only the current group.</summary>
    Func<MediaItem, bool> Playable()
    {
        var inner = PlayableBase();
        return _unratedOnly ? i => inner(i) && (i.Stars == null || i == _current) : inner;
    }

    Func<MediaItem, bool> PlayableBase()
    {
        if (_repeat == RepeatMode.Group && _current != null && Playlist.GroupOf(_current) is { } group)
            return i => group.Items.Contains(i) && Playlist.InScope(i);
        return Playlist.InScope;
    }

    MediaItem? NextInOrder(int delta)
    {
        var order = Playlist.PlayOrder();
        if (order.Count == 0) return null;
        var ok = Playable();
        bool wrap = _repeat is RepeatMode.All or RepeatMode.Group;
        int start = _current == null ? (delta > 0 ? -1 : order.Count) : order.IndexOf(_current);
        for (int step = 1; step <= order.Count; step++)
        {
            int i = start + step * delta;
            if (wrap) i = ((i % order.Count) + order.Count) % order.Count;
            else if (i < 0 || i >= order.Count) return null;
            if (ok(order[i])) return order[i];
        }
        return null;
    }

    /// <summary>The current file ended.</summary>
    void Advance()
    {
        if (_repeat == RepeatMode.One && _current != null) { Play(_current); return; }
        if (_random) { RandomJump(); return; }
        if (NextInOrder(+1) is { } next) { Play(next); return; }
        _mpv?.Command("stop");
        if (_library != null) { _library.Playing = null; _library.ProcessPending(); }
        Osd("End of " + (Playlist.Scope.Count > 0 ? Playlist.ScopeLabel : "playlist"));
    }

    void SetRandom(bool on)
    {
        _random = on;
        _seen.Clear();
        _history.Clear();
        RandomToggle.IsChecked = on;
        RandomMenu.IsChecked = on;
        UpdateBadges();
        Osd(on ? "Random: on" : "Random: off");
    }

    void RandomToggle_Click(object sender, RoutedEventArgs e) => SetRandom(RandomToggle.IsChecked == true);

    RepeatMode _repeat = Settings.Current.Repeat;

    static readonly (string Icon, string Text)[] RepeatLooks =
    {
        ("", "Repeat: off"),
        ("", "Repeat: the whole list"),
        ("", "Repeat: this group"),
        ("", "Repeat: this file"),
    };

    void SetRepeat(RepeatMode mode, bool announce = true)
    {
        _repeat = mode;
        var (icon, text) = RepeatLooks[(int)mode];
        RepeatIcon.Text = icon;
        RepeatBadge.Text = mode == RepeatMode.Group ? "G" : "";
        RepeatToggle.IsChecked = mode != RepeatMode.Off;
        RepeatToggle.ToolTip = text + "  (click or l: off → list → group → file)";
        RepeatMenu.Header = text;
        if (!announce) return;
        if (mode == RepeatMode.Group && _current != null && Playlist.GroupOf(_current) is { } g) text += $" ({g.Label})";
        Osd(text);
        Settings.Current.Repeat = mode;
        Settings.Current.Save();
    }

    void CycleRepeat() => SetRepeat((RepeatMode)(((int)_repeat + 1) % 4));

    void Repeat_Click(object sender, RoutedEventArgs e) => CycleRepeat();

    /// <summary>Jump to an item not played yet this round, never the current one.</summary>
    void RandomJump()
    {
        var ok = Playable();
        var candidates = Playlist.PlayOrder().Where(i => i != _current && ok(i)).ToList();
        var pool = candidates.Where(i => !_seen.Contains(i)).ToList();
        if (pool.Count == 0)
        {
            _seen.Clear(); // everything had a turn: start a new round
            pool = candidates;
        }
        if (pool.Count == 0) { Osd("Random: nothing else to play"); return; }

        var pick = pool[Random.Shared.Next(pool.Count)];
        if (_current != null) { _seen.Add(_current); _history.Add(_current); }
        _seen.Add(pick);
        Play(pick);
    }

    /// <summary>Random mode p: back to the item played before this one.</summary>
    void RandomBack()
    {
        while (_history.Count > 0)
        {
            var item = _history[^1];
            _history.RemoveAt(_history.Count - 1);
            if (_library?.Items.Contains(item) == true) { Play(item); return; }
        }
        Osd("Nothing earlier in this random run");
    }

    // ---------------- info bar ----------------

    void UpdateInfo()
    {
        var item = _current;
        FileNameText.Text = item?.Name ?? "Open a folder to start (File › Open folder, or drop it here)";
        TierBadge.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        if (item != null)
        {
            var tierColor = Theme.TierBrush(item.Stars);
            TierBadge.Background = new SolidColorBrush(((SolidColorBrush)tierColor).Color) { Opacity = 0.16 };
            TierBadge.BorderBrush = tierColor;
            TierBadge.ToolTip = item.Stars != null ? item.RatingText : "Not rated yet (1–5)";
            TierBadgeText.Text = item.Stars != null ? $"{item.TierLabel} TIER" : "UNRATED";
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
        if (_fps is { } fps && fps > 0) parts.Add($"{fps:0.##} fps");
        if (!string.IsNullOrEmpty(_codec)) parts.Add(_codec.ToUpperInvariant());
        if (!string.IsNullOrEmpty(_channels)) parts.Add(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(_channels));
        parts.Add(_current.SizeText);
        MediaText.Text = string.Join("  •  ", parts);
        UpdateFileStats();
    }

    void UpdateBadges()
    {
        ScopeBadge.Visibility = Playlist.Scope.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ScopeText.Text = "Only: " + Playlist.ScopeLabel;
        ScopeBadge.ToolTip = "Playing only: " + Playlist.ScopeLabel;
        // Key hints follow the user's current shortcuts.
        HintPrev.Text = Hotkeys.FirstKey("prev");
        HintPlay.Text = Hotkeys.FirstKey("pause");
        HintNext.Text = Hotkeys.FirstKey("next");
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
        foreach (var stars in Config.Tiers.Select(t => (int?)t.Stars).Append(null))
        {
            var hint = new TextBlock { Style = (Style)FindResource("KeyHint") };
            var button = new System.Windows.Controls.Primitives.ToggleButton
            {
                Style = style,
                Content = new StackPanel { Children = { new TextBlock { Text = stars is { } s ? Config.ByStars(s)!.Label : "Unrated", HorizontalAlignment = HorizontalAlignment.Center }, hint } },
                ToolTip = stars is { } t ? $"Rate the playing video {Config.ByStars(t)!.Label}" : "Clear the playing video's rating",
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

    // ---------------- player state (mpv properties) ----------------

    /// <summary>Runs on mpv's event thread.</summary>
    void OnMpvProperty(string name, object? value)
    {
        switch (name)
        {
            case "time-pos": _timePos = value as double? ?? 0; return;
            case "duration": if (value is double d) { _duration = d; Dispatcher.BeginInvoke(DrawMoments); } return;
        }
        Dispatcher.BeginInvoke(() =>
        {
            switch (name)
            {
                case "pause":
                    _paused = value is true;
                    PlayPauseButton.Content = value is true ? "" : "";
                    return;
                case "volume" when value is double v:
                    _volumeFromMpv = true;
                    VolumeSlider.Value = Math.Min(v, VolumeSlider.Maximum);
                    _volumeFromMpv = false;
                    return;
                case "speed" when value is double sp:
                    SpeedButton.Content = sp.ToString("0.##", CultureInfo.InvariantCulture) + "\u00D7";
                    SpeedButton.Visibility = Math.Abs(sp - 1) < 0.001 ? Visibility.Collapsed : Visibility.Visible;
                    return;
                case "mute":
                    VolumeIcon.Text = value is true ? "" : "";
                    return;
                case "width": _videoW = value as double?; break;
                case "height": _videoH = value as double?; break;
                case "container-fps": _fps = value as double?; break;
                case "video-format": _codec = value as string; break;
                case "audio-params/hr-channels": _channels = value as string; break;
            }
            UpdateMediaText();
        });
    }

    void UpdateTime()
    {
        if (_seeking && Mouse.LeftButton == MouseButtonState.Released) EndSeek(); // missed button-up
        double duration = _duration, pos = _timePos;
        if (!_seeking)
        {
            SeekSlider.Maximum = Math.Max(duration, 0.001);
            SeekSlider.Value = Math.Clamp(pos, 0, SeekSlider.Maximum);
        }
        TimeText.Text = _current == null ? "" :
            $"{FormatTime(_seeking ? SeekSlider.Value : pos, duration)} / {FormatTime(duration, duration)}";
    }

    static string FormatTime(double seconds, double total)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return total >= 3600 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
    }

    void EndSeek()
    {
        if (!_seeking) return;
        _seeking = false;
        Seek(SeekSlider.Value, exact: true);
    }

    void Seek(double seconds, bool exact)
    {
        if (_current == null) return;
        try { _mpv?.Command("seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), exact ? "absolute+exact" : "absolute"); }
        catch (InvalidOperationException) { } // nothing loaded yet
    }

    void TrySet(string property, string value)
    {
        try { _mpv?.SetString(property, value); } catch (InvalidOperationException) { }
    }

    // Ctrl+R: undo stray player hotkeys (zoom, pan, speed, delays, loops, colours...) by putting these
    // back to their values when mpv started. Volume and fullscreen are left alone.
    static readonly string[] ResetProps =
    {
        "speed", "mute", "video-zoom", "video-pan-x", "video-pan-y", "video-rotate",
        "video-aspect-override", "video-crop", "video-unscaled", "panscan", "brightness", "contrast", "gamma",
        "saturation", "hue", "deband", "deinterlace", "sub-visibility", "sub-delay", "sub-scale",
        "sub-pos", "audio-delay", "loop-file", "loop-playlist", "ab-loop-a", "ab-loop-b", "osd-level",
    };

    void ResetSettings()
    {
        if (_mpv == null) return;
        var changed = new List<string>();
        foreach (var (prop, value) in _startupValues)
        {
            if (value == null || _mpv.GetString(prop) == value) continue;
            TrySet(prop, value);
            changed.Add(prop);
        }
        Osd(changed.Count == 0 ? "Settings: nothing to reset" : "Reset: " + string.Join(", ", changed));
    }

    void SetFullscreen(bool on)
    {
        if (on == _fullscreen) return;
        _fullscreen = on;
        MenuBarPanel.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (_playlistWindow == null) SetPanelVisible(!on && PlaylistToggle.IsChecked == true);
        if (on)
        {
            _stateBeforeFullscreen = WindowState;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Normal; // so Maximized covers the taskbar too
            WindowState = WindowState.Maximized;
            MovePanelsToOverlay();
            _lastCursor = WinForms.Cursor.Position;
            _overlayTimer.Start();
            Dispatcher.BeginInvoke(ShowOverlay, DispatcherPriority.Loaded);
        }
        else
        {
            _overlayTimer.Stop();
            MovePanelsBack();
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = _stateBeforeFullscreen;
        }
    }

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
        _overlay.Show();
    }

    void OverlayTick()
    {
        var cursor = WinForms.Cursor.Position;
        if (cursor != _lastCursor)
        {
            _lastCursor = cursor;
            ShowOverlay();
            return;
        }
        if (_overlay is not { IsVisible: true }) return;
        // Stay while the mouse is on the controls, a slider is dragged or a menu is open.
        bool busy = _overlay.IsMouseOver || Mouse.Captured != null || _seeking;
        if (!busy && DateTime.Now - _lastActivity > OverlayIdle)
        {
            _overlay.Hide();
            // Hand the keyboard back to the main window if the overlay had it.
            if (!IsActive) Activate();
        }
    }

    // ---------------- menu and control bar ----------------

    void Exit_Click(object sender, RoutedEventArgs e) => Close();
    void PlayPause_Click(object sender, RoutedEventArgs e) => TryCycle("pause");
    void Next_Click(object sender, RoutedEventArgs e) => RunCommand("next");
    void Prev_Click(object sender, RoutedEventArgs e) => RunCommand("prev");
    void RandomMenu_Click(object sender, RoutedEventArgs e) => SetRandom(!_random);
    void Fullscreen_Click(object sender, RoutedEventArgs e) => SetFullscreen(!_fullscreen);
    void ImportTags_Click(object sender, RoutedEventArgs e) => RunCommand("import");
    void CycleView_Click(object sender, RoutedEventArgs e) => RunCommand("view");
    /// <summary>Resume: keep where the current file was left (forget it if it was near the start or end).</summary>
    static readonly double[] Speeds = { 0.25, 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4 };

    void StepSpeed(int dir)
    {
        if (_mpv == null) return;
        double now = double.TryParse(_mpv.GetString("speed"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 1;
        double next = dir > 0 ? Speeds.FirstOrDefault(v => v > now + 0.001, Speeds[^1])
                              : Speeds.LastOrDefault(v => v < now - 0.001, Speeds[0]);
        TrySet("speed", next.ToString(CultureInfo.InvariantCulture));
        Osd("Speed: " + next.ToString("0.##", CultureInfo.InvariantCulture) + "\u00D7");
    }

    void SpeedButton_Click(object sender, RoutedEventArgs e) => RunCommand("speed:reset");
    void Slower_Click(object sender, RoutedEventArgs e) => RunCommand("speed:down");
    void Faster_Click(object sender, RoutedEventArgs e) => RunCommand("speed:up");
    void FramePrev_Click(object sender, RoutedEventArgs e) => RunCommand("frame:prev");
    void FrameNext_Click(object sender, RoutedEventArgs e) => RunCommand("frame:next");

    void RememberPosition()
    {
        if (!Settings.Current.Resume || _current == null) return;
        bool middle = _timePos > 10 && (_duration <= 0 || _duration - _timePos > 10);
        Settings.Current.SetPosition(_current.Fingerprint ?? _current.Key, middle ? _timePos : null);
        Settings.Current.Save();
    }

    void SeekBy(double seconds)
    {
        try { _mpv?.Command("seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), "relative+exact"); } // exact: keyframes can be far apart
        catch { /* nothing loaded */ }
    }

    void OpenPreferences()
    {
        var dlg = new PreferencesWindow(_library) { Owner = this };
        if (dlg.ShowDialog() != true) { if (dlg.ShortcutsChanged) ApplyHotkeys(); return; }
        Config.Apply(Settings.Current);
        ApplyHotkeys();
        _library?.RefreshAll();
        OnLibraryChanged();
        UpdateBadges();
    }

    void Preferences_Click(object sender, RoutedEventArgs e) => RunCommand("prefs");

    void ResetSettings_Click(object sender, RoutedEventArgs e) => RunCommand("reset");
    void Search_Click(object sender, RoutedEventArgs e) => RunCommand("search");

    void TryCycle(string property)
    {
        try { _mpv?.Command("cycle", property); } catch (InvalidOperationException) { }
    }

    void Shortcuts_Click(object sender, RoutedEventArgs e) => ShowShortcuts();

    /// <summary>Help → Keyboard shortcuts (F1): see and change every shortcut; changes apply at once.</summary>
    void ShowShortcuts()
    {
        new ShortcutsWindow(() => { ApplyHotkeys(); UpdateBadges(); }) { Owner = this }.ShowDialog();
    }

    void About_Click(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    void ClearScope_Click(object sender, RoutedEventArgs e) => Playlist.ClearScope();

    void RemoveTag_Click(object sender, RoutedEventArgs e)
    {
        if (_current != null && (sender as Button)?.Tag is string tag) _library?.ToggleTag(_current, tag);
    }

    void AddTag_Click(object sender, RoutedEventArgs e) => RunCommand("addtag");


    // ---------------- library actions ----------------

    void MoveToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_library == null) { MoveToggle.IsChecked = false; return; }
        _library.ToggleMoveOnRate();
    }

    void Reorganize_Click(object sender, RoutedEventArgs e) => Reorganize();

    void Reorganize()
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        var plan = Dialogs.AskReorganize(this, _library);
        if (plan != null) _library.RunReorganize(plan);
    }

    void ImportFolderTags()
    {
        if (_library == null) return;
        new FolderTagsWindow(_library, offer: false) { Owner = this }.ShowDialog();
    }

    /// <summary>After a library opens: offer its new folder names as tags once (never names the user declined).</summary>
    void OfferFolderTags(Library library)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_library != library || !IsActive || !FolderTagsWindow.HasNewNames(library)) return;
            new FolderTagsWindow(library, offer: true) { Owner = this }.ShowDialog();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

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
            Title = AppInfo.Name + " — Playlist",
            Content = Playlist,
            Width = Math.Max(_playlistWidth.Value, 400),
            Height = ActualHeight,
            Left = Left + ActualWidth,
            Top = Top,
            Background = Playlist.Background,
            Owner = this,
            ShowInTaskbar = false,
        };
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
