using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;

namespace TierViewer;

/// <summary>
/// Moving pictures in the reader: animated GIF, WebP, APNG and AVIF pages play in a loop. Frames are read one at a
/// time while playing (<see cref="FrameReader"/>, a few ahead in <see cref="AnimationPlayer"/>), so a long or large
/// animation starts at once, plays to its end and needs memory for a handful of frames only.
/// Shown by ReaderView.Animate (one page, paged layouts; vertical scroll keeps the first frame).
/// </summary>
public static class AnimatedPages
{
    /// <summary>True when the bytes look like an animation (more than one frame).</summary>
    public static bool LooksAnimated(byte[] b)
    {
        if (b.Length < 32) return false;
        string head = Encoding.ASCII.GetString(b, 0, Math.Min(b.Length, 64));
        if (head.StartsWith("GIF8"))
        {
            // A graphic control block per frame.
            int first = b.AsSpan().IndexOf(GifControl);
            return first >= 0 && b.AsSpan(first + 3).IndexOf(GifControl) >= 0;
        }
        if (head.StartsWith("RIFF") && head[8..12] == "WEBP") return head[12..16] == "VP8X" && (b[20] & 0x02) != 0;
        if (b[0] == 0x89 && head[1..4] == "PNG")
        {
            int acTL = b.AsSpan().IndexOf("acTL"u8), idat = b.AsSpan().IndexOf("IDAT"u8);
            return acTL > 0 && (idat < 0 || acTL < idat);
        }
        if (head[4..8] == "ftyp") return head.Contains("avis"); // AVIF image sequence
        return false;
    }

    static ReadOnlySpan<byte> GifControl => [0x21, 0xF9, 0x04];

    /// <summary>A reader for the animation's frames, or null when it can't be read. <paramref name="w"/> × <paramref name="h"/>:
    /// the size shown (device px). <paramref name="ffmpeg"/> reads AVIF, where frames build on each other.</summary>
    public static FrameReader? Open(byte[] bytes, int w, int h, string? ffmpeg)
    {
        FrameReader? reader = null;
        try
        {
            reader = bytes[0] switch
            {
                (byte)'G' => new GifFrames(bytes),
                (byte)'R' => new WebpFrames(bytes),
                0x89 => new PngFrames(bytes),
                _ => ffmpeg != null ? (FrameReader?)AvifFrames.Open(bytes, w, h, ffmpeg) ?? new AllFrames(bytes, w, h) : new AllFrames(bytes, w, h),
            };
            if (reader.Width > 0 && reader.Height > 0 && (long)reader.Width * reader.Height <= 100_000_000) return reader;
        }
        catch (Exception) { }
        reader?.Dispose();
        return null;
    }

    /// <summary>Browsers treat very short delays as 100 ms; pictures are made with that in mind.</summary>
    internal static int Delay(int ms) => ms < 20 ? 100 : ms;
}

/// <summary>Reads an animation frame by frame. <see cref="Canvas"/> holds the whole picture after each
/// <see cref="Next"/>, as premultiplied BGRA (WPF's Pbgra32). Used by one thread at a time.</summary>
public abstract class FrameReader : IDisposable
{
    public int Width { get; protected set; }
    public int Height { get; protected set; }
    public byte[] Canvas { get; private set; } = [];
    byte[]? _saved;

    protected void Size(int w, int h) => (Width, Height) = (w, h);

    /// <summary>Set aside when the first frame is read, so a picture too large to play costs nothing.</summary>
    protected void NeedCanvas() { if (Canvas.Length == 0) Canvas = new byte[Width * 4 * Height]; }

    /// <summary>Draws the next frame; its delay in ms, or -1 at the end.</summary>
    public abstract int Next();
    /// <summary>Back to the first frame.</summary>
    public abstract void Rewind();
    public virtual void Dispose() { }

    // What happens to a frame's area before the next one is drawn.
    Int32Rect _area;
    int _dispose; // 0 stays, 1 cleared, 2 back to what was there before

    protected void ClearCanvas() { _dispose = 0; Array.Clear(Canvas); }

