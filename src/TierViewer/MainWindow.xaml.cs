using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace TierViewer;

public partial class MainWindow : Window
{
    static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".webm", ".avi", ".mov", ".wmv", ".flv", ".m4v", ".mpg", ".mpeg", ".ts", ".m2ts", ".3gp",
    };

    Mpv? _mpv;
    MediaItem? _current;
    Window? _playlistWindow;
    GridLength _playlistWidth = new(520);
    CancellationTokenSource? _durationScan;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += (_, _) => { _durationScan?.Cancel(); _mpv?.Dispose(); };

        Playlist.PlayRequested += Play;
        Playlist.DetachToggleRequested += ToggleDetached;

        // The video area is a native (WinForms) window, so WPF drag events never reach it.
        VideoPanel.DragEnter += (_, e) =>
            e.Effect = e.Data?.GetDataPresent(WinForms.DataFormats.FileDrop) == true
                ? WinForms.DragDropEffects.Copy : WinForms.DragDropEffects.None;
        VideoPanel.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(WinForms.DataFormats.FileDrop) is string[] paths) OpenPaths(paths);
        };
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _mpv = new Mpv(VideoPanel.Handle);
            _mpv.FileEnded += () => Dispatcher.BeginInvoke(() => Step(+1));
            _mpv.ScriptMessage += args => Dispatcher.BeginInvoke(() => OnScriptMessage(args));
            // Keys pressed while the video has focus.
            _mpv.BindKey("n", "tv-next");
            _mpv.BindKey("p", "tv-prev");
            _mpv.BindKey(">", "tv-next");
            _mpv.BindKey("<", "tv-prev");
            _mpv.BindKey("NEXT", "tv-next");
            _mpv.BindKey("PREV", "tv-prev");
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

    void OnScriptMessage(string[] args)
    {
        switch (args.FirstOrDefault())
        {
            case "tv-next": Step(+1); break;
            case "tv-prev": Step(-1); break;
        }
    }

    // ---------- Opening ----------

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

    /// <summary>Open any mix of folders (scanned recursively) and video files, and start playing.</summary>
    void OpenPaths(IReadOnlyList<string> paths)
    {
        if (_mpv == null) return;

        var files = new List<string>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
                files.AddRange(Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                    .Where(IsVideo)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            else if (File.Exists(path) && IsVideo(path))
                files.Add(path);
        }

        var label = paths.Count == 1 ? paths[0] : $"{paths.Count} items";
        if (files.Count == 0)
        {
            StatusText.Text = $"No videos found in {label}";
            return;
        }

        var items = files.Select((f, i) => new MediaItem(i + 1, f)).ToList();
        Playlist.SetItems(items);
        StatusText.Text = label;
        Title = $"TierViewer — {Path.GetFileName(paths[0].TrimEnd('\\', '/'))}";
        Activate();

        Play(Playlist.OrderedItems()[0]);
        LoadDurations(items);
    }

    /// <summary>Fill in play times from Windows in the background.</summary>
    void LoadDurations(List<MediaItem> items)
    {
        _durationScan?.Cancel();
        var cts = _durationScan = new CancellationTokenSource();
        Task.Run(() =>
        {
            foreach (var item in items)
            {
                if (cts.IsCancellationRequested) return;
                var d = ShellDuration.Get(item.FullPath);
                if (d != null) Dispatcher.BeginInvoke(() => item.Duration = d);
            }
        });
    }

    static bool IsVideo(string path) => VideoExtensions.Contains(Path.GetExtension(path));

    // ---------- Playback order ----------

    void Play(MediaItem item)
    {
        if (_mpv == null) return;
        _current = item;
        _mpv.Play(item.FullPath);
        Playlist.ShowCurrent(item);
        Title = $"TierViewer — {item.Name}";
    }

    /// <summary>Move to the next/previous item in the order the playlist shows.</summary>
    void Step(int delta)
    {
        var order = Playlist.OrderedItems();
        if (order.Count == 0) return;
        int index = _current == null ? -1 : order.IndexOf(_current);
        int next = index + delta;
        if (next < 0 || next >= order.Count) return; // stop at either end
        Play(order[next]);
    }

    void Window_KeyDown(object sender, KeyEventArgs e)
    {
        // Keys while the playlist (not the video) has focus.
        if (e.Key == Key.N) { Step(+1); e.Handled = true; }
        else if (e.Key == Key.P) { Step(-1); e.Handled = true; }
    }

    // ---------- Playlist placement: attached panel or its own window ----------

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
