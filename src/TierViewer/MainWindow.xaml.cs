using System.IO;
using System.Windows;
using Microsoft.Win32;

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

        // A folder passed on the command line opens right away.
        var args = Environment.GetCommandLineArgs();
        if (args.Length > 1 && Directory.Exists(args[1])) OpenFolder(args[1]);
    }

    void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a video folder" };
        if (dialog.ShowDialog(this) == true) OpenFolder(dialog.FolderName);
    }

    void OpenFolder(string folder)
    {
        if (_mpv == null) return;

        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => VideoExtensions.Contains(Path.GetExtension(f)))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (files.Count == 0)
        {
            StatusText.Text = $"No videos found in {folder}";
            return;
        }

        _mpv.Command("loadfile", files[0], "replace");
        foreach (var f in files.Skip(1)) _mpv.Command("loadfile", f, "append");

        StatusText.Text = $"{folder}  —  {files.Count} videos";
        Title = $"TierViewer — {Path.GetFileName(folder)}";
    }
}
