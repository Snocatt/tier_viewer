using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace TierViewer;

/// <summary>Small dialogs built in code: add a tag, reorganize into tier folders.</summary>
public static class Dialogs
{
    static Window NewDialog(Window owner, string title, double width) => new()
    {
        Title = title,
        Owner = owner,
        Width = width,
        SizeToContent = SizeToContent.Height,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ResizeMode = ResizeMode.NoResize,
        ShowInTaskbar = false,
        Background = (Brush)Application.Current.FindResource("PanelBrush"),
        Foreground = (Brush)Application.Current.FindResource("TextBrush"),
    };

    /// <summary>A page holds several videos: tick the ones to keep. Returns null when cancelled.</summary>
    public static List<VideoInfo>? PickVideos(Window owner, string page, List<VideoInfo> videos)
    {
        var dialog = NewDialog(owner, L.T("dialogs.Videos on", "Videos on ") + page, 640);
        var boxes = videos.Select(v => new CheckBox
        {
            IsChecked = true, Foreground = dialog.Foreground, Margin = new Thickness(0, 2, 0, 2),
            Content = (v.Title != "" ? v.Title : v.Ref.Url) + (v.LengthText != "" ? "   ·  " + v.LengthText : ""),
            ToolTip = v.Ref.Url,
        }).ToList();
        var list = new StackPanel();
        foreach (var b in boxes) list.Children.Add(b);
        var scroll = new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 0) };
        var all = new Button { Content = L.T("dialogs.All", "All") };
        var none = new Button { Content = L.T("dialogs.None", "None") };
        all.Click += (_, _) => boxes.ForEach(b => b.IsChecked = true);
        none.Click += (_, _) => boxes.ForEach(b => b.IsChecked = false);
        var ok = new Button { Content = L.T("dialogs.Add", "Add"), IsDefault = true };
        var cancel = new Button { Content = L.T("dialogs.Cancel", "Cancel"), IsCancel = true };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(14),
            Children = { new TextBlock { Text = L.F("dialogs.{} videos found. Untick the ones you don't want", "{0} videos found. Untick the ones you don't want (they stay out when the page is read again).", videos.Count), TextWrapping = TextWrapping.Wrap }, scroll, Ui.Buttons(all, none, ok, cancel) },
        };
        if (dialog.ShowDialog() != true) return null;
        return videos.Where((_, i) => boxes[i].IsChecked == true).ToList();
    }

    /// <summary>Ask for a line of text. Returns null when cancelled.</summary>
    public static string? AskText(Window owner, string title, string prompt, string initial = "")
    {
        var dialog = NewDialog(owner, title, 420);
        var box = new TextBox { Text = initial, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(4, 2, 4, 2) };
        var ok = new Button { Content = "OK", IsDefault = true };
        var cancel = new Button { Content = L.T("dialogs.Cancel", "Cancel"), IsCancel = true };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Content = new StackPanel { Margin = new Thickness(14), Children = { new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap }, box, Ui.Buttons(ok, cancel) } };
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return dialog.ShowDialog() == true ? box.Text.Trim() : null;
    }

    /// <summary>Ask for an archive's password (hidden while typing). Returns null when cancelled.</summary>
    public static string? AskPassword(Window owner, string archiveName, bool wrong)
    {
        var dialog = NewDialog(owner, L.T("viewer.passwordTitle", "Password"), 420);
        var box = new PasswordBox { Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(4, 2, 4, 2) };
        var ok = new Button { Content = L.T("common.ok", "OK"), IsDefault = true };
        var cancel = new Button { Content = L.T("common.cancel", "Cancel"), IsCancel = true };
        ok.Click += (_, _) => dialog.DialogResult = true;
        var panel = new StackPanel { Margin = new Thickness(14) };
        if (wrong)
            panel.Children.Add(new TextBlock
            {
                Text = L.T("viewer.passwordWrong", "That password didn't open it. Try again."),
                Foreground = Brushes.IndianRed, Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap,
            });
        panel.Children.Add(new TextBlock { Text = L.F("viewer.passwordPrompt", "\"{0}\" is locked with a password.", archiveName), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(box);
        panel.Children.Add(new TextBlock
        {
            Text = L.T("viewer.passwordNote", "Kept only until Tier Player closes, and tried first on other locked archives."),
            Foreground = (Brush)Application.Current.FindResource("MutedBrush"), FontSize = 11, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(Ui.Buttons(ok, cancel));
        dialog.Content = panel;
        dialog.Loaded += (_, _) => box.Focus();
        return dialog.ShowDialog() == true ? box.Password : null;
    }

    /// <summary>Ask for one or more tags (comma separated). Returns null when cancelled.</summary>
    public static string? AskTag(Window owner, string itemName, List<(string Tag, int Count)> known, IEnumerable<string> existing)
    {
        var dialog = NewDialog(owner, L.T("dialogs.Add tag", "Add tag"), 420);
        var box = new TagBox(() => known, () => existing) { Margin = new Thickness(0, 6, 0, 0) };
        var ok = new Button { Content = L.T("dialogs.Add", "Add"), IsDefault = false };
        var cancel = new Button { Content = L.T("dialogs.Cancel", "Cancel"), IsCancel = true };
        string? result = null;
        ok.Click += (_, _) => { result = box.Text; dialog.DialogResult = true; };
        box.Committed += text => { result = text; dialog.DialogResult = true; };
        box.Cancelled += () => dialog.DialogResult = false;

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(14),
            Children =
            {
                new TextBlock { Text = itemName, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Brushes.Gray },
                new TextBlock { Text = L.T("dialogs.Tag (several: separate with commas)", "Tag (several: separate with commas)"), Margin = new Thickness(0, 8, 0, 0) },
                box,
                Ui.Buttons(ok, cancel),
            },
        };
        dialog.Loaded += (_, _) => box.FocusInput();
        return dialog.ShowDialog() == true ? result : null;
    }
}