    /// <summary>Finish the frame shown so far, and note how the coming one (at <paramref name="area"/>) ends.</summary>
    protected void Begin(Int32Rect area, int dispose)
    {
        if (_dispose == 1)
            for (int y = _area.Y; y < _area.Y + _area.Height; y++) Array.Clear(Canvas, (y * Width + _area.X) * 4, _area.Width * 4);
        else if (_dispose == 2 && _saved != null) Buffer.BlockCopy(_saved, 0, Canvas, 0, Canvas.Length);
        int x0 = Math.Clamp(area.X, 0, Width), y0 = Math.Clamp(area.Y, 0, Height);
        _area = new Int32Rect(x0, y0, Math.Clamp(area.X + area.Width, x0, Width) - x0, Math.Clamp(area.Y + area.Height, y0, Height) - y0);
        _dispose = dispose;
        if (dispose == 2) Buffer.BlockCopy(Canvas, 0, _saved ??= new byte[Canvas.Length], 0, Canvas.Length);
    }

    /// <summary>Put a frame's pixels (premultiplied BGRA) on the canvas, over what is there or in its place.</summary>
    protected void Draw(byte[] src, int x, int y, int w, int h, bool over)
    {
        int cols = Math.Min(w, Width - x), rows = Math.Min(h, Height - y);
        if (cols <= 0) return;
        for (int r = 0; r < rows; r++)
        {
            int s = r * w * 4, d = ((y + r) * Width + x) * 4;
            if (!over) { Buffer.BlockCopy(src, s, Canvas, d, cols * 4); continue; }
            for (int c = 0; c < cols; c++, s += 4, d += 4)
            {
                int a = src[s + 3];
                if (a == 0) continue;
                if (a == 255) { BitConverter.TryWriteBytes(Canvas.AsSpan(d, 4), BitConverter.ToUInt32(src, s)); continue; }
                for (int k = 0; k < 4; k++) Canvas[d + k] = (byte)Math.Min(255, src[s + k] + (Canvas[d + k] * (255 - a) + 127) / 255);
            }
        }
    }

    protected static void Premultiply(byte[] p)
    {
        for (int i = 0; i + 3 < p.Length; i += 4)
        {
            int a = p[i + 3];
            if (a == 255) continue;
            p[i] = (byte)((p[i] * a + 127) / 255);
            p[i + 1] = (byte)((p[i + 1] * a + 127) / 255);
            p[i + 2] = (byte)((p[i + 2] * a + 127) / 255);
        }
    }
}

/// <summary>Animated GIF, read by our own code: a frame costs a few ms and nothing is kept but the picture.</summary>
sealed class GifFrames : FrameReader
{
    readonly byte[] _b;
    readonly int _start;        // the first block after the header
    readonly uint[]? _global;
    int _at;
    byte[] _index = [];         // colour numbers of the frame being read
    readonly short[] _prefix = new short[4096];
    readonly byte[] _suffix = new byte[4096], _stack = new byte[4097];

    public GifFrames(byte[] b)
    {
        _b = b;
        Size(b[6] | b[7] << 8, b[8] | b[9] << 8);
        _at = 13;
        if ((b[10] & 0x80) != 0) _global = Palette(2 << (b[10] & 7));
        _start = _at;
    }

    uint[] Palette(int n)
    {
        var p = new uint[256];
        Array.Fill(p, 0xFF000000u);
        for (int i = 0; i < n; i++, _at += 3) p[i] = 0xFF000000u | (uint)_b[_at] << 16 | (uint)_b[_at + 1] << 8 | _b[_at + 2];
        return p;
    }

    public override void Rewind() => _at = _start;

    void SkipBlocks()
    {
        while (_at < _b.Length && _b[_at] != 0) _at += _b[_at] + 1;
        _at++;
    }

