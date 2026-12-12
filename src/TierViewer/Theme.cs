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
    /// <summary>Colours for added tiers (after D), in order.</summary>
    public static readonly string[] ExtraTierColors = { "#3A9EAE", "#4A78C8", "#C85A8C", "#8A6A4A" };

    /// <summary>Color for a tier (by stars), or the "unrated" gray for null.</summary>
    public static Brush TierBrush(int? stars)
    {
        if (stars is not { } s || Config.ByStars(s) is not { } tier) return Find("TierUnrated");
        return Brush(TierColor(tier));
    }

    /// <summary>The tier's colour as #RRGGBB: the user's pick, else S..D's own colour, else one of the added-tier colours.</summary>
    public static string TierColor(Config.Tier tier)
    {
        if (Settings.Current.TierColors.TryGetValue(tier.Folder, out var hex) && Parse(hex) != null) return hex;
        return DefaultTierColor(tier);
    }

    public static string DefaultTierColor(Config.Tier tier)
    {
        if (!tier.Extra && Find("Tier" + Config.DefaultLabel(tier.Stars)) is SolidColorBrush own) return own.Color.ToString().Remove(1, 2);
        int index = Config.Tiers.Where(t => t.Extra).ToList().IndexOf(tier);
        return ExtraTierColors[Math.Clamp(index, 0, ExtraTierColors.Length - 1)];
    }

    static readonly Dictionary<string, Brush> Brushes_ = new(StringComparer.OrdinalIgnoreCase);

    static Brush Brush(string hex)
    {
        if (Brushes_.TryGetValue(hex, out var b)) return b;
        b = Parse(hex) is { } c ? new SolidColorBrush(c) : Brushes.Gray;
        b.Freeze();
        return Brushes_[hex] = b;
    }

    /// <summary>"#RRGGBB" as a colour, or null.</summary>
    public static Color? Parse(string? hex)
    {
        try { return hex != null && hex.StartsWith('#') ? (Color)ColorConverter.ConvertFromString(hex) : null; }
        catch { return null; }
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
