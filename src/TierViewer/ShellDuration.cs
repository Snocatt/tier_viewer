using System.Runtime.InteropServices;

namespace TierViewer;

/// <summary>Reads a media file's play time from Windows (System.Media.Duration), without opening the video.</summary>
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

    public static TimeSpan? Get(string path)
    {
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, GPS_DEFAULT, ref iid, out var store);
            try
            {
                store.GetValue(ref _durationKey, out var value);
                try { return value.VarType == VT_UI8 ? TimeSpan.FromTicks((long)value.UInt64Value) : null; }
                finally { PropVariantClear(ref value); }
            }
            finally { Marshal.ReleaseComObject(store); }
        }
        catch (Exception) { return null; }
    }
}
