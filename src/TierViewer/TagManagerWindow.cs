using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// All tags with how many files carry them, grouped by category: rename (or merge into another tag), delete,
/// colour and category, plus suggestions for tags that look like the same thing.
/// </summary>
public sealed class TagManagerWindow : Window
{
    readonly Library _library;
    readonly ListBox _list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly TextBox _filter = new() { Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBox _newName = new() { Width = 180, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _rename = new() { Content = "Rename / merge", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 3, 10, 3) };
    readonly Button _delete = new() { Content = "Delete", Padding = new Thickness(10, 3, 10, 3) };
    readonly ComboBox _category = new() { IsEditable = true, Width = 180, Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _setCategory = new() { Content = "Set category", Padding = new Thickness(10, 3, 10, 3) };
    readonly StackPanel _colors = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel _suggestions = new();
    readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    readonly Brush _muted = (Brush)Application.Current.FindResource("MutedBrush");

    public TagManagerWindow(Library library)
    {
        _library = library;
        Title = "Tags";
        Width = 600;
        Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("PanelBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        _list.Foreground = Foreground;
        _note.Foreground = _muted;

        var top = new StackPanel { Margin = new Thickness(14, 12, 14, 0) };
        top.Children.Add(new TextBlock { Text = "Search tags or categories", Foreground = _muted, Margin = new Thickness(0, 0, 0, 4) });
        top.Children.Add(_filter);

        var actions = new StackPanel { Margin = new Thickness(14, 8, 14, 0) };
        actions.Children.Add(new TextBlock { Text = "Selected tag", Foreground = _muted, Margin = new Thickness(0, 0, 0, 4) });
        actions.Children.Add(Line(_newName, _rename, _delete));
        actions.Children.Add(Line(_category, _setCategory));
        actions.Children.Add(Line(new TextBlock { Text = "Colour", Foreground = _muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }, _colors));
        actions.Children.Add(_note);
        actions.Children.Add(new TextBlock { Text = "Look-alike tags", Foreground = _muted, Margin = new Thickness(0, 12, 0, 4) });
        actions.Children.Add(new ScrollViewer { Content = _suggestions, MaxHeight = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 10, 14, 14) };

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(close);
        root.Children.Add(actions);
        root.Children.Add(new Border { Child = _list, Margin = new Thickness(14, 0, 14, 0) });
        Content = root;

        _filter.TextChanged += (_, _) => Fill();
        _list.SelectionChanged += (_, _) => Selected();
        _newName.TextChanged += (_, _) => UpdateNote();
        _rename.Click += (_, _) => Rename();
        _delete.Click += (_, _) => Delete();
        _setCategory.Click += (_, _) => SetCategory();
        _newName.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Rename(); e.Handled = true; } };
        _category.KeyDown += (_, e) => { if (e.Key == Key.Enter) { SetCategory(); e.Handled = true; } };
        Loaded += (_, _) => _filter.Focus();
        Fill();
    }

    static StackPanel Line(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    string? SelectedTag => (_list.SelectedItem as ListBoxItem)?.Tag as string;

    void Fill()
    {
        var keep = SelectedTag;
        _list.Items.Clear();
        var text = _filter.Text.Trim().TrimStart('#');
        var global = _library.GlobalTagCounts();
        var groups = _library.TagCounts()
            .Where(c => c.Tag.Contains(text, StringComparison.OrdinalIgnoreCase) || (TagStyle.CategoryOf(c.Tag)?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false))
            .GroupBy(c => TagStyle.CategoryOf(c.Tag) ?? "")
            .OrderBy(g => g.Key == "" ? 1 : 0).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var group in groups)
        {
            if (groups.Count > 1 || group.Key != "")
                _list.Items.Add(new ListBoxItem
                {
                    Content = new TextBlock { Text = group.Key == "" ? "No category" : group.Key, FontWeight = FontWeights.SemiBold, Foreground = _muted },
                    IsEnabled = false, Margin = new Thickness(0, 6, 0, 0),
                });
            foreach (var (tag, count) in group)
            {
                var line = new DockPanel();
                int all = global.GetValueOrDefault(TagDb.AsciiLower(tag));
                var n = new TextBlock { Text = (count == 1 ? "1 file" : $"{count} files") + (all != count ? $"  ·  {all} in all libraries" : ""), Foreground = _muted };
                DockPanel.SetDock(n, Dock.Right);
                line.Children.Add(n);
                if (TagStyle.ColorOf(tag) is { } color)
                {
                    var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = color, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(dot, Dock.Left);
                    line.Children.Add(dot);
                }
                line.Children.Add(new TextBlock { Text = "#" + tag });
                var item = new ListBoxItem { Content = line, Tag = tag, Padding = new Thickness(12, 3, 6, 3), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                _list.Items.Add(item);
                if (tag == keep) _list.SelectedItem = item;
            }
        }
        _category.ItemsSource = TagStyle.Categories();
        FillSuggestions();
        Selected();
    }

    void Selected()
    {
        var tag = SelectedTag;
        bool any = tag != null;
        _newName.IsEnabled = _rename.IsEnabled = _delete.IsEnabled = _category.IsEnabled = _setCategory.IsEnabled = any;
        _newName.Text = tag ?? "";
        _category.Text = tag != null ? TagStyle.CategoryOf(tag) ?? "" : "";
        _colors.Children.Clear();
        if (tag != null)
        {
            var current = Settings.Current.TagColors.GetValueOrDefault(TagDb.AsciiLower(tag));
            void Swatch(string? hex, string name)
            {
                bool on = hex == current;
                var b = new Border
                {
                    Width = 22, Height = 22, Margin = new Thickness(0, 0, 5, 0), ToolTip = name, CornerRadius = new CornerRadius(3),
                    Background = hex != null ? (Brush)new BrushConverter().ConvertFromString(hex)! : Brushes.Transparent,
                    BorderThickness = new Thickness(on ? 2 : 1), Cursor = Cursors.Hand,
                    BorderBrush = on ? Brushes.White : (Brush)Application.Current.FindResource("BorderBrush"),
                    Child = hex == null ? new TextBlock { Text = "∅", Foreground = _muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null,
                };
                b.MouseLeftButtonUp += (_, _) => { TagStyle.SetColor(tag, hex); Fill(); };
                _colors.Children.Add(b);
            }
            Swatch(null, "No colour");
            foreach (var (name, hex) in TagStyle.Palette) Swatch(hex, name);
        }
        UpdateNote();
    }

    void UpdateNote()
    {
        var tag = SelectedTag;
        var name = _newName.Text.Trim().TrimStart('#');
        if (tag == null) { _note.Text = "Pick a tag. Renames and deletes apply in every library (others when they are next opened); undo with u covers this library."; return; }
        bool merge = name != "" && !string.Equals(name, tag, StringComparison.OrdinalIgnoreCase)
                     && _library.TagCounts().Any(c => string.Equals(c.Tag, name, StringComparison.OrdinalIgnoreCase));
        _note.Text = merge ? $"#{name} already exists: #{tag} will be merged into it." : "Renames and deletes apply in every library (others when they are next opened); undo with u covers this library.";
    }

    void Rename()
    {
        var tag = SelectedTag;
        var name = _newName.Text.Trim().TrimStart('#');
        if (tag == null || name == "" || name == tag) return;
        Merge(tag, name);
    }

    void Merge(string from, string to)
    {
        _library.ReplaceTag(from, to);
        TagStyle.Rename(from, to);
        _filter.Text = "";
        Fill();
    }

    void Delete()
    {
        var tag = SelectedTag;
        if (tag == null) return;
        int n = _library.TagCount(tag);
        int all = _library.GlobalTagCounts().GetValueOrDefault(TagDb.AsciiLower(tag));
        var where = all > n ? $"{n} files here and {all - n} in other libraries" : $"{n} files";
        if (all > 0 && MessageBox.Show(this, $"Delete #{tag} from {where}? (Undo with u covers this library only.)", Title,
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _library.ReplaceTag(tag, null);
        Fill();
    }

    void SetCategory()
    {
        if (SelectedTag is not { } tag) return;
        TagStyle.SetCategory(tag, _category.Text);
        Fill();
    }

    // ---------------- suggestions ----------------

    /// <summary>Tags that look like the same thing (case, _ - spaces, plural, one typo): offer to merge the smaller into the bigger.</summary>
    void FillSuggestions()
    {
        _suggestions.Children.Clear();
        var global = _library.GlobalTagCounts();
        var tags = _library.TagCounts().Select(c => (c.Tag, Count: global.GetValueOrDefault(TagDb.AsciiLower(c.Tag)))).Where(c => c.Count > 0).ToList();
        var seen = new HashSet<string>();
        foreach (var keep in tags)
            foreach (var drop in tags)
            {
                if (keep.Tag == drop.Tag || keep.Count < drop.Count || (keep.Count == drop.Count && string.CompareOrdinal(keep.Tag, drop.Tag) > 0)) continue;
                if (!Similar(keep.Tag, drop.Tag) || !seen.Add(drop.Tag)) continue;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var go = new Button { Content = "Merge", Padding = new Thickness(10, 1, 10, 1) };
                string from = drop.Tag, to = keep.Tag;
                go.Click += (_, _) => Merge(from, to);
                DockPanel.SetDock(go, Dock.Right);
                row.Children.Add(go);
                row.Children.Add(new TextBlock { Text = $"#{drop.Tag} ({drop.Count})  →  #{keep.Tag} ({keep.Count})", VerticalAlignment = VerticalAlignment.Center });
                _suggestions.Children.Add(row);
            }
        if (_suggestions.Children.Count == 0)
            _suggestions.Children.Add(new TextBlock
            {
                Text = "None found. (Folder names can become tags: Tiers › Folder names to tags, I.)", Foreground = _muted, TextWrapping = TextWrapping.Wrap,
            });
    }

    static string Norm(string t)
    {
        var s = new string(TagDb.AsciiLower(t).Where(char.IsLetterOrDigit).ToArray());
        return s.Length > 3 && s.EndsWith('s') ? s[..^1] : s;
    }

    static bool Similar(string a, string b)
    {
        string x = Norm(a), y = Norm(b);
        if (x == y) return true;
        if (x.Any(char.IsDigit) || y.Any(char.IsDigit)) return false; // "part1" / "part2" are different on purpose
        return x.Length >= 5 && y.Length >= 5 && Math.Abs(x.Length - y.Length) <= 1 && Distance(x, y) == 1;
    }

    static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}