    public override int Next()
    {
        NeedCanvas();
        bool first = _at == _start;
        int delay = 0, clear = -1, dispose = 0;
        try
        {
            while (_at < _b.Length)
            {
                byte block = _b[_at++];
                if (block == 0x3B) return -1;
                if (block == 0x21)
                {
                    if (_b[_at++] == 0xF9 && _b[_at] >= 4)
                    {
                        int flags = _b[_at + 1];
                        delay = (_b[_at + 2] | _b[_at + 3] << 8) * 10;
                        clear = (flags & 1) != 0 ? _b[_at + 4] : -1;
                        dispose = (flags >> 2 & 7) switch { 2 => 1, 3 => 2, _ => 0 };
                    }
                    SkipBlocks();
                    continue;
                }
                if (block != 0x2C) continue; // stray bytes between blocks
                int x = _b[_at] | _b[_at + 1] << 8, y = _b[_at + 2] | _b[_at + 3] << 8;
                int w = _b[_at + 4] | _b[_at + 5] << 8, h = _b[_at + 6] | _b[_at + 7] << 8, packed = _b[_at + 8];
                _at += 9;
                var colours = (packed & 0x80) != 0 ? Palette(2 << (packed & 7)) : _global;
                if (first) ClearCanvas();
                Begin(new Int32Rect(x, y, w, h), dispose);
                if ((long)w * h > 100_000_000) return -1;
                if (_index.Length < w * h) _index = new byte[w * h];
                int got = Unpack(w * h);
                if (colours != null) Paint(x, y, w, h, got, colours, clear, (packed & 0x40) != 0);
                return AnimatedPages.Delay(delay);
            }
        }
        catch (IndexOutOfRangeException) { _at = _b.Length; } // the file is cut off
        return -1;
    }

    /// <summary>The frame's LZW data into _index; the number of pixels it held.</summary>
    int Unpack(int count)
    {
        int minBits = _b[_at++];
        if (minBits is < 1 or > 11) { SkipBlocks(); return 0; }
        int clear = 1 << minBits, end = clear + 1, next = clear + 2, size = minBits + 1, old = -1, n = 0;
        byte firstByte = 0;
        for (int i = 0; i < clear; i++) { _prefix[i] = -1; _suffix[i] = (byte)i; }
        uint bits = 0;
        int have = 0, left = 0;
        var b = _b; var index = _index; var prefix = _prefix; var suffix = _suffix; var stack = _stack;
        while (n < count)
        {
            while (have < size)
            {
                if (left == 0)
                {
                    if (_at >= b.Length || b[_at] == 0) goto done;
                    left = b[_at++];
                }
                if (_at >= b.Length) goto done;
                bits |= (uint)b[_at++] << have;
                have += 8;
                left--;
            }
            int code = (int)(bits & (1u << size) - 1);
            bits >>= size;
            have -= size;
            if (code == clear) { size = minBits + 1; next = clear + 2; old = -1; continue; }
            if (code == end) break;
            if (old < 0)
            {
                if (code >= clear) break; // damaged
                index[n++] = firstByte = (byte)code;
                old = code;
                continue;
            }
            if (code > next || code == next && next >= 4096) break; // damaged
            int c = code, sp = 0;
            if (code == next) { stack[sp++] = firstByte; c = old; }
            while (c >= clear) { stack[sp++] = suffix[c]; c = prefix[c]; }
            firstByte = (byte)c;
            stack[sp++] = firstByte;
            if (next < 4096)
            {
                prefix[next] = (short)old;
                suffix[next++] = firstByte;
                if (next == 1 << size && size < 12) size++;
            }
            old = code;
            while (sp > 0 && n < count) index[n++] = stack[--sp];
        }
    done:
        _at += left; // the rest of the block being read, then any after it
        SkipBlocks();
        return n;
    }

    unsafe void Paint(int x, int y, int w, int h, int got, uint[] colours, int clear, bool interlaced)
    {
        int cols = Math.Min(w, Width - x), row = 0, pass = 0, step = interlaced ? 8 : 1;
        if (cols <= 0) return;
        fixed (byte* canvas = Canvas, index = _index)
        fixed (uint* colour = colours)
            for (int r = 0; r < h; r++)
            {
                int from = r * w, n = Math.Min(cols, got - from);
                if (n <= 0) return;
                if (y + row < Height)
                {
                    uint* d = (uint*)canvas + (long)(y + row) * Width + x;
                    byte* s = index + from;
                    if (clear < 0) for (int c = 0; c < n; c++) d[c] = colour[s[c]];
                    else for (int c = 0; c < n; c++) if (s[c] != clear) d[c] = colour[s[c]];
                }
                row += step;
                while (interlaced && row >= h && pass < 3) { pass++; row = 8 >> pass; step = 16 >> pass; }
            }
    }
}

/// <summary>Animated WebP: each frame is a small WebP of its own, read by Magick and put in its place.</summary>
sealed class WebpFrames : FrameReader
{
    readonly byte[] _b;
    int _at = 12;

    public WebpFrames(byte[] b)
    {
        _b = b;
        Size(1 + U24(24), 1 + U24(27)); // VP8X is the first chunk
    }

