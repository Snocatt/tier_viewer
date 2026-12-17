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
    readonly Button _rename = new() { Content = L.T("tagmanager.Rename / merge", "Rename / merge"), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 3, 10, 3) };
    readonly Button _delete = new() { Content = L.T("tagmanager.Delete", "Delete"), Padding = new Thickness(10, 3, 10, 3) };
    readonly ComboBox _category = new() { IsEditable = true, Width = 180, Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _setCategory = new() { Content = L.T("tagmanager.Set category", "Set category"), Padding = new Thickness(10, 3, 10, 3) };
    readonly StackPanel _colors = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel _suggestions = new();
    readonly TextBlock _selLabel = new() { Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
    readonly WrapPanel _keep = new() { Visibility = Visibility.Collapsed };
    readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    readonly Brush _muted = (Brush)Application.Current.FindResource("MutedBrush");

    public TagManagerWindow(Library library)
    {
        _library = library;
        Title = L.T("tagmanager.Tags", "Tags");
        Width = 600;
        Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "TagManager");
        ShowInTaskbar = false;
        Ui.Dress(this);
        _list.Foreground = Foreground;
        _note.Foreground = _muted;

        var top = new StackPanel { Margin = new Thickness(14, 12, 14, 0) };
        top.Children.Add(new TextBlock { Text = L.T("tagmanager.Search tags or categories", "Search tags or categories"), Foreground = _muted, Margin = new Thickness(0, 0, 0, 4) });
        top.Children.Add(_filter);

        var actions = new StackPanel { Margin = new Thickness(14, 8, 14, 0) };
        _selLabel.Foreground = _muted;
        actions.Children.Add(_selLabel);
        actions.Children.Add(_keep);
        actions.Children.Add(Line(_newName, _rename, _delete));
        actions.Children.Add(Line(_category, _setCategory));
        actions.Children.Add(Line(new TextBlock { Text = L.T("tagmanager.Colour", "Colour"), Foreground = _muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }, _colors));
        actions.Children.Add(_note);
        var wizard = new Button { Content = L.T("tagmanager.Clean-up wizard…", "Clean-up wizard…"), Padding = new Thickness(10, 1, 10, 1), ToolTip = L.T("tagmanager.Groups of similar tags to merge in one go", "Groups of similar tags to merge in one go") };
        wizard.Click += (_, _) => { new TagCleanupWindow(_library) { Owner = this }.ShowDialog(); Fill(); };
        var ai = new Button { Content = L.T("tagmanager.Sort with AI…", "Sort with AI…"), Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(0, 0, 6, 0), ToolTip = L.T("tagmanager.Let AI suggest categories for tags without one", "Let AI suggest categories for tags without one") };
        ai.Click += (_, _) => { new TagAiWindow(_library) { Owner = this }.ShowDialog(); Fill(); };
        DockPanel.SetDock(ai, Dock.Right);
        DockPanel.SetDock(wizard, Dock.Right);
        actions.Children.Add(new DockPanel
        {
            Margin = new Thickness(0, 12, 0, 4), LastChildFill = true,
            Children = { wizard, ai, new TextBlock { Text = L.T("tagmanager.Look-alike tags", "Look-alike tags"), Foreground = _muted, VerticalAlignment = VerticalAlignment.Bottom } },
        });
        actions.Children.Add(new ScrollViewer { Content = _suggestions, MaxHeight = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var close = new Button { Content = L.T("tagmanager.Close", "Close"), IsCancel = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 10, 14, 14) };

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
                    Content = new TextBlock { Text = group.Key == "" ? L.T("tagmanager.No category", "No category") : group.Key, FontWeight = FontWeights.SemiBold, Foreground = _muted },
                    IsEnabled = false, Margin = new Thickness(0, 6, 0, 0),
                });
            foreach (var (tag, count) in group)
            {
                var line = new DockPanel();
                int all = global.GetValueOrDefault(TagDb.AsciiLower(tag));
                var n = new TextBlock { Text = (count == 1 ? L.T("tagmanager.1 file", "1 file") : L.F("tagmanager.{} files", "{0} files", count)) + (all != count ? L.F("tagmanager.· {} in all libraries", "  ·  {0} in all libraries", all) : ""), Foreground = _muted };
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
        _selLabel.Text = many ? L.F("tagmanager.{} tags selected: merge them into one name (clic", "{0} tags selected: merge them into one name (click a name to keep it, or type a new one)", tags.Count) : L.T("tagmanager.Selected tag", "Selected tag");
        _rename.Content = many ? L.F("tagmanager.Merge {} tags", "Merge {0} tags", tags.Count) : L.T("tagmanager.Rename / merge", "Rename / merge");
        _delete.Content = many ? L.F("tagmanager.Delete {}", "Delete {0}", tags.Count) : L.T("tagmanager.Delete", "Delete");
        // Several: offer the most used one (in all libraries) as the name to keep.
        var global = many ? _library.GlobalTagCounts() : null;
        _newName.Text = !many ? tag ?? "" : tags.OrderByDescending(t => global!.GetValueOrDefault(TagDb.AsciiLower(t))).First();
        _keep.Children.Clear();
        _keep.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
        if (many)
            foreach (var t in tags)
            {
                var b = new Button { Content = $"#{t} ({global!.GetValueOrDefault(TagDb.AsciiLower(t))})", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 4), ToolTip = L.T("tagmanager.Keep this name", "Keep this name") };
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
            Swatch(null, L.T("tagmanager.No colour", "No colour"));
            foreach (var (name, hex) in TagStyle.Palette) Swatch(hex, name);
        }
        UpdateNote();
    }

    static readonly string Everywhere = L.T("tagmanager.Renames, merges and deletes apply in every libra", "Renames, merges and deletes apply in every library (others when they are next opened); undo with u covers this library.");

    void UpdateNote()
    {
        var tags = SelectedTags;
        var name = _newName.Text.Trim().TrimStart('#');
        if (tags.Count == 0) { _note.Text = L.T("tagmanager.Pick a tag (Ctrl/Shift+click or Shift+arrows for", "Pick a tag (Ctrl/Shift+click or Shift+arrows for several). ") + Everywhere; return; }
        if (tags.Count > 1) { _note.Text = name == "" ? Everywhere : $"#{string.Join(", #", tags)} → #{name}. " + Everywhere; return; }
        var tag = tags[0];
        bool merge = name != "" && !string.Equals(name, tag, StringComparison.OrdinalIgnoreCase)
                     && _library.TagCounts().Any(c => string.Equals(c.Tag, name, StringComparison.OrdinalIgnoreCase));
        _note.Text = merge ? L.F("tagmanager.#{} already exists: #{} will be merged into it.", "#{0} already exists: #{1} will be merged into it. ", name, tag) + Everywhere : Everywhere;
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
        var what = tags.Count == 1 ? "#" + tags[0] : L.F("tagmanager.{} tags", "{0} tags", tags.Count);
        var where = all > n ? L.F("tagmanager.{} files here and {} in other libraries", "{0} files here and {1} in other libraries", n, all - n) : L.F("tagmanager.{} files", "{0} files", n);
        if (all > 0 && MessageBox.Show(this, L.F("tagmanager.Delete {} from {}? (Undo with u covers this libr", "Delete {0} from {1}? (Undo with u covers this library only.)", what, where), Title,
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
                if (!TagClusters.Similar(keep.Tag, drop.Tag) || TagClusters.IsIgnored(keep.Tag, drop.Tag) || !seen.Add(drop.Tag)) continue;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var go = new Button { Content = L.T("tagmanager.Merge", "Merge"), Padding = new Thickness(10, 1, 10, 1) };
                string from = drop.Tag, to = keep.Tag;
                go.Click += (_, _) => Merge(from, to);
                var skip = new Button { Content = L.T("tagmanager.Not the same", "Not the same"), Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(6, 0, 0, 0), ToolTip = L.T("tagmanager.Don't suggest this pair again", "Don't suggest this pair again") };
                skip.Click += (_, _) => { Settings.Current.IgnoredMerges.Add(TagClusters.PairKey(from, to)); Settings.Current.Save(); FillSuggestions(); };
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
                Text = L.T("tagmanager.None found. (Folder names can become tags: Tiers", "None found. (Folder names can become tags: Tiers › Folder names to tags, I.)"), Foreground = _muted, TextWrapping = TextWrapping.Wrap,
            });
    }

}
