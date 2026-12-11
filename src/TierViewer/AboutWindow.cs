using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TierViewer;

/// <summary>Help → About: the wide logo, one line on what the app does, version and the project link.</summary>
public sealed class AboutWindow : Window
{
    const string RepoUrl = "https://github.com/Snocatt/tier_viewer";

    public AboutWindow()
    {
        Title = "About " + AppInfo.Name;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("BgBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        var muted = (Brush)Application.Current.FindResource("MutedBrush");

        var logo = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/logo_wide.png")),
            Height = 84, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16),
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);

        var version = typeof(AboutWindow).Assembly.GetName().Version;
        var link = new Hyperlink(new Run(RepoUrl)) { NavigateUri = new Uri(RepoUrl), Foreground = (Brush)Application.Current.FindResource("AccentBrush") };
        link.RequestNavigate += (_, e) => Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });

        var ok = new Button { Content = "OK", Width = 84, IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        ok.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(24, 22, 24, 18),
            Width = 380,
            Children =
            {
                logo,
                new TextBlock { Text = "Watch and rate at the same time: sort videos into tiers, tag them, and play only what you choose.", TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = $"{AppInfo.Name} {version?.ToString(3)} · playback by mpv (libmpv)", Foreground = muted, Margin = new Thickness(0, 10, 0, 0) },
                new TextBlock(link) { Margin = new Thickness(0, 4, 0, 0) },
                ok,
            },
        };
    }
}
