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

    static StackPanel Buttons(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        foreach (var b in buttons) { b.MinWidth = 80; b.Margin = new Thickness(6, 0, 0, 0); b.Padding = new Thickness(8, 3, 8, 3); panel.Children.Add(b); }
        return panel;
    }

    /// <summary>A page holds several videos: tick the ones to keep. Returns null when cancelled.</summary>
    public static List<VideoInfo>? PickVideos(Window owner, string page, List<VideoInfo> videos)
    {
        var dialog = NewDialog(owner, "Videos on " + page, 640);
        var boxes = videos.Select(v => new CheckBox
        {
            IsChecked = true, Foreground = dialog.Foreground, Margin = new Thickness(0, 2, 0, 2),
            Content = (v.Title != "" ? v.Title : v.Ref.Url) + (v.LengthText != "" ? "   ·  " + v.LengthText : ""),
            ToolTip = v.Ref.Url,
        }).ToList();
        var list = new StackPanel();
        foreach (var b in boxes) list.Children.Add(b);
        var scroll = new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 0) };
        var all = new Button { Content = "All" };
        var none = new Button { Content = "None" };
        all.Click += (_, _) => boxes.ForEach(b => b.IsChecked = true);
        none.Click += (_, _) => boxes.ForEach(b => b.IsChecked = false);
        var ok = new Button { Content = "Add", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(14),
            Children = { new TextBlock { Text = $"{videos.Count} videos found. Untick the ones you don't want (they stay out when the page is read again).", TextWrapping = TextWrapping.Wrap }, scroll, Buttons(all, none, ok, cancel) },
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
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Content = new StackPanel { Margin = new Thickness(14), Children = { new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap }, box, Buttons(ok, cancel) } };
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return dialog.ShowDialog() == true ? box.Text.Trim() : null;
    }

    /// <summary>Ask for one or more tags (comma separated). Returns null when cancelled.</summary>
    public static string? AskTag(Window owner, string itemName, List<(string Tag, int Count)> known, IEnumerable<string> existing)
    {
        var dialog = NewDialog(owner, "Add tag", 420);
        var box = new TagBox(() => known, () => existing) { Margin = new Thickness(0, 6, 0, 0) };
        var ok = new Button { Content = "Add", IsDefault = false };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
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
                new TextBlock { Text = "Tag (several: separate with commas)", Margin = new Thickness(0, 8, 0, 0) },
                box,
                Buttons(ok, cancel),
            },
        };
        dialog.Loaded += (_, _) => box.FocusInput();
        return dialog.ShowDialog() == true ? result : null;
    }

    /// <summary>Choose where tier folders go and confirm. Returns the plan to run, or null.</summary>
    public static Library.ReorganizePlan? AskReorganize(Window owner, Library library)
    {
        var dialog = NewDialog(owner, "Reorganize by tier", 560);
        string main = library.Root;
        Library.ReorganizePlan plan = library.PlanReorganize(main);

        var useRoot = new RadioButton { Content = "Library folder:  " + library.Root, IsChecked = true, Foreground = Brushes.Gainsboro, Margin = new Thickness(0, 4, 0, 0) };
        var useOther = new RadioButton { Content = "Another folder...", Foreground = Brushes.Gainsboro, Margin = new Thickness(0, 4, 0, 0) };
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = "Move", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };

        void Update()
        {
            plan = library.PlanReorganize(main);
            var stay = $"{plan.Unrated} unrated";
            if (plan.InPlace > 0) stay += $", {plan.InPlace} already in place";
            if (plan.Outside > 0) stay += $", {plan.Outside} outside the library";
            summary.Text = plan.Moves.Count == 0
                ? $"Nothing to move ({stay})."
                : $"Move {plan.Moves.Count} rated items into tier folders under:\n{main}\\\n\n" +
                  $"Tier folders: {string.Join(", ", Config.Tiers.Select(t => t.Folder))}\n" +
                  $"{stay} stay where they are.\n\nYou can undo this with u.";
            ok.IsEnabled = plan.Moves.Count > 0;
        }

        useRoot.Checked += (_, _) => { main = library.Root; Update(); };
        useOther.Click += (_, _) =>
        {
            var pick = new OpenFolderDialog { Title = "Main folder for the tier folders", InitialDirectory = library.Root };
            if (pick.ShowDialog(dialog) == true)
            {
                main = pick.FolderName;
                useOther.Content = "Another folder:  " + main;
            }
            else useRoot.IsChecked = true;
            Update();
        };
        ok.Click += (_, _) => dialog.DialogResult = true;

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(14),
            Children =
            {
                new TextBlock { Text = "Where should the tier folders go?", FontWeight = FontWeights.SemiBold },
                useRoot,
                useOther,
                summary,
                Buttons(ok, cancel),
            },
        };
        Update();
        return dialog.ShowDialog() == true ? plan : null;
    }
}
