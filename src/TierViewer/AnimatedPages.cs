using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;

namespace TierViewer;

/// <summary>
/// Moving pictures in the reader (image viewer slice 11): animated GIF, WebP, APNG and AVIF pages play in a loop.
/// The header tells an animation apart; Magick.NET then gives every frame at the size the page is shown,
/// with its delay. Played by ReaderView.Animate (one page, paged layouts; vertical scroll keeps the first frame).
/// </summary>
public static class AnimatedPages
{
    const int MaxFrames = 600;
    const long MaxBytes = 400L * 1024 * 1024; // decoded frames kept in memory, at most

    /// <summary>True when the bytes look like an animation (more than one frame).</summary>
    public static bool LooksAnimated(byte[] b)
    {
        if (b.Length < 32) return false;
        string head = Encoding.ASCII.GetString(b, 0, Math.Min(b.Length, 64));
        if (head.StartsWith("GIF8")) return Count(b, [0x21, 0xF9, 0x04], 2) >= 2; // a graphic control block per frame
        if (head.StartsWith("RIFF") && head[8..12] == "WEBP") return head[12..16] == "VP8X" && (b[20] & 0x02) != 0;
        if (b[0] == 0x89 && head[1..4] == "PNG")
        {
            int acTL = IndexOf(b, "acTL"u8.ToArray()), idat = IndexOf(b, "IDAT"u8.ToArray());
            return acTL > 0 && (idat < 0 || acTL < idat);
        }
        if (head[4..8] == "ftyp") return head.Contains("avis"); // AVIF image sequence
        return false;
    }

    /// <summary>All frames (whole pictures, w × h device px) and their delays in ms, or null when it can't be read.</summary>
    public static (List<BitmapSource> Frames, List<int> Delays)? Decode(byte[] bytes, int w, int h)
    {
        try
        {
            using var all = new MagickImageCollection(bytes);
            if (all.Count < 2) return null;
            all.Coalesce();
            var frames = new List<BitmapSource>();
            var delays = new List<int>();
            long used = 0;
            foreach (var frame in all.Take(MaxFrames))
            {
                if (used > MaxBytes) break;
                frame.Resize(new MagickGeometry((uint)w, (uint)h) { IgnoreAspectRatio = true });
                var pixels = frame.ToByteArray(MagickFormat.Bgra);
                var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
                bmp.Freeze();
                frames.Add(bmp);
                used += pixels.Length;
                // Delay is in ticks of 1/TicksPerSecond (GIF: 1/100 s). Browsers treat very short delays as 100 ms.
                int tps = frame.AnimationTicksPerSecond > 0 ? frame.AnimationTicksPerSecond : 100;
                int ms = (int)(frame.AnimationDelay * 1000L / tps);
                delays.Add(ms < 20 ? 100 : ms);
            }
            return frames.Count >= 2 ? (frames, delays) : null;
        }
        catch (Exception) { return null; }
    }

    static int Count(byte[] b, byte[] what, int enough)
    {
        int n = 0;
        for (int i = 0; i <= b.Length - what.Length && n < enough; i++)
            if (b.AsSpan(i, what.Length).SequenceEqual(what)) n++;
        return n;
    }

    static int IndexOf(byte[] b, byte[] what) => b.AsSpan().IndexOf(what);
}
