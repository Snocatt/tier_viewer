using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace TierViewer;

/// <summary>
/// Reorganize the library into a folder tree under a mother folder: Mother \ [Artist ▾] \ [Series ▾] \ [▾].
/// Each level is picked from a dropdown; the next dropdown appears once a level is chosen, and an empty one ends
/// the tree. The tree now and after are shown side by side with the file moves; running it keeps a move log
/// and "Undo last reorganize" puts everything back.
/// </summary>
public sealed class FolderReorganizeWindow : Window
{
    static readonly string Stop = L.T("folderreorganize.(stop here)", "(stop here)");
    readonly Library _library;
    readonly string? _holdDir;
    string _mother;
    readonly List<string> _levels = new();
    readonly TextBlock _motherText = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly WrapPanel _template = new() { Margin = new Thickness(0, 8, 0, 0) };
    readonly CheckBox _clean = new() { Content = L.T("folderreorganize.Remove folders left empty", "Remove folders left empty"), IsChecked = true, Margin = new Thickness(0, 8, 0, 0) };
    readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    readonly TreeView _now = new(), _after = new();
    readonly ListView _list = new();
    readonly Button _run = new() { Content = L.T("folderreorganize.Move files", "Move files") };
    readonly Button _undo = new() { Content = L.T("folderreorganize.Undo last reorganize", "Undo last reorganize") };
    readonly Brush _muted = (Brush)Application.Current.FindResource("MutedBrush");
    List<Library.FolderMove> _plan = new();

    public FolderReorganizeWindow(Library library, string? holdDir)
    {
        _library = library;
        _holdDir = holdDir;
        _mother = Settings.Current.ReorganizeMother is { Length: > 0 } m && Directory.Exists(m) ? m : library.Root;
        _levels.AddRange((Settings.Current.ReorganizeTemplate ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim().Trim('{', '}')).Where(s => s != ""));
        Title = L.T("folderreorganize.Reorganize folders", "Reorganize folders");
        Width = 1000;
        Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "ReorganizeFolders");
        ShowInTaskbar = false;
        Ui.Dress(this);
        _clean.Foreground = Foreground;
        _run.Click += (_, _) => Run();
        _undo.Click += (_, _) => Undo();

