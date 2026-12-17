using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TierViewer;

/// <summary>Renders the library as a classic tier list picture (a row per tier, a tile per file) and saves it as PNG.</summary>
public static class TierListImage
{
    const int Width = 1280, LabelWidth = 130, TileW = 192, TileH = 108;

    public static void Save(Library library, string path, bool includeUnrated)
    {
        var bg = new SolidColorBrush(Color.FromRgb(0x1B, 0x1E, 0x24));
        var rowBg = new SolidColorBrush(Color.FromRgb(0x25, 0x29, 0x31));
        var text = Brushes.WhiteSmoke;
        var thumbs = new Dictionary<string, BitmapSource?>(StringComparer.OrdinalIgnoreCase);

        var root = new StackPanel { Width = Width, Background = bg };
        root.Children.Add(new TextBlock
        {
            Text = Path.GetFileName(library.Root.TrimEnd('\\', '/')), Foreground = text, FontSize = 28,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(16, 14, 16, 2),
        });
        root.Children.Add(new TextBlock
        {
            Text = L.F("tierlistimage.Tier list · {} rated · {}", "Tier list · {0} rated · {1:yyyy-MM-dd}", library.Items.Count(i => i.Stars != null), DateTime.Now),
            Foreground = Brushes.Gray, FontSize = 14, Margin = new Thickness(16, 0, 16, 12),
        });

        var rows = Config.Tiers.Select(t => (Label: t.Label, Stars: (int?)t.Stars)).ToList();
        if (includeUnrated) rows.Add((L.T("tierlistimage.Unrated", "Unrated"), null));
        foreach (var (label, stars) in rows)
        {
            var items = library.Items.Where(i => i.Stars == stars).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var row = new DockPanel { Background = rowBg, Margin = new Thickness(8, 0, 8, 6), MinHeight = TileH + 34 };
            var tag = new Border
            {
                Width = LabelWidth, Background = Theme.TierBrush(stars),
                Child = new TextBlock
                {
                    Text = label, FontSize = label.Length <= 2 ? 44 : 20, FontWeight = FontWeights.Bold, Foreground = Brushes.Black,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(6),
                },
            };
            DockPanel.SetDock(tag, Dock.Left);
            row.Children.Add(tag);
            var tiles = new WrapPanel { Margin = new Thickness(6, 6, 0, 0) };
            foreach (var item in items) tiles.Children.Add(Tile(item, thumbs, text));
            row.Children.Add(tiles);
            root.Children.Add(row);
        }
        root.Children.Add(new TextBlock
        {
            Text = L.T("tierlistimage.Made with", "Made with ") + AppInfo.Name, Foreground = Brushes.DimGray, FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 4, 16, 10),
        });

        root.Measure(new Size(Width, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        var tmp = path + ".tmp";
        using (var fs = File.Create(tmp)) png.Save(fs);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Save an element already on screen (all of it, also the part scrolled away) as a PNG, on a background.</summary>
    public static void SaveElement(FrameworkElement element, string path, Brush background)
    {
        int w = (int)Math.Ceiling(element.ActualWidth), h = (int)Math.Ceiling(element.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(background, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        var tmp = path + ".tmp";
        using (var fs = File.Create(tmp)) png.Save(fs);
        File.Move(tmp, path, overwrite: true);
    }

    static FrameworkElement Tile(MediaItem item, Dictionary<string, BitmapSource?> cache, Brush text)
    {
        // Comic volumes show their cover page (the spec's "tier list picture with covers").
        if (!cache.TryGetValue(item.FullPath, out var thumb))
            cache[item.FullPath] = thumb = item.IsVolume ? VolumeThumbs.Cover(item, TileW * 2) : Thumbnail(item.FullPath, TileW * 2);
        var face = new Border
        {
            Width = TileW, Height = TileH, Background = Brushes.Black, ClipToBounds = true,
            Child = thumb != null
                ? new Image { Source = thumb, Stretch = Stretch.UniformToFill }
                : new TextBlock
                {
                    Text = Path.GetExtension(item.FullPath).TrimStart('.').ToUpperInvariant(), Foreground = Brushes.Gray, FontSize = 22,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
        };
        var panel = new StackPanel { Width = TileW, Margin = new Thickness(0, 0, 6, 6) };
        panel.Children.Add(face);
        panel.Children.Add(new TextBlock
        {
            Text = Path.GetFileNameWithoutExtension(item.Name), Foreground = text, FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 3, 2, 0),
        });
        return panel;
    }

    // ---------------- Windows Explorer thumbnails ----------------

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SIZE { public int cx, cy; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr bindCtx, [In] ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

    /// <summary>The thumbnail Explorer shows for a file (for a folder: its picture), or null.</summary>
    public static BitmapSource? Thumbnail(string path, int size)
    {
        const int BiggerSizeOk = 0x1, ThumbnailOnly = 0x8;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory);
            try
            {
                if (factory.GetImage(new SIZE { cx = size, cy = size }, BiggerSizeOk | ThumbnailOnly, out var hbm) != 0 || hbm == IntPtr.Zero)
                    return null;
                try
                {
                    var src = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
                finally { DeleteObject(hbm); }
            }
            finally { Marshal.ReleaseComObject(factory); }
        }
        catch (Exception) { return null; }
    }
}
