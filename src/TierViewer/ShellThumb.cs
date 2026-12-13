using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace TierViewer;

/// <summary>Video thumbnails from the Windows shell (the same pictures Explorer shows), cached per path.</summary>
public static class ShellThumb
{
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size2 size, int flags, out IntPtr hbitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Size2 { public int Cx, Cy; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr bindCtx, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

    const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_THUMBNAILONLY = 0x8;

    static readonly Dictionary<string, BitmapSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static bool TryCached(string path, out BitmapSource? picture)
    {
        lock (Cache) return Cache.TryGetValue(path, out picture);
    }

    /// <summary>The thumbnail (frozen, usable on any thread), or null when Windows has none. Slow: call off the UI thread.</summary>
    public static BitmapSource? Get(string path, int width)
    {
        if (TryCached(path, out var cached)) return cached;
        BitmapSource? result = null;
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
            if (factory.GetImage(new Size2 { Cx = width, Cy = width }, SIIGBF_THUMBNAILONLY | SIIGBF_BIGGERSIZEOK, out var hbmp) == 0 && hbmp != IntPtr.Zero)
            {
                try
                {
                    result = Imaging.CreateBitmapSourceFromHBitmap(hbmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    result.Freeze();
                }
                finally { DeleteObject(hbmp); }
            }
            Marshal.ReleaseComObject(factory);
        }
        catch { }
        lock (Cache) Cache[path] = result;
        return result;
    }
}
