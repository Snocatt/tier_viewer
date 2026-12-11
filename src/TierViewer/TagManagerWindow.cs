using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>All tags with how many files carry them: rename (or merge into another tag) and delete, across the library.</summary>
public sealed class TagManagerWindow : Window
{
    readonly Library _library;
    readonly ListBox _list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly TextBox _filter = new() { Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBox _newName = new() { Width = 200, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _rename = new() { Content = "Rename / merge", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 3, 10, 3) };
    readonly Button _delete = new() { Content = "Delete", Padding = new Thickness(10, 3, 10, 3) };
    readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    readonly Brush _muted = (Brush)Application.Current.FindResource("MutedBrush");

    public TagManagerWindow(Library library)
    {
        _library = library;
        Title = "Tags";
        Width = 520;
        Height = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("PanelBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        _list.Foreground = Foreground;
        _note.Foreground = _muted;

        var top = new StackPanel { Margin = new Thickness(14, 12, 14, 0) };
        top.Children.Add(new TextBlock { Text = "Search tags", Foreground = _muted, Margin = new Thickness(0, 0, 0, 4) });
        top.Children.Add(_filter);

        var actions = new StackPanel { Margin = new Thickness(14, 8, 14, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_newName);
        row.Children.Add(_rename);
        row.Children.Add(_delete);
        actions.Children.Add(new TextBlock { Text = "Selected tag", Foreground = _muted, Margin = new Thickness(0, 0, 0, 4) });
        actions.Children.Add(row);
        actions.Children.Add(_note);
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
        _newName.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Rename(); e.Handled = true; } };
        Loaded += (_, _) => _filter.Focus();
        Fill();
    }

    string? SelectedTag => (_list.SelectedItem as ListBoxItem)?.Tag as string;

    void Fill()
    {
        var keep = SelectedTag;
        _list.Items.Clear();
        foreach (var (tag, count) in _library.TagCounts().Where(c => c.Tag.Contains(_filter.Text.Trim().TrimStart('#'), StringComparison.OrdinalIgnoreCase)))
        {
            var line = new DockPanel();
            var n = new TextBlock { Text = count == 1 ? "1 file" : $"{count} files", Foreground = _muted };
            DockPanel.SetDock(n, Dock.Right);
            line.Children.Add(n);
            line.Children.Add(new TextBlock { Text = "#" + tag });
            var item = new ListBoxItem { Content = line, Tag = tag, Padding = new Thickness(6, 3, 6, 3), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            _list.Items.Add(item);
            if (tag == keep) _list.SelectedItem = item;
        }
        Selected();
    }

    void Selected()
    {
        bool any = SelectedTag != null;
        _newName.IsEnabled = _rename.IsEnabled = _delete.IsEnabled = any;
        _newName.Text = SelectedTag ?? "";
        UpdateNote();
    }

    void UpdateNote()
    {
        var tag = SelectedTag;
        var name = _newName.Text.Trim().TrimStart('#');
        if (tag == null) { _note.Text = "Pick a tag. Changes apply to every file in this library; undo with u."; return; }
        bool merge = name != "" && !string.Equals(name, tag, StringComparison.OrdinalIgnoreCase)
                     && _library.TagCounts().Any(c => string.Equals(c.Tag, name, StringComparison.OrdinalIgnoreCase) && c.Count > 0);
        _note.Text = merge ? $"#{name} already exists: #{tag} will be merged into it." : "Changes apply to every file in this library; undo with u.";
    }

    void Rename()
    {
        var tag = SelectedTag;
        var name = _newName.Text.Trim().TrimStart('#');
        if (tag == null || name == "" || name == tag) return;
        _library.ReplaceTag(tag, name);
        _filter.Text = "";
        Fill();
    }

    void Delete()
    {
        var tag = SelectedTag;
        if (tag == null) return;
        int n = _library.TagCount(tag);
        if (n > 0 && MessageBox.Show(this, $"Remove #{tag} from {n} files? (Undo with u.)", Title,
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _library.ReplaceTag(tag, null);
        Fill();
    }
}
