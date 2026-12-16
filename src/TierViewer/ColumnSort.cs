using System.Windows;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>
/// Sort arrow for a list column: the header template (App.xaml) shows <c>Glyph</c> after the title and uses
/// the normal text colour while it is set.
/// </summary>
public static class ColumnSort
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.RegisterAttached(
        "Glyph", typeof(string), typeof(ColumnSort), new PropertyMetadata(null));

    public static string? GetGlyph(DependencyObject d) => (string?)d.GetValue(GlyphProperty);
    public static void SetGlyph(DependencyObject d, string? value) => d.SetValue(GlyphProperty, value);

    /// <summary>Put ▲ (ascending) or ▼ (descending) on <paramref name="sorted"/> and clear it on the others.</summary>
    public static void Mark(IEnumerable<GridViewColumn> columns, GridViewColumn? sorted, bool descending)
    {
        foreach (var c in columns) SetGlyph(c, c == sorted ? (descending ? "▼" : "▲") : null);
    }
}
