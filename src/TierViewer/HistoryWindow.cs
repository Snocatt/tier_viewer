using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>Recent rating and tag changes, newest first. Undo back to any of them.</summary>
public sealed class HistoryWindow : Window
{
    readonly Library _library;
    readonly ListBox _list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly Button _undoTo = new() { Content = "Undo back to here", MinWidth = 140, Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _redo = new() { Content = "Redo", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };

    public HistoryWindow(Library library)
    {
        _library = library;
        Title = "Recent changes";
        Width = 560;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "History");
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("PanelBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        _list.Foreground = Foreground;

        var hint = new TextBlock
        {
            Text = "Pick a change and undo it together with everything after it. Ratings and tags only; files moved by Reorganize are moved back too.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 12, 14, 8),
            Foreground = (Brush)Application.Current.FindResource("MutedBrush"),
        };
        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 90 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 8, 14, 14) };
        buttons.Children.Add(_undoTo);
        buttons.Children.Add(_redo);
        buttons.Children.Add(close);

        var root = new DockPanel();
        DockPanel.SetDock(hint, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(hint);
        root.Children.Add(buttons);
        root.Children.Add(new Border { Child = _list, Margin = new Thickness(14, 0, 14, 0) });
        Content = root;

        _undoTo.Click += (_, _) => { if (_list.SelectedIndex >= 0) { _library.UndoTo(_list.SelectedIndex); Fill(); } };
        _redo.Click += (_, _) => { _library.Redo(); Fill(); };
        _list.SelectionChanged += (_, _) => _undoTo.IsEnabled = _list.SelectedIndex >= 0;
        _list.MouseDoubleClick += (_, _) => { if (_list.SelectedIndex >= 0) { _library.UndoTo(_list.SelectedIndex); Fill(); } };
        Fill();
    }

    void Fill()
    {
        _list.Items.Clear();
        foreach (var c in _library.History())
            _list.Items.Add(new TextBlock { Text = $"{c.When:HH:mm:ss}    {c.Text}", Margin = new Thickness(2, 3, 2, 3) });
        if (_list.Items.Count == 0)
            _list.Items.Add(new TextBlock { Text = "No changes yet in this session.", IsEnabled = false });
        _undoTo.IsEnabled = false;
        _redo.IsEnabled = _library.CanRedo;
    }
}
