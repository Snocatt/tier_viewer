using System.Runtime.InteropServices;
using System.Text;

namespace TierViewer;

/// <summary>Minimal libmpv wrapper: create a player that renders into a native window handle.</summary>
public sealed class Mpv : IDisposable
{
    const string Lib = "libmpv-2.dll";

    [DllImport(Lib)] static extern IntPtr mpv_create();
    [DllImport(Lib)] static extern int mpv_initialize(IntPtr ctx);
    [DllImport(Lib)] static extern void mpv_terminate_destroy(IntPtr ctx);
    [DllImport(Lib)] static extern int mpv_set_option_string(IntPtr ctx, byte[] name, byte[] data);
    [DllImport(Lib)] static extern int mpv_command(IntPtr ctx, IntPtr[] args);
    [DllImport(Lib)] static extern IntPtr mpv_error_string(int error);

    IntPtr _ctx;

    public Mpv(IntPtr windowHandle)
    {
        _ctx = mpv_create();
        if (_ctx == IntPtr.Zero) throw new InvalidOperationException("mpv_create failed");
        SetOption("wid", windowHandle.ToInt64().ToString());
        SetOption("input-default-bindings", "yes");
        SetOption("input-vo-keyboard", "yes");
        SetOption("osc", "yes");
        SetOption("keep-open", "yes");
        // TierViewer handles drops itself (folders become a library, not a bare mpv playlist).
        SetOption("drag-and-drop", "no");
        Check(mpv_initialize(_ctx), "initialize");
    }

    public void SetOption(string name, string value) =>
        Check(mpv_set_option_string(_ctx, Utf8(name), Utf8(value)), $"set option {name}");

    /// <summary>Run an mpv command, e.g. Command("loadfile", path, "append").</summary>
    public void Command(params string[] args)
    {
        var ptrs = new IntPtr[args.Length + 1];
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                var bytes = Utf8(args[i]);
                ptrs[i] = Marshal.AllocHGlobal(bytes.Length);
                Marshal.Copy(bytes, 0, ptrs[i], bytes.Length);
            }
            Check(mpv_command(_ctx, ptrs), args[0]);
        }
        finally
        {
            foreach (var p in ptrs) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
        }
    }

    static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + "\0");

    static void Check(int code, string what)
    {
        if (code < 0)
            throw new InvalidOperationException($"mpv {what}: {Marshal.PtrToStringUTF8(mpv_error_string(code))}");
    }

    public void Dispose()
    {
        if (_ctx != IntPtr.Zero) { mpv_terminate_destroy(_ctx); _ctx = IntPtr.Zero; }
    }
}
