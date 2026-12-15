using System;
using System.Runtime.InteropServices;

namespace TierViewer;

/// <summary>Win32 calls for moving the main window by dragging inside the video area.</summary>
static class WindowDrag
{
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
}
