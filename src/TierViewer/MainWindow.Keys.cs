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

/// <summary>Shell hand-off, closing, and key handling.</summary>
public partial class MainWindow
{
    // ---------------- keys ----------------

    /// <summary>Key -> command. The same keys work in the video (via mpv) and in the playlist.</summary>
    Dictionary<string, string> _keyMap = new(), _viewerKeyMap = new();
    readonly HashSet<string> _boundKeys = new(StringComparer.Ordinal);

    /// <summary>A menu entry or button tagged "key:&lt;command&gt;" runs that command.</summary>
    void Command_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && tag.StartsWith("key:")) RunCommand(tag[4..]);
    }

    /// <summary>(Re)bind every shortcut from the preferences, in mpv and for the window.</summary>
    void ApplyHotkeys()
    {
        _keyMap = Hotkeys.Map();
        _viewerKeyMap = Hotkeys.Map(viewer: true);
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

    bool _loaded, _mpvFailed;

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Folders/files passed on the command line (or dropped onto the exe/shortcut) open right away.
        PageDecoder.Mark("loaded: begin");
        var raw = Environment.GetCommandLineArgs().Skip(1).Concat(_shellPaths).ToList();
        _shellPaths.Clear();
        var args = Modes.Paths(raw);
        // Light start: launched with pictures or comic archives only, the reader shows without the video engine,
        // which starts when a video or an address is first opened (it takes about 20 MB that a picture never needs).
        bool light = args.Length > 0 && args.All(a => File.Exists(a) && (Volumes.IsImage(a) || Volumes.IsArchive(a)));
        if (light)
        {
            ApplyHotkeys(); // key maps; mpv's own bindings come with StartMpv
            var later = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.5) };
            later.Tick += (_, _) => { later.Stop(); StartBackgroundWork(); };
            later.Start();
        }
        else StartMpv();
        _loaded = true;
        Task.Run(Gallery.ClearTemp); // pages read without saving last time
        _uiTimer.Start();

        Modes.ClearJumpList();
        bool tour = Welcome.Due && Welcome.Show(this);
        if (!Settings.Current.ModesExplained) Modes.Explain(this, () => OpenPreferences("General"));
        if (CentralDb.Recovered is { } recovered)
            Dispatcher.BeginInvoke(() => MessageBox.Show(this, recovered, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning),
                System.Windows.Threading.DispatcherPriority.Background);
        PageDecoder.Mark("loaded: opening the files given");
        if (args.Length > 0) OpenArgs(args, ShellChoice(raw));
        else ReopenLast();
        if (tour) StartTour();
        RestoreDetached();
    }

    bool _backgroundStarted;

    /// <summary>Work that goes on behind every session, with or without the video engine: online tool updates, and
    /// AI subtitles left unfinished (the PC went off, the worker was closed) go on by themselves.</summary>
    void StartBackgroundWork()
    {
        if (_backgroundStarted) return;
        _backgroundStarted = true;
        OnlineTools.UpdateInBackground();
        SubtitleQueue.StartWorker();
        WatchSubtitleWork();
    }

    /// <summary>Starts the video engine once (light starts call it later). False when it could not start.</summary>
    bool StartMpv()
    {
        if (_mpv != null) return true;
        if (_mpvFailed) return false;
        try
        {
            _mpv = new Mpv(VideoPanel.Handle);
            ApplySubtitleLanguage();
            StartBackgroundWork();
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
            if (Settings.Current.Volume is { } vol) TrySet("volume", vol.ToString("0", CultureInfo.InvariantCulture));
            if (Settings.Current.Mute) TrySet("mute", "yes");
            TrySet("cursor-autohide", ((int)OverlayIdle.TotalMilliseconds).ToString()); // hide with the controls
            return true;
        }
        catch (Exception ex)
        {
            _mpv?.Dispose();
            _mpv = null;
            _mpvFailed = true;
            StatusText.Text = L.T("main.keys.Could not start mpv:", "Could not start mpv: ") + ex.Message;
            return false;
        }
    }

    /// <summary>Files and folders open as a library; web addresses are added as online videos.
    /// A picture opens its folder as a volume, at that picture.</summary>
    async void OpenArgs(string[] args, OpenChoice? choice = null)
    {
        _openAtFile = null;
        for (int i = 0; i < args.Length; i++)
            if (File.Exists(args[i]) && Volumes.IsImage(args[i]))
            {
                _openAtFile ??= Path.GetFullPath(args[i]);
                var dir = Path.GetDirectoryName(Path.GetFullPath(args[i]))!;
                // The only picture in its folder stays a picture of its own (a volume needs 2 or more).
                if (Volumes.FolderPages(dir).Count >= 2) args[i] = dir;
            }
        args = args.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var paths = args.Where(a => !a.Contains("://")).ToArray();
        // A picture opened from Explorer is a quick look: no tag offers popping up over it.
        if (paths.Length > 0) await OpenPathsAsync(paths, choice: choice, quiet: _openAtFile != null);
        foreach (var url in args.Where(a => a.Contains("://"))) OpenAddress(url);
    }

    /// <summary>The Explorer menu says how to open: Play = as a new list, Add = to the open list. Null = as usual.</summary>
    static OpenChoice? ShellChoice(IEnumerable<string> args) =>
        args.Contains(ExplorerMenu.PlaySwitch) ? OpenChoice.New : args.Contains(ExplorerMenu.AddSwitch) ? OpenChoice.Add : null;

    readonly List<string> _shellPaths = new();
    DispatcherTimer? _shellTimer;

    /// <summary>Paths from a later launch of the exe. Explorer starts one launch per selected file,
    /// so paths arriving close together open as one list.</summary>
    public void OpenFromShell(string[] paths)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (paths.Length == 0) return;
        _shellPaths.AddRange(paths); // switches too: --play or --add from the Explorer menu
        if (!_loaded) return; // OnLoaded opens them
        _shellTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Normal, (_, _) =>
        {
            _shellTimer!.Stop();
            var choice = ShellChoice(_shellPaths);
            var batch = Modes.Paths(_shellPaths).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            _shellPaths.Clear();
            if (batch.Length > 0) OpenArgs(batch, choice);
        }, Dispatcher);
        _shellTimer.Stop();
        _shellTimer.Start();
    }

    void OnClosed(object? sender, EventArgs e)
    {
        _watch?.Dispose();
        Gallery.ClearTemp();
        _durationScan?.Cancel();
        _fingerprintScan?.Cancel();
        EndReading();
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
        if (GridKey(e)) return;
        if (CardKey(e)) return;
        if (SelectionKey(e)) return;
        // Enter on a picture row picked in the list opens it (the reader's fullscreen key, unless that picture is up already).
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && Playlist.OtherPagePicked) return;
        // Play / pause and the file-jump keys win over a focused list or button.
        var cmd = Lookup(e);
        // While reading, page keys win too (a focused list would take arrows, Space, Home and End).
        if (cmd is not ("pause" or "next" or "prev" or "group:first" or "group:last") && !(ReaderOpen && cmd?.StartsWith("view:") == true)) return;
        RunCommand(cmd); // before a focused list or button takes the key
        e.Handled = true;
    }

    string? Lookup(KeyEventArgs e)
    {
        _lastKey = e.Key == Key.System ? e.SystemKey : e.Key;
        // The comic reader's keys come first while it is open (and not hidden behind the home screen).
        if (ReaderOpen && !_homeVisible)
            foreach (var name in Hotkeys.Names(e))
                if (_viewerKeyMap.TryGetValue(name, out var vcmd)) return vcmd;
        foreach (var name in Hotkeys.Names(e))
            if (_keyMap.TryGetValue(name, out var cmd)) return cmd;
        return null;
    }

    void Window_KeyDown(object sender, KeyEventArgs e)
    {
        // Typing into a text box is not a command.
        if (Keyboard.FocusedElement is TextBoxBase or ComboBox { IsEditable: true }) return;
        if (GridKey(e)) return;
        if (CardKey(e)) return;
        if (_tagPick != null && DigitOf(e) is { } d) { RunCommand("digit:" + d); e.Handled = true; return; }
        if (_tagPick != null && e.Key == Key.Escape) { _tagPick = null; Osd(L.T("main.keys.Tag pick cancelled", "Tag pick cancelled")); e.Handled = true; return; }
        // Arrow keys still move through the list when it has focus.
        if (e.Key is Key.Up or Key.Down && Keyboard.FocusedElement is ListViewItem or ListView) return;
        if (Lookup(e) is { } cmd)
        {
            RunCommand(cmd);
            e.Handled = true;
        }
    }

}
