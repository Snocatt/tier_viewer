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

    /// <summary>Show the plan for moving tiers out of folder names. True = run it.</summary>
    public static bool AskTierMigration(Window owner, Library library, Library.TierMigrationPlan plan)
    {
        var dialog = NewDialog(owner, "Move tiers into the database", 640);
        string L(int? s) => s is { } v && Config.ByStars(v) is { } t ? t.Label : "unrated";
        var lines = plan.Writes
            .OrderBy(w => w.Saved == null ? 1 : 0).ThenBy(w => w.Item.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(w => w.Saved == null
                ? $"{L(w.Stars)}   {library.RelativeFolder(w.Item)}\\{w.Item.Name}"
                : $"{L(w.Stars)}   (database had {L(w.Saved)})   {library.RelativeFolder(w.Item)}\\{w.Item.Name}");
        var list = new TextBox
        {
            Text = string.Join("\n", lines), IsReadOnly = true, Height = 260, FontFamily = new FontFamily("Consolas"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 8, 0, 0),
        };
        var text = $"Tiers will live only in the database from now on. Folder names such as 1_S or 2_A will no longer give a file its tier, " +
                   $"and rating will never move files.\n\n" +
                   $"Nothing changes on screen: every file keeps the tier it shows now.\n" +
                   $"  •  {plan.Missing} files get their tier from their folder written into the database\n" +
                   (plan.Conflicts > 0 ? $"  •  {plan.Conflicts} files had a different tier in the database; the folder's tier (the one shown) wins\n" : "") +
                   $"  •  {plan.Agree} files already match their folder" +
                   (plan.FolderIgnored > 0 ? $", {plan.FolderIgnored} keep the database tier over their folder (as shown now)" : "") + "\n\n" +
                   "No file is moved or renamed. Both databases (library.json and this library's .tags.json) are backed up first.";
        var ok = new Button { Content = "Move tiers", IsDefault = true };
        var later = new Button { Content = "Not now", IsCancel = true };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(14),
            Children =
            {
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = "Files that get a tier written:", Margin = new Thickness(0, 10, 0, 0), FontWeight = FontWeights.SemiBold },
                list,
                new TextBlock { Text = "Not now: this library keeps reading tiers from folders, and rating is off until the tiers are moved (Tiers menu).",
                                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 8, 0, 0) },
                Buttons(ok, later),
            },
        };
        return dialog.ShowDialog() == true;
    }
}
