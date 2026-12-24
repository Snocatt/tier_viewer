using System.Runtime.InteropServices;
using System.Text;

namespace TierViewer;

/// <summary>
/// Minimal libmpv wrapper: a player that renders into a native window handle.
/// TierViewer owns the play order, so mpv only ever holds the current file.
/// Events are raised on a background thread.
/// </summary>
public sealed class Mpv : IDisposable
{
    const string Lib = "libmpv-2.dll";

    [DllImport(Lib)] static extern IntPtr mpv_create();
    [DllImport(Lib)] static extern int mpv_initialize(IntPtr ctx);
    [DllImport(Lib)] static extern void mpv_terminate_destroy(IntPtr ctx);
    [DllImport(Lib)] static extern int mpv_set_option_string(IntPtr ctx, byte[] name, byte[] data);
    [DllImport(Lib)] static extern int mpv_command(IntPtr ctx, IntPtr[] args);
    [DllImport(Lib)] static extern IntPtr mpv_error_string(int error);
    [DllImport(Lib)] static extern IntPtr mpv_wait_event(IntPtr ctx, double timeout);
    [DllImport(Lib)] static extern void mpv_wakeup(IntPtr ctx);
    [DllImport(Lib)] static extern int mpv_observe_property(IntPtr ctx, ulong id, byte[] name, int format);
    [DllImport(Lib)] static extern IntPtr mpv_get_property_string(IntPtr ctx, byte[] name);
    [DllImport(Lib)] static extern int mpv_set_property_string(IntPtr ctx, byte[] name, byte[] data);
    [DllImport(Lib)] static extern void mpv_free(IntPtr data);

    // mpv_event_id values used here (client.h).
    const int EventNone = 0, EventShutdown = 1, EventEndFile = 7, EventClientMessage = 16, EventPropertyChange = 22;
    // mpv_format values (client.h).
    const int FormatString = 1, FormatFlag = 3, FormatDouble = 5;
    const int EndFileReasonEof = 0;

    IntPtr _ctx;
    readonly Thread _eventThread;
    volatile bool _closing;

    /// <summary>The current file played to its end.</summary>
    public event Action? FileEnded;
    /// <summary>A "script-message" was sent, e.g. from a key bound with <see cref="BindKey"/>.</summary>
    public event Action<string[]>? ScriptMessage;
    /// <summary>An observed property changed: name and value (string, bool, double, or null when unavailable).</summary>
    public event Action<string, object?>? PropertyChanged;

    /// <param name="configure">Extra options set before mpv starts (e.g. a muted preview player).</param>
    public Mpv(IntPtr windowHandle, Action<Mpv>? configure = null)
    {
        _ctx = mpv_create();
        if (_ctx == IntPtr.Zero) throw new InvalidOperationException("mpv_create failed");
        SetOption("wid", windowHandle.ToInt64().ToString());
        SetOption("input-default-bindings", "yes");
        SetOption("input-vo-keyboard", "yes");
        // The window has its own control bar, so mpv's on-screen controller is off (OSD messages still show).
        SetOption("osc", "no");
        SetOption("idle", "yes");
        SetOption("keep-open", "no");
        SetOption("reset-on-next-file", "sub-delay,audio-delay,ab-loop-a,ab-loop-b"); // timing fixes and loops belong to one file
        // Decode on the graphics card when it can (it falls back to the CPU for formats it can't do safely).
        SetOption("hwdec", "auto-safe");
        // TierViewer handles drops itself (folders become a library, not a bare mpv playlist).
        SetOption("drag-and-drop", "no");
        // Embedded: a click must not start dragging the window, or double-clicks never arrive.
        SetOption("window-dragging", "no");
        // Subtitle files next to the video whose names start like it load automatically.
        SetOption("sub-auto", "fuzzy");
        // ...also from subtitle folders next to it.
        SetOption("sub-file-paths", "subs;Subs;subtitles;Subtitles;sub;Sub");
        // Online addresses go through yt-dlp (beside tierp.exe); Deno beside it answers YouTube's script checks.
        SetOption("ytdl", "yes");
        if (YtDlp.Prepare() is { } ytdl) SetOption("script-opts", "ytdl_hook-ytdl_path=" + ytdl);
        // Debugging aid: TIERVIEWER_MPV_LOG=<file> writes mpv's log there.
        if (Environment.GetEnvironmentVariable("TIERVIEWER_MPV_LOG") is { Length: > 0 } log)
        {
            SetOption("log-file", log);
            SetOption("msg-level", "all=v,input=debug");
        }
        configure?.Invoke(this);
        Check(mpv_initialize(_ctx), "initialize");

        _eventThread = new Thread(EventLoop) { IsBackground = true, Name = "mpv events" };
        _eventThread.Start();
    }

