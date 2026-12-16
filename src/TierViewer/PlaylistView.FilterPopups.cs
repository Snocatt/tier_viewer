using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>Filter by a column header (number popup or tick list), the "?" cheat sheet and #tag suggestions.
/// Everything ends as words in the search box, the one source of truth.</summary>
public partial class PlaylistView
{
    // ---------------- shared popup frame ----------------

    static Popup MakePopup(UIElement anchor, UIElement content, PlacementMode placement = PlacementMode.Bottom)
    {
        var border = new Border
        {
            Background = Ui.Res("CardBrush"), BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 12, 10), Child = content,
        };
        TextElement.SetForeground(border, Ui.Res("TextBrush"));
        return new Popup { PlacementTarget = anchor, Placement = placement, StaysOpen = false, AllowsTransparency = true, Child = border };
    }

    /// <summary>Replace the words for which <paramref name="mine"/> is true with <paramref name="add"/>.</summary>
    void ReplaceWords(Func<string, bool> mine, IEnumerable<string> add)
    {
        var words = SplitWords(SearchBox.Text).Where(w => !mine(w)).Concat(add).ToList();
        FilterText = string.Join(' ', words);
    }

    // ---------------- header: "Filter by <column>…" ----------------

    /// <summary>Whether a column can be filtered from its header.</summary>
    internal static bool CanFilter(ColumnDef def) =>
        def.Rule != null || def.Id is "tier" or "tags" or "ext" || def.Id.StartsWith(PlaylistColumns.CategoryPrefix, StringComparison.Ordinal);

    void FilterByColumn(ColumnDef def, UIElement anchor)
    {
        if (def.Rule != null) NumberFilter(def, anchor);
        else TickFilter(def, anchor);
    }

    /// <summary>≥ / ≤ / between + value; Enter applies. Writes e.g. elo&gt;=1550 (between: two words).</summary>
    void NumberFilter(ColumnDef def, UIElement anchor)
    {
        string rule = def.Rule!;
        bool Mine(string w) => RuleRx.Match(w) is { Success: true } m && m.Groups[1].Value.Equals(rule, StringComparison.OrdinalIgnoreCase);
        var current = SplitWords(SearchBox.Text).Where(Mine).Select(w => RuleRx.Match(w)).ToList();

        var op = new ComboBox { Width = 92, Margin = new Thickness(0, 0, 6, 0) };
        op.Items.Add("≥"); op.Items.Add("≤"); op.Items.Add(L.T("list.filterBetween", "between"));
        var a = new TextBox { Width = 64, Padding = new Thickness(4, 2, 4, 2) };
        var and = new TextBlock { Text = L.T("list.filterAnd", "and"), Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        var b = new TextBox { Width = 64, Padding = new Thickness(4, 2, 4, 2) };
        void Sync() { and.Visibility = b.Visibility = op.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed; }
        op.SelectionChanged += (_, _) => Sync();
        if (current.Count >= 2) { op.SelectedIndex = 2; a.Text = current[0].Groups[3].Value; b.Text = current[1].Groups[3].Value; }
        else if (current.Count == 1) { op.SelectedIndex = current[0].Groups[2].Value.StartsWith('<') ? 1 : 0; a.Text = current[0].Groups[3].Value; }
        else op.SelectedIndex = 0;
        Sync();

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(op); row.Children.Add(a); row.Children.Add(and); row.Children.Add(b);
        if (def.Unit is { } unit)
            row.Children.Add(new TextBlock { Text = UnitText(unit), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.MutedBrush });
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = L.F("list.filterBy", "Filter by {0}", def.Header), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(row);
        panel.Children.Add(new TextBlock
        {
            Text = L.T("list.filterNumberHint", "Enter applies, an empty value removes the filter, Esc closes."),
            Foreground = Ui.MutedBrush, FontSize = 11.5, Margin = new Thickness(0, 8, 0, 0),
        });
        var popup = MakePopup(anchor, panel);

        static string? Num(string s) =>
            double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0
                ? v.ToString(CultureInfo.InvariantCulture) : null;
        void Apply()
        {
            var words = new List<string>();
            if (Num(a.Text) is { } x)
            {
                if (op.SelectedIndex == 2 && Num(b.Text) is { } y)
                {
                    double dx = double.Parse(x, CultureInfo.InvariantCulture), dy = double.Parse(y, CultureInfo.InvariantCulture);
                    words.Add($"{rule}>={(dx <= dy ? x : y)}");
                    words.Add($"{rule}<={(dx <= dy ? y : x)}");
                }
                else words.Add(rule + (op.SelectedIndex == 1 ? "<=" : ">=") + x);
            }
            ReplaceWords(Mine, words);
            popup.IsOpen = false;
        }
        panel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Apply(); }
            else if (e.Key == Key.Escape) { e.Handled = true; popup.IsOpen = false; }
        };
        popup.Opened += (_, _) => Dispatcher.BeginInvoke(() => { a.Focus(); a.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
        popup.IsOpen = true;
    }

    /// <summary>A tick list of the values present (tier, type, tags, tag category); written as one word, values joined by |.</summary>
    void TickFilter(ColumnDef def, UIElement anchor)
    {
        if (_library == null) return;
        var items = _library.Items;
        // (shown text, search word, count)
        List<(string Text, string Word, int Count)> values;
        Func<string, bool> isValue;
        if (def.Id == "tier")
        {
            values = Config.Tiers.OrderByDescending(t => t.Stars)
                .Select(t => (t.Label, t.Label, items.Count(i => i.Stars == t.Stars))).ToList();
            values.Add((L.T("list.unrated", "unrated"), "?", items.Count(i => i.Stars == null)));
            isValue = p => p == "?" || p.Equals("unrated", StringComparison.OrdinalIgnoreCase)
                           || Config.Tiers.Any(t => p.Equals(t.Label, StringComparison.OrdinalIgnoreCase));
        }
        else if (def.Id == "ext")
        {
            values = items.Select(PlaylistColumns.Ext).Where(e => e != "").GroupBy(e => e).OrderByDescending(g => g.Count())
                .Select(g => ("." + g.Key, "ext:" + g.Key, g.Count())).ToList();
            isValue = p => p.StartsWith("ext:", StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            string? category = def.Id == "tags" ? null : def.En;
            values = items.SelectMany(i => i.Tags)
                .Where(t => !t.Contains(' ') && (category == null || string.Equals(TagStyle.CategoryOf(t)?.Trim(), category, StringComparison.OrdinalIgnoreCase)))
                .GroupBy(t => t, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => (g.Key, "#" + g.Key, g.Count())).ToList();
            var words = values.Select(v => v.Word).ToHashSet(StringComparer.OrdinalIgnoreCase);
            isValue = p => words.Contains(p);
        }
        bool Mine(string w) => !w.StartsWith('-') && w.Split('|', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } parts && parts.All(isValue);
        var ticked = SplitWords(SearchBox.Text).Where(Mine).SelectMany(w => w.Split('|')).Select(p => p == "unrated" ? "?" : p)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var boxes = new List<(CheckBox Box, string Word)>();
        var list = new StackPanel();
        foreach (var (text, word, count) in values)
        {
            var box = new CheckBox { Content = $"{text}  ({count})", IsChecked = ticked.Contains(word), Margin = new Thickness(0, 2, 0, 2) };
            boxes.Add((box, word));
            list.Children.Add(box);
        }
        if (values.Count == 0)
            list.Children.Add(new TextBlock { Text = L.T("list.filterNoValues", "Nothing to choose here yet."), Foreground = Ui.MutedBrush });
        var panel = new StackPanel { MinWidth = 180 };
        panel.Children.Add(new TextBlock { Text = L.F("list.filterBy", "Filter by {0}", def.Header), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var apply = new Button { Content = L.T("list.filterApply", "Apply"), Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(apply);
        var popup = MakePopup(anchor, panel);
        void Apply()
        {
            var chosen = boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Word).ToList();
            ReplaceWords(Mine, chosen.Count == 0 ? Array.Empty<string>() : new[] { string.Join('|', chosen) });
            popup.IsOpen = false;
        }
        apply.Click += (_, _) => Apply();
        panel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Apply(); }
            else if (e.Key == Key.Escape) { e.Handled = true; popup.IsOpen = false; }
        };
        popup.Opened += (_, _) => Dispatcher.BeginInvoke(() => { if (boxes.Count > 0) boxes[0].Box.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
        popup.IsOpen = true;
    }

    // ---------------- "?" cheat sheet ----------------

    void SearchHelp_Click(object sender, RoutedEventArgs e)
    {
        var grid = new System.Windows.Controls.Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        void Line(string word, string meaning, bool head = false)
        {
            int r = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition());
            var w = new TextBlock { Text = word, Margin = new Thickness(0, head ? 8 : 1, 14, 1), FontFamily = new FontFamily("Consolas"), Foreground = Ui.Res("AccentBrush") };
            var m = new TextBlock { Text = meaning, Margin = new Thickness(0, head ? 8 : 1, 0, 1) };
            if (head) { w.Text = ""; m.FontWeight = FontWeights.SemiBold; m.Foreground = Ui.MutedBrush; }
            System.Windows.Controls.Grid.SetRow(w, r); System.Windows.Controls.Grid.SetRow(m, r); System.Windows.Controls.Grid.SetColumn(m, 1);
            grid.Children.Add(w); grid.Children.Add(m);
        }
        Line("", L.T("help.search.words", "All words must match"), true);
        Line("text", L.T("help.search.text", "part of the name or a tag"));
        Line("#tag", L.T("help.search.tag", "has exactly this tag"));
        Line("S  A  ?", L.T("help.search.tier", "this tier; ? = unrated"));
        Line("a|b", L.T("help.search.or", "either word"));
        Line("-word", L.T("help.search.not", "not this word"));
        Line("untagged  held", L.T("help.search.special", "no tags; in the hold folder"));
        Line("no:actor", L.T("help.search.noCategory", "no tag of that category"));
        Line("subs  nosubs:ko", L.T("help.search.subs", "subtitles (any, or a language)"));
        Line("folder:  ext:  channel:", L.T("help.search.textRules", "text in that column"));
        Line("", L.T("help.search.numbers", "Numbers: word then < > <= >= = and a value, e.g. plays>=3"), true);
        foreach (var col in PlaylistColumns.All.Where(c => c.Rule != null))
            Line(col.Rule!, col.Header + (col.Unit is { } u ? $"  ({UnitText(u)})" : ""));
        Line("up  down", L.T("help.search.upDown", "days since the last promotion / demotion"));
        var panel = new StackPanel();
        panel.Children.Add(grid);
        panel.Children.Add(new TextBlock
        {
            Text = L.T("help.search.tip", "Tip: right-click a column title → Filter by… Esc clears the search."),
            Foreground = Ui.MutedBrush, FontSize = 11.5, Margin = new Thickness(0, 10, 0, 0),
        });
        var popup = MakePopup(SearchHelpButton, new ScrollViewer { Content = panel, MaxHeight = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        popup.Placement = PlacementMode.Bottom;
        popup.IsOpen = true;
    }

    // ---------------- #tag suggestions in the search box ----------------

    Popup? _tagPopup;
    ListBox? _tagList;

    /// <summary>The "#fragment" the caret is in, or null.</summary>
    (int Start, string Fragment)? TagFragment()
    {
        var text = SearchBox.Text;
        int caret = SearchBox.CaretIndex;
        int start = text.LastIndexOf(' ', Math.Max(0, caret - 1)) + 1;
        if (caret < start) return null;
        var word = text[start..caret];
        if (word.StartsWith('-')) { start++; word = word[1..]; }
        int bar = word.LastIndexOf('|');
        if (bar >= 0) { start += bar + 1; word = word[(bar + 1)..]; }
        return word.StartsWith('#') ? (start, word[1..]) : null;
    }

    void UpdateTagSuggestions()
    {
        if (_library == null || !SearchBox.IsKeyboardFocused || TagFragment() is not { } f) { CloseTagSuggestions(); return; }
        var tags = _library.TagCounts().Where(t => t.Count > 0 && !t.Tag.Contains(' ') && t.Tag.StartsWith(f.Fragment, StringComparison.OrdinalIgnoreCase)
                                                    && !t.Tag.Equals(f.Fragment, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(t => t.Count).Take(8).ToList();
        if (tags.Count == 0) { CloseTagSuggestions(); return; }
        if (_tagPopup == null)
        {
            _tagList = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Ui.Res("TextBrush"), Focusable = false, MinWidth = 160 };
            _tagList.PreviewMouseLeftButtonUp += (_, _) => AcceptTag();
            _tagPopup = new Popup
            {
                PlacementTarget = SearchBox, Placement = PlacementMode.Bottom, StaysOpen = true, AllowsTransparency = true,
                Child = new Border { Background = Ui.Res("CardBrush"), BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(2), Child = _tagList },
            };
        }
        _tagList!.Items.Clear();
        foreach (var (tag, count) in tags) _tagList.Items.Add(new ListBoxItem { Content = $"#{tag}  ({count})", Tag = tag, Focusable = false });
        _tagList.SelectedIndex = 0;
        _tagPopup.IsOpen = true;
    }

    void CloseTagSuggestions() { if (_tagPopup != null) _tagPopup.IsOpen = false; }

    void SearchBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => CloseTagSuggestions();

    bool TagSuggestionsOpen => _tagPopup?.IsOpen == true;

    void AcceptTag()
    {
        if (_tagList?.SelectedItem is not ListBoxItem { Tag: string tag } || TagFragment() is not { } f) { CloseTagSuggestions(); return; }
        var text = SearchBox.Text;
        int end = f.Start + 1 + f.Fragment.Length;
        var rest = text[end..];
        var insert = "#" + tag + (rest.StartsWith(' ') ? "" : " ");
        CloseTagSuggestions();
        SearchBox.Text = text[..f.Start] + insert + rest;
        SearchBox.CaretIndex = f.Start + insert.Length;
        CloseTagSuggestions();
    }

    /// <summary>Up/Down/Enter/Tab/Esc while suggestions are open. Returns whether the key was used.</summary>
    bool TagSuggestionKey(Key key)
    {
        if (!TagSuggestionsOpen || _tagList == null) return false;
        switch (key)
        {
            case Key.Down: _tagList.SelectedIndex = Math.Min(_tagList.Items.Count - 1, _tagList.SelectedIndex + 1); return true;
            case Key.Up: _tagList.SelectedIndex = Math.Max(0, _tagList.SelectedIndex - 1); return true;
            case Key.Enter or Key.Tab: AcceptTag(); return true;
            case Key.Escape: CloseTagSuggestions(); return true;
        }
        return false;
    }
}
