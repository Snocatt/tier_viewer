using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TierViewer;

/// <summary>
/// Image viewer slice 14, cover tier board: every cover in a row per tier (unrated last). A comic series with 2+
/// volumes is one cover in the series' tier when "Comic series as one line" is on, as in the list. Click selects,
/// 1-5 / 0 rate, Enter or double-click opens, drag a cover onto another row to move it there. Covers are kept in
/// memory only in Privacy mode (no disk cache: <see cref="VolumeThumbs"/>).
/// </summary>
public sealed class CoverBoardWindow : Window
{
    sealed class Entry
    {
        public MediaItem? Item;
        public SeriesNode? Series;
        public required MediaItem Cover;
        public string Name => Series?.Name ?? Path.GetFileNameWithoutExtension(Item!.Name);
        public int? Stars => Series != null ? Series.ListStars : Item!.Stars;
        public string Id => Series?.Id ?? Item!.FullPath;
    }

    const double TileW = 132, ComicH = 186, VideoH = 74;
    readonly Library _library;
    readonly Action<MediaItem> _open;
    readonly StackPanel _rows = new();
    readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    readonly ComboBox _kind = new() { MinWidth = 140, Margin = new Thickness(12, 0, 0, 0) };
    readonly TextBlock _count = new() { Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    readonly Dictionary<string, BitmapSource?> _covers = new();
    readonly List<(Entry Entry, Border Tile)> _tiles = new();
    string? _selected;
    Point _dragStart;

    public CoverBoardWindow(Library library, Action<MediaItem> open)
    {
        _library = library;
        _open = open;
        Title = L.T("board.title", "Cover tier board");
        Width = 1180;
        Height = 820;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "CoverBoard");
        Background = (Brush)Application.Current.FindResource("BgBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");

        bool comics = library.Items.Any(i => i.IsVolume), videos = library.Items.Any(i => !i.IsVolume);
        _kind.Items.Add(L.T("board.comics", "Comics"));
        _kind.Items.Add(L.T("board.videos", "Videos"));
        _kind.Items.Add(L.T("board.all", "All"));
        _kind.SelectedIndex = comics ? 0 : 1;
        _kind.Visibility = comics && videos ? Visibility.Visible : Visibility.Collapsed;
        _kind.SelectionChanged += (_, _) => Build();

        var save = new Button { Content = L.T("board.save", "Save as picture…"), Padding = new Thickness(12, 3, 12, 3), Focusable = false };
        save.Click += (_, _) => SavePicture();
        var header = new DockPanel { Margin = new Thickness(16, 12, 16, 8) };
        DockPanel.SetDock(save, Dock.Right);
        header.Children.Add(save);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(new TextBlock { Text = Path.GetFileName(library.Root.TrimEnd('\\')), FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        left.Children.Add(_kind);
        left.Children.Add(_count);
        header.Children.Add(left);
        var hint = new TextBlock
        {
            Text = L.T("board.hint", "Click selects   ·   1-5 rate, 0 clears   ·   ← → move   ·   Enter or double-click opens   ·   drag a cover to another row"),
            Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 10),
        };
        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(hint, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(hint);
        _scroll.Content = _rows;
        root.Children.Add(_scroll);
        Content = root;
        PreviewKeyDown += OnKey;
        Loaded += (_, _) => Build();
    }

    List<Entry> Entries()
    {
        var items = _library.Items.Where(i => !i.IsOnline && _kind.SelectedIndex switch { 0 => i.IsVolume, 1 => !i.IsVolume, _ => true });
        var list = new List<Entry>();
        var seen = new HashSet<SeriesNode>();
        foreach (var i in items)
        {
            if (Settings.Current.SeriesCollapse && i.Series?.Top is { } top && top.AllVolumes.Skip(1).Any())
            {
                if (seen.Add(top)) list.Add(new Entry { Series = top, Cover = Reading.InOrder(top).FirstOrDefault() ?? i });
            }
            else list.Add(new Entry { Item = i, Cover = i });
        }
        return list;
    }

    void Build()
    {
        double offset = _scroll.VerticalOffset;
        _rows.Children.Clear();
        _tiles.Clear();
        var entries = Entries();
        _count.Text = L.F("board.count", "{0} covers", entries.Count);
        var rows = Config.Tiers.Select(t => (Label: t.Label, Stars: (int?)t.Stars)).Append((L.T("board.unrated", "Unrated"), null));
        foreach (var (label, stars) in rows)
        {
            var mine = entries.Where(e => e.Stars == stars).OrderBy(e => MediaItem.NaturalKey(e.Name), StringComparer.Ordinal).ToList();
            var row = new DockPanel { Background = (Brush)Application.Current.FindResource("PanelBrush"), Margin = new Thickness(12, 0, 12, 6), MinHeight = 90, AllowDrop = true };
            var tag = new Border
            {
                Width = 96, Background = Theme.TierBrush(stars),
                Child = new TextBlock
                {
                    Text = label, FontSize = label.Length <= 2 ? 36 : 16, FontWeight = FontWeights.Bold, Foreground = stars == null ? Brushes.WhiteSmoke : Brushes.Black,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                },
            };
            DockPanel.SetDock(tag, Dock.Left);
            row.Children.Add(tag);
            var wrap = new WrapPanel { Margin = new Thickness(6, 6, 0, 0) };
            foreach (var e in mine) wrap.Children.Add(Tile(e));
            row.Children.Add(wrap);
            int? target = stars;
            row.Drop += (_, ev) => { if (ev.Data.GetData(typeof(Entry)) is Entry e) Rate(e, target); };
            _rows.Children.Add(row);
        }
        _scroll.ScrollToVerticalOffset(offset);
        Select(_tiles.FirstOrDefault(t => t.Entry.Id == _selected).Entry ?? _tiles.FirstOrDefault().Entry, bringIntoView: false);
    }

    Border Tile(Entry e)
    {
        double h = e.Cover.IsVolume ? ComicH : VideoH;
        var image = new Image { Stretch = Stretch.UniformToFill };
        var face = new Grid { Width = TileW, Height = h, Background = Brushes.Black, ClipToBounds = true, Children = { image } };
        if (e.Series != null)
            face.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(4),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = L.F("board.vols", "{0} vols", e.Series.AllVolumes.Count()), Foreground = Brushes.White, FontSize = 11 },
            });
        var panel = new StackPanel { Width = TileW };
        panel.Children.Add(face);
        panel.Children.Add(new TextBlock { Text = e.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 3, 2, 2), ToolTip = e.Series?.Path ?? e.Item!.Name });
        var tile = new Border { Child = panel, BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Margin = new Thickness(0, 0, 6, 6), Background = Brushes.Transparent };
        tile.MouseLeftButtonDown += (_, ev) =>
        {
            Select(e, bringIntoView: false);
            _dragStart = ev.GetPosition(this);
            if (ev.ClickCount == 2) Open(e);
        };
        tile.MouseMove += (_, ev) =>
        {
            if (ev.LeftButton != MouseButtonState.Pressed) return;
            var d = ev.GetPosition(this) - _dragStart;
            if (Math.Abs(d.X) + Math.Abs(d.Y) > 8) DragDrop.DoDragDrop(tile, new DataObject(typeof(Entry), e), DragDropEffects.Move);
        };
        _tiles.Add((e, tile));
        LoadCover(e.Cover, image, (int)(TileW * 2));
        return tile;
    }

    void LoadCover(MediaItem item, Image image, int box)
    {
        if (_covers.TryGetValue(item.FullPath, out var known)) { image.Source = known; return; }
        _ = Task.Run(() => item.IsVolume ? VolumeThumbs.Cover(item, box) : ShellThumb.Get(item.FullPath, box)).ContinueWith(t =>
        {
            var pic = t.IsFaulted ? null : t.Result;
            _covers[item.FullPath] = pic;
            image.Source = pic;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void Select(Entry? e, bool bringIntoView)
    {
        _selected = e?.Id;
        var accent = (Brush)Application.Current.FindResource("AccentBrush");
        foreach (var (entry, tile) in _tiles)
        {
            bool on = entry == e;
            tile.BorderBrush = on ? accent : Brushes.Transparent;
            if (on && bringIntoView) tile.BringIntoView();
        }
    }

    Entry? Selected => _tiles.FirstOrDefault(t => t.Entry.Id == _selected).Entry;

    void Rate(Entry e, int? stars)
    {
        if (e.Stars == stars) return;
        using (_library.Source("manual"))
        {
            if (e.Series != null) _library.RateSeries(e.Series, stars);
            else _library.Rate(e.Item!, stars);
        }
        _selected = e.Id;
        Build();
    }

    void Open(Entry e)
    {
        var item = e.Item ?? (Reading.InOrder(e.Series!).FirstOrDefault(v => !Reading.Finished(v)) ?? e.Cover);
        Close();
        _open(item);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        int index = _tiles.FindIndex(t => t.Entry.Id == _selected);
        int digit = e.Key is >= Key.D0 and <= Key.D9 ? e.Key - Key.D0 : e.Key is >= Key.NumPad0 and <= Key.NumPad9 ? e.Key - Key.NumPad0 : -1;
        if (e.Key == Key.Escape) Close();
        else if (index >= 0 && (digit == 0 || e.Key == Key.Oem3)) Rate(_tiles[index].Entry, null);
        else if (index >= 0 && digit > 0 && Config.ByStars(digit) != null) Rate(_tiles[index].Entry, digit);
        else if (e.Key is Key.Right or Key.Down && _tiles.Count > 0) Select(_tiles[Math.Min(_tiles.Count - 1, index + 1)].Entry, true);
        else if (e.Key is Key.Left or Key.Up && _tiles.Count > 0) Select(_tiles[Math.Max(0, index - 1)].Entry, true);
        else if (e.Key == Key.Enter && index >= 0) Open(_tiles[index].Entry);
        else return;
        e.Handled = true;
    }

    void SavePicture()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("board.saveTitle", "Save the cover tier board as a picture"),
            FileName = Path.GetFileName(_library.Root.TrimEnd('\\')) + " " + L.T("board.fileName", "cover tier list") + ".png",
            Filter = "PNG|*.png", AddToRecent = false,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var keep = Selected;
            Select(null, false);
            try { TierListImage.SaveElement(_rows, dialog.FileName, (Brush)Application.Current.FindResource("BgBrush")); }
            finally { Select(keep, false); }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(this, L.T("board.saveFailed", "Could not save the picture:") + "\n" + ex.Message, AppInfo.Name); }
    }
}