    public void SetOption(string name, string value) =>
        Check(mpv_set_option_string(_ctx, Utf8(name), Utf8(value)), $"set option {name}");

    /// <summary>Make a key inside the video send <c>script-message &lt;message&gt;</c> to us.</summary>
    public void BindKey(string key, string message) => Command("keybind", key, "script-message " + message);

    public void Play(string path, double? start = null)
    {
        if (start is { } s) Command("loadfile", path, "replace", "-1", "start=" + s.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        else Command("loadfile", path, "replace");
    }

    public enum Kind { String = FormatString, Flag = FormatFlag, Double = FormatDouble }

    /// <summary>Report changes of a property through <see cref="PropertyChanged"/> (raised on the event thread).</summary>
    public void Observe(string name, Kind kind) =>
        Check(mpv_observe_property(_ctx, 0, Utf8(name), (int)kind), $"observe {name}");

    public string? GetString(string name)
    {
        var p = mpv_get_property_string(_ctx, Utf8(name));
        if (p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUTF8(p); }
        finally { mpv_free(p); }
    }

    public void SetString(string name, string value) =>
        Check(mpv_set_property_string(_ctx, Utf8(name), Utf8(value)), $"set {name}");

    /// <summary>Run an mpv command, e.g. Command("loadfile", path, "replace").</summary>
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

    void EventLoop()
    {
        while (!_closing)
        {
            // struct mpv_event { int event_id; int error; uint64 reply_userdata; void* data; }
            var ev = mpv_wait_event(_ctx, -1);
            int id = Marshal.ReadInt32(ev);
            var data = Marshal.ReadIntPtr(ev, 16);
            switch (id)
            {
                case EventNone: break;
                case EventShutdown: return;
                case EventEndFile:
                    // struct mpv_event_end_file { int reason; ... }
                    if (Marshal.ReadInt32(data) == EndFileReasonEof) FileEnded?.Invoke();
                    break;
                case EventClientMessage:
                    // struct mpv_event_client_message { int num_args; const char** args; }
                    int n = Marshal.ReadInt32(data);
                    var argv = Marshal.ReadIntPtr(data, 8);
                    var args = new string[n];
                    for (int i = 0; i < n; i++)
                        args[i] = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) ?? "";
                    ScriptMessage?.Invoke(args);
                    break;
                case EventPropertyChange:
                    // struct mpv_event_property { const char* name; mpv_format format; void* data; }
                    var name = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(data)) ?? "";
                    int format = Marshal.ReadInt32(data, 8);
                    var value = Marshal.ReadIntPtr(data, 16);
                    object? v = value == IntPtr.Zero ? null : format switch
                    {
                        FormatString => Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(value)),
                        FormatFlag => Marshal.ReadInt32(value) != 0,
                        FormatDouble => BitConverter.Int64BitsToDouble(Marshal.ReadInt64(value)),
                        _ => null, // MPV_FORMAT_NONE: property unavailable
                    };
                    PropertyChanged?.Invoke(name, v);
                    break;
            }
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
        if (_ctx == IntPtr.Zero) return;
        _closing = true;
        mpv_wakeup(_ctx);
        _eventThread.Join(1000);
        mpv_terminate_destroy(_ctx);
        _ctx = IntPtr.Zero;
    }
}
