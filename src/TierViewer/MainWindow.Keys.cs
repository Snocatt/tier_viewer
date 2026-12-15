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
            OnlineTools.UpdateInBackground();
            ApplySubtitleLanguage();
            // AI subtitles left unfinished (the PC went off, the worker was closed) go on by themselves.
            if (SubtitleQueue.Read().Items.Any(i => i.State is "waiting" or "working")) { SubtitleQueue.StartWorker(); WatchSubtitleWork(); }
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
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not start mpv: " + ex.Message;
            return;
        }

        // Folders/files passed on the command line (or dropped onto the exe/shortcut) open right away.
        var args = Environment.GetCommandLineArgs().Skip(1).Concat(_shellPaths).ToArray();
        _shellPaths.Clear();
        if (args.Length > 0) OpenArgs(args);
        else ReopenLast();
        RestoreDetached();
    }

    /// <summary>Files and folders open as a library; web addresses are added as online videos.</summary>
    void OpenArgs(string[] args)
    {
        var paths = args.Where(a => !a.Contains("://")).ToArray();
        if (paths.Length > 0) OpenPaths(paths);
        foreach (var url in args.Where(a => a.Contains("://"))) OpenAddress(url);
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
            if (batch.Length > 0) OpenArgs(batch);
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

}
