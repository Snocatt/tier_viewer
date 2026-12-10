using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace TierViewer;

/// <summary>The playlist: a sortable list of items. Playback follows the order shown here.</summary>
public partial class PlaylistView : UserControl
{
    // Column header text -> property to sort by.
    static readonly Dictionary<string, string> SortKeys = new()
    {
        ["#"] = nameof(MediaItem.Number),
        ["Name"] = nameof(MediaItem.Name),
        ["Time"] = nameof(MediaItem.Duration),
        ["Size"] = nameof(MediaItem.Size),
        ["Modified"] = nameof(MediaItem.Modified),
    };

    public ObservableCollection<MediaItem> Items { get; } = new();
    readonly ICollectionView _view;

    /// <summary>The user asked to play this item (double-click or Enter).</summary>
    public event Action<MediaItem>? PlayRequested;
    public event Action? DetachToggleRequested;

    public PlaylistView()
    {
        InitializeComponent();
        List.ItemsSource = Items;
        _view = CollectionViewSource.GetDefaultView(Items);
    }

    public bool IsDetached
    {
        set => DetachButton.Content = value ? "Attach" : "Detach";
    }

    public void SetItems(IEnumerable<MediaItem> items)
    {
        Items.Clear();
        foreach (var item in items) Items.Add(item);
        HeaderText.Text = $"Playlist — {Items.Count} items";
    }

    /// <summary>Items in the order currently shown.</summary>
    public List<MediaItem> OrderedItems() => _view.Cast<MediaItem>().ToList();

    public void ShowCurrent(MediaItem item)
    {
        foreach (var i in Items) i.IsPlaying = ReferenceEquals(i, item);
        List.SelectedItem = item;
        List.ScrollIntoView(item);
    }

    void Header_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column.Header: string header } ||
            !SortKeys.TryGetValue(header, out var key)) return;

        // Click a title to sort, click it again to reverse.
        var current = _view.SortDescriptions.FirstOrDefault();
        var direction = current.PropertyName == key && current.Direction == ListSortDirection.Ascending
            ? ListSortDirection.Descending : ListSortDirection.Ascending;
        _view.SortDescriptions.Clear();
        _view.SortDescriptions.Add(new SortDescription(key, direction));
    }

    void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is MediaItem item) PlayRequested?.Invoke(item);
    }

    void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && List.SelectedItem is MediaItem item)
        {
            PlayRequested?.Invoke(item);
            e.Handled = true;
        }
    }

    void DetachButton_Click(object sender, RoutedEventArgs e) => DetachToggleRequested?.Invoke();
}
