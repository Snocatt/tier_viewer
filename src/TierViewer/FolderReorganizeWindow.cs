using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>
/// Reorganize the library's folder tree by a template ("{Artist}/{Series}"): a dry run shows the tree now and
/// after, side by side, with every file's move; files can be left out or given another path. Running it keeps a
/// move log, and "Undo last reorganize" puts everything back.
/// </summary>
public sealed class FolderReorganizeWindow : Window
{
    readonly Library _library;
    readonly string? _holdDir;
    readonly TextBox _template = new() { MinWidth = 300 };
    readonly TextBox _names = new() { MinWidth = 300 };
    readonly CheckBox _merge = new() { Content = "Merge folders that would hold a single file into their parent" };
    readonly CheckBox _clean = new() { Content = "Remove folders left empty", IsChecked = true };
    readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) };
    readonly TreeView _now = new(), _after = new();
    readonly ListView _list = new();
    readonly RadioButton _showChanges = new() { Content = "Changes", IsChecked = true };
    readonly RadioButton _showProblems = new() { Content = "Problems only" };
    readonly RadioButton _showAll = new() { Content = "All files" };
    readonly Button _run = new() { Content = "Move files", IsDefault = false };
    readonly Button _undo = new() { Content = "Undo last reorganize" };
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly Brush _muted = (Brush)Application.Current.FindResource("MutedBrush");
    List<Library.FolderMove> _plan = new();

    static readonly string[] Presets =
    {
        "{Artist}/{Series}", "{Channel}/{year}", "{Studio}/{Genre}", "{Series}", "{year}/{month}", "{ext}",
    };

    public FolderReorganizeWindow(Library library, string? holdDir)
    {
        _library = library;
        _holdDir = holdDir;
        Title = "Reorganize folders";
        Width = 1150;
        Height = 780;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "ReorganizeFolders");
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("PanelBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        foreach (var c in new Control[] { _merge, _clean, _showChanges, _showProblems, _showAll }) c.Foreground = Foreground;

        _template.Text = Settings.Current.ReorganizeTemplate is { Length: > 0 } t ? t : Presets[0];
        _names.Text = Settings.Current.ReorganizeNames ?? "";
        _template.TextChanged += (_, _) => Later();
        _names.TextChanged += (_, _) => Later();
        _merge.Click += (_, _) => Replan();
        _showChanges.Checked += (_, _) => ShowList();
        _showProblems.Checked += (_, _) => ShowList();
        _showAll.Checked += (_, _) => ShowList();
        _debounce.Tick += (_, _) => { _debounce.Stop(); Replan(); };
        _run.Click += (_, _) => Run();
        _undo.Click += (_, _) => Undo();

        var root = new Grid { Margin = new Thickness(12) };
        foreach (var h in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(1.3, GridUnitType.Star), GridLength.Auto })
            root.RowDefinitions.Add(new RowDefinition { Height = h });

        Add(root, 0, Row("Folders:", _template, PresetButton(), new TextBlock
        {
            Text = "  words: " + string.Join(" ", Words().Select(w => "{" + w + "}")), Foreground = _muted,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        }));
        Add(root, 1, Row("File names:", _names, new TextBlock
        {
            Text = "  empty keeps names · e.g. [{Code}] {title} ({year}) · missing words drop out", Foreground = _muted, VerticalAlignment = VerticalAlignment.Center,
        }));
        Add(root, 2, new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { _merge, Gap(18), _clean } });
        Add(root, 3, _summary);

        var trees = new Grid();
        trees.ColumnDefinitions.Add(new ColumnDefinition());
        trees.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        trees.ColumnDefinitions.Add(new ColumnDefinition());
        trees.Children.Add(Titled("Now", _now));
        var right = Titled("After", _after);
        Grid.SetColumn(right, 2);
        trees.Children.Add(right);
        Add(root, 4, trees);

        Add(root, 5, new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 4),
            Children = { new TextBlock { Text = "Files:  ", VerticalAlignment = VerticalAlignment.Center }, _showChanges, Gap(10), _showProblems, Gap(10), _showAll,
                new TextBlock { Text = "     tick = moved · double-click or F2 = other path · Space = leave out / put back", Foreground = _muted, VerticalAlignment = VerticalAlignment.Center } },
        });
        BuildList();
        Add(root, 6, _list);

        var close = new Button { Content = "Close", IsCancel = true };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var b in new[] { _undo, _run, close }) { b.MinWidth = 90; b.Margin = new Thickness(8, 0, 0, 0); b.Padding = new Thickness(10, 3, 10, 3); buttons.Children.Add(b); }
        Add(root, 7, buttons);
        Content = root;

        Loaded += (_, _) => { Replan(); _template.Focus(); _template.SelectAll(); };
        Closed += (_, _) =>
        {
            Settings.Current.ReorganizeTemplate = _template.Text.Trim();
            Settings.Current.ReorganizeNames = _names.Text.Trim();
            Settings.Current.Save();
        };
    }

    static IEnumerable<string> Words() =>
        Settings.Current.TagCategories.Values.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
            .Concat(Library.FactWords);

    Button PresetButton()
    {
        var b = new Button { Content = "Presets ▾", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        b.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = b };
            foreach (var p in Presets)
            {
                var mi = new MenuItem { Header = p.Replace("_", "__") };
                mi.Click += (_, _) => _template.Text = p;
                menu.Items.Add(mi);
            }
            menu.Items.Add(new Separator());
            foreach (var w in Words())
            {
                var mi = new MenuItem { Header = "Add {" + w.Replace("_", "__") + "}" };
                mi.Click += (_, _) =>
                {
                    var t = _template.Text.TrimEnd('/', ' ');
                    _template.Text = (t == "" ? "" : t + "/") + "{" + w + "}";
                };
                menu.Items.Add(mi);
            }
            menu.IsOpen = true;
        };
        return b;
    }

    static FrameworkElement Gap(double w) => new Border { Width = w };

    static void Add(Grid g, int row, UIElement e) { Grid.SetRow(e, row); g.Children.Add(e); }

    static StackPanel Row(string label, params UIElement[] parts)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        p.Children.Add(new TextBlock { Text = label, Width = 80, VerticalAlignment = VerticalAlignment.Center });
        foreach (var x in parts) p.Children.Add(x);
        return p;
    }

    FrameworkElement Titled(string title, TreeView tree)
    {
        tree.Background = (Brush)Application.Current.FindResource("CardBrush");
        tree.Foreground = Foreground;
        tree.BorderBrush = (Brush)Application.Current.FindResource("BorderBrush");
        var d = new DockPanel();
        var head = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 3) };
        DockPanel.SetDock(head, Dock.Top);
        d.Children.Add(head);
        d.Children.Add(tree);
        return d;
    }

    void BuildList()
    {
        _list.Background = (Brush)Application.Current.FindResource("CardBrush");
        _list.Foreground = Foreground;
        _list.BorderBrush = (Brush)Application.Current.FindResource("BorderBrush");
        VirtualizingPanel.SetIsVirtualizing(_list, true);
        var view = new GridView();
        var check = new FrameworkElementFactory(typeof(CheckBox));
        check.SetBinding(ToggleButton_IsChecked, new Binding(nameof(Library.FolderMove.Include)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        check.AddHandler(System.Windows.Controls.Primitives.ToggleButton.ClickEvent, new RoutedEventHandler((_, _) => Revalidate()));
        view.Columns.Add(new GridViewColumn { Header = "", Width = 34, CellTemplate = new DataTemplate { VisualTree = check } });
        view.Columns.Add(new GridViewColumn { Header = "Now", Width = 440, DisplayMemberBinding = new Binding(nameof(Library.FolderMove.From)) });
        view.Columns.Add(new GridViewColumn { Header = "After", Width = 440, DisplayMemberBinding = new Binding(nameof(Library.FolderMove.To)) });
        view.Columns.Add(new GridViewColumn { Header = "Note", Width = 200, DisplayMemberBinding = new Binding(nameof(Library.FolderMove.Note)) });
        _list.View = view;
        _list.MouseDoubleClick += (_, _) => EditSelected();
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.F2) { EditSelected(); e.Handled = true; }
            else if (e.Key == Key.Space)
            {
                foreach (Library.FolderMove m in _list.SelectedItems) m.Include = !m.Include;
                Revalidate();
                e.Handled = true;
            }
        };
    }

    static readonly DependencyProperty ToggleButton_IsChecked = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty;

    void Later() { _debounce.Stop(); _debounce.Start(); }

    void Replan()
    {
        // Edits and left-out files survive a new template only while the file stays in the plan.
        var kept = _plan.Where(p => p.Edited || !p.Include).ToDictionary(p => p.Item, p => p);
        _plan = _library.PlanFolders(new Library.FolderOptions(_template.Text, _names.Text, _merge.IsChecked == true), _holdDir);
        foreach (var m in _plan)
            if (kept.TryGetValue(m.Item, out var old)) { m.Include = old.Include; if (old.Edited) { m.To = old.To; m.Edited = true; } }
        Revalidate();
    }

    void Revalidate()
    {
        _library.Validate(_plan);
        var moving = _plan.Where(p => p.Include && !p.Unchanged).ToList();
        int missing = _plan.Count(p => p.Missing.Count > 0), conflicts = _plan.Count(p => p.Conflict),
            several = _plan.Count(p => p.Several.Count > 0), left = _plan.Count(p => !p.Include && !p.Unchanged);
        _summary.Text = $"{_plan.Count} files in {_library.Root}.  {moving.Count} will move, {_plan.Count(p => p.Unchanged)} already in place" +
                        (left > 0 ? $", {left} left out" : "") + ".   " +
                        $"Without a value (→ {Library.Unsorted}): {missing}.   Same name: {conflicts}.   Several values: {several}.";
        _run.Content = moving.Count == 0 ? "Move files" : $"Move {moving.Count} files";
        _run.IsEnabled = moving.Count > 0;
        _undo.IsEnabled = _library.LastFolderRun() != null;
        FillTree(_now, _plan.Select(p => p.From));
        FillTree(_after, _plan.Select(p => p.Include ? p.To : p.From));
        ShowList();
    }

    void ShowList()
    {
        IEnumerable<Library.FolderMove> rows = _plan;
        if (_showChanges.IsChecked == true) rows = rows.Where(p => !p.Unchanged || p.Edited);
        else if (_showProblems.IsChecked == true) rows = rows.Where(p => p.Conflict || p.Missing.Count > 0 || p.Several.Count > 0);
        _list.ItemsSource = rows.ToList();
    }

    /// <summary>Folders only (with file counts), two levels open: a big library stays quick to show.</summary>
    static void FillTree(TreeView tree, IEnumerable<string> paths)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase); // files below, all levels
        int top = 0;
        foreach (var p in paths)
        {
            var dir = Path.GetDirectoryName(p);
            if (string.IsNullOrEmpty(dir)) { top++; continue; }
            for (var d = dir; !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
                counts[d] = counts.GetValueOrDefault(d) + 1;
        }
        var nodes = new Dictionary<string, TreeViewItem>(StringComparer.OrdinalIgnoreCase);
        tree.Items.Clear();
        if (top > 0) tree.Items.Add(new TreeViewItem { Header = $"(library folder)  {top}", Foreground = tree.Foreground });
        foreach (var (dir, n) in counts)
        {
            var depth = dir.Count(c => c == Path.DirectorySeparatorChar);
            var node = new TreeViewItem
            {
                Header = $"{Path.GetFileName(dir)}  {n}", Foreground = tree.Foreground, IsExpanded = depth < 1,
                FontWeight = Path.GetFileName(dir) == Library.Unsorted ? FontWeights.SemiBold : FontWeights.Normal,
            };
            nodes[dir] = node;
            var parent = Path.GetDirectoryName(dir);
            if (!string.IsNullOrEmpty(parent) && nodes.TryGetValue(parent, out var pn)) pn.Items.Add(node);
            else tree.Items.Add(node);
        }
    }

    void EditSelected()
    {
        if (_list.SelectedItem is not Library.FolderMove m) return;
        var box = new TextBox { Text = m.To, MinWidth = 520 };
        var dialog = new Window
        {
            Title = "Path after reorganizing", Owner = this, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Background, Foreground = Foreground,
        };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 10, 6, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Margin = new Thickness(0, 10, 0, 0) };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(14),
            Children =
            {
                new TextBlock { Text = "Relative to the library folder (folders\\file name):", Margin = new Thickness(0, 0, 0, 4) },
                box,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
            },
        };
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        if (dialog.ShowDialog() != true) return;
        var parts = box.Text.Split('/', '\\').Select(Library.Safe).Where(s => s != "").ToArray();
        if (parts.Length == 0) return;
        if (Path.GetExtension(parts[^1]) == "") parts[^1] += Path.GetExtension(m.Item.Name);
        m.To = Path.Combine(parts);
        m.Edited = true;
        m.Include = true;
        Revalidate();
    }

    void Run()
    {
        var moving = _plan.Count(p => p.Include && !p.Unchanged);
        if (MessageBox.Show(this, $"Move {moving} files into the new folders?\n\nA move log is kept: \"Undo last reorganize\" (here or with u) puts every file back.",
                AppInfo.Name, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        Cursor = Cursors.Wait;
        try
        {
            var log = _library.RunFolders(_plan, _clean.IsChecked == true, out var skipped, out var failed);
            MessageBox.Show(this, $"Moved {log.Moves.Count} files." +
                                  (log.RemovedDirs.Count > 0 ? $"\nRemoved {log.RemovedDirs.Count} empty folders." : "") +
                                  (skipped > 0 ? $"\n{skipped} skipped (playing or missing)." : "") +
                                  (failed > 0 ? $"\n{failed} failed (locked?)." : ""), AppInfo.Name);
        }
        finally { Cursor = null; }
        _plan.Clear();
        Replan();
    }

    void Undo()
    {
        if (_library.LastFolderRun() is not { } log) return;
        if (MessageBox.Show(this, $"Put back the {log.Moves.Count} files moved on {log.At:g}?", AppInfo.Name,
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _library.UndoFolders(log);
        MessageBox.Show(this, _library.LastMessage ?? "Undone", AppInfo.Name);
        _plan.Clear();
        Replan();
    }
}