    int U24(int i) => _b[i] | _b[i + 1] << 8 | _b[i + 2] << 16;
    public override void Rewind() => _at = 12;

    public override int Next()
    {
        NeedCanvas();
        if (_at == 12) ClearCanvas();
        while (_at + 8 <= _b.Length)
        {
            int at = _at + 8;
            long size = BitConverter.ToUInt32(_b, _at + 4);
            bool frame = _b.AsSpan(_at, 4).SequenceEqual("ANMF"u8);
            if (at + size > _b.Length) { _at = _b.Length; return -1; } // cut off
            _at = (int)Math.Min(_b.Length, at + size + (size & 1));
            if (!frame || size < 24) continue;
            int x = U24(at) * 2, y = U24(at + 3) * 2, w = 1 + U24(at + 6), h = 1 + U24(at + 9), flags = _b[at + 15];
            MagickSafe.Ready();
            using var image = new MagickImage(Still(_b.AsSpan(at + 16, (int)size - 16), w, h), new MagickReadSettings { Format = MagickFormat.WebP });
            var pixels = image.ToByteArray(MagickFormat.Bgra);
            if ((int)image.Width != w || (int)image.Height != h) return -1;
            Premultiply(pixels);
            Begin(new Int32Rect(x, y, w, h), flags & 1);
            Draw(pixels, x, y, w, h, over: (flags & 2) == 0);
            return AnimatedPages.Delay(U24(at + 12));
        }
        return -1;
    }

    /// <summary>The frame's own chunks as a WebP file (one with transparency needs the extended header).</summary>
    static byte[] Still(ReadOnlySpan<byte> chunks, int w, int h)
    {
        bool alpha = chunks.StartsWith("ALPH"u8);
        var file = new byte[12 + (alpha ? 18 : 0) + chunks.Length];
        "RIFF"u8.CopyTo(file);
        BitConverter.TryWriteBytes(file.AsSpan(4), file.Length - 8);
        "WEBP"u8.CopyTo(file.AsSpan(8));
        int at = 12;
        if (alpha)
        {
            "VP8X"u8.CopyTo(file.AsSpan(12));
            file[16] = 10;
            file[20] = 0x10;
            (file[24], file[25], file[26]) = ((byte)(w - 1), (byte)(w - 1 >> 8), (byte)(w - 1 >> 16));
            (file[27], file[28], file[29]) = ((byte)(h - 1), (byte)(h - 1 >> 8), (byte)(h - 1 >> 16));
            at = 30;
        }
        chunks.CopyTo(file.AsSpan(at));
        return file;
    }
}

