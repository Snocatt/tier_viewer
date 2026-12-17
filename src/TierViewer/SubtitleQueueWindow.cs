using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>
/// AI subtitle helper: pick videos, languages and speed, add them to the list, and watch the background
/// worker go through it (progress, time left, graphics card load). The work runs in its own program
/// (<see cref="SubtitleQueue"/>), so this window and the player can be closed meanwhile.
/// Keys: Enter adds, Space pauses or goes on, Del removes, S stops, R starts again, Esc closes.
/// </summary>
public sealed class SubtitleQueueWindow : Window
{
    /// <summary>A video to choose: its path and length (when known).</summary>
    public sealed record Pick(string FullPath, TimeSpan? Duration);

    readonly Pick? _current;
    readonly List<Pick> _selected, _shown;
    List<Pick> _files = new();
    readonly RadioButton _pickFiles = new();
    readonly RadioButton _pickCurrent = new(), _pickSelected = new(), _pickShown = new();
    readonly CheckBox _ko = new() { Content = "Korean" }, _en = new() { Content = "English" };
    readonly CheckBox _sounds = new() { Content = "Leave moans and other wordless sounds out of the translations" };
    readonly CheckBox _skip = new() { Content = L.T("subs.skip", "Skip videos that already have these subtitles (untick: make them again, the old files go to the Recycle Bin)"), IsChecked = true };
    readonly RadioButton _fast = new() { Content = L.T("subs.fast", "Fast (about 5 minutes for a 4-hour video on an RTX 5080; misses quiet lines)") };
    readonly RadioButton _careful = new() { Content = L.T("subs.careful", "Careful (more accurate: also hears whispers and short words, makes up less; several times slower)") };
    readonly TextBlock _estimate = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    readonly Button _add = new() { Content = "Add to the list", MinWidth = 120, IsDefault = true };
    readonly ListBox _list = new() { SelectionMode = SelectionMode.Extended, BorderThickness = new Thickness(1) };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap }, _gpu = new() { Margin = new Thickness(0, 2, 0, 0) };
    readonly Button _pause = new() { Content = "Pause", MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Brush _muted;
    bool _paused, _readingGpu;
    string _shownList = "";

    public SubtitleQueueWindow(MediaItem? current, List<MediaItem> selected, List<MediaItem> shown, bool standalone = false)
    {
        static bool Local(MediaItem i) => !i.IsOnline && !i.IsVolume && File.Exists(i.FullPath);
        _current = current is { IsOnline: false, IsVolume: false } ? new Pick(current.FullPath, current.Duration) : null;
        _selected = selected.Where(Local).Select(i => new Pick(i.FullPath, i.Duration)).ToList();
        _shown = shown.Where(Local).Select(i => new Pick(i.FullPath, i.Duration)).ToList();
        Title = "AI subtitle helper";
        Width = 680;
        Height = 720;
        WindowStartupLocation = standalone ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "SubtitleQueue");
        ShowInTaskbar = standalone;
        Ui.Dress(this);
        _muted = (Brush)Application.Current.FindResource("MutedBrush");
        SourceInitialized += (_, _) => Theme.UseDarkTitleBar(this);

        var top = new StackPanel { Margin = new Thickness(14, 12, 14, 0) };
        top.Children.Add(Heading("Videos"));
        _pickCurrent.Content = _current == null ? "This video (none is open)" : "This video: " + Path.GetFileName(_current.FullPath);
        _pickCurrent.IsEnabled = _current != null;
        _pickSelected.Content = $"Selected in the list ({_selected.Count})";
        _pickSelected.IsEnabled = _selected.Count > 0;
        _pickShown.Content = $"Everything shown in the list ({_shown.Count})";
        _pickShown.IsEnabled = _shown.Count > 0;
        (_selected.Count > 1 ? _pickSelected : _current != null ? _pickCurrent : _selected.Count > 0 ? _pickSelected : _shown.Count > 0 ? _pickShown : _pickFiles).IsChecked = true;
        // Opened from the notification-area icon there is no player list to choose from: only files and folders.
        foreach (var r in new[] { _pickCurrent, _pickSelected, _pickShown }) { r.GroupName = "pick"; Dress(r); if (!standalone) top.Children.Add(r); }
        _pickFiles.GroupName = "pick";
        _pickFiles.Content = "Files or a folder I choose";
        Dress(_pickFiles);
        _pickFiles.VerticalAlignment = VerticalAlignment.Center;
        var files = Make("Files...", null, ChooseFiles);
        var folder = Make("Folder...", null, ChooseFolder);
        files.Margin = new Thickness(12, 0, 8, 0);
        folder.Margin = new Thickness(0);
        top.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0), Children = { _pickFiles, files, folder } });

        top.Children.Add(Heading("Translate the Japanese into"));
        _ko.IsChecked = Settings.Current.SubtitleLanguages.Contains("ko");
        _en.IsChecked = Settings.Current.SubtitleLanguages.Contains("en");
        var langs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in new[] { _ko, _en }) { Dress(c); c.Margin = new Thickness(0, 2, 18, 2); langs.Children.Add(c); }
        top.Children.Add(langs);
        var ai = Ai.ProviderFor("subtitles");
        top.Children.Add(new TextBlock
        {
            Foreground = _muted, TextWrapping = TextWrapping.Wrap,
            Text = ai == Ai.None ? "AI is off (Preferences › AI): only the Japanese lines will be made."
                : $"A Japanese subtitle file is always made. Translation: {Ai.Info(ai).Name}, {Ai.For("subtitles")?.Model}.",
        });

        top.Children.Add(Heading("Speed"));
        (Settings.Current.WhisperBatch > 1 ? _fast : _careful).IsChecked = true;
        foreach (var r in new[] { _fast, _careful }) { r.GroupName = "speed"; Dress(r); top.Children.Add(r); }
        // Tested 2026-12-17: dialogue is fine, moans/whispers under music are often misheard (no model did better yet).
        if (Settings.Current.ShowAdultSources)
            top.Children.Add(new TextBlock
            {
                Foreground = _muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
                Text = L.T("subs.adultNote", "Experimental for adult videos: dialogue is heard well, but moans and whispers are often misheard as words. Careful mode mishears less."),
            });
        Dress(_sounds);
        _sounds.IsChecked = Settings.Current.SubtitleSkipSounds;
        _sounds.Margin = new Thickness(0, 6, 0, 0);
        top.Children.Add(_sounds);
        Dress(_skip);
        _skip.Margin = new Thickness(0, 2, 0, 0);
        top.Children.Add(_skip);
        top.Children.Add(_estimate);
        top.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _add } });
        top.Children.Add(Heading("The list"));

        _list.Background = (Brush)Application.Current.FindResource("BgBrush");
        _list.Foreground = Foreground;
        _list.BorderBrush = (Brush)Application.Current.FindResource("BorderBrush");
        _list.Margin = new Thickness(14, 0, 14, 0);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);

        var stop = Make("Stop", "S", () => { SubtitleQueue.Stop(Picked()); Refresh(); });
        var again = Make("Start again", "R", () => { Restart(); });
        var remove = Make("Remove", "Del", () => { SubtitleQueue.Remove(Picked()); Refresh(); });
        var clear = Make("Clear finished", null, () => { SubtitleQueue.ClearFinished(); Refresh(); });
        var up = Make("↑", null, () => { foreach (var v in Picked()) SubtitleQueue.Move(v, -1); Refresh(); });
        var down = Make("↓", null, () => { foreach (var v in Picked().AsEnumerable().Reverse()) SubtitleQueue.Move(v, 1); Refresh(); });
        up.MinWidth = down.MinWidth = 34;
        _pause.ToolTip = "Space";
        _pause.Click += (_, _) => TogglePause();
        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 80 };
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), Children = { _pause, stop, again, remove, clear, up, down } };
        var bottom = new DockPanel { Margin = new Thickness(14, 8, 14, 14) };
        DockPanel.SetDock(close, Dock.Right);
        close.VerticalAlignment = VerticalAlignment.Bottom;
        bottom.Children.Add(close);
        _gpu.Foreground = _muted;
        bottom.Children.Add(new StackPanel { Children = { _status, _gpu, buttons } });

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(_list);
        Content = root;

        foreach (var t in new ToggleButton[] { _pickCurrent, _pickSelected, _pickShown, _pickFiles, _ko, _en, _fast, _careful, _skip })
        { t.Checked += (_, _) => ShowEstimate(); t.Unchecked += (_, _) => ShowEstimate(); }
        _add.Click += (_, _) => Add();
        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { ShowEstimate(); Refresh(); _timer.Start(); SubtitleQueue.StartWorker(); };
        Closed += (_, _) => _timer.Stop();
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            switch (e.Key)
            {
                case Key.Space when Keyboard.FocusedElement is not (ToggleButton or Button): TogglePause(); break;
                case Key.Delete: SubtitleQueue.Remove(Picked()); Refresh(); break;
                case Key.S: SubtitleQueue.Stop(Picked()); Refresh(); break;
                case Key.R: Restart(); break;
                default: return;
            }
            e.Handled = true;
        };
    }

    static TextBlock Heading(string text) => Ui.Heading(text, top: 10, bottom: 4, size: 13);

    void Dress(Control c) { c.Foreground = Foreground; if (c is RadioButton) c.Margin = new Thickness(0, 2, 0, 2); }

    static Button Make(string text, string? key, Action click)
    {
        var b = new Button { Content = text, MinWidth = 80, Margin = new Thickness(0, 0, 8, 4), ToolTip = key };
        b.Click += (_, _) => click();
        return b;
    }

    List<string> Languages()
    {
        var l = new List<string>();
        if (_ko.IsChecked == true) l.Add("ko");
        if (_en.IsChecked == true) l.Add("en");
        return l;
    }

    /// <summary>The videos the choices above stand for, without the ones that are finished already.</summary>
    void ChooseFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Videos to subtitle", Filter = "Videos|" + string.Join(";", Config.MediaExtensions.Select(e => "*" + e)) + "|All files|*.*" };
        if (dialog.ShowDialog(this) == true) SetFiles(dialog.FileNames);
    }

    void ChooseFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Folder with videos to subtitle (subfolders too)" };
        if (dialog.ShowDialog(this) != true) return;
        try { SetFiles(Directory.EnumerateFiles(dialog.FolderName, "*", SearchOption.AllDirectories).Where(Library.IsMedia).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)); }
        catch (Exception ex) { _estimate.Text = "Could not read the folder: " + ex.Message; }
    }

    void SetFiles(IEnumerable<string> paths)
    {
        _files = paths.Select(p => new Pick(p, ShellDuration.Get(p))).ToList();
        _pickFiles.Content = $"Files or a folder I choose ({_files.Count})";
        _pickFiles.IsChecked = true;
        ShowEstimate();
    }

    List<Pick> Chosen()
    {
        var items = _pickFiles.IsChecked == true ? _files : _pickCurrent.IsChecked == true ? (_current == null ? new() : new List<Pick> { _current })
            : _pickSelected.IsChecked == true ? _selected : _shown;
        if (_skip.IsChecked != true) return items;
        var langs = Languages().Prepend("ja").ToList();
        return items.Where(i => !langs.All(l => File.Exists(Srt.PathFor(i.FullPath, l)))).ToList();
    }

    /// <summary>A rough time for a video: listening (measured: about 50x play speed fast, 4x careful (2026-12-16, lower speech threshold), plus loading)
    /// and translating (about 300x per language with a local 12b model).</summary>
    double Seconds(Pick i, int langs)
    {
        double len = i.Duration?.TotalSeconds ?? 1800;
        return len / (_fast.IsChecked == true ? 50 : 4) + 30 + langs * len / 300;
    }

    void ShowEstimate()
    {
        var items = Chosen();
        int langs = Ai.ProviderFor("subtitles") == Ai.None ? 0 : Languages().Count;
        var length = TimeSpan.FromSeconds(items.Sum(i => i.Duration?.TotalSeconds ?? 0));
        _estimate.Text = items.Count == 0 ? (_pickFiles.IsChecked == true && _files.Count == 0 ? "Choose files or a folder first." : "Nothing to add: these videos have their subtitles already.")
            : $"{items.Count} video{(items.Count == 1 ? "" : "s")}, {(int)length.TotalHours}:{length.Minutes:00} of video: " +
              SubtitleJob.Minutes(items.Sum(i => Seconds(i, langs))) + " of work.";
        _add.IsEnabled = items.Count > 0;
    }

    void Add()
    {
        var items = Chosen();
        if (items.Count == 0) return;
        Settings.Current.SubtitleLanguages = Languages();
        Settings.Current.WhisperBatch = _fast.IsChecked == true ? 8 : 0;
        Settings.Current.SubtitleSkipSounds = _sounds.IsChecked == true;
        Settings.Current.Save();
        // Not skipping: what was made before is thrown away, or the job would just reuse the old Japanese file.
        if (_skip.IsChecked != true)
            foreach (var i in items.Where(i => SubtitleQueue.HasSubtitles(i.FullPath))) SubtitleQueue.DeleteSubtitles(i.FullPath);
        SubtitleQueue.Add(items.Select(i => i.FullPath), Languages(), Settings.Current.WhisperBatch);
        SubtitleQueue.StartWorker();
        Refresh();
    }

    List<string> Picked() => _list.SelectedItems.Cast<ListBoxItem>().Select(i => (string)i.Tag).ToList();

    void Restart()
    {
        var q = SubtitleQueue.Read();
        foreach (var group in q.Items.Where(i => i.State != "working" && Picked().Contains(i.Video)).GroupBy(i => (string.Join(",", i.Languages), i.Batch)))
            SubtitleQueue.Add(group.Select(i => i.Video), group.First().Languages, group.Key.Batch);
        SubtitleQueue.StartWorker();
        Refresh();
    }

    void TogglePause()
    {
        SubtitleQueue.SetPaused(!_paused);
        Refresh();
    }

    void Refresh()
    {
        var q = SubtitleQueue.Read();
        var status = SubtitleQueue.Status();
        _paused = q.Paused;
        _pause.Content = _paused ? "Go on" : "Pause";
        int waiting = q.Items.Count(i => i.State == "waiting");
        bool running = SubtitleQueue.WorkerRunning();
        var working = q.Items.FirstOrDefault(i => i.State == "working");
        _status.Text = working != null && status != null ? $"{Path.GetFileName(working.Video)}: {status.Text.Split(" · ")[0]}" + (waiting > 0 ? $"   ({waiting} waiting)" : "")
            : running ? "Starting…"
            : waiting > 0 ? $"{waiting} waiting. The worker is not running: press Start again or reopen this window."
            : q.Items.Count == 0 ? "The list is empty." : "Nothing is running.";

        // Rebuild the rows only when something changed, so the selection and scrolling stay put.
        string Line(SubtitleQueueItem i) => i.State switch
        {
            "working" => status?.Text.Split(" · ")[0] ?? "starting",
            "waiting" => SubtitleWork.Find(i.Video) is { } w ? $"waiting (heard {w.HeardPercent()}% so far)" : "waiting",
            "done" => "done: " + i.Message,
            "failed" => "not finished: " + i.Message + " (Start again goes on from there)",
            _ => SubtitleWork.Find(i.Video) is { } w ? $"stopped (heard {w.HeardPercent()}%; Start again goes on from there)" : "stopped",
        };
        var rows = q.Items.Select(i => (i.Video, i.State, Text: Line(i))).ToList();
        var key = string.Join("\n", rows.Select(r => r.Video + "|" + r.State + "|" + r.Text));
        if (key != _shownList)
        {
            _shownList = key;
            var picked = Picked();
            _list.Items.Clear();
            foreach (var (video, state, text) in rows)
            {
                var panel = new StackPanel { Margin = new Thickness(2, 3, 2, 3) };
                panel.Children.Add(new TextBlock { Text = Path.GetFileName(video), TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = state == "working" ? FontWeights.SemiBold : FontWeights.Normal });
                panel.Children.Add(new TextBlock { Text = text, Foreground = _muted, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
                var item = new ListBoxItem { Content = panel, Tag = video, ToolTip = video, Foreground = Foreground };
                _list.Items.Add(item);
                if (picked.Contains(video)) item.IsSelected = true;
            }
        }

        if (_readingGpu) return;
        _readingGpu = true;
        Task.Run(GpuStatus.Read).ContinueWith(t =>
        {
            _readingGpu = false;
            _gpu.Text = t.Result is { } g ? "Graphics card: " + g + (g.MemoryPercent >= 95 ? "   (memory almost full)" : "") : "";
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
}
