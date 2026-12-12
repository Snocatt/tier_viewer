using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// All tags with how many files carry them, grouped by category: rename (or merge into another tag), merge
/// several selected tags into one, delete,
/// colour and category, plus suggestions for tags that look like the same thing.
/// </summary>
public sealed class TagManagerWindow : Window
{
    readonly Library _library;
    readonly ListBox _list = new() { SelectionMode = SelectionMode.Extended, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly TextBox _filter = new() { Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBox _newName = new() { Width = 180, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _rename = new() { Content = "Rename / merge", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 3, 10, 3) };
    readonly Button _delete = new() { Content = "Delete", Padding = new Thickness(10, 3, 10, 3) };
    readonly ComboBox _category = new() { IsEditable = true, Width = 180, Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _setCategory = new() { Content = "Set category", Padding = new Thickness(10, 3, 10, 3) };
    readonly StackPanel _colors = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel _suggestions = new();
    readonly TextBlock _selLabel = new() { Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
    readonly WrapPanel _keep = new() { Visibility = Visibility.Collapsed };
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
        _selLabel.Foreground = _muted;
        actions.Children.Add(_selLabel);
        actions.Children.Add(_keep);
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
        // Del deletes the selection; Enter or F2 goes to the name box (rename, or merge several).
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete) { Delete(); e.Handled = true; }
            else if ((e.Key == Key.Enter || e.Key == Key.F2) && SelectedTags.Count > 0) { _newName.Focus(); _newName.SelectAll(); e.Handled = true; }
        };
        _filter.KeyDown += (_, e) => { if (e.Key == Key.Down && _list.Items.Count > 0) { _list.SelectedIndex = _list.Items.IndexOf(_list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.IsEnabled)); (_list.ItemContainerGenerator.ContainerFromIndex(_list.SelectedIndex) as ListBoxItem)?.Focus(); e.Handled = true; } };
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

    /// <summary>The selected tags, in list order.</summary>
    List<string> SelectedTags => _list.Items.OfType<ListBoxItem>().Where(i => i.IsSelected).Select(i => (string)i.Tag).ToList();

    string? _pendingSelect;

    void Fill()
    {
        var keep = _pendingSelect != null ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) { _pendingSelect } : SelectedTags.ToHashSet();
        _pendingSelect = null;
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
                if (keep.Contains(tag)) item.IsSelected = true;
            }
        }
        _category.ItemsSource = TagStyle.Categories();
        FillSuggestions();
        Selected();
    }

    void Selected()
    {
        var tags = SelectedTags;
        var tag = tags.FirstOrDefault();
        bool any = tag != null, many = tags.Count > 1;
        _newName.IsEnabled = _rename.IsEnabled = _delete.IsEnabled = _category.IsEnabled = _setCategory.IsEnabled = any;
        _selLabel.Text = many ? $"{tags.Count} tags selected: merge them into one name (click a name to keep it, or type a new one)" : "Selected tag";
        _rename.Content = many ? $"Merge {tags.Count} tags" : "Rename / merge";
        _delete.Content = many ? $"Delete {tags.Count}" : "Delete";
        // Several: offer the most used one (in all libraries) as the name to keep.
        var global = many ? _library.GlobalTagCounts() : null;
        _newName.Text = !many ? tag ?? "" : tags.OrderByDescending(t => global!.GetValueOrDefault(TagDb.AsciiLower(t))).First();
        _keep.Children.Clear();
        _keep.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
        if (many)
            foreach (var t in tags)
            {
                var b = new Button { Content = $"#{t} ({global!.GetValueOrDefault(TagDb.AsciiLower(t))})", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 4), ToolTip = "Keep this name" };
                b.Click += (_, _) => { _newName.Text = t; _newName.Focus(); _newName.CaretIndex = t.Length; };
                _keep.Children.Add(b);
            }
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
                b.MouseLeftButtonUp += (_, _) => { foreach (var t in tags) TagStyle.SetColor(t, hex); Fill(); };
                _colors.Children.Add(b);
            }
            Swatch(null, "No colour");
            foreach (var (name, hex) in TagStyle.Palette) Swatch(hex, name);
        }
        UpdateNote();
    }

    const string Everywhere = "Renames, merges and deletes apply in every library (others when they are next opened); undo with u covers this library.";

    void UpdateNote()
    {
        var tags = SelectedTags;
        var name = _newName.Text.Trim().TrimStart('#');
        if (tags.Count == 0) { _note.Text = "Pick a tag (Ctrl/Shift+click or Shift+arrows for several). " + Everywhere; return; }
        if (tags.Count > 1) { _note.Text = name == "" ? Everywhere : $"#{string.Join(", #", tags)} → #{name}. " + Everywhere; return; }
        var tag = tags[0];
        bool merge = name != "" && !string.Equals(name, tag, StringComparison.OrdinalIgnoreCase)
                     && _library.TagCounts().Any(c => string.Equals(c.Tag, name, StringComparison.OrdinalIgnoreCase));
        _note.Text = merge ? $"#{name} already exists: #{tag} will be merged into it. " + Everywhere : Everywhere;
    }

    void Rename()
    {
        var tags = SelectedTags;
        var name = _newName.Text.Trim().TrimStart('#');
        if (tags.Count == 0 || name == "" || (tags.Count == 1 && name == tags[0])) return;
        Merge(tags, name);
    }

    void Merge(string from, string to) => Merge(new List<string> { from }, to);

    void Merge(List<string> from, string to)
    {
        _library.ReplaceTags(from, to);
        // Colour and category: the kept name's own first, then the first selected tag that has one.
        foreach (var f in from.OrderByDescending(f => string.Equals(f, to, StringComparison.OrdinalIgnoreCase)))
            TagStyle.Rename(f, to);
        _filter.Text = "";
        _pendingSelect = to;
        Fill();
    }

    void Delete()
    {
        var tags = SelectedTags;
        if (tags.Count == 0) return;
        var global = _library.GlobalTagCounts();
        int n = tags.Sum(_library.TagCount);
        int all = tags.Sum(t => global.GetValueOrDefault(TagDb.AsciiLower(t)));
        var what = tags.Count == 1 ? "#" + tags[0] : $"{tags.Count} tags";
        var where = all > n ? $"{n} files here and {all - n} in other libraries" : $"{n} files";
        if (all > 0 && MessageBox.Show(this, $"Delete {what} from {where}? (Undo with u covers this library only.)", Title,
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _library.ReplaceTags(tags, null);
        Fill();
    }

    void SetCategory()
    {
        foreach (var tag in SelectedTags) TagStyle.SetCategory(tag, _category.Text);
        Fill();
    }

    // ---------------- suggestions ----------------

    /// <summary>Tags that look like the same thing (case, _ - spaces, plural, one typo): offer to merge the smaller into the bigger.</summary>
    void FillSuggestions()
    {
        _suggestions.Children.Clear();
        var global = _library.GlobalTagCounts();
        var tags = _library.TagCounts().Select(c => (c.Tag, Count: global.GetValueOrDefault(TagDb.AsciiLower(c.Tag)))).ToList();
        var seen = new HashSet<string>();
        foreach (var keep in tags)
            foreach (var drop in tags)
            {
                if (keep.Tag == drop.Tag || keep.Count < drop.Count || (keep.Count == drop.Count && string.CompareOrdinal(keep.Tag, drop.Tag) > 0)) continue;
                if (!Similar(keep.Tag, drop.Tag) || IsIgnored(keep.Tag, drop.Tag) || !seen.Add(drop.Tag)) continue;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var go = new Button { Content = "Merge", Padding = new Thickness(10, 1, 10, 1) };
                string from = drop.Tag, to = keep.Tag;
                go.Click += (_, _) => Merge(from, to);
                var skip = new Button { Content = "Not the same", Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Don't suggest this pair again" };
                skip.Click += (_, _) => { Settings.Current.IgnoredMerges.Add(PairKey(from, to)); Settings.Current.Save(); FillSuggestions(); };
                DockPanel.SetDock(skip, Dock.Right);
                DockPanel.SetDock(go, Dock.Right);
                row.Children.Add(skip);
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

    static string PairKey(string a, string b) =>
        string.CompareOrdinal(TagDb.AsciiLower(a), TagDb.AsciiLower(b)) < 0 ? TagDb.AsciiLower(a) + "|" + TagDb.AsciiLower(b) : TagDb.AsciiLower(b) + "|" + TagDb.AsciiLower(a);

    static bool IsIgnored(string a, string b) => Settings.Current.IgnoredMerges.Contains(PairKey(a, b));

    static readonly string[] NamedCategories = { "artist", "character", "series", "actor", "director", "studio" };

    static bool Named(string tag) => TagStyle.CategoryOf(tag) is { } c && NamedCategories.Contains(c.ToLowerInvariant());

    /// <summary>"samus" and "samus_aran": the shorter one's words start the longer one's (names only: artists, characters…).</summary>
    static bool Contained(string a, string b)
    {
        if (!Named(a) && !Named(b)) return false;
        static string[] Words(string t) => TagDb.AsciiLower(TagCleanup.StripSeries(t)).Split(new[] { '_', ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
        var (s, l) = Words(a).Length <= Words(b).Length ? (Words(a), Words(b)) : (Words(b), Words(a));
        return s.Length > 0 && s.Length < l.Length && string.Concat(s).Length >= 4 && s.SequenceEqual(l.Take(s.Length));
    }

    static bool Similar(string a, string b)
    {
        string x = Norm(a), y = Norm(b);
        if (x == y) return true;
        // "samus aran (metroid)" and "samus_aran"
        if (TagCleanup.Key(TagCleanup.StripSeries(a)) == TagCleanup.Key(TagCleanup.StripSeries(b))) return true;
        if (Contained(a, b)) return true;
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
