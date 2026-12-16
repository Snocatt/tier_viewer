using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// "More columns…": every playlist column with a tick, in display order. Move up/down (Alt+↑/↓), Space ticks,
/// a width box, Reset. Modelled on Explorer's "Choose details".
/// </summary>
public sealed class ColumnsWindow : Window
{
    public sealed record Entry(string Id, string Header, bool Visible, double Width);

    readonly ListBox _list = new() { BorderThickness = new Thickness(1), Background = Brushes.Transparent, MinHeight = 200 };
    readonly TextBox _width = new() { Width = 70 };
    readonly Dictionary<string, double> _widths = new();
    bool _filling;

    /// <summary>The columns in their new order with tick and width; set when OK closes the window.</summary>
    public List<Entry> Result { get; private set; } = new();

    public ColumnsWindow(IEnumerable<Entry> entries)
    {
        Title = L.T("columns.title", "Choose columns");
        Width = 440;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Ui.Dress(this);
        _list.Foreground = Foreground;
        _list.BorderBrush = Ui.Res("BorderBrush");
        Fill(entries);

        _list.SelectionChanged += (_, _) => ShowWidth();
        _list.PreviewKeyDown += List_PreviewKeyDown;
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Alt || e.Key != Key.System) return;
            if (e.SystemKey == Key.Up) { Move(-1); e.Handled = true; }
            else if (e.SystemKey == Key.Down) { Move(1); e.Handled = true; }
        };
        _width.TextChanged += (_, _) =>
        {
            if (_filling || Selected is not { } id) return;
            if (double.TryParse(_width.Text, out var w) && w >= 16 && w <= 2000) _widths[id] = w;
        };

        var top = new StackPanel { Margin = new Thickness(14, 12, 14, 8) };
        top.Children.Add(Ui.Note(L.T("columns.note", "Tick the columns to show in the list. Move a column up or down to change its place (Alt+↑ / Alt+↓). Space ticks the selected column.")));

        var side = new StackPanel { Margin = new Thickness(10, 0, 0, 0), Width = 110 };
        side.Children.Add(SideButton(L.T("columns.moveUp", "Move up"), () => Move(-1)));
        side.Children.Add(SideButton(L.T("columns.moveDown", "Move down"), () => Move(1)));
        side.Children.Add(new TextBlock { Text = L.T("columns.width", "Width (pixels)"), Margin = new Thickness(0, 14, 0, 4), Foreground = Ui.MutedBrush });
        side.Children.Add(_width);
        side.Children.Add(SideButton(L.T("columns.reset", "Reset"), Reset, top: 14));

        var ok = new Button { Content = L.T("common.ok", "OK"), IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) =>
        {
            Result = Items.Select(cb => new Entry((string)cb.Tag, (string)cb.Content, cb.IsChecked == true, _widths[(string)cb.Tag])).ToList();
            DialogResult = true;
        };
        var cancel = new Button { Content = L.T("common.cancel", "Cancel"), IsCancel = true, MinWidth = 90 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 10, 14, 14) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var middle = new DockPanel { Margin = new Thickness(14, 0, 14, 0) };
        DockPanel.SetDock(side, Dock.Right);
        middle.Children.Add(side);
        middle.Children.Add(_list);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(buttons);
        root.Children.Add(middle);
        Content = root;

        Loaded += (_, _) =>
        {
            _list.SelectedIndex = 0;
            (_list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
        };
    }

    IEnumerable<CheckBox> Items => _list.Items.OfType<CheckBox>();
    string? Selected => (_list.SelectedItem as CheckBox)?.Tag as string;

    static Button SideButton(string text, Action click, double top = 0)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, top, 0, 6), Padding = new Thickness(8, 3, 8, 3) };
        b.Click += (_, _) => click();
        return b;
    }

    void Fill(IEnumerable<Entry> entries)
    {
        _list.Items.Clear();
        foreach (var e in entries)
        {
            _widths[e.Id] = e.Width;
            _list.Items.Add(new CheckBox
            {
                Content = e.Header, Tag = e.Id, IsChecked = e.Visible || e.Id == "name", Foreground = Foreground,
                // Name is always shown. Focus stays on the row, so Space and the arrows work on the list.
                IsHitTestVisible = e.Id != "name", Opacity = e.Id == "name" ? 0.6 : 1, Focusable = false, Margin = new Thickness(2, 3, 2, 3),
            });
        }
    }

    void List_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.None) return;
        if (_list.SelectedItem is CheckBox cb && (string)cb.Tag != "name") cb.IsChecked = cb.IsChecked != true;
        e.Handled = true;
    }

    void Move(int by)
    {
        int i = _list.SelectedIndex, j = i + by;
        if (i < 0 || j < 0 || j >= _list.Items.Count) return;
        var item = _list.Items[i];
        _list.Items.RemoveAt(i);
        _list.Items.Insert(j, item);
        _list.SelectedIndex = j;
        _list.ScrollIntoView(item);
        Dispatcher.BeginInvoke(() => (_list.ItemContainerGenerator.ContainerFromIndex(j) as ListBoxItem)?.Focus(),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void ShowWidth()
    {
        _filling = true;
        _width.Text = Selected is { } id ? _widths[id].ToString("0") : "";
        _filling = false;
    }

    void Reset()
    {
        var defaults = PlaylistColumns.DefaultOrder();
        Fill(defaults.Concat(PlaylistColumns.All.Select(d => d.Id).Where(id => !defaults.Contains(id)))
            .Select(id => PlaylistColumns.Get(id)!)
            .Select(d => new Entry(d.Id, d.Header, d.Default, d.Width)));
        _list.SelectedIndex = 0;
    }
}
