using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TierViewer;

/// <summary>
/// Saves and restores a window's size, position and maximized state with the Win32 placement calls.
/// They work in device pixels, so mixed-DPI monitors are handled, and Windows moves a window that
/// would land off every screen (e.g. a monitor that is gone) back onto a visible one.
/// </summary>
static class WindowPlacement
{
    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPLACEMENT
    {
        public int length, flags, showCmd;
        public POINT minPosition, maxPosition;
        public RECT normalPosition;
    }

    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT wp);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT wp);

    const int SW_HIDE = 0, WPF_RESTORETOMAXIMIZED = 2;

    /// <summary>The window's normal (restored) bounds in device pixels, plus whether it is maximized.
    /// <paramref name="maximized"/> overrides the window's own state (fullscreen counts as its earlier state).</summary>
    public static Settings.WindowBounds? Get(Window w, bool? maximized = null)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return null;
        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref wp)) return null;
        var r = wp.normalPosition;
        bool max = maximized ?? (w.WindowState == WindowState.Maximized
            || (w.WindowState == WindowState.Minimized && (wp.flags & WPF_RESTORETOMAXIMIZED) != 0));
        return new Settings.WindowBounds(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, max);
    }

    /// <summary>Call from SourceInitialized, before the window is shown.</summary>
    public static void Apply(Window w, Settings.WindowBounds? b)
    {
        if (b == null || b.Width < 200 || b.Height < 150) return;
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return;
        var wp = new WINDOWPLACEMENT
        {
            length = Marshal.SizeOf<WINDOWPLACEMENT>(),
            showCmd = SW_HIDE, // set the bounds only; WPF shows the window as usual
            normalPosition = new RECT { Left = b.Left, Top = b.Top, Right = b.Left + b.Width, Bottom = b.Top + b.Height },
        };
        SetWindowPlacement(hwnd, ref wp);
        if (b.Maximized) w.WindowState = WindowState.Maximized;
    }

    /// <summary>A secondary window opens at the size it had when last closed (it still centres on its owner).
    /// Call after the window sets its default Width and Height.</summary>
    public static void RememberSize(Window w, string name)
    {
        if (Settings.Current.WindowSizes.TryGetValue(name, out var s))
        {
            var area = SystemParameters.WorkArea;
            w.Width = Math.Clamp(s.Width, Math.Max(w.MinWidth, 200), Math.Max(area.Width, 200));
            w.Height = Math.Clamp(s.Height, Math.Max(w.MinHeight, 150), Math.Max(area.Height, 150));
        }
        w.Closing += (_, _) =>
        {
            var r = w.WindowState == WindowState.Normal ? new Rect(0, 0, w.ActualWidth, w.ActualHeight) : w.RestoreBounds;
            if (r.Width < 100 || r.Height < 100) return;
            Settings.Current.WindowSizes[name] = new Settings.Size2(Math.Round(r.Width), Math.Round(r.Height));
            Settings.Current.Save();
        };
    }
}
