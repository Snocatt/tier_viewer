using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>Preview and run "[S] name.mp4" renames (or take the tier back out of the names).</summary>
public sealed class RenameWindow : Window
{
    readonly Library _library;
    readonly RadioButton _add = new() { Content = L.T("rename.Put the tier in front of file names: [S] name.mp", "Put the tier in front of file names:  [S] name.mp4"), IsChecked = true, Margin = new Thickness(0, 0, 0, 4) };
    readonly RadioButton _remove = new() { Content = L.T("rename.Take the tier out of file names again", "Take the tier out of file names again"), Margin = new Thickness(0, 0, 0, 4) };
    readonly ListBox _list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly TextBlock _count = new() { Margin = new Thickness(0, 8, 0, 4) };
    readonly Button _ok = new() { Content = L.T("rename.Rename", "Rename"), IsDefault = true, MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
    List<(MediaItem Item, string NewName)> _plan = new();

    public RenameWindow(Library library)
    {
        _library = library;
        Title = L.T("rename.Tier in file names", "Tier in file names");
        Width = 760;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "Rename");
        ShowInTaskbar = false;
        Ui.Dress(this);
        _list.Foreground = Foreground;
        foreach (var r in new[] { _add, _remove }) { r.Foreground = Foreground; r.Checked += (_, _) => Fill(); }

        var top = new StackPanel { Margin = new Thickness(14, 12, 14, 0) };
        top.Children.Add(_add);
        top.Children.Add(_remove);
        top.Children.Add(new TextBlock
        {
            Text = L.T("rename.Ratings stay attached. Unrated files keep their", "Ratings stay attached. Unrated files keep their names. A changed tier replaces the old prefix. Undo with u."),
            Foreground = (Brush)Application.Current.FindResource("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
        });
        top.Children.Add(_count);

        var cancel = new Button { Content = L.T("rename.Cancel", "Cancel"), IsCancel = true, MinWidth = 90 };
        _ok.Click += (_, _) =>
        {
            _library.RunRename(_plan, _add.IsChecked == true);
            DialogResult = true;
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 8, 14, 14) };
        buttons.Children.Add(_ok);
        buttons.Children.Add(cancel);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(buttons);
        root.Children.Add(new Border { Child = _list, Margin = new Thickness(14, 0, 14, 0) });
        Content = root;
        Fill();
    }

    void Fill()
    {
        bool withTier = _add.IsChecked == true;
        _plan = _library.Items
            .Where(i => File.Exists(i.FullPath)) // comics (folders) keep their names
            .Select(i => (Item: i, NewName: Library.NameWithTier(i, withTier)))
            .Where(p => p.NewName != Path.GetFileName(p.Item.FullPath))
            .OrderBy(p => p.NewName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        _list.Items.Clear();
        foreach (var (item, newName) in _plan)
            _list.Items.Add(new TextBlock { Text = $"{Path.GetFileName(item.FullPath)}   →   {newName}", Margin = new Thickness(2, 2, 2, 2) });
        _count.Text = _plan.Count == 0 ? L.T("rename.Nothing to rename.", "Nothing to rename.") : L.F("rename.{} files will be renamed:", "{0} files will be renamed:", _plan.Count);
        _ok.IsEnabled = _plan.Count > 0;
    }
}