/// <summary>Animated PNG: each frame is made into a plain PNG, read by Windows and put in its place.</summary>
sealed class PngFrames : FrameReader
{
    static readonly uint[] Crcs = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ c >> 1 : c >> 1;
        return c;
    }).ToArray();

    readonly byte[] _b;
    readonly byte[] _header;                               // IHDR's content; width and height change per frame
    readonly List<(int At, int Length)> _shared = new();   // palette, transparency and the like, before the first picture
    readonly int _start;
    int _at;

    public PngFrames(byte[] b)
    {
        _b = b;
        Size(I32(16), I32(20));
        _header = b[16..29];
        _at = 8;
        // Up to the first frame's description or the first picture data.
        while (_at + 12 <= b.Length && !Is("fcTL") && !Is("IDAT"))
        {
            if (Is("PLTE") || Is("tRNS") || Is("gAMA") || Is("cHRM") || Is("sRGB") || Is("iCCP")) _shared.Add((_at + 8, I32(_at)));
            Skip();
        }
        _start = _at;
    }

    int I32(int i) => _b[i] << 24 | _b[i + 1] << 16 | _b[i + 2] << 8 | _b[i + 3];
    bool Is(string type) => _b[_at + 4] == type[0] && _b[_at + 5] == type[1] && _b[_at + 6] == type[2] && _b[_at + 7] == type[3];
    void Skip()
    {
        int n = I32(_at);
        _at = n < 0 || (long)_at + 12 + n > _b.Length ? _b.Length : _at + 12 + n;
    }
    public override void Rewind() => _at = _start;

    public override int Next()
    {
        NeedCanvas();
        bool first = _at == _start;
        if (first) ClearCanvas();
        while (_at + 12 <= _b.Length && !Is("fcTL")) Skip(); // a still picture for programs that don't play comes first
        if (_at + 12 + 26 > _b.Length) return -1;
        int c = _at + 8;
        int w = I32(c + 4), h = I32(c + 8), x = I32(c + 12), y = I32(c + 16);
        int num = _b[c + 20] << 8 | _b[c + 21], den = _b[c + 22] << 8 | _b[c + 23], dispose = _b[c + 24];
        bool over = _b[c + 25] == 1;
        if (w <= 0 || h <= 0 || x < 0 || y < 0 || w > Width || h > Height) return -1;
        Skip();
        var file = new MemoryStream();
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = (byte[])_header.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, w);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), h);
        Chunk(file, "IHDR"u8, header);
        foreach (var (at, length) in _shared) Chunk(file, _b.AsSpan(at - 4, 4), _b.AsSpan(at, length));
        while (_at + 12 <= _b.Length && !Is("fcTL") && !Is("IEND"))
        {
            int n = I32(_at);
            if (n < 0 || (long)_at + 12 + n > _b.Length) break;
            if (Is("IDAT")) Chunk(file, "IDAT"u8, _b.AsSpan(_at + 8, n));
            else if (Is("fdAT") && n > 4) Chunk(file, "IDAT"u8, _b.AsSpan(_at + 12, n - 4)); // after its running number
            Skip();
        }
        Chunk(file, "IEND"u8, []);
        file.Position = 0;
        var picture = new BitmapImage(); // as still pages are read, so colours match the first picture shown
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.StreamSource = file;
        picture.EndInit();
        var pixels = new byte[w * 4 * h];
        new FormatConvertedBitmap(picture, PixelFormats.Pbgra32, null, 0).CopyPixels(pixels, w * 4, 0);
        if (first && dispose == 2) dispose = 1; // nothing to go back to
        Begin(new Int32Rect(x, y, w, h), dispose);
        Draw(pixels, x, y, w, h, over);
        return AnimatedPages.Delay(num * 1000 / (den == 0 ? 100 : den));
    }

    static void Chunk(Stream to, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> n = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(n, data.Length);
        to.Write(n);
        to.Write(type);
        to.Write(data);
        uint crc = 0xFFFFFFFF;
        foreach (byte v in type) crc = Crcs[(crc ^ v) & 0xFF] ^ crc >> 8;
        foreach (byte v in data) crc = Crcs[(crc ^ v) & 0xFF] ^ crc >> 8;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(n, ~crc);
        to.Write(n);
    }
}

/// <summary>AVIF image sequence: a short AV1 video. ffmpeg reads it at the size shown and hands over frame after frame,
/// looping by itself; delays come from the file's own time table. One with transparency (a second track) is left to
/// <see cref="AllFrames"/>.</summary>
sealed class AvifFrames : FrameReader
{
    readonly string _file;
    readonly string _ffmpeg;
    readonly List<int> _delays;
    Process? _process;
    int _frame;
    volatile bool _closed;

    AvifFrames(string file, string ffmpeg, List<int> delays, int w, int h)
    {
        (_file, _ffmpeg, _delays) = (file, ffmpeg, delays);
        Size(w, h);
        AppDomain.CurrentDomain.ProcessExit += OnExit; // the app closed while it plays: this thread gets no chance to clean up
    }

    public static AvifFrames? Open(byte[] b, int w, int h, string ffmpeg)
    {
        if (b.AsSpan().IndexOf("auxv"u8) >= 0) return null;
        var delays = Delays(b);
        if (delays.Count < 2) return null;
        foreach (var old in Directory.EnumerateFiles(Path.GetTempPath(), "tierp-*.avif")) // left when the app was closed while one played
            try { if (File.GetCreationTimeUtc(old) < DateTime.UtcNow.AddHours(-12)) File.Delete(old); } catch (Exception) { }
        var file = Path.Combine(Path.GetTempPath(), $"tierp-{Guid.NewGuid():N}.avif"); // ffmpeg has to move about in it
        // The file also holds a still picture, which ffmpeg would take instead of the animation: hide it in the copy.
        var copy = (byte[])b.Clone();
        for (long at = 0; at + 8 <= copy.Length;)
        {
            var box = copy.AsSpan((int)at);
            if (box.Slice(4, 4).SequenceEqual("meta"u8)) "free"u8.CopyTo(box[4..]);
            long size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(box);
            if (size == 1 && box.Length >= 16) size = System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(box[8..]);
            if (size < 8) break;
            at += size;
        }
        File.WriteAllBytes(file, copy);
        return new AvifFrames(file, ffmpeg, delays, w, h);
    }

