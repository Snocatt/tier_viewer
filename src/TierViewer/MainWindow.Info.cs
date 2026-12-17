using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>The info area under the video: per-file numbers, tag chips with counts, inline tag input.</summary>
public partial class MainWindow
{
    TagBox? _tagBox;

    bool _tagsExpanded;
    MediaItem? _tagsItem;
    const int TagLines = 3;

    /// <summary>Tag chips: most used first, in the tag's colour; past 3 lines the rest fold into "+N".</summary>
    void UpdateTagChips()
    {
        // Keep the input box and the "+ Tag" button; rebuild the chips in front of them.
        while (TagWrap.Children.Count > 0 && TagWrap.Children[0] != TagInputHost) TagWrap.Children.RemoveAt(0);
        if (_current is not { } item || _library == null) return;
        if (item != _tagsItem) { _tagsItem = item; _tagsExpanded = false; }

        var chips = item.Tags.Select(t => (Tag: t, Count: _library.TagCount(t)))
            .OrderByDescending(c => c.Count).ThenBy(c => c.Tag, StringComparer.OrdinalIgnoreCase).ToList();
        int at = 0;
        foreach (var (tag, count) in chips) TagWrap.Children.Insert(at++, item.IsInherited(tag) ? InheritedChip(item, tag, count) : Chip(tag, count));
        if (_tagsExpanded || chips.Count < 4) return;

        // After layout: fold chips until everything (with "+N" and "+ Tag") fits in 3 lines.
        Dispatcher.BeginInvoke(() =>
        {
            if (TagWrap.Children.Count == 0 || TagWrap.Children[0] is not FrameworkElement first) return;
            double lineHeight = first.ActualHeight + first.Margin.Top + first.Margin.Bottom;
            if (lineHeight <= 0) return;
            double limit = lineHeight * TagLines - 1;
            bool TooTall() => AddTagButton.IsVisible && AddTagButton.TranslatePoint(new Point(0, 0), TagWrap).Y >= limit;
            if (!TooTall()) return;
            var chipsNow = TagWrap.Children.OfType<Border>().Where(b => b.Tag is string).ToList();
            var more = new Button
            {
                Style = (Style)FindResource("FlatButton"), Margin = new Thickness(0, 0, 8, 4),
                Padding = new Thickness(8, 3, 8, 3), ToolTip = L.T("main.info.Show all tags", "Show all tags"),
            };
            more.Click += (_, _) => { _tagsExpanded = true; UpdateTagChips(); };
            TagWrap.Children.Insert(TagWrap.Children.IndexOf(TagInputHost), more);
            int hidden = 0;
            for (int i = chipsNow.Count - 1; i >= 0; i--)
            {
                chipsNow[i].Visibility = Visibility.Collapsed;
                more.Content = $"+{++hidden}";
                TagWrap.UpdateLayout();
                if (!TooTall()) break;
            }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    Border Chip(string tag, int count)
    {
        var color = TagStyle.ColorOf(tag);
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        if (color != null)
            panel.Children.Add(new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = color, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = tag, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(new TextBlock
        {
            Text = count.ToString(), Foreground = (Brush)FindResource("MutedBrush"), FontSize = 11, Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, ToolTip = L.T("main.info.Files with this tag", "Files with this tag"),
        });
        var remove = new Button { Style = (Style)FindResource("FlatButton"), Content = "✕", Tag = tag, Margin = new Thickness(6, 0, 0, 0), ToolTip = L.T("main.info.Remove this tag", "Remove this tag") };
        remove.Click += RemoveTag_Click;
        panel.Children.Add(remove);
        var category = TagStyle.CategoryOf(tag);
        return new Border
        {
            Child = panel, Tag = tag, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 8, 4), Padding = new Thickness(10, 3, 4, 3),
            Background = (Brush)FindResource("CardBrush"), BorderThickness = new Thickness(1),
            BorderBrush = color ?? (Brush)FindResource("BorderBrush"),
            ToolTip = category != null ? $"{category}: {tag}" : null,
        };
    }

    /// <summary>A tag a comic volume takes from its series: dashed, no remove button (it is removed on the series).</summary>
    Border InheritedChip(MediaItem item, string tag, int count)
    {
        var chip = Chip(tag, count);
        var panel = (StackPanel)chip.Child;
        chip.Child = null; // the panel moves into the grid below
        panel.Children.RemoveAt(panel.Children.Count - 1);
        panel.Margin = new Thickness(0, 0, 6, 0);
        var from = item.Series?.Chain.FirstOrDefault(n => _library!.OwnSeriesTags(n).Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)));
        chip.Child = new Grid
        {
            Children =
            {
                new System.Windows.Shapes.Rectangle
                {
                    Stroke = chip.BorderBrush, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 2 }, RadiusX = 4, RadiusY = 4,
                    Margin = new Thickness(-10, -3, -4, -3),
                },
                panel,
            },
        };
        chip.BorderThickness = new Thickness(0);
        chip.Background = Brushes.Transparent;
        chip.ToolTip = L.F("series.chipTip", "From the series {0}. Change it on the series line in the list.", from?.Path ?? "");
        return chip;
    }

