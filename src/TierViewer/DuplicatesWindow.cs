using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>Exact copies in the library (same content fingerprint), with a way to recycle the extra copies.</summary>
public sealed class DuplicatesWindow : Window
{
    readonly Library _library;
    readonly Action<MediaItem> _recycle;
    readonly StackPanel _groups = new() { Margin = new Thickness(14, 0, 14, 0) };
    readonly TextBlock _summary = new() { Margin = new Thickness(14, 12, 14, 8), TextWrapping = TextWrapping.Wrap };
    readonly Button _recycleButton = new() { Content = L.T("duplicates.Move checked to the Recycle Bin", "Move checked to the Recycle Bin"), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 3, 10, 3) };
    readonly Dictionary<CheckBox, MediaItem> _checks = new();
    readonly Brush _muted = (Brush)Application.Current.FindResource("MutedBrush");

    public DuplicatesWindow(Library library, Action<MediaItem> recycle)
    {
        _library = library;
        _recycle = recycle;
        Title = L.T("duplicates.Find duplicates", "Find duplicates");
        Width = 820;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "Duplicates");
        ShowInTaskbar = false;
        Ui.Dress(this);

        var pick = new Button { Content = L.T("duplicates.Check all but one in each group", "Check all but one in each group"), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 3, 10, 3) };
        pick.ToolTip = L.T("duplicates.Keeps the best-rated copy (or the first one) of", "Keeps the best-rated copy (or the first one) of each group");
        pick.Click += (_, _) => CheckExtras();
        _recycleButton.Click += (_, _) => RecycleChecked();
        var close = new Button { Content = L.T("duplicates.Close", "Close"), IsCancel = true, MinWidth = 90 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 8, 14, 14) };
        buttons.Children.Add(pick);
        buttons.Children.Add(_recycleButton);
        buttons.Children.Add(close);

        var root = new DockPanel();
        DockPanel.SetDock(_summary, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(_summary);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = _groups, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Fill();
    }

    List<List<MediaItem>> FindGroups()
    {
        return _library.Items.Where(i => i.Fingerprint != null)
            .GroupBy(i => i.Fingerprint!)
            .Where(g => g.Count() > 1)
            .Select(g => g.OrderByDescending(i => i.Stars ?? Config.UnratedRank).ThenBy(i => i.FullPath, StringComparer.OrdinalIgnoreCase).ToList())
            .OrderByDescending(g => g[0].Size)
            .ToList();
    }

    async void Fill()
    {
        // Files the background scan has not reached yet are hashed here, off the UI thread.
        var missing = _library.Items.Where(i => i.Fingerprint == null).ToList();
        if (missing.Count > 0)
        {
            _summary.Text = L.F("duplicates.Reading {} files...", "Reading {0} files...", missing.Count);
            Cursor = Cursors.AppStarting;
            var found = await Task.Run(() => missing
                .Select(i => (Item: i, Fp: File.Exists(i.FullPath) ? Fingerprint.Compute(i.FullPath) : null)).ToList());
            foreach (var (item, fp) in found) item.Fingerprint ??= fp;
            Cursor = null;
        }
        var groups = FindGroups();

        _groups.Children.Clear();
        _checks.Clear();
        long wasted = groups.Sum(g => g[0].Size * (g.Count - 1));
        _summary.Text = groups.Count == 0
            ? L.T("duplicates.No duplicates: every file in this library has di", "No duplicates: every file in this library has different content.")
            : L.F("duplicates.{} files have exact copies ({} extra, {}). Copie", "{0} files have exact copies ({1} extra, {2}). Copies are found by content, so renamed copies count too. Re-encoded versions of a video are not found.", groups.Count, groups.Sum(g => g.Count - 1), Size(wasted));

        foreach (var group in groups)
        {
            var box = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            box.Children.Add(new TextBlock
            {
                Text = L.F("duplicates.{} copies · {}", "{0} copies · {1}", group.Count, group[0].SizeText), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4),
            });
            foreach (var item in group)
            {
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var check = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                check.Checked += (_, _) => UpdateButton();
                check.Unchecked += (_, _) => UpdateButton();
                _checks[check] = item;
                DockPanel.SetDock(check, Dock.Left);
                row.Children.Add(check);
                var tier = new TextBlock
                {
                    Text = item.Stars != null ? item.TierLabel : L.T("list.unrated", "unrated"), Width = 70, Foreground = Theme.TierBrush(item.Stars),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                DockPanel.SetDock(tier, Dock.Right);
                row.Children.Add(tier);
                var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                text.Inlines.Add(new System.Windows.Documents.Run(item.Name));
                text.Inlines.Add(new System.Windows.Documents.Run("   " + Path.GetDirectoryName(item.FullPath)) { Foreground = _muted });
                text.ToolTip = item.FullPath;
                row.Children.Add(text);
                box.Children.Add(row);
            }
            _groups.Children.Add(box);
        }
        UpdateButton();
    }

    void CheckExtras()
    {
        foreach (var (check, item) in _checks)
        {
            // Groups are sorted best-rated first: keep the first of each group.
            var group = _checks.Values.Where(i => i.Fingerprint == item.Fingerprint).ToList();
            check.IsChecked = group.IndexOf(item) > 0;
        }
    }

    void UpdateButton()
    {
        int n = _checks.Keys.Count(c => c.IsChecked == true);
        _recycleButton.IsEnabled = n > 0;
        _recycleButton.Content = n > 0 ? L.F("duplicates.Move {} checked to the Recycle Bin", "Move {0} checked to the Recycle Bin", n) : L.T("duplicates.Move checked to the Recycle Bin", "Move checked to the Recycle Bin");
    }

    void RecycleChecked()
    {
        var items = _checks.Where(p => p.Key.IsChecked == true).Select(p => p.Value).ToList();
        if (items.Count == 0) return;
        // Never leave a group with no copy at all.
        foreach (var group in items.GroupBy(i => i.Fingerprint))
            if (_library.Items.Count(i => i.Fingerprint == group.Key) <= group.Count())
            {
                MessageBox.Show(this, L.T("duplicates.Keep at least one copy of each file.", "Keep at least one copy of each file."), Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        if (MessageBox.Show(this, L.F("duplicates.Move {} files to the Recycle Bin?", "Move {0} files to the Recycle Bin?", items.Count), Title, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        foreach (var item in items)
        {
            // Pass a rating on to a kept copy that has none.
            if (item.Stars is { } stars)
                foreach (var keep in _library.Items.Where(i => i.Fingerprint == item.Fingerprint && i.Stars == null && !items.Contains(i)))
                    using (_library.Source("duplicates")) _library.Rate(keep, stars);
            _recycle(item);
        }
        Dispatcher.BeginInvoke(Fill, System.Windows.Threading.DispatcherPriority.Background);
    }

    static string Size(long bytes) =>
        bytes >= 1L << 30 ? L.F("duplicates.{} GB", "{0:0.0} GB", bytes / (double)(1L << 30)) : L.F("duplicates.{} MB", "{0:0.0} MB", bytes / (double)(1L << 20));
}
