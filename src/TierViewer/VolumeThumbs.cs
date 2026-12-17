using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;

namespace TierViewer;

/// <summary>
/// Small pictures of comic pages: volume covers (list, Insight home) and page thumbnails (slider, page grid).
/// Always kept in memory for this run; in personal mode also on disk in %LOCALAPPDATA%\TierPlayer\thumbs so they
/// come back at once next time. In Privacy mode nothing is written to disk (docs/image-viewer, decision 5).
/// Archives are never unpacked to disk. Slow calls: use off the UI thread.
/// </summary>
public static class VolumeThumbs
{
    static readonly Dictionary<string, BitmapSource?> Memory = new();
    static readonly SemaphoreSlim Throttle = new(2);

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Id, "thumbs");

    /// <summary>Remembered already (no work needed)?</summary>
    public static bool TryCached(string key, out BitmapSource? picture)
    {
        lock (Memory) return Memory.TryGetValue(key, out picture);
    }

    /// <summary>The cache key of a page picture: the volume's library key (name and size), the page and the box.</summary>
    public static string Key(MediaItem item, int page, int box) => $"{item.Key}|{item.FullPath}|{page}|{box}";

    /// <summary>A page picture no larger than <paramref name="box"/> square device pixels. <paramref name="read"/>
    /// gives the page's bytes and its file name (only called when the picture isn't cached).</summary>
    public static BitmapSource? Get(string key, int box, Func<(byte[]? Bytes, string Name)> read,
        Func<BitmapSource, BitmapSource>? after = null, int decodeBox = 0)
    {
        if (TryCached(key, out var hit)) return hit;
        Throttle.Wait();
        try
        {
            if (TryCached(key, out hit)) return hit;
            var file = Modes.Private ? null : Path.Combine(Dir, Hash(key) + ".jpg");
            BitmapSource? pic = file != null ? LoadFile(file) : null;
            if (pic == null)
            {
                var (bytes, name) = read();
                pic = bytes == null ? null : PageDecoder.Decode(bytes, name, decodeBox > 0 ? decodeBox : box, decodeBox > 0 ? decodeBox : box);
                if (pic != null && after != null) pic = after(pic);
                if (pic != null && file != null) SaveFile(pic, file);
            }
            lock (Memory)
            {
                if (Memory.Count > 2000) Memory.Clear(); // a rough cap; pictures are small (about 30-60 KB each)
                Memory[key] = pic;
            }
            return pic;
        }
        finally { Throttle.Release(); }
    }

    /// <summary>The cover (first page) of a volume, for lists and cards. Locked archives with no password typed
    /// this run have none.</summary>
    public static BitmapSource? Cover(MediaItem item, int box)
    {
        if (ParseCrop(item.CoverCrop) is not { } crop)
            return Get(Key(item, item.CoverPage ?? 0, box), box, () => FirstPage(item));
        // A part of the page: decode the page so that the part comes out about box big, then cut it out.
        int big = (int)Math.Min(8000, box / Math.Max(0.05, Math.Max(crop.Width, crop.Height)));
        return Get(Key(item, item.CoverPage ?? 0, box) + "|" + item.CoverCrop, box, () => FirstPage(item), pic => Crop(pic, crop), big);
    }

    /// <summary>"x,y,w,h" shares of a picture (invariant culture), or null.</summary>
    public static Rect? ParseCrop(string text)
    {
        var parts = text.Split(',');
        if (parts.Length != 4) return null;
        var v = new double[4];
        for (int i = 0; i < 4; i++)
            if (!double.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i])) return null;
        var r = new Rect(v[0], v[1], v[2], v[3]);
        r.Intersect(new Rect(0, 0, 1, 1));
        return r.IsEmpty || r.Width <= 0 || r.Height <= 0 ? null : r;
    }

    public static string FormatCrop(Rect r) => string.Join(",", new[] { r.X, r.Y, r.Width, r.Height }
        .Select(d => Math.Round(d, 4).ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>The part <paramref name="share"/> (shares 0-1) of a picture.</summary>
    public static BitmapSource Crop(BitmapSource pic, Rect share)
    {
        int x = (int)Math.Floor(share.X * pic.PixelWidth), y = (int)Math.Floor(share.Y * pic.PixelHeight);
        int w = Math.Clamp((int)Math.Round(share.Width * pic.PixelWidth), 1, pic.PixelWidth - Math.Min(x, pic.PixelWidth - 1));
        int h = Math.Clamp((int)Math.Round(share.Height * pic.PixelHeight), 1, pic.PixelHeight - Math.Min(y, pic.PixelHeight - 1));
        x = Math.Min(x, pic.PixelWidth - 1); y = Math.Min(y, pic.PixelHeight - 1);
        var cut = new CroppedBitmap(pic, new Int32Rect(x, y, w, h));
        // A copy of its own, so the whole page isn't kept in memory behind it.
        var copy = new WriteableBitmap(cut);
        copy.Freeze();
        return copy;
    }

    static (byte[]?, string) FirstPage(MediaItem item) => ReadPage(item, item.CoverPage ?? 0);

    /// <summary>Number of pages of a volume (reads the folder or archive when not known yet; 0 = unknown).</summary>
    public static int PageCount(MediaItem item)
    {
        if (item.Pages is { } n) return n;
        try { return item.IsFolder ? Volumes.FolderPages(item.FullPath).Count : Volumes.ArchivePages(item.FullPath) ?? 0; }
        catch (Exception) { return 0; }
    }

    /// <summary>A page picture at about <paramref name="box"/> px, decoded fresh (not cached: used for big pictures).</summary>
    public static BitmapSource? DecodePage(MediaItem item, int at, int box)
    {
        var (bytes, name) = ReadPage(item, at);
        return bytes == null ? null : PageDecoder.Decode(bytes, name, box, box);
    }

    /// <summary>The bytes and file name of page <paramref name="at"/> (0-based; out of range: the first).</summary>
    public static (byte[]?, string) ReadPage(MediaItem item, int at)
    {
        try
        {
            if (item.IsFolder)
            {
                var pages = Volumes.FolderPages(item.FullPath);
                var first = pages.ElementAtOrDefault(at) ?? pages.FirstOrDefault();
                return first == null ? (null, "") : (File.ReadAllBytes(first.FullName), first.Name);
            }
            if (item.IsPicture) return (File.ReadAllBytes(item.FullPath), item.Name);
            var result = ArchiveBook.Open(item.FullPath, null, out var book);
            foreach (var pw in ArchiveBook.KnownPasswords.ToList())
            {
                if (result == ArchiveBook.Result.Ok) break;
                result = ArchiveBook.Open(item.FullPath, pw, out book);
            }
            if (result != ArchiveBook.Result.Ok || book == null) return (null, "");
            if (at < 0 || at >= book.Pages.Count) at = 0;
            using (book) return book.Pages.Count == 0 ? (null, "") : (book.Read(at), Path.GetFileName(book.Pages[at]));
        }
        catch (Exception) { return (null, ""); }
    }

    static BitmapSource? LoadFile(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.StreamSource = new MemoryStream(File.ReadAllBytes(file));
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception) { return null; }
    }

    static void SaveFile(BitmapSource pic, string file)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
            encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(pic, System.Windows.Media.PixelFormats.Bgr24, null, 0)));
            var temp = file + ".tmp";
            using (var fs = File.Create(temp)) encoder.Save(fs);
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception) { }
    }

    static string Hash(string key) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..20].ToLowerInvariant();

    /// <summary>Delete the disk cache (Privacy mode turned on, or a clean-up).</summary>
    public static void ClearDisk()
    {
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true); } catch (Exception) { }
    }
}
