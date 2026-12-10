using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace TierViewer;

public partial class MainWindow : Window
{
    Mpv? _mpv;
    Library? _library;
    MediaItem? _current;
    Window? _playlistWindow;
    GridLength _playlistWidth = new(620);
    CancellationTokenSource? _durationScan;

    // Random mode: items already played this round, and the items jumped away from (for p).
    bool _random;
    readonly HashSet<MediaItem> _seen = new();
    readonly List<MediaItem> _history = new();

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += OnClosed;

        Playlist.PlayRequested += Play;
        Playlist.DetachToggleRequested += ToggleDetached;
        Playlist.SelectionRulesChanged += UpdateBadges;
        Playlist.ItemCommand += (item, cmd) => RunCommand(cmd, item);

        // The video area is a native (WinForms) window, so WPF drag events never reach it.
        VideoPanel.DragEnter += (_, e) =>
            e.Effect = e.Data?.GetDataPresent(WinForms.DataFormats.FileDrop) == true
                ? WinForms.DragDropEffects.Copy : WinForms.DragDropEffects.None;
        VideoPanel.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(WinForms.DataFormats.FileDrop) is string[] paths) OpenPaths(paths);
        };
    }

    // ---------------- keys ----------------

    /// <summary>Key -> command. The same keys work in the video (via mpv) and in the playlist.</summary>
    static readonly Dictionary<string, string> KeyCommands = BuildKeyCommands();

    static Dictionary<string, string> BuildKeyCommands()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var t in Config.Tiers) map[t.Stars.ToString()] = $"rate:{t.Stars}";
        map["0"] = map["`"] = "rate:clear";
        foreach (var (key, tag) in Config.TagKeys) map[key] = "tag:" + tag;
        map["t"] = "addtag";
        map["u"] = "undo";
        map["r"] = "random";
        map["R"] = "reorganize";
        map["M"] = "move";
        map["I"] = "import";
        map["v"] = "view";
        map["n"] = map[">"] = "next";
        map["p"] = map["<"] = "prev";
        return map;
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _mpv = new Mpv(VideoPanel.Handle);
            _mpv.FileEnded += () => Dispatcher.BeginInvoke(Advance);
            _mpv.ScriptMessage += args => Dispatcher.BeginInvoke(() =>
            {
                if (args.Length == 2 && args[0] == "tv") RunCommand(args[1]);
            });
            foreach (var (key, cmd) in KeyCommands) _mpv.BindKey(key, "tv " + cmd);
            _mpv.BindKey("NEXT", "tv next");
            _mpv.BindKey("PREV", "tv prev");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not start mpv: " + ex.Message;
            return;
        }

        // Folders/files passed on the command line (or dropped onto the exe/shortcut) open right away.
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (args.Length > 0) OpenPaths(args);
    }

    void OnClosed(object? sender, EventArgs e)
    {
        _durationScan?.Cancel();
        _mpv?.Dispose();
        if (_library != null)
        {
            // The last file is free now: run moves that were waiting for it.
            _library.Playing = null;
            _library.ProcessPending();
            _library.SaveMetaIfChanged();
        }
    }

    void Window_KeyDown(object sender, KeyEventArgs e)
    {
        // Typing into a text box is not a command.
        if (Keyboard.FocusedElement is TextBoxBase or ComboBox { IsEditable: true }) return;
        if (e.Key == Key.Space && _mpv != null) { _mpv.Command("cycle", "pause"); e.Handled = true; return; }
        var key = KeyName(e.Key, Keyboard.Modifiers);
        if (key != null && KeyCommands.TryGetValue(key, out var cmd))
        {
            RunCommand(cmd);
            e.Handled = true;
        }
    }

    static string? KeyName(Key key, ModifierKeys mods)
    {
        if (mods.HasFlag(ModifierKeys.Control) || mods.HasFlag(ModifierKeys.Alt)) return null;
        bool shift = mods.HasFlag(ModifierKeys.Shift);
        if (key is >= Key.D0 and <= Key.D9 && !shift) return ((char)('0' + (key - Key.D0))).ToString();
        if (key is >= Key.NumPad0 and <= Key.NumPad9) return ((char)('0' + (key - Key.NumPad0))).ToString();
        if (key is >= Key.A and <= Key.Z)
        {
            var c = (char)('a' + (key - Key.A));
            return (shift ? char.ToUpperInvariant(c) : c).ToString();
        }
        return key switch
        {
            Key.Oem3 when !shift => "`",
            Key.OemPeriod when shift => ">",
            Key.OemComma when shift => "<",
            _ => null,
        };
    }

    // ---------------- commands ----------------

    /// <summary>Run a command on an item (default: the one playing).</summary>
    void RunCommand(string cmd, MediaItem? target = null)
    {
        var item = target ?? _current;
        switch (cmd)
        {
            case "next": Step(+1); return;
            case "prev": Step(-1); return;
            case "random": SetRandom(!_random); return;
            case "view": Playlist.CycleView(); return;
            case "undo":
                if (_library?.Undo() is { } undone) Playlist.ShowCurrent(_current ?? undone);
                return;
            case "move": _library?.ToggleMoveOnRate(); return;
            case "import": ImportFolderTags(); return;
            case "reorganize": Reorganize(); return;
        }
        if (_library == null || item == null) { Osd("Play something first"); return; }

        if (cmd == "rate:clear") _library.Rate(item, null);
        else if (cmd.StartsWith("rate:")) _library.Rate(item, int.Parse(cmd[5..]));
        else if (cmd.StartsWith("tag:")) _library.ToggleTag(item, cmd[4..]);
        else if (cmd == "addtag") PromptTag(item);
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

        if (_library != null) { _library.Playing = null; _library.ProcessPending(); _library.SaveMetaIfChanged(); }
        _library = library;
        _library.Message += Osd;
        _library.Changed += OnLibraryChanged;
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
    }

    void OnLibraryChanged()
    {
        Playlist.Rebuild();
        if (_current != null) Playlist.ShowCurrent(_current);
        MoveToggle.IsChecked = _library?.Db.MoveOnRate == true;
        UpdateInfo();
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
        _current = item;
        _library.Playing = item;
        _mpv.Play(item.FullPath);
        Playlist.ShowCurrent(item);
        Title = $"TierViewer — {item.Name}";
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

    MediaItem? NextInOrder(int delta)
    {
        var order = Playlist.PlayOrder();
        if (order.Count == 0) return null;
        int i = _current == null ? (delta > 0 ? -1 : order.Count) : order.IndexOf(_current);
        for (i += delta; i >= 0 && i < order.Count; i += delta)
            if (Playlist.InScope(order[i])) return order[i];
        return null;
    }

    /// <summary>The current file ended.</summary>
    void Advance()
    {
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
        UpdateBadges();
        Osd(on ? "Random: on" : "Random: off");
    }

    void RandomToggle_Click(object sender, RoutedEventArgs e) => SetRandom(RandomToggle.IsChecked == true);

    /// <summary>Jump to an item not played yet this round, never the current one.</summary>
    void RandomJump()
    {
        var candidates = Playlist.PlayOrder().Where(i => i != _current && Playlist.InScope(i)).ToList();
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
        RatingText.Text = item == null ? "" : item.Stars != null ? item.RatingText : "unrated";
        TagChips.ItemsSource = item?.Tags;
        AddTagButton.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
    }

    void UpdateBadges()
    {
        RandomBadge.Visibility = _random ? Visibility.Visible : Visibility.Collapsed;
        ScopeBadge.Visibility = Playlist.Scope.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ScopeText.Text = "Playing only: " + Playlist.ScopeLabel;
    }

    void ClearScope_Click(object sender, RoutedEventArgs e) => Playlist.ClearScope();

    void RemoveTag_Click(object sender, RoutedEventArgs e)
    {
        if (_current != null && (sender as Button)?.Tag is string tag) _library?.ToggleTag(_current, tag);
    }

    void AddTag_Click(object sender, RoutedEventArgs e) => RunCommand("addtag");

    void PromptTag(MediaItem item)
    {
        if (_library == null) return;
        var text = Dialogs.AskTag(this, item.Name, _library.Db.KnownTags());
        if (!string.IsNullOrWhiteSpace(text)) _library.AddTags(item, text);
    }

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
        var answer = MessageBox.Show(this,
            "Add each file's subfolder names as tags?\n(Tier folders are left out.)",
            "Folder names to tags", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) _library.ImportFolderTags();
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
            Title = "TierViewer — Playlist",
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