    /// <summary>Only the core numbers (plays, favourite moments, win rate); the rest shows on hover.</summary>
    void UpdateFileStats()
    {
        FileStats.Children.Clear();
        if (_current is not { } item) { FileStats.Visibility = Visibility.Collapsed; return; }
        var u = CentralDb.Current.UsageOf(item);
        int moments = CentralDb.Current.MomentsOf(item).Count;
        var muted = (Brush)FindResource("MutedBrush");

        void Add(string icon, string text, Brush? iconBrush = null)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0) };
            panel.Children.Add(new TextBlock { Text = icon, Foreground = iconBrush ?? muted, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(new TextBlock { Text = text, Foreground = muted, VerticalAlignment = VerticalAlignment.Center });
            FileStats.Children.Add(panel);
        }

        int plays = u?.Plays ?? 0;
        int w = u?.Wins ?? 0, l = u?.Losses ?? 0;
        Add("▶", plays.ToString());
        Add("♥", moments.ToString(), moments > 0 ? new SolidColorBrush(Color.FromRgb(0xFF, 0x5F, 0xA8)) : null);
        if (w + l > 0) Add("⚔", $"{100.0 * w / (w + l):0}%");

        // Everything else on hover.
        var lines = new List<string>
        {
            L.F("main.info.Played {} times", "Played {0} times", plays) + (u?.Seconds is > 0 and var s ? L.F("main.info., {} watched", ", {0} watched", WatchedText(s)) : ""),
            L.F("main.info.Favourite moments: {}", "Favourite moments: {0}", moments),
            w + l > 0 ? L.F("main.info.Tournaments: {} wins, {} losses ({}%), Elo {}", "Tournaments: {0} wins, {1} losses ({2:0}%), Elo {3:0}", w, l, 100.0 * w / (w + l), u!.Rating) : L.T("main.info.Tournaments: none yet", "Tournaments: none yet"),
            u is { Opens: > 0 } o ? L.F("main.info.Opened {} times: skipped {}, watched to the end", "Opened {0} times: skipped {1}, watched to the end {2:0}%", o.Opens, o.Skips, o.FinishRate) : L.T("main.info.Not opened yet", "Not opened yet"),
            u?.LastPlayed is { } last ? L.F("main.info.Last played {} ({})", "Last played {0} ({1:g})", Ago(last), last) : L.T("main.info.Never played before", "Never played before"),
        };
        if (MediaText.Text != "") lines.Add(MediaText.Text);
        FileStats.ToolTip = string.Join("\n", lines);
        FileStats.Background = Brushes.Transparent; // so the whole line shows the tooltip
        FileStats.Visibility = Visibility.Visible;
    }

    static string WatchedText(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}m" : $"{t.Seconds}s";
    }

    static string Ago(DateTime when)
    {
        var d = DateTime.Now - when;
        if (d.TotalMinutes < 1) return L.T("main.info.just now", "just now");
        if (d.TotalHours < 1) return L.F("main.info.{} min ago", "{0} min ago", (int)d.TotalMinutes);
        if (d.TotalDays < 1) return L.F("main.info.{} h ago", "{0} h ago", (int)d.TotalHours);
        if (d.TotalDays < 2) return "yesterday";
        if (d.TotalDays < 60) return L.F("main.info.{} days ago", "{0} days ago", (int)d.TotalDays);
        return when.ToString("d");
    }

    /// <summary>t or "+ Tag": type a tag right in the info area, with a dropdown of existing tags.</summary>
    void PromptTag(MediaItem item)
    {
        if (_library == null) return;
        if (!InfoPanel.IsVisible || item != _current)
        {
            // Info area hidden (e.g. fullscreen without the controller), or a file other than the
            // one playing (from the list menu): use the dialog.
            var text = Dialogs.AskTag(this, item.Name, _library.TagCounts(), item.Tags);
            if (!string.IsNullOrWhiteSpace(text)) _library.AddTags(item, text);
            return;
        }
        if (_tagBox == null)
        {
            _tagBox = new TagBox(() => _library?.TagCounts() ?? new(), () => _current?.Tags ?? Array.Empty<string>());
            _tagBox.Committed += text =>
            {
                if (_current != null) _library?.AddTags(_current, text);
                CloseTagInput();
            };
            _tagBox.Cancelled += CloseTagInput;
            _tagBox.LostKeyboardFocus += (_, e) =>
            {
                if (e.NewFocus is DependencyObject d && IsDescendant(_tagBox, d)) return;
                if (e.NewFocus is FrameworkElement { Parent: null }) return; // the dropdown's own window
                Dispatcher.BeginInvoke(() => { if (!_tagBox.IsKeyboardFocusWithin) CloseTagInput(); },
                    System.Windows.Threading.DispatcherPriority.Input);
            };
            TagInputHost.Content = _tagBox;
        }
        _tagBox.Text = "";
        TagInputHost.Visibility = Visibility.Visible;
        AddTagButton.Visibility = Visibility.Collapsed;
        Dispatcher.BeginInvoke(_tagBox.FocusInput, System.Windows.Threading.DispatcherPriority.Input);
    }

    void CloseTagInput()
    {
        TagInputHost.Visibility = Visibility.Collapsed;
        AddTagButton.Visibility = _current == null ? Visibility.Collapsed : Visibility.Visible;
        if (TagInputHost.IsKeyboardFocusWithin) VideoHost.Focus();
    }

    static bool IsDescendant(DependencyObject root, DependencyObject d)
    {
        for (var p = d; p != null; p = VisualTreeHelper.GetParent(p) ?? LogicalTreeHelper.GetParent(p))
            if (p == root) return true;
        return false;
    }

    /// <summary>e or "Tag search": look the playing file up online and add the ticked tags with their categories.</summary>
    void OpenTagSearch()
    {
        if (_library == null || _current is not { } item) { Osd(L.T("main.info.Play a file first", "Play a file first")); return; }
        if (item.IsVolume) { ComicTagSearch(item); return; }
        int.TryParse(_mpv?.GetString("width"), out var w);
        int.TryParse(_mpv?.GetString("height"), out var h);
        LookUpTags(item, w, h, null);
    }

    /// <summary>Filter action: tag search for each file in turn (exact matches add themselves; Esc skips, Stop ends).</summary>
    void LookUpTagsBatch(List<MediaItem> items)
    {
        int added = 0, done = 0;
        foreach (var item in items)
        {
            done++;
            var win = LookUpTags(item, 0, 0, $"{done} / {items.Count}");
            if (win?.DialogResult == true) added++;
            if (win?.StopBatch == true) break;
        }
        Osd(L.F("main.info.Tag search: tags added to {} of {} files", "Tag search: tags added to {0} of {1} files", added, done));
    }

    /// <summary>Opens the tag search for one file and adds what was picked; returns the closed window (null if none opened).</summary>
    TagSearchWindow? LookUpTags(MediaItem item, int w, int h, string? batch)
    {
        if (_library == null) return null;
        // Context for Rule34: the folder the file sits in (unless it is the library root, a tier or hold folder)
        // and tags already filed as Artist; the video size ranks same-size posts first.
        var hints = item.Tags.Where(t => string.Equals(TagStyle.CategoryOf(t), "Artist", StringComparison.OrdinalIgnoreCase)).ToList();
        var folder = item.IsOnline ? null : System.IO.Path.GetDirectoryName(item.FullPath);
        var folderName = System.IO.Path.GetFileName(folder) ?? "";
        if (folder != null && !string.Equals(folder.TrimEnd('\\'), _library.Root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            && !Config.Tiers.Any(t => string.Equals(t.Folder, folderName, StringComparison.OrdinalIgnoreCase))
            && !string.Equals(folderName, Settings.Current.HoldFolder, StringComparison.OrdinalIgnoreCase))
            hints.Add(folderName);
        var win = new TagSearchWindow(item, item.Tags, hints, w, h, batch, item.IsVolume && hints.Count > 0 && hints[^1] == folderName ? folderName : null) { Owner = this };
        if (win.ShowDialog() != true || win.Chosen.Count == 0) return win;
        // Categories only for tags that don't have one yet (the user's own choice wins).
        foreach (var t in win.Chosen)
            if (TagStyle.CategoryOf(t.Name) == null) Settings.Current.TagCategories[TagDb.AsciiLower(t.Name)] = t.Category;
        Settings.Current.Save();
        _library.AddTags(item, string.Join(",", win.Chosen.Select(t => t.Name)));
        UpdateInfo();
        return win;
    }

    void ShowTagManager()
    {
        if (_library == null) { Osd(L.T("main.info.Open a folder first", "Open a folder first")); return; }
        new TagManagerWindow(_library) { Owner = this }.ShowDialog();
        UpdateInfo();
        Playlist.Rebuild();
    }

    void ShowTagCleanup()
    {
        if (_library == null) { Osd(L.T("main.info.Open a folder first", "Open a folder first")); return; }
        new TagCleanupWindow(_library) { Owner = this }.ShowDialog();
        UpdateInfo();
        Playlist.Rebuild();
    }

    void ShowTagAi()
    {
        if (_library == null) { Osd(L.T("main.info.Open a folder first", "Open a folder first")); return; }
        new TagAiWindow(_library) { Owner = this }.ShowDialog();
        UpdateInfo();
        Playlist.Rebuild();
    }

    void ShowTagSuggest(TagSuggestWindow.Mode mode)
    {
        if (_library == null) { Osd(L.T("main.info.Open a folder first", "Open a folder first")); return; }
        new TagSuggestWindow(_library, mode) { Owner = this }.ShowDialog();
        UpdateInfo();
        Playlist.Rebuild();
    }
}
