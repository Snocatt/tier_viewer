using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>Filter chips under the search box. The box text is the one source of truth: chips only show its words,
/// and ✕ removes a word from the text.</summary>
public partial class PlaylistView
{
    /// <summary>"Save as collection…" pressed on the chip row (the main window asks for a name).</summary>
    public event Action<string>? SaveFilterRequested;

    static string[] SplitWords(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    void BuildFilterChips()
    {
        FilterChips.Children.Clear();
        var words = SplitWords(SearchBox.Text);
        FilterChips.Visibility = words.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (words.Length == 0) return;
        for (int n = 0; n < words.Length; n++)
        {
            int index = n;
            FilterChips.Children.Add(Chip(ChipText(words[n]), ChipTip(words[n]), () => RemoveWord(index)));
        }
        FilterChips.Children.Add(LinkButton(L.T("list.filterClear", "Clear"), () => FilterText = ""));
        FilterChips.Children.Add(LinkButton(L.T("list.filterSave", "Save as collection…"),
            () => SaveFilterRequested?.Invoke(string.Join(' ', SplitWords(SearchBox.Text)))));
    }

    void RemoveWord(int index)
    {
        var words = SplitWords(SearchBox.Text).ToList();
        if (index < words.Count) words.RemoveAt(index);
        FilterText = string.Join(' ', words);
    }

    /// <summary>How a word reads on its chip: "plays ≥ 3", "not held", "#action or #music", "unrated".</summary>
    internal static string ChipText(string word)
    {
        if (word.Contains('|') && word.Length > 1)
            return string.Join(" " + L.T("list.filterOr", "or") + " ", word.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(ChipText));
        if (word.Length > 1 && word[0] == '-') return L.T("list.filterNot", "not") + " " + ChipText(word[1..]);
        if (word == "?") return L.T("list.unrated", "unrated");
        if (RuleRx.Match(word) is { Success: true } m)
        {
            var op = m.Groups[2].Value switch { ">=" => "≥", "<=" => "≤", var o => o };
            var unit = RuleColumn(m.Groups[1].Value)?.Unit == "%" ? "%" : "";
            return $"{m.Groups[1].Value.ToLowerInvariant()} {op} {m.Groups[3].Value}{unit}";
        }
        return word;
    }

    /// <summary>The column a rule word belongs to (null for up/down, which have none).</summary>
    internal static ColumnDef? RuleColumn(string rule) =>
        PlaylistColumns.All.FirstOrDefault(c => string.Equals(c.Rule, rule, StringComparison.OrdinalIgnoreCase));

    static string ChipTip(string word)
    {
        var bare = word.TrimStart('-');
        if (RuleRx.Match(bare) is { Success: true } m && RuleColumn(m.Groups[1].Value) is { } col)
            return col.Unit is { } u ? $"{col.Header} ({UnitText(u)})" : col.Header;
        return L.T("list.filterChipTip", "Click ✕ to remove this word from the search");
    }

    internal static string UnitText(string unit) => unit switch
    {
        "min" => L.T("unit.min", "minutes"),
        "MB" => "MB",
        "%" => "%",
        "days ago" => L.T("unit.daysAgo", "days ago"),
        "days" => L.T("unit.days", "days"),
        "Mbps" => "Mbps",
        "lines" => L.T("unit.lines", "lines, e.g. 1080"),
        _ => unit,
    };

    Border Chip(string text, string tip, Action remove)
    {
        var x = new TextBlock
        {
            Text = "✕", FontSize = 11, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("MutedBrush"), Cursor = Cursors.Hand,
            ToolTip = L.T("list.filterRemove", "Remove this word"),
        };
        x.MouseEnter += (_, _) => x.Foreground = (Brush)FindResource("TextBrush");
        x.MouseLeave += (_, _) => x.Foreground = (Brush)FindResource("MutedBrush");
        x.MouseLeftButtonUp += (_, e) => { e.Handled = true; remove(); };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new TextBlock { Text = text, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(x);
        return new Border
        {
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(0, 4, 6, 0),
            BorderBrush = (Brush)FindResource("BorderBrush"), Background = (Brush)FindResource("HoverBrush"),
            Padding = new Thickness(9, 2, 8, 3), ToolTip = tip, Child = panel,
        };
    }

    TextBlock LinkButton(string text, Action click)
    {
        var t = new TextBlock
        {
            Text = text, FontSize = 12.5, Margin = new Thickness(4, 6, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("AccentBrush"), Cursor = Cursors.Hand,
        };
        t.MouseEnter += (_, _) => t.TextDecorations = TextDecorations.Underline;
        t.MouseLeave += (_, _) => t.TextDecorations = null;
        t.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return t;
    }
}
