using System.Runtime.InteropServices;

namespace TierViewer;

/// <summary>
/// Hides the mouse pointer over the video while the fullscreen controls are hidden. mpv draws into a
/// native child window of its own, so the pointer is blanked by giving that window (and the panel
/// holding it) a fully transparent class cursor, then restoring the original ones.
/// </summary>
sealed class VideoCursor
{
    const int GCLP_HCURSOR = -12;
    const uint WM_SETCURSOR = 0x0020, WM_MOUSEMOVE = 0x0200;
    const int HTCLIENT = 1;

    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")] static extern IntPtr SetClassLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] static extern IntPtr CreateCursor(IntPtr inst, int xHot, int yHot, int w, int h, byte[] and, byte[] xor);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point p);

    readonly IntPtr _blank;
    readonly Dictionary<IntPtr, IntPtr> _saved = new();

    public VideoCursor()
    {
        var and = new byte[128]; // 32x32, 1 bit per pixel: AND all ones + XOR all zeros = transparent
        Array.Fill(and, (byte)0xFF);
        _blank = CreateCursor(IntPtr.Zero, 0, 0, 32, 32, and, new byte[128]);
    }

    public bool Hidden => _saved.Count > 0;
    public IntPtr Blank => _blank;

    /// <summary>Hide or show the pointer over the video windows under <paramref name="root"/> (the panel handle).</summary>
    public void Set(IntPtr root, bool hidden)
    {
        if (root == IntPtr.Zero || _blank == IntPtr.Zero) return;
        if (hidden == Hidden) return;
        var windows = new List<IntPtr> { root };
        if (hidden) EnumChildWindows(root, (h, _) => { windows.Add(h); return true; }, IntPtr.Zero);
        else windows = _saved.Keys.ToList();
        foreach (var w in windows)
        {
            if (hidden) _saved[w] = SetClassLongPtr(w, GCLP_HCURSOR, _blank);
            else SetClassLongPtr(w, GCLP_HCURSOR, _saved[w]);
        }
        if (!hidden) _saved.Clear();
        // The pointer only changes on its next WM_SETCURSOR, so ask the window under it now.
        var under = WindowFromPoint(System.Windows.Forms.Cursor.Position);
        if (under != IntPtr.Zero)
            SendMessage(under, WM_SETCURSOR, under, (IntPtr)((int)WM_MOUSEMOVE << 16 | HTCLIENT));
    }
}