        var browse = new Button { Content = L.T("folderreorganize.Browse…", "Browse…"), Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(8, 0, 0, 0) };
        browse.Click += (_, _) => Browse();
        var motherRow = new DockPanel();
        var label = new TextBlock { Text = L.T("folderreorganize.Mother folder:", "Mother folder:  "), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
        DockPanel.SetDock(label, Dock.Left);
        DockPanel.SetDock(browse, Dock.Right);
        motherRow.Children.Add(label);
        motherRow.Children.Add(browse);
        motherRow.Children.Add(_motherText);

        var root = new Grid { Margin = new Thickness(14) };
        foreach (var h in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), GridLength.Auto })
            root.RowDefinitions.Add(new RowDefinition { Height = h });
        Add(root, 0, motherRow);
        Add(root, 1, _template);
        Add(root, 2, _clean);
        Add(root, 3, _summary);

        var trees = new Grid();
        trees.ColumnDefinitions.Add(new ColumnDefinition());
        trees.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        trees.ColumnDefinitions.Add(new ColumnDefinition());
        trees.Children.Add(Titled(L.T("folderreorganize.Now", "Now"), _now));
        var right = Titled(L.T("folderreorganize.After", "After"), _after);
        Grid.SetColumn(right, 2);
        trees.Children.Add(right);
        Add(root, 4, trees);

        BuildList();
        var listBox = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var head = new TextBlock { Text = L.T("folderreorganize.Files that move (untick to leave one out, double", "Files that move   (untick to leave one out, double-click for another path)"), Foreground = _muted, Margin = new Thickness(0, 0, 0, 3) };
        DockPanel.SetDock(head, Dock.Top);
        listBox.Children.Add(head);
        listBox.Children.Add(_list);
        Add(root, 5, listBox);

        var close = new Button { Content = L.T("folderreorganize.Close", "Close"), IsCancel = true };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var b in new[] { _undo, _run, close }) { b.MinWidth = 90; b.Margin = new Thickness(8, 0, 0, 0); b.Padding = new Thickness(10, 3, 10, 3); buttons.Children.Add(b); }
        Add(root, 6, buttons);
        Content = root;

        Loaded += (_, _) => { BuildTemplate(); Replan(); };
        Closed += (_, _) =>
        {
            Settings.Current.ReorganizeMother = _mother;
            Settings.Current.ReorganizeTemplate = string.Join("/", _levels.Select(l => "{" + l + "}"));
            Settings.Current.Save();
        };
    }

    /// <summary>Tier, tag categories in use, then file facts.</summary>
    static IEnumerable<string> Choices() =>
        new[] { "tier" }.Concat(Settings.Current.TagCategories.Values.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
            .Concat(new[] { "year", "month", "ext" });

    void Browse()
    {
        var pick = new OpenFolderDialog { Title = L.T("folderreorganize.Mother folder: the new folder tree goes in here", "Mother folder: the new folder tree goes in here"), InitialDirectory = _mother };
        if (pick.ShowDialog(this) != true) return;
        _mother = pick.FolderName;
        BuildTemplate();
        Replan();
    }

    /// <summary>Mother \ [level ▾] \ [level ▾] \ [▾]: one dropdown per chosen level plus an empty one.</summary>
    void BuildTemplate()
    {
        _motherText.Text = _mother;
        _template.Children.Clear();
        _template.Children.Add(Part(Path.GetFileName(_mother.TrimEnd('\\')) is { Length: > 0 } n ? n : _mother, bold: true));
        for (int i = 0; i <= _levels.Count; i++)
        {
            _template.Children.Add(Part("  \\  ", bold: false));
            _template.Children.Add(Dropdown(i));
        }
        _template.Children.Add(Part(L.T("folderreorganize.file", "  \\  file"), bold: false, muted: true));
    }

    TextBlock Part(string text, bool bold, bool muted = false) => new()
    {
        Text = text, VerticalAlignment = VerticalAlignment.Center, FontSize = 14,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Foreground = muted ? _muted : Foreground,
    };

    Button Dropdown(int level)
    {
        var chosen = level < _levels.Count ? _levels[level] : null;
        var b = new Button
        {
            Content = (chosen ?? "choose…") + "  ▾", MinWidth = 110, Padding = new Thickness(10, 3, 10, 3),
            Foreground = chosen == null ? _muted : Foreground,
        };
        b.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = b };
            foreach (var c in Choices().Prepend(Stop))
            {
                var mi = new MenuItem { Header = c.Replace("_", "__"), IsChecked = c == chosen };
                mi.Click += (_, _) => Choose(level, c);
                menu.Items.Add(mi);
            }
            menu.IsOpen = true;
        };
        return b;
    }

    void Choose(int level, string choice)
    {
        // Picking a level drops the ones below it only when it ends the tree.
        if (choice == Stop) _levels.RemoveRange(level, _levels.Count - level);
        else if (level < _levels.Count) _levels[level] = choice;
        else _levels.Add(choice);
        BuildTemplate();
        Replan();
    }

    static void Add(Grid g, int row, UIElement e) { Grid.SetRow(e, row); g.Children.Add(e); }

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
        check.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
            new Binding(nameof(Library.FolderMove.Include)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        check.AddHandler(System.Windows.Controls.Primitives.ToggleButton.ClickEvent, new RoutedEventHandler((_, _) => Revalidate()));
        view.Columns.Add(new GridViewColumn { Header = "", Width = 34, CellTemplate = new DataTemplate { VisualTree = check } });
        view.Columns.Add(new GridViewColumn { Header = L.T("folderreorganize.Now", "Now"), Width = 380, DisplayMemberBinding = new Binding(nameof(Library.FolderMove.From)) });
        view.Columns.Add(new GridViewColumn { Header = L.T("folderreorganize.After", "After"), Width = 380, DisplayMemberBinding = new Binding(nameof(Library.FolderMove.To)) });
        view.Columns.Add(new GridViewColumn { Header = L.T("folderreorganize.Note", "Note"), Width = 170, DisplayMemberBinding = new Binding(nameof(Library.FolderMove.Note)) });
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

    void Replan()
    {
        // Left-out files and edited paths survive a change of levels.
        var kept = _plan.Where(p => p.Edited || !p.Include).ToDictionary(p => p.Item, p => p);
        var template = string.Join("/", _levels.Select(l => "{" + l + "}"));
        _plan = _library.PlanFolders(new Library.FolderOptions(template, "", false), _mother, _holdDir);
        foreach (var m in _plan)
            if (kept.TryGetValue(m.Item, out var old)) { m.Include = old.Include; if (old.Edited) { m.To = old.To; m.Edited = true; } }
        Revalidate();
    }

    void Revalidate()
    {
        _library.Validate(_plan);
        var moving = _plan.Count(p => p.Include && !p.Unchanged);
        int missing = _plan.Count(p => p.Missing.Count > 0), conflicts = _plan.Count(p => p.Conflict);
        _summary.Text = _levels.Count == 0
            ? L.T("folderreorganize.Choose the first folder level above.", "Choose the first folder level above.")
            : L.F("folderreorganize.{} files: {} move, {} already in place.", "{0} files: {1} move, {2} already in place.", _plan.Count, moving, _plan.Count(p => p.Unchanged)) +
              (missing > 0 ? L.F("folderreorganize.{} without a value go to {}.", "   {0} without a value go to {1}.", missing, Library.Unsorted) : "") +
              (conflicts > 0 ? L.F("folderreorganize.{} share a name (they get ' (1)').", "   {0} share a name (they get \" (1)\").", conflicts) : "");
        _run.Content = moving == 0 || _levels.Count == 0 ? L.T("folderreorganize.Move files", "Move files") : L.F("folderreorganize.Move {} files", "Move {0} files", moving);
        _run.IsEnabled = moving > 0 && _levels.Count > 0;
        _undo.IsEnabled = _library.LastFolderRun() != null;
        FillTree(_now, _library.Root, _plan.Select(p => p.Item.FullPath));
        FillTree(_after, _mother, _plan.Select(p => p.Include ? p.ToFull : p.Item.FullPath));
        _list.ItemsSource = _levels.Count == 0 ? null : _plan.Where(p => !p.Unchanged || p.Edited).ToList();
    }

    /// <summary>Folders only, with file counts (all levels below), relative to a base folder.</summary>
    static void FillTree(TreeView tree, string baseDir, IEnumerable<string> fullPaths)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int top = 0, elsewhere = 0;
        foreach (var full in fullPaths)
        {
            var rel = Path.GetRelativePath(baseDir, full);
            if (rel.StartsWith("..") || Path.IsPathRooted(rel)) { elsewhere++; continue; }
            var dir = Path.GetDirectoryName(rel);
            if (string.IsNullOrEmpty(dir)) { top++; continue; }
            for (var d = dir; !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
                counts[d] = counts.GetValueOrDefault(d) + 1;
        }
        tree.Items.Clear();
        var name = Path.GetFileName(baseDir.TrimEnd('\\'));
        if (top > 0) tree.Items.Add(new TreeViewItem { Header = L.F("folderreorganize.(in {} itself) {}", "(in {0} itself)  {1}", name, top), Foreground = tree.Foreground });
        var nodes = new Dictionary<string, TreeViewItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var (dir, n) in counts)
        {
            var node = new TreeViewItem
            {
                Header = $"{Path.GetFileName(dir)}  {n}", Foreground = tree.Foreground, IsExpanded = !dir.Contains(Path.DirectorySeparatorChar),
                FontWeight = Path.GetFileName(dir) == Library.Unsorted ? FontWeights.SemiBold : FontWeights.Normal,
            };
            nodes[dir] = node;
            var parent = Path.GetDirectoryName(dir);
            if (!string.IsNullOrEmpty(parent) && nodes.TryGetValue(parent, out var pn)) pn.Items.Add(node);
            else tree.Items.Add(node);
        }
        if (elsewhere > 0) tree.Items.Add(new TreeViewItem { Header = L.F("folderreorganize.(outside {}) {}", "(outside {0})  {1}", name, elsewhere), Foreground = tree.Foreground });
    }

    void EditSelected()
    {
        if (_list.SelectedItem is not Library.FolderMove m) return;
        var box = new TextBox { Text = m.To, MinWidth = 520 };
        var dialog = new Window
        {
            Title = L.T("folderreorganize.Path after reorganizing", "Path after reorganizing"), Owner = this, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Background, Foreground = Foreground,
        };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 10, 6, 0) };
        var cancel = new Button { Content = L.T("folderreorganize.Cancel", "Cancel"), IsCancel = true, MinWidth = 80, Margin = new Thickness(0, 10, 0, 0) };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(14),
            Children =
            {
                new TextBlock { Text = L.T("folderreorganize.Inside the mother folder (foldersfile name):", "Inside the mother folder (folders\\file name):"), Margin = new Thickness(0, 0, 0, 4) },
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
        if (MessageBox.Show(this, L.F("folderreorganize.Move {} files into the new folders under {}? 'Un", "Move {0} files into the new folders under\n{1}?\n\n\"Undo last reorganize\" (here or with u) puts every file back.", moving, _mother),
                AppInfo.Name, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        Cursor = Cursors.Wait;
        try
        {
            var log = _library.RunFolders(_plan, _clean.IsChecked == true, out var skipped, out var failed);
            MessageBox.Show(this, L.F("folderreorganize.Moved {} files.", "Moved {0} files.", log.Moves.Count) +
                                  (log.RemovedDirs.Count > 0 ? L.F("folderreorganize.Removed {} empty folders.", "\nRemoved {0} empty folders.", log.RemovedDirs.Count) : "") +
                                  (skipped > 0 ? L.F("folderreorganize.{} skipped (playing or missing).", "\n{0} skipped (playing or missing).", skipped) : "") +
                                  (failed > 0 ? L.F("folderreorganize.{} failed (locked?).", "\n{0} failed (locked?).", failed) : ""), AppInfo.Name);
        }
        finally { Cursor = null; }
        _plan.Clear();
        Replan();
    }

    void Undo()
    {
        if (_library.LastFolderRun() is not { } log) return;
        if (MessageBox.Show(this, L.F("folderreorganize.Put back the {} files moved on {}?", "Put back the {0} files moved on {1:g}?", log.Moves.Count, log.At), AppInfo.Name,
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _library.UndoFolders(log);
        MessageBox.Show(this, _library.LastMessage ?? L.T("folderreorganize.Undone", "Undone"), AppInfo.Name);
        _plan.Clear();
        Replan();
    }
}
