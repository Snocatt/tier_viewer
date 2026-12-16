using System.IO;
using System.Security.Cryptography;
using System.Text;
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
    public static BitmapSource? Get(string key, int box, Func<(byte[]? Bytes, string Name)> read)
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
                pic = bytes == null ? null : PageDecoder.Decode(bytes, name, box, box);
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
    public static BitmapSource? Cover(MediaItem item, int box) => Get(Key(item, item.CoverPage ?? 0, box), box, () => FirstPage(item));

    static (byte[]?, string) FirstPage(MediaItem item)
    {
        try
        {
            if (item.IsFolder)
            {
                var pages = Volumes.FolderPages(item.FullPath);
                var first = pages.ElementAtOrDefault(item.CoverPage ?? 0) ?? pages.FirstOrDefault();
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
            int at = item.CoverPage is { } c && c < book.Pages.Count ? c : 0;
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
