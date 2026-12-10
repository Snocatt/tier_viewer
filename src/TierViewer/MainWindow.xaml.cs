using System.IO;
using System.Windows;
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

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += (_, _) => _mpv?.Dispose();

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

        _mpv.Command("loadfile", files[0], "replace");
        foreach (var f in files.Skip(1)) _mpv.Command("loadfile", f, "append");

        StatusText.Text = $"{label}  —  {files.Count} videos";
        Title = $"TierViewer — {Path.GetFileName(paths[0].TrimEnd('\\', '/'))}";
        Activate();
    }

    static bool IsVideo(string path) => VideoExtensions.Contains(Path.GetExtension(path));
}
