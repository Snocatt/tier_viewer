using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;

namespace TierViewer;

/// <summary>Colors and window chrome shared by the whole app (brushes live in App.xaml).</summary>
public static class Theme
{
    static readonly string[] DefaultOrder = { "S", "A", "B", "C", "D" };

    /// <summary>Color for a tier (by stars), or the "unrated" gray for null.</summary>
    public static Brush TierBrush(int? stars)
    {
        if (stars is not { } s || Config.ByStars(s) is not { } tier) return Find("TierUnrated");
        // Labels S..D have their own color; other labels borrow one by position (best tier first).
        if (Application.Current?.TryFindResource("Tier" + tier.Label) is Brush own) return own;
        int index = Config.Tiers.ToList().IndexOf(tier);
        return Find("Tier" + DefaultOrder[Math.Clamp(index, 0, DefaultOrder.Length - 1)]);
    }

    static Brush Find(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

    // ---------------- dark title bar ----------------

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    const int DwmwaUseImmersiveDarkMode = 20;

    /// <summary>Keep the native title bar, but in its dark variant (Windows 10 20H1+ / 11).</summary>
    public static void UseDarkTitleBar(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        int on = 1;
        DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref on, sizeof(int));
    }
}

/// <summary>Binds a tier color: value is the item's stars (int? ; null = unrated).</summary>
public sealed class TierBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Theme.TierBrush(value as int?);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
