using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;

namespace TierViewer;

/// <summary>
/// Decodes one comic page to a frozen bitmap no larger than the screen area it is shown in (high-quality reduce
/// at decode time keeps memory low and screentone moiré down). JPG, PNG, GIF, BMP and TIFF go through Windows
/// (WIC), and WebP too when Windows has its codec; AVIF, JPEG XL and HEIC, and anything Windows fails on, go
/// through Magick.NET.
/// Safe to call from any thread.
/// </summary>
public static class PageDecoder
{
    static readonly HashSet<string> WicExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", // WebP: Windows 10/11 ship a codec; Magick.NET if not
      ".ico", ".jxr", ".wdp", ".hdp" };

    /// <summary>Timing lines go here when the TIERP_READER_LOG environment variable names a file (size and speed checks).</summary>
    static readonly string? LogPath = Environment.GetEnvironmentVariable("TIERP_READER_LOG");

    /// <summary>A timing line for the reader log (page turns, pictures reaching the screen); nothing without TIERP_READER_LOG.</summary>
    public static void Log(string what)
    {
        if (LogPath == null) return;
        try { lock (WicExtensions) File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff}\t{what}\n"); }
        catch (IOException) { }
    }

    static long _churn; // bytes of picture memory used and let go since the last clean-up

    /// <summary>Decoding leaves large blocks behind (the full-size picture, copies made on the way) that .NET only
    /// frees at its next full clean-up; on a PC with a lot of memory that can be a gigabyte later. Count them, and
    /// clean up in the background once a lot has piled up.</summary>
    static void Used(long bytes)
    {
        if (Interlocked.Add(ref _churn, bytes) > 300_000_000) Tidy(thorough: false);
    }

    /// <summary>Hand unused picture memory back to Windows. <paramref name="thorough"/> (when idle): also packs what
    /// is left; otherwise a light pass that does not hold up decoding.</summary>
    public static void Tidy(bool thorough)
    {
        if (Interlocked.Read(ref _churn) < (thorough ? 40_000_000 : 300_000_000)) return;
        Interlocked.Exchange(ref _churn, 0);
        Task.Run(() =>
        {
            if (thorough)
            {
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect();
                GC.WaitForPendingFinalizers(); // pictures WPF holds outside .NET memory
                GC.Collect();
            }
            else GC.Collect(2, GCCollectionMode.Forced, blocking: false);
            Mark(thorough ? "memory handed back (idle)" : "memory handed back");
        });
    }

    /// <summary>A start-up timing line: milliseconds since the process started (reader log only).</summary>
    public static void Mark(string what)
    {
        if (LogPath == null) return;
        using var me = Process.GetCurrentProcess();
        Log($"start\t{(DateTime.Now - me.StartTime).TotalMilliseconds:0} ms\t{what}\tprivate {me.PrivateMemorySize64 >> 20} MB, .NET in use {GC.GetTotalMemory(false) >> 20} MB, .NET held {GC.GetGCMemoryInfo().TotalCommittedBytes >> 20} MB");
    }

    /// <summary>The page in <paramref name="bytes"/>, reduced to fit <paramref name="maxW"/> x <paramref name="maxH"/>
    /// device pixels (never enlarged). Null when no decoder can read it.</summary>
    public static BitmapSource? Decode(byte[] bytes, string name, int maxW, int maxH)
    {
        var clock = Stopwatch.StartNew();
        string how = "wic";
        BitmapSource? result = null;
        if (WicExtensions.Contains(Path.GetExtension(name)))
        {
            try { result = Wic(bytes, maxW, maxH); }
            catch (Exception) { result = null; }
        }
        if (result == null)
        {
            how = "magick";
            try { result = Magick(bytes, name, maxW, maxH); }
            catch (Exception) { result = null; }
        }
        if (LogPath != null)
        {
            try
            {
                File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff}\t{how}\t{clock.ElapsedMilliseconds} ms\t{bytes.Length / 1024} KB\t" +
                    $"{result?.PixelWidth}x{result?.PixelHeight}\t{name}\n");
            }
            catch (IOException) { }
        }
        return result;
    }

    /// <summary>A page's picture size from its first bytes (the header), without decoding it; (0, 0) when unknown.</summary>
    public static (int W, int H) Measure(byte[] bytes, string name)
    {
        if (WicExtensions.Contains(Path.GetExtension(name)))
        {
            try
            {
                var frame = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                return Orientation(frame) >= 5 ? (frame.PixelHeight, frame.PixelWidth) : (frame.PixelWidth, frame.PixelHeight);
            }
            catch (Exception) { }
        }
        try
        {
            MagickSafe.Ready();
            var info = Hint(name) is { } format ? new MagickImageInfo(bytes, new MagickReadSettings { Format = format }) : new MagickImageInfo(bytes);
            return ((int)info.Width, (int)info.Height);
        }
        catch (Exception) { return (0, 0); }
    }

    /// <summary>The page with brightness and contrast changed (-100 to 100 each, 0: as it is), like the video's
    /// picture settings. Only the copy on screen changes, never the file.</summary>
    public static BitmapSource Adjust(BitmapSource page, int brightness, int contrast)
    {
        if (brightness == 0 && contrast == 0) return page;
        var lut = new byte[256];
        double gain = (100 + contrast) / 100.0, lift = brightness * 2.55;
        for (int v = 0; v < 256; v++) lut[v] = (byte)Math.Clamp(Math.Round((v - 127.5) * gain + 127.5 + lift), 0, 255);
        BitmapSource src = page.Format == PixelFormats.Bgra32 ? page : new FormatConvertedBitmap(page, PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight, stride = w * 4;
        var pixels = new byte[stride * h];
        src.CopyPixels(pixels, stride, 0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = lut[pixels[i]];
            pixels[i + 1] = lut[pixels[i + 1]];
            pixels[i + 2] = lut[pixels[i + 2]];
        }
        var result = BitmapSource.Create(w, h, page.DpiX, page.DpiY, PixelFormats.Bgra32, null, pixels, stride);
        result.Freeze();
        return result;
    }

    /// <summary>The most pixels one decoded page may have (400 MB as BGRA). Past about 500 million pixels Windows cannot
    /// hold a picture in one piece at all; a very large scan zoomed to its own size is shown at this size instead.</summary>
    const double MaxPixels = 100e6;

    static double Scale(int w, int h, int maxW, int maxH)
    {
        if (w <= 0 || h <= 0) return 1;
        double s = maxW <= 0 || maxH <= 0 ? 1 : Math.Min(1, Math.Min((double)maxW / w, (double)maxH / h));
        return Math.Min(s, Math.Sqrt(MaxPixels / ((double)w * h)));
    }

    /// <summary>How the camera held the picture (EXIF orientation 1-8; 1: upright). Windows does not turn pictures itself.</summary>
    static int Orientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is not BitmapMetadata meta) return 1;
            foreach (var query in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}", "/app1/{ushort=0}/{ushort=274}" })
                if (meta.ContainsQuery(query) && meta.GetQuery(query) is ushort o && o is >= 1 and <= 8) return o;
        }
        catch (Exception) { }
        return 1;
    }

    /// <summary>The picture turned upright for EXIF orientation <paramref name="o"/>.</summary>
    static BitmapSource Upright(BitmapSource image, int o)
    {
        var m = o switch
        {
            2 => new Matrix(-1, 0, 0, 1, 0, 0),  // mirrored
            3 => new Matrix(-1, 0, 0, -1, 0, 0), // upside down
            4 => new Matrix(1, 0, 0, -1, 0, 0),
            5 => new Matrix(0, 1, 1, 0, 0, 0),
            6 => new Matrix(0, 1, -1, 0, 0, 0),  // turn a quarter clockwise
            7 => new Matrix(0, -1, -1, 0, 0, 0),
            8 => new Matrix(0, -1, 1, 0, 0, 0),  // turn a quarter anticlockwise
            _ => Matrix.Identity,
        };
        if (m.IsIdentity) return image;
        var turned = new TransformedBitmap(image, new MatrixTransform(m));
        var copy = new WriteableBitmap(turned); // one plain bitmap, so drawing does not redo the turn
        copy.Freeze();
        return copy;
    }

    static BitmapSource Wic(byte[] bytes, int maxW, int maxH)
    {
        var frame = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        int turn = Orientation(frame);
        if (turn >= 5) (maxW, maxH) = (maxH, maxW); // lying on its side in the file: the box is for the upright picture
        double s = Scale(frame.PixelWidth, frame.PixelHeight, maxW, maxH);
        var image = new BitmapImage();
        var source = new Detachable(bytes);
        image.BeginInit();
        image.StreamSource = source;
        image.CacheOption = BitmapCacheOption.OnLoad;
        // Decode straight to the shown size (WIC's reducing scaler); keeps the aspect ratio when only the width is set.
        if (s < 1) image.DecodePixelWidth = Math.Max(1, (int)Math.Round(frame.PixelWidth * s));
        image.EndInit();
        image.Freeze();
        source.Detach(); // the picture is decoded: without this every cached page would keep its whole file in memory
        Used(bytes.Length + image.PixelWidth * 4L * image.PixelHeight);
        return Upright(image, turn);
    }

    /// <summary>A read-only stream over a page's bytes that can let go of them: a BitmapImage keeps its StreamSource
    /// for as long as it lives, even after it has decoded everything.</summary>
    sealed class Detachable(byte[] bytes) : Stream
    {
        byte[]? _bytes = bytes;
        readonly long _length = bytes.Length;
        long _at;

        public void Detach() => _bytes = null;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position { get => _at; set => _at = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_bytes is not { } b || _at >= b.Length) return 0;
            int n = (int)Math.Min(count, b.Length - _at);
            Buffer.BlockCopy(b, (int)_at, buffer, offset, n);
            _at += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) =>
            _at = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _at + offset, _ => _length + offset };
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>The format to read a file as, from its name, for types Magick cannot tell from the bytes alone: TGA has
    /// no signature, and camera raw files look like TIFF (read that way, only their small preview shows).</summary>
    static MagickFormat? Hint(string name)
    {
        var ext = Path.GetExtension(name).TrimStart('.');
        if (ext.Equals("tga", StringComparison.OrdinalIgnoreCase)) return MagickFormat.Tga;
        if (Volumes.RawExtensions.Contains("." + ext) && Enum.TryParse<MagickFormat>(ext, ignoreCase: true, out var raw)) return raw;
        return null;
    }

    static MagickImage Read(byte[] bytes, string name)
    {
        MagickSafe.Ready();
        if (Hint(name) is { } format)
            try { return new MagickImage(bytes, new MagickReadSettings { Format = format }); }
            catch (MagickException) { } // a wrong extension: let Magick look at the bytes
        return new MagickImage(bytes);
    }

    static BitmapSource Magick(byte[] bytes, string name, int maxW, int maxH)
    {
        using var image = Read(bytes, name);
        image.AutoOrient();
        // A colour profile (wide-gamut or CMYK scans): convert to sRGB so colours look as meant. WIC does this itself.
        // A profile that says it is sRGB already needs nothing (JPEG XL files carry one; converting costs 40 ms a page).
        var profile = image.GetColorProfile();
        bool srgb = profile?.Description?.Contains("sRGB", StringComparison.OrdinalIgnoreCase) == true && image.ColorSpace != ColorSpace.CMYK;
        if ((profile != null && !srgb) || image.ColorSpace == ColorSpace.CMYK)
        {
            try { image.TransformColorSpace(ColorProfiles.SRGB); } catch (Exception) { }
        }
        double s = Scale((int)image.Width, (int)image.Height, maxW, maxH);
        int w = (int)image.Width, h = (int)image.Height;
        Used(w * 12L * h); // Magick's copy, ours, and the one WPF makes
        var pixels = image.ToByteArray(MagickFormat.Bgra);
        BitmapSource bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        if (s < 1)
        {
            // Windows reduces the picture (the same smooth filter as for JPEG and PNG pages): several times quicker
            // than Magick, which matters when pages are turned fast.
            double sx = Math.Max(1, Math.Round(w * s)) / w, sy = Math.Max(1, Math.Round(h * s)) / h;
            var small = new WriteableBitmap(new TransformedBitmap(bitmap, new ScaleTransform(sx, sy)));
            small.Freeze();
            return small;
        }
        bitmap.Freeze();
        return bitmap;
    }
}