    /// <summary>Each frame's time in ms from the track's tables (mdhd: units a second, stts: runs of equal times).</summary>
    static List<int> Delays(byte[] b)
    {
        var delays = new List<int>();
        int U(int i) => b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3];
        int mdhd = b.AsSpan().IndexOf("mdhd"u8), stts = b.AsSpan().IndexOf("stts"u8);
        if (mdhd < 0 || stts < 0) return delays;
        double units = U(mdhd + (b[mdhd + 4] == 1 ? 24 : 16));
        int runs = U(stts + 8);
        for (int r = 0, at = stts + 12; r < runs && at + 8 <= b.Length && units > 0; r++, at += 8)
            for (int n = U(at), k = 0; k < n && delays.Count < 1_000_000; k++)
                delays.Add(AnimatedPages.Delay((int)Math.Round(U(at + 4) * 1000 / units)));
        return delays;
    }

    public override void Rewind() { } // ffmpeg goes round by itself

    public override int Next()
    {
        NeedCanvas();
        if (_process == null)
        {
            var psi = new ProcessStartInfo(_ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (var a in new[] { "-v", "quiet", "-nostdin", "-threads", "4", "-stream_loop", "-1", "-i", _file, "-an", "-fps_mode", "passthrough",
                         "-vf", $"scale={Width}:{Height}:flags=area", "-pix_fmt", "bgra", "-f", "rawvideo", "-" }) psi.ArgumentList.Add(a);
            _process = Process.Start(psi);
            if (_closed) Stop();
        }
        if (_process!.StandardOutput.BaseStream.ReadAtLeast(Canvas, Canvas.Length, throwOnEndOfStream: false) < Canvas.Length) return -1;
        return _delays[_frame++ % _delays.Count];
    }

    /// <summary>End ffmpeg from another thread, so a read that waits for it returns.</summary>
    public void Stop()
    {
        _closed = true;
        try { _process?.Kill(); } catch (Exception) { }
    }

    void OnExit(object? sender, EventArgs e) => Dispose();

    public override void Dispose()
    {
        AppDomain.CurrentDomain.ProcessExit -= OnExit;
        Stop();
        try { _process?.WaitForExit(2000); _process?.Dispose(); } catch (Exception) { }
        try { File.Delete(_file); } catch (Exception) { }
    }
}

/// <summary>Every frame read by Magick before the first one shows, up to 400 MB: only for what the others can't read.</summary>
sealed class AllFrames : FrameReader
{
    const long MaxBytes = 400L * 1024 * 1024;
    readonly List<(byte[] Pixels, int Delay)> _frames = new();
    int _at;

    public AllFrames(byte[] bytes, int w, int h)
    {
        MagickSafe.Ready();
        using var all = new MagickImageCollection(bytes);
        all.Coalesce();
        long used = 0;
        foreach (var frame in all)
        {
            if (used > MaxBytes) break;
            frame.Resize(new MagickGeometry((uint)w, (uint)h) { IgnoreAspectRatio = true });
            var pixels = frame.ToByteArray(MagickFormat.Bgra);
            Premultiply(pixels);
            used += pixels.Length;
            int tps = frame.AnimationTicksPerSecond > 0 ? frame.AnimationTicksPerSecond : 100;
            _frames.Add((pixels, AnimatedPages.Delay((int)(frame.AnimationDelay * 1000L / tps))));
        }
        Size(w, h);
    }

    public override void Rewind() => _at = 0;

    public override int Next()
    {
        NeedCanvas();
        if (_at >= _frames.Count) return -1;
        Buffer.BlockCopy(_frames[_at].Pixels, 0, Canvas, 0, Canvas.Length);
        return _frames[_at++].Delay;
    }
}

/// <summary>Reads frames a little ahead of the screen on a thread of its own, reduced to the size shown. The screen
/// takes them with <see cref="TryTake"/> and gives each one back with <see cref="Return"/>.</summary>
public sealed class AnimationPlayer : IDisposable
{
    public sealed record Frame(byte[] Pixels) { public int Delay; }

