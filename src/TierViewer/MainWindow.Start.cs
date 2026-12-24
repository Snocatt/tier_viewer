using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>The start screen: what the video area shows until something is opened.</summary>
public partial class MainWindow
{
    Border? _start;

    /// <summary>
    /// Open buttons, the drop hint, recent places (personal mode only) and the guide, in place of a black
    /// video area. The video window is hidden while it shows (WPF can't draw over it).
    /// </summary>
    void InitStart()
    {
        var box = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 520, Margin = new Thickness(24) };
        box.Children.Add(new TextBlock
        {
            Text = L.T("start.title", "Open a folder to start"), FontSize = 26, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        });
        box.Children.Add(new TextBlock
        {
            Text = L.T("start.hint", "Videos and comics in it become one list you can rate while you watch. You can also drop a folder or files here."),
            Foreground = (Brush)FindResource("MutedBrush"), FontSize = 14, Margin = new Thickness(0, 6, 0, 18),
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        });

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        buttons.Children.Add(StartButton(L.T("main.opening.Open folder…", "Open folder…"), "openfolder", primary: true));
        buttons.Children.Add(StartButton(L.T("main.opening.Open files…", "Open files…"), "openfiles"));
        buttons.Children.Add(StartButton(L.T("main.opening.Open address…", "Open address…"), "openurl"));
        box.Children.Add(buttons);

        var recent = (Modes.KeepRecent ? Settings.Current.Recent : []).Where(p => Directory.Exists(p) || File.Exists(p)).Take(5).ToList();
        if (recent.Count > 0)
        {
            box.Children.Add(new TextBlock
            {
                Text = L.T("start.recent", "RECENT"), FontSize = 11, Foreground = (Brush)FindResource("AccentBrush"),
                Margin = new Thickness(0, 26, 0, 4), HorizontalAlignment = HorizontalAlignment.Center,
            });
            foreach (var path in recent)
            {
                var p = path;
                var link = Ui.Link(Path.GetFileName(p.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : p, () => OpenPaths([p]));
                link.ToolTip = p;
                link.Focusable = false;
                link.Margin = new Thickness(0);
                link.HorizontalAlignment = HorizontalAlignment.Center;
                link.Foreground = (Brush)FindResource("TextBrush");
                box.Children.Add(link);
            }
        }

        var more = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 26, 0, 0) };
        foreach (var (text, id) in new[] { (L.T("start.tour", "Show me around (1 minute)"), "tour"), (L.Cmd("shortcuts", "Keyboard shortcuts…"), "shortcuts") })
        {
            var link = Ui.Link(text, () => RunCommand(id));
            link.Focusable = false;
            link.Margin = new Thickness(9, 0, 9, 0);
            more.Children.Add(link);
        }
        box.Children.Add(more);

        _start = new Border { Background = (Brush)FindResource("BgBrush"), Child = box, AllowDrop = true };
        Grid.SetRow(_start, 0);
        Grid.SetColumn(_start, 0);
        MainGrid.Children.Add(_start);
        VideoHost.Visibility = Visibility.Hidden;
    }

    /// <summary>A start-screen button with the command's key beside its name.</summary>
    Button StartButton(string text, string command, bool primary = false)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        if (Hotkeys.FirstKey(command) is { Length: > 0 } key)
            content.Children.Add(new TextBlock { Text = key, FontSize = 11, Opacity = 0.6, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(4), FontSize = 14, Focusable = false };
        if (primary)
        {
            button.BorderBrush = (Brush)FindResource("AccentBrush");
            button.FontWeight = FontWeights.SemiBold;
        }
        button.Click += (_, _) => RunCommand(command);
        return button;
    }

    /// <summary>Something was opened: the start screen goes away for good.</summary>
    void HideStart()
    {
        if (_start == null) return;
        MainGrid.Children.Remove(_start);
        _start = null;
        if (!_homeVisible && !ReaderOpen) VideoHost.Visibility = Visibility.Visible;
    }
}
