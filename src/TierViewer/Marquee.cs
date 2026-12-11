using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// The see-through selection box drawn while dragging over the playlist, like the one in Windows Explorer.
/// It lives in the list's adorner layer, so the list itself does not change.
/// </summary>
public sealed class Marquee : Adorner
{
    static readonly Brush Fill = Freeze(new SolidColorBrush(Color.FromArgb(0x38, 0x4D, 0x8B, 0xD6)));
    static readonly Pen Edge = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 0x6E, 0xA6, 0xE8)), 1));
    Rect _rect;

    Marquee(UIElement owner) : base(owner) => IsHitTestVisible = false;

    /// <summary>Show the box over <paramref name="owner"/> (or move it there if it is already shown).</summary>
    public static Marquee? Show(UIElement owner, Marquee? current, Rect rect)
    {
        if (current == null)
        {
            if (AdornerLayer.GetAdornerLayer(owner) is not { } layer) return null;
            current = new Marquee(owner);
            layer.Add(current);
        }
        current._rect = rect;
        current.InvalidateVisual();
        return current;
    }

    public void Remove() => AdornerLayer.GetAdornerLayer(AdornedElement)?.Remove(this);

    protected override void OnRender(DrawingContext dc)
    {
        // Snap to whole pixels so the 1 px edge stays sharp.
        var r = new Rect(Math.Floor(_rect.X) + 0.5, Math.Floor(_rect.Y) + 0.5, Math.Round(_rect.Width), Math.Round(_rect.Height));
        dc.DrawRectangle(Fill, Edge, r);
    }

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }
}