    public int Width { get; }
    public int Height { get; }
    readonly FrameReader _reader;
    readonly Queue<Frame> _ready = new(), _free = new();
    bool _stop;
    /// <summary>No more frames will come: a still picture, or a damaged file.</summary>
    public bool Ended { get { lock (_ready) return _ended && _ready.Count == 0; } }
    bool _ended;

    /// <param name="w">The size shown, device px; a smaller animation is played at its own size.</param>
    /// <param name="h">See <paramref name="w"/>.</param>
    public AnimationPlayer(FrameReader reader, int w, int h)
    {
        _reader = reader;
        (Width, Height) = w < reader.Width && h <= reader.Height ? (w, h) : (reader.Width, reader.Height);
        long size = Width * 4L * Height;
        int ahead = (int)Math.Clamp(48_000_000 / size, 2, 6);
        for (int i = 0; i < ahead; i++) _free.Enqueue(new Frame(new byte[size]));
        new Thread(Read) { IsBackground = true, Name = "Animation", Priority = ThreadPriority.BelowNormal }.Start();
    }

    void Read()
    {
        try
        {
            int inLoop = 0;
            while (true)
            {
                Frame? frame;
                lock (_ready)
                {
                    while (!_stop && _free.Count == 0) Monitor.Wait(_ready);
                    if (_stop) return;
                    frame = _free.Dequeue();
                }
                int delay = _reader.Next();
                if (delay < 0)
                {
                    if (inLoop < 2) return; // one frame (or none that can be read): a still picture
                    inLoop = 0;
                    _reader.Rewind();
                    delay = _reader.Next();
                    if (delay < 0) return;
                }
                inLoop++;
                Reduce(_reader.Canvas, _reader.Width, _reader.Height, frame.Pixels, Width, Height);
                frame.Delay = delay;
                lock (_ready) _ready.Enqueue(frame);
            }
        }
        catch (Exception ex) { PageDecoder.Log($"animation stopped\t{ex.Message}"); } // damaged: the last good frame stays
        finally
        {
            lock (_ready) _ended = true;
            _reader.Dispose();
        }
    }

    public bool TryTake(out Frame frame)
    {
        lock (_ready) return _ready.TryDequeue(out frame!);
    }

    public void Return(Frame frame)
    {
        lock (_ready) { _free.Enqueue(frame); Monitor.Pulse(_ready); }
    }

    public void Dispose()
    {
        lock (_ready) { _stop = true; Monitor.PulseAll(_ready); }
        (_reader as AvifFrames)?.Stop();
    }

    /// <summary>A smaller copy: every new pixel is the average of the area it covers.</summary>
    static unsafe void Reduce(byte[] from, int w, int h, byte[] to, int tw, int th)
    {
        if (w == tw && h == th) { Buffer.BlockCopy(from, 0, to, 0, to.Length); return; }
        double sx = (double)w / tw, sy = (double)h / th;
        Parallel.For(0, th, new ParallelOptions { MaxDegreeOfParallelism = 4 }, () => new float[w * 4], (y, _, sums) =>
        {
            Array.Clear(sums);
            double top = y * sy, bottom = Math.Min(h, top + sy);
            fixed (byte* src = from, dst = to)
            fixed (float* sum = sums)
            {
                for (int r = (int)top; r < h && r < bottom; r++)
                {
                    float weight = (float)(Math.Min(bottom, r + 1) - Math.Max(top, r));
                    if (weight <= 0) continue;
                    byte* s = src + (long)r * w * 4;
                    for (int i = 0; i < w * 4; i++) sum[i] += s[i] * weight;
                }
                byte* d = dst + (long)y * tw * 4;
                for (int x = 0; x < tw; x++, d += 4)
                {
                    double left = x * sx, right = Math.Min(w, left + sx);
                    float b = 0, g = 0, r = 0, a = 0;
                    for (int c = (int)left; c < w && c < right; c++)
                    {
                        float weight = (float)(Math.Min(right, c + 1) - Math.Max(left, c));
                        float* p = sum + c * 4;
                        b += p[0] * weight; g += p[1] * weight; r += p[2] * weight; a += p[3] * weight;
                    }
                    float area = (float)((bottom - top) * (right - left));
                    d[0] = (byte)(b / area + 0.5f); d[1] = (byte)(g / area + 0.5f); d[2] = (byte)(r / area + 0.5f); d[3] = (byte)(a / area + 0.5f);
                }
            }
            return sums;
        }, _ => { });
    }
}
