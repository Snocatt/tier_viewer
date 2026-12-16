using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TierViewer;

/// <summary>
/// The page grid (g in the reader): every page of the volume as a small picture with its number, over the page area.
/// Arrow keys, Page Up/Down, Home and End move the choice, Enter or a click opens it, Esc or g closes. Pictures come
/// from <see cref="VolumeThumbs"/> in the background, nearest the current page first.
/// </summary>
public sealed class PageGrid : UserControl
{
    const double CellW = 132, PicH = 180;
    readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    readonly WrapPanel _panel = new() { Margin = new Thickness(16), HorizontalAlignment = HorizontalAlignment.Center };
    readonly List<Border> _cells = new();
    readonly List<Image> _pics = new();
    int _choice;

    /// <summary>A page was picked (0-based).</summary>
    public event Action<int>? Picked;
    public event Action? Closed;

    public PageGrid(int count, int current, string title)
    {
        Background = new SolidColorBrush(Color.FromRgb(0x10, 0x12, 0x16));
        var dock = new DockPanel();
        var head = new TextBlock
        {
            Text = title, Foreground = Brushes.White, FontSize = 14, Margin = new Thickness(20, 12, 20, 0),
        };
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        _scroll.Content = _panel;
        dock.Children.Add(_scroll);
        Content = dock;
        for (int i = 0; i < count; i++)
        {
            int page = i;
            var pic = new Image { Width = CellW - 12, Height = PicH, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality);
            var stack = new StackPanel();
            stack.Children.Add(pic);
            stack.Children.Add(new TextBlock
            {
                Text = (i + 1).ToString(), Foreground = Brushes.LightGray, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0),
            });
            var cell = new Border
            {
                Width = CellW, Padding = new Thickness(5), Margin = new Thickness(4), CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Child = stack, Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
            };
            cell.MouseLeftButtonUp += (_, e) => { e.Handled = true; Picked?.Invoke(page); };
            _cells.Add(cell);
            _pics.Add(pic);
            _panel.Children.Add(cell);
        }
        // Clicks on the dark background close the grid; the reader below must not see them.
        MouseLeftButtonDown += (_, e) => e.Handled = true;
        MouseLeftButtonUp += (_, e) => { e.Handled = true; Closed?.Invoke(); };
        PreviewMouseWheel += (_, e) => { e.Handled = true; _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - e.Delta); };
        Loaded += (_, _) => Choose(current);
        _choice = current;
    }

    public void SetPicture(int index, BitmapSource? pic)
    {
        if (index >= 0 && index < _pics.Count) _pics[index].Source = pic;
    }

    int Columns => Math.Max(1, (int)((_scroll.ViewportWidth - 32) / (CellW + 8)));

    void Choose(int index)
    {
        if (_cells.Count == 0) return;
        _cells[_choice].BorderBrush = Brushes.Transparent;
        _choice = Math.Clamp(index, 0, _cells.Count - 1);
        _cells[_choice].BorderBrush = (Brush)Application.Current.FindResource("AccentBrush");
        _cells[_choice].BringIntoView();
    }

    /// <summary>A key while the grid is open. Every key is taken (the reader's keys wait until it closes).</summary>
    public void Key(KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        int rows = Math.Max(1, (int)(_scroll.ViewportHeight / (PicH + 40)));
        switch (key)
        {
            case System.Windows.Input.Key.Right: Choose(_choice + 1); break;
            case System.Windows.Input.Key.Left: Choose(_choice - 1); break;
            case System.Windows.Input.Key.Down: Choose(_choice + Columns); break;
            case System.Windows.Input.Key.Up: Choose(_choice - Columns); break;
            case System.Windows.Input.Key.PageDown or System.Windows.Input.Key.Next: Choose(_choice + Columns * rows); break;
            case System.Windows.Input.Key.PageUp or System.Windows.Input.Key.Prior: Choose(_choice - Columns * rows); break;
            case System.Windows.Input.Key.Home: Choose(0); break;
            case System.Windows.Input.Key.End: Choose(_cells.Count - 1); break;
            case System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space: Picked?.Invoke(_choice); break;
            case System.Windows.Input.Key.Escape or System.Windows.Input.Key.G or System.Windows.Input.Key.Q: Closed?.Invoke(); break;
        }
    }
}
