using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// Shared building blocks for the code-built windows: dark window colours, headings, notes,
/// label + input rows, buttons and link buttons. One look everywhere.
/// </summary>
public static class Ui
{
    public static Brush Res(string key) => (Brush)Application.Current.FindResource(key);
    public static Brush MutedBrush => Res("MutedBrush");

    /// <summary>The dark window colours.</summary>
    public static void Dress(Window w)
    {
        w.Background = Res("PanelBrush");
        w.Foreground = Res("TextBrush");
    }

    public static TextBlock Heading(string text, double top = 16, double bottom = 6, double size = 16) => new()
    {
        Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, top, 0, bottom),
    };

    /// <summary>A small upper-case section title inside a page ("SHOWING").</summary>
    public static TextBlock Section(string text) => new()
    {
        Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = MutedBrush,
        Margin = new Thickness(0, 16, 0, 4),
    };

    /// <summary>Muted text that wraps.</summary>
    public static TextBlock Note(string text, double top = 0, double bottom = 6) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, bottom), Foreground = MutedBrush,
    };

    public static TextBlock Muted(string text, double top = 0) => new()
    {
        Text = text, Margin = new Thickness(0, top, 0, 3), Foreground = MutedBrush,
    };

    /// <summary>Label, input and an optional unit on one line.</summary>
    public static DockPanel Row(string label, FrameworkElement input, string? unit = null, double labelWidth = 170)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), LastChildFill = false };
        row.Children.Add(new TextBlock { Text = label, Width = labelWidth, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        row.Children.Add(input);
        if (unit != null)
            row.Children.Add(new TextBlock { Text = unit, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = MutedBrush });
        return row;
    }

    /// <summary>A check box or similar with the usual spacing and text colour.</summary>
    public static T Spaced<T>(T e) where T : FrameworkElement
    {
        e.Margin = new Thickness(0, 8, 0, 4);
        if (e is Control c) c.Foreground = Res("TextBrush");
        return e;
    }

    public static Button Btn(string text, Action click, string? tip = null, double padX = 8)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(padX, 3, padX, 3), ToolTip = tip };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Right-aligned dialog buttons (OK, Cancel …).</summary>
    public static StackPanel Buttons(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        foreach (var b in buttons) { b.MinWidth = 80; b.Margin = new Thickness(6, 0, 0, 0); b.Padding = new Thickness(8, 3, 8, 3); panel.Children.Add(b); }
        return panel;
    }

    /// <summary>A text link in the accent colour.</summary>
    public static Button Link(string text, Action click)
    {
        var b = new Button
        {
            Content = text, Style = (Style)Application.Current.FindResource("FlatButton"), Foreground = Res("AccentBrush"),
            Padding = new Thickness(0, 2, 0, 2), Margin = new Thickness(0, 0, 18, 0),
        };
        b.Click += (_, _) => click();
        return b;
    }
}
