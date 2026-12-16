using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>Comic volumes in the list: resting the mouse on a volume's row shows its cover beside the mouse
/// (personal mode with pictures on, like the Insight cards; Privacy mode shows none).</summary>
public partial class PlaylistView
{
    Popup? _coverTip;
    Image? _coverImage;
    MediaItem? _coverItem;
    DispatcherTimer? _coverWait;

    void SetupCoverTips()
    {
        _coverImage = new Image { MaxWidth = 180, MaxHeight = 250 };
        _coverTip = new Popup
        {
            PlacementTarget = List, Placement = PlacementMode.MousePoint, HorizontalOffset = 18, VerticalOffset = 12,
            AllowsTransparency = true, IsHitTestVisible = false,
            Child = new Border
            {
                Background = (System.Windows.Media.Brush)FindResource("CardBrush"), BorderBrush = (System.Windows.Media.Brush)FindResource("BorderBrush"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(4), Child = _coverImage,
            },
        };
        _coverWait = new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Background, (_, _) => ShowCover(), Dispatcher);
        _coverWait.Stop();
        List.MouseMove += (_, e) =>
        {
            var item = RowAt(e.OriginalSource)?.Item;
            if (item == _coverItem) return;
            HideCover();
            if (item is not { IsVolume: true } || !Modes.Thumbnails || e.LeftButton == MouseButtonState.Pressed) return;
            _coverItem = item;
            _coverWait.Start();
        };
        List.MouseLeave += (_, _) => HideCover();
        List.PreviewMouseDown += (_, _) => HideCover();
    }

    void HideCover()
    {
        _coverWait?.Stop();
        _coverItem = null;
        if (_coverTip != null) _coverTip.IsOpen = false;
    }

    void ShowCover()
    {
        _coverWait!.Stop();
        if (_coverItem is not { } item) return;
        const int Box = 256;
        if (VolumeThumbs.TryCached(VolumeThumbs.Key(item, 0, Box), out var hit)) { Open(hit); return; }
        _ = Task.Run(() => VolumeThumbs.Cover(item, Box)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (_coverItem == item) Open(t.IsCompletedSuccessfully ? t.Result : null);
        }));

        void Open(System.Windows.Media.Imaging.BitmapSource? pic)
        {
            if (pic == null || _coverTip == null || _coverImage == null) return;
            _coverImage.Source = pic;
            _coverTip.IsOpen = false; // reopen at the mouse
            _coverTip.IsOpen = true;
        }
    }
}
