using System.Runtime.InteropServices;

namespace TierViewer;

/// <summary>Reads a media file's play time (System.Media.Duration) and picture size from Windows, without opening the video.</summary>
public static class ShellDuration
{
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey { public Guid FormatId; public uint PropertyId; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PropVariant
    {
        [FieldOffset(0)] public ushort VarType;
        [FieldOffset(8)] public ulong UInt64Value;
    }

    const ushort VT_UI8 = 21;
    const int GPS_DEFAULT = 0;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHGetPropertyStoreFromParsingName(string path, IntPtr bindCtx, int flags,
        ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref PropVariant value);

    // PKEY_Media_Duration: {64440490-4C8B-11D1-8B70-080036B11A03}, 3 (100 ns units)
    static PropertyKey _durationKey = new() { FormatId = new("64440490-4C8B-11D1-8B70-080036B11A03"), PropertyId = 3 };

    // PKEY_Video_FrameWidth / FrameHeight / FrameRate (frames per 1000 s): {64440491-4C8B-11D1-8B70-080036B11A03}, 3 / 4 / 6
    static PropertyKey _widthKey = new() { FormatId = new("64440491-4C8B-11D1-8B70-080036B11A03"), PropertyId = 3 };
    static PropertyKey _heightKey = new() { FormatId = new("64440491-4C8B-11D1-8B70-080036B11A03"), PropertyId = 4 };
    static PropertyKey _rateKey = new() { FormatId = new("64440491-4C8B-11D1-8B70-080036B11A03"), PropertyId = 6 };
    const ushort VT_UI4 = 19;

    public static TimeSpan? Get(string path) => Read(path, picture: false).Duration;

    /// <summary>Play time and, if asked, picture size (width, height, frames per second; 0 when Windows has none).
    /// Ok is false when the file couldn't be read at all.</summary>
    public static (bool Ok, TimeSpan? Duration, int W, int H, double Fps) Read(string path, bool picture)
    {
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, GPS_DEFAULT, ref iid, out var store);
            try
            {
                var ticks = Value(store, ref _durationKey, VT_UI8);
                TimeSpan? d = ticks is { } t ? TimeSpan.FromTicks((long)t) : null;
                if (!picture) return (true, d, 0, 0, 0);
                int w = (int)(Value(store, ref _widthKey, VT_UI4) ?? 0), h = (int)(Value(store, ref _heightKey, VT_UI4) ?? 0);
                double fps = (Value(store, ref _rateKey, VT_UI4) ?? 0) / 1000.0;
                return (true, d, w, h, fps);
            }
            finally { Marshal.ReleaseComObject(store); }
        }
        catch (Exception) { return (false, null, 0, 0, 0); }
    }

    static ulong? Value(IPropertyStore store, ref PropertyKey key, ushort type)
    {
        store.GetValue(ref key, out var value);
        try { return value.VarType != type ? null : type == VT_UI4 ? value.UInt64Value & 0xFFFFFFFF : value.UInt64Value; }
        finally { PropVariantClear(ref value); }
    }
}
