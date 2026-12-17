using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>
/// Mouse selection in the list, like Windows Explorer: press on the rows and drag to draw a see-through box;
/// every file row the box touches is selected while you drag. Plain drag replaces the selection, Ctrl+drag
/// toggles rows against the selection held at the start, Shift+drag extends from the anchor row.
/// Dragging past the top or bottom edge scrolls (faster the further out); Esc puts the old selection back.
/// Rows are found by index and measured row heights, not by the containers on screen, so it stays correct
/// while virtualized rows are recycled during fast drags and scrolling.
/// </summary>
public partial class PlaylistView
{
    /// <summary>A press that may become a box. Positions are in content coordinates (pixels from the first row).</summary>
    sealed class Press
    {
        public double X, Y;               // where the press began (X in list coordinates, Y in content coordinates)
        public Point At;                  // the press in list coordinates, for the drag distance
        public ModifierKeys Mods;
        public List<Row> Before = new();  // selection when the press began (Ctrl base, Esc restore)
        public Row? Anchor;               // Shift+drag extends from here
        public bool Dragging;
        public List<Row> Rows = new();
        public double[] Tops = Array.Empty<double>(), Heights = Array.Empty<double>();
    }

    Press? _press;
    Row? _anchor;            // last row clicked without Shift
    DispatcherTimer? _boxTimer;
    double _scrollCarry;     // fractional rows/pixels of auto-scroll not yet applied

    void BeginPress(MouseButtonEventArgs e)
    {
        _press = null;
        if (List.ItemsSource is not List<Row> rows) return;
        // Only presses in the rows area: not on the column headers, the scroll bars or a header's buttons.
        for (var d = e.OriginalSource as DependencyObject; d != null && d != List;
             d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is GridViewColumnHeader or System.Windows.Controls.Primitives.ScrollBar or ButtonBase) return;
        var area = RowsArea();
        var at = e.GetPosition(List);
        if (area.IsEmpty || !area.Contains(at)) return;

        var row = RowAt(e.OriginalSource);
        var mods = Keyboard.Modifiers;
        if (!mods.HasFlag(ModifierKeys.Shift) && row != null) _anchor = row;
        _press = new Press
        {
            X = at.X, At = at, Mods = mods, Rows = rows,
            Before = List.SelectedItems.Cast<Row>().ToList(),
            Anchor = _anchor != null && rows.Contains(_anchor) ? _anchor : row,
        };
        MeasureRows(_press);
        _press.Y = ToContent(_press, at.Y);
    }

