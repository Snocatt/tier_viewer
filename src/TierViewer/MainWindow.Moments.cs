using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace TierViewer;

/// <summary>Favourite moments: c marks the current position; marks sit on the seek bar, hovering one shows its picture.</summary>
public partial class MainWindow
{
    static readonly Brush MomentBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x5F, 0xA8));
    const double ThumbInset = 7; // half the seek bar's thumb: where the track starts and ends
    readonly Popup _momentPopup = new() { AllowsTransparency = true, Placement = PlacementMode.Top, StaysOpen = true };
    readonly Image _momentImage = new() { Width = 176, Stretch = Stretch.Uniform };
    readonly TextBlock _momentTime = new() { Foreground = Brushes.White, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
    bool _momentPopupBuilt;

    static string MomentDir => System.IO.Path.Combine(
        AppInfo.DataDir, "moments");

    internal static string MomentFile(MediaItem item, double t)
    {
        var id = item.Fingerprint ?? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.Key)))[..32];
        id = id.Replace("v1:", "").Replace(':', '_'); // online videos: "yt:id"
        return System.IO.Path.Combine(MomentDir, $"{id}_{(long)Math.Round(t * 1000)}.jpg");
    }

    void AddMoment()
    {
        if (ReaderOpen && !_homeVisible) { ToggleFavouritePage(); return; }
        if (_mpv == null || _current is not { } item) { Osd(L.T("main.moments.Play something first", "Play something first")); return; }
        var t = Math.Round(_timePos, 2);
        var list = CentralDb.Current.MomentsOf(item).ToList();
        // c again near a mark (within 2 s) takes it off.
        if (list.Where(m => Math.Abs(m - t) <= 2).OrderBy(m => Math.Abs(m - t)).Cast<double?>().FirstOrDefault() is { } near)
        {
            RemoveMoment(item, near);
            return;
        }
        list.Add(t);
        CentralDb.Current.SetMoments(item, list);
        CentralDb.Current.SaveIfChanged();
        Osd(L.F("main.moments.♥ Favourite moment {} ({} in this file)", "♥ Favourite moment {0}  ({1} in this file)", FormatTime(t, _duration), list.Count));
        DrawMoments();

        // A small picture for the hover preview (videos only).
        if (_videoW is > 0)
        {
            var file = MomentFile(item, t);
            try
            {
                Directory.CreateDirectory(MomentDir);
                _mpv.Command("screenshot-to-file", file, "video");
                _ = Task.Run(() => ShrinkPicture(file));
            }
            catch { }
        }
    }

    static void ShrinkPicture(string file)
    {
        try
        {
            for (int i = 0; i < 20 && !File.Exists(file); i++) Thread.Sleep(100);
            var img = new BitmapImage();
            using (var fs = File.OpenRead(file))
            {
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.DecodePixelWidth = 352;
                img.StreamSource = fs;
                img.EndInit();
            }
            var enc = new JpegBitmapEncoder { QualityLevel = 82 };
            enc.Frames.Add(BitmapFrame.Create(img));
            var tmp = file + ".tmp";
            using (var fs = File.Create(tmp)) enc.Save(fs);
            File.Move(tmp, file, overwrite: true);
        }
        catch { }
    }

    void RemoveNearestMoment()
    {
        if (ReaderOpen && !_homeVisible) { RemoveNearestFavourite(); return; }
        if (_current is not { } item) return;
        var list = CentralDb.Current.MomentsOf(item).ToList();
        if (list.Count == 0) { Osd(L.T("main.moments.No favourite moments in this file", "No favourite moments in this file")); return; }
        var nearest = list.OrderBy(m => Math.Abs(m - _timePos)).First();
        if (Math.Abs(nearest - _timePos) > 10) { Osd(L.T("main.moments.No favourite moment within 10 seconds", "No favourite moment within 10 seconds")); return; }
        RemoveMoment(item, nearest);
    }

    void RemoveMoment(MediaItem item, double t)
    {
        var list = CentralDb.Current.MomentsOf(item).Where(m => Math.Abs(m - t) > 0.001).ToList();
        CentralDb.Current.SetMoments(item, list);
        CentralDb.Current.SaveIfChanged();
        try { File.Delete(MomentFile(item, t)); } catch { }
        Osd(L.F("main.moments.Favourite moment removed ({} left)", "Favourite moment removed ({0} left)", list.Count));
        _momentPopup.IsOpen = false;
        DrawMoments();
    }

    void SeekSlider_SizeChanged(object sender, SizeChangedEventArgs e) => DrawMoments();

    void DrawMoments()
    {
        MomentLayer.Children.Clear();
        int count = _current is { } now ? CentralDb.Current.MomentsOf(now).Count : 0;
        MomentButton.ToolTip = WithKey("Mark a favourite moment", "moment") + (count > 0 ? L.F("main.moments.. This file has {}", ". This file has {0}", count) : "");
        UpdateFileStats();
        double width = SeekSlider.ActualWidth - 2 * ThumbInset;
        double mid = SeekSlider.ActualHeight / 2;
        if (width <= 0) return;
        if (ReaderOpen) { DrawFavouritePages(width, mid); return; }
        if (_current is not { } item || _duration <= 0) return;
        foreach (var t in CentralDb.Current.MomentsOf(item))
        {
            // A 4 px mark inside a wider see-through box, so it is easy to hit (right-click removes it).
            var mark = new Border
            {
                Width = 12, Height = 18, Background = Brushes.Transparent, Cursor = Cursors.Hand,
                Child = new Rectangle { Width = 4, Height = 14, RadiusX = 2, RadiusY = 2, Fill = MomentBrush },
            };
            Canvas.SetLeft(mark, ThumbInset + width * Math.Clamp(t / _duration, 0, 1) - 6);
            Canvas.SetTop(mark, mid - 9);
            double at = t;
            mark.MouseEnter += (_, _) => ShowMomentPreview(mark, item, at);
            mark.MouseLeave += (_, _) => _momentPopup.IsOpen = false;
            mark.MouseLeftButtonDown += (_, e) => { e.Handled = true; try { _mpv?.Command("seek", at.ToString(CultureInfo.InvariantCulture), "absolute+exact"); } catch { } };
            mark.MouseRightButtonDown += (_, e) => { e.Handled = true; RemoveMoment(item, at); };
            MomentLayer.Children.Add(mark);
        }
    }

    void ShowMomentPreview(FrameworkElement mark, MediaItem item, double t)
    {
        if (!_momentPopupBuilt)
        {
            var stack = new StackPanel();
            stack.Children.Add(_momentImage);
            stack.Children.Add(_momentTime);
            _momentPopup.Child = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x12, 0x14, 0x18)), CornerRadius = new CornerRadius(4),
                Padding = new Thickness(3), BorderBrush = MomentBrush, BorderThickness = new Thickness(1), Child = stack,
            };
            _momentPopupBuilt = true;
        }
        var file = MomentFile(item, t);
        _momentImage.Source = null;
        _momentImage.Visibility = Visibility.Collapsed;
        if (File.Exists(file))
        {
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.DecodePixelWidth = 176;
                img.UriSource = new Uri(file);
                img.EndInit();
                _momentImage.Source = img;
                _momentImage.Visibility = Visibility.Visible;
            }
            catch { }
        }
        _momentTime.Text = "♥ " + FormatTime(t, _duration) + L.T("main.moments.(click: jump · right-click: remove)", "   (click: jump · right-click: remove)");
        _momentPopup.PlacementTarget = mark;
        _momentPopup.HorizontalOffset = -(_momentImage.Visibility == Visibility.Visible ? 88 : 60);
        _momentPopup.VerticalOffset = -6;
        _momentPopup.IsOpen = true;
    }
}