    void List_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_press is not { } p) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndBox(); return; }
        var pos = e.GetPosition(List);
        if (!p.Dragging)
        {
            if (Math.Abs(pos.X - p.At.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(pos.Y - p.At.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            p.Dragging = true;
            List.CaptureMouse(); // after the list's own capture, so its drag-to-extend no longer runs
            _scrollCarry = 0;
            _boxTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Input, (_, _) => BoxTick(), Dispatcher);
            _boxTimer.Start();
        }
        e.Handled = true;
        UpdateBox(pos);
    }

    void List_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_press is { Dragging: true }) e.Handled = true; // no click on the row under the pointer
        EndBox();
    }

    void List_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_press is { Dragging: true } && !List.IsMouseCaptured) EndBox();
    }

    void EndBox()
    {
        bool dragged = _press?.Dragging == true;
        _press = null;
        _boxTimer?.Stop();
        SelectionBox.Visibility = Visibility.Collapsed;
        if (dragged && List.IsMouseCaptured) List.ReleaseMouseCapture();
        if (dragged) KeepListFocus();
    }

    /// <summary>
    /// Put the keyboard focus back on the list (its first selected row if on screen; never scrolls), so Del, rating and tag keys act on
    /// all selected rows. Needed after a drag that began below the last row or scrolled the pressed row away, and
    /// after a rebuild that replaced the rows: otherwise the keys fall back to the playing file.
    /// </summary>
    void KeepListFocus()
    {
        var first = List.SelectedItems.Cast<Row>().FirstOrDefault();
        if (first != null && List.ItemContainerGenerator.ContainerFromItem(first) is ListViewItem c && c.IsVisible) c.Focus();
        else List.Focus();
    }

    /// <summary>While dragging: Esc restores the old selection; near the edges the list scrolls.</summary>
    void BoxTick()
    {
        if (_press is not { Dragging: true } p) { _boxTimer?.Stop(); return; }
        if (Keyboard.IsKeyDown(Key.Escape))
        {
            ApplySelection(p.Before);
            EndBox();
            return;
        }
        var pos = Mouse.GetPosition(List);
        var area = RowsArea();
        double past = pos.Y < area.Top ? pos.Y - area.Top : pos.Y > area.Bottom ? pos.Y - area.Bottom : 0;
        if (past != 0 && FindScroller(List) is { } sv)
        {
            // Speed grows with the distance past the edge: about 3 rows a second just outside, ~40 far out.
            double rowsPerSecond = Math.Min(40, 3 + Math.Abs(past) / 4);
            double step = rowsPerSecond * 0.03 * (sv.CanContentScroll ? 1 : ItemHeight(p));
            _scrollCarry += Math.Sign(past) * step;
            double whole = sv.CanContentScroll ? Math.Truncate(_scrollCarry) : _scrollCarry;
            if (whole != 0)
            {
                _scrollCarry -= whole;
                sv.ScrollToVerticalOffset(sv.VerticalOffset + whole);
                sv.UpdateLayout();
            }
        }
        UpdateBox(pos);
    }

    void UpdateBox(Point pos)
    {
        if (_press is not { } p) return;
        var area = RowsArea();
        double y = ToContent(p, Math.Clamp(pos.Y, area.Top, area.Bottom));
        double top = Math.Min(p.Y, y), bottom = Math.Max(p.Y, y);

        // Draw: back from content to list coordinates, clipped to the rows area.
        double shift = ContentShift(p);
        var box = new Rect(new Point(Math.Clamp(p.X, area.Left, area.Right), top - shift),
                           new Point(Math.Clamp(pos.X, area.Left, area.Right), bottom - shift));
        box.Intersect(area);
        if (box.IsEmpty) SelectionBox.Visibility = Visibility.Collapsed;
        else
        {
            Canvas.SetLeft(SelectionBox, box.Left);
            Canvas.SetTop(SelectionBox, box.Top);
            SelectionBox.Width = Math.Max(1, box.Width);
            SelectionBox.Height = Math.Max(1, box.Height);
            SelectionBox.Visibility = Visibility.Visible;
        }

        // Select: every file row whose span touches the box (group headers are skipped).
        var hits = new List<Row>();
        for (int i = 0; i < p.Rows.Count; i++)
            if (!p.Rows[i].IsHeader && p.Tops[i] + p.Heights[i] > top && p.Tops[i] < bottom) hits.Add(p.Rows[i]);

        List<Row> want;
        if (p.Mods.HasFlag(ModifierKeys.Control))
        {
            var set = new HashSet<Row>(p.Before);
            foreach (var r in hits) if (!set.Add(r)) set.Remove(r);
            want = p.Rows.Where(set.Contains).ToList();
        }
        else if (p.Mods.HasFlag(ModifierKeys.Shift) && p.Anchor != null && p.Rows.IndexOf(p.Anchor) is var a and >= 0)
        {
            int b = RowIndexAt(p, y);
            want = p.Rows.GetRange(Math.Min(a, b), Math.Abs(a - b) + 1).Where(r => !r.IsHeader).ToList();
        }
        else want = hits;
        ApplySelection(want);
    }

    /// <summary>Make the selection exactly <paramref name="want"/>, touching only rows that change.</summary>
    void ApplySelection(List<Row> want)
    {
        var keep = new HashSet<Row>(want);
        foreach (var r in List.SelectedItems.Cast<Row>().Where(r => !keep.Contains(r)).ToList()) List.SelectedItems.Remove(r);
        var have = new HashSet<Row>(List.SelectedItems.Cast<Row>());
        foreach (var r in want) if (!have.Contains(r)) List.SelectedItems.Add(r);
    }

    // ---------------- geometry ----------------

    /// <summary>The part of the list that shows rows (below the column headers, inside the scroll bars), in list coordinates.</summary>
    Rect RowsArea()
    {
        if (FindScroller(List) is not { } sv || sv.Template?.FindName("PART_ScrollContentPresenter", sv) is not FrameworkElement scp
            || !scp.IsVisible) return Rect.Empty;
        var origin = scp.TranslatePoint(new Point(0, 0), List);
        return new Rect(origin.X, origin.Y, scp.ActualWidth, scp.ActualHeight);
    }

    /// <summary>Row tops and heights in content coordinates, from one measured file row and one measured header row.</summary>
    void MeasureRows(Press p)
    {
        double item = 0, header = 0;
        for (int i = 0; i < p.Rows.Count && (item == 0 || header == 0); i++)
            if (List.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement c && c.ActualHeight > 0)
            {
                if (p.Rows[i].IsHeader) header = header == 0 ? c.ActualHeight : header;
                else item = item == 0 ? c.ActualHeight : item;
            }
        if (item == 0) item = header > 0 ? header : 30;
        if (header == 0) header = item;
        p.Tops = new double[p.Rows.Count];
        p.Heights = new double[p.Rows.Count];
        double y = 0;
        for (int i = 0; i < p.Rows.Count; i++)
        {
            p.Tops[i] = y;
            p.Heights[i] = p.Rows[i].IsHeader ? header : item;
            y += p.Heights[i];
        }
    }

    static double ItemHeight(Press p) =>
        p.Rows.Select((r, i) => (r, i)).FirstOrDefault(x => !x.r.IsHeader) is var f && f.r != null ? p.Heights[f.i] : 30;

    /// <summary>Content Y minus list Y right now (changes as the list scrolls).</summary>
    double ContentShift(Press p)
    {
        // Use the first row that is on screen: its measured top against where it is drawn.
        if (FindScroller(List) is { } sv)
        {
            int first = sv.CanContentScroll ? (int)Math.Floor(sv.VerticalOffset) : -1;
            if (first >= 0 && first < p.Rows.Count
                && List.ItemContainerGenerator.ContainerFromIndex(first) is FrameworkElement c && c.IsVisible)
                return p.Tops[first] - c.TranslatePoint(new Point(0, 0), List).Y;
            if (!sv.CanContentScroll) return sv.VerticalOffset - RowsArea().Top;
        }
        for (int i = 0; i < p.Rows.Count; i++)
            if (List.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement c && c.IsVisible)
                return p.Tops[i] - c.TranslatePoint(new Point(0, 0), List).Y;
        return -RowsArea().Top;
    }

    double ToContent(Press p, double listY) => listY + ContentShift(p);

    static int RowIndexAt(Press p, double contentY)
    {
        for (int i = 0; i < p.Rows.Count; i++)
            if (contentY < p.Tops[i] + p.Heights[i]) return i;
        return p.Rows.Count - 1;
    }

    // ---------------- selection summary ----------------

    string _countText = "";

    void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateHeaderText();

    /// <summary>"N items" normally; "5 selected · 34 min · 1.2 GB" while more than one file is selected.</summary>
    void UpdateHeaderText()
    {
        var files = List.SelectedItems.Cast<Row>().Where(r => r.Item != null).Select(r => r.Item!).Distinct().ToList();
        if (files.Count <= 1) { HeaderText.Text = _countText; return; }
        var parts = new List<string> { L.F("list.selected", "{0} selected", files.Count) };
        double minutes = files.Sum(i => i.Duration?.TotalMinutes ?? 0);
        if (minutes >= 1)
            parts.Add(minutes >= 60 ? L.F("list.hoursMinutes", "{0} h {1} min", (int)(minutes / 60), (int)(minutes % 60))
                                    : L.F("list.minutes", "{0} min", (int)Math.Round(minutes)));
        long bytes = files.Where(i => !i.IsOnline).Sum(i => i.Size);
        if (bytes > 0) parts.Add(bytes >= 1L << 30 ? L.F("playlistview.selection.{} GB", "{0:0.0} GB", bytes / (double)(1L << 30)) : L.F("playlistview.selection.{} MB", "{0:0.0} MB", bytes / (double)(1L << 20)));
        HeaderText.Text = string.Join(" · ", parts);
    }
}
