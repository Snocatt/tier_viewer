using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// A tag input with a dropdown of existing tags (most used first, with counts) that filters as you type.
/// ↑ ↓ pick, Enter / Tab add, comma separates several tags, Esc cancels.
/// </summary>
public sealed class TagBox : Grid
{
    readonly TextBox _box = new() { MinWidth = 160, Padding = new Thickness(6, 2, 6, 2), VerticalContentAlignment = VerticalAlignment.Center };
    readonly ListBox _list = new() { MaxHeight = 260, MinWidth = 200, BorderThickness = new Thickness(0), Focusable = false };
    readonly Popup _popup = new() { StaysOpen = true, AllowsTransparency = true, Placement = PlacementMode.Bottom };
    readonly Func<List<(string Tag, int Count)>> _source;
    readonly Func<IEnumerable<string>> _exclude;

    /// <summary>Text to add (may hold several tags separated by commas).</summary>
    public event Action<string>? Committed;
    public event Action? Cancelled;

    public TagBox(Func<List<(string Tag, int Count)>> source, Func<IEnumerable<string>> exclude)
    {
        _source = source;
        _exclude = exclude;
        Children.Add(_box);
        _list.Background = (Brush)Application.Current.FindResource("CardBrush");
        _list.Foreground = (Brush)Application.Current.FindResource("TextBrush");
        _popup.Child = new Border
        {
            Child = _list, BorderBrush = (Brush)Application.Current.FindResource("BorderBrush"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Background = _list.Background, Padding = new Thickness(2),
        };
        _popup.PlacementTarget = _box;

        _box.TextChanged += (_, _) => Fill();
        _box.GotKeyboardFocus += (_, _) => Fill();
        _box.LostKeyboardFocus += (_, e) =>
        {
            // Clicking a suggestion moves focus into the list; anything else closes the box.
            if (e.NewFocus is DependencyObject d && IsInside(d)) return;
            _popup.IsOpen = false;
        };
        _box.PreviewKeyDown += OnKey;
        // The list never takes focus (typing stays in the box); a click picks the row under the mouse.
        _list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            for (var d = e.OriginalSource as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d))
                if (d is ListBoxItem { Tag: string tag }) { Accept(tag); break; }
            e.Handled = true;
        };
    }

    public string Text { get => _box.Text; set => _box.Text = value; }

    public void FocusInput()
    {
        _box.Focus();
        Keyboard.Focus(_box);
        _box.CaretIndex = _box.Text.Length;
    }

    bool IsInside(DependencyObject d)
    {
        for (var p = d; p != null; p = VisualTreeHelper.GetParent(p) ?? LogicalTreeHelper.GetParent(p))
            if (p == _list || p == this) return true;
        return false;
    }

    /// <summary>The tag being typed: the text after the last comma.</summary>
    string Current => _box.Text.Split(',')[^1].Trim().TrimStart('#');

    void Fill()
    {
        var all = _source();
        // "category:tag" lists only that category's tags and gives a new tag that category.
        var (category, typed) = TagStyle.SplitTyped(Current, all.Select(c => c.Tag));
        var taken = new HashSet<string>(_exclude().Select(TagDb.AsciiLower));
        foreach (var t in _box.Text.Split(',').SkipLast(1)) taken.Add(TagDb.AsciiLower(TagStyle.SplitTyped(t.Trim().TrimStart('#'), Array.Empty<string>()).Tag));
        var matches = all
            .Where(c => !taken.Contains(TagDb.AsciiLower(c.Tag)))
            .Where(c => category == null || string.Equals(TagStyle.CategoryOf(c.Tag), category, StringComparison.OrdinalIgnoreCase))
            .Where(c => typed == "" || c.Tag.Contains(typed, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => typed != "" && c.Tag.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(c => c.Count)
            .Take(30).ToList();
        _list.Items.Clear();
        // A new name goes on top, never a long scroll away: Enter picks it when no existing tag starts
        // with what was typed, otherwise it is one ↑ above the best match.
        bool isNew = typed != "" && !all.Any(c => string.Equals(c.Tag, typed, StringComparison.OrdinalIgnoreCase));
        if (isNew)
        {
            var cat = category == null ? "" :
                TagStyle.Categories().Any(c => string.Equals(c, category, StringComparison.OrdinalIgnoreCase)) ? L.F("tagbox.in {}", "  in {0}", category) : L.F("tagbox.in new category {}", "  in new category {0}", category);
            _list.Items.Add(new ListBoxItem
            {
                Content = new TextBlock { Text = L.F("tagbox.+ new tag #{}{}", "+ new tag  #{0}{1}", typed.Replace(' ', '_'), cat), FontStyle = FontStyles.Italic },
                Tag = category == null ? typed : category + ":" + typed, Padding = new Thickness(6, 2, 6, 2), Focusable = false,
            });
        }
        else if (category != null && typed == "" && !TagStyle.Categories().Any(c => string.Equals(c, category, StringComparison.OrdinalIgnoreCase)))
            _list.Items.Add(new ListBoxItem
            {
                Content = new TextBlock { Text = L.F("tagbox.New category {}: type the tag", "New category {0}: type the tag", category), FontStyle = FontStyles.Italic },
                Padding = new Thickness(6, 2, 6, 2), Focusable = false, IsEnabled = false,
            });
        var muted = (Brush)Application.Current.FindResource("MutedBrush");
        foreach (var (tag, count) in matches)
        {
            var row = new DockPanel();
            var n = new TextBlock { Text = count.ToString(), Foreground = muted, Margin = new Thickness(16, 0, 2, 0) };
            DockPanel.SetDock(n, Dock.Right);
            row.Children.Add(n);
            row.Children.Add(new TextBlock { Text = "#" + tag });
            _list.Items.Add(new ListBoxItem { Content = row, Tag = tag, Padding = new Thickness(6, 2, 6, 2), Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch });
        }
        bool prefix = typed != "" && matches.Count > 0 && matches[0].Tag.StartsWith(typed, StringComparison.OrdinalIgnoreCase);
        _list.SelectedIndex = typed == "" || _list.Items.Count == 0 ? -1 : isNew && prefix ? 1 : 0;
        _popup.IsOpen = _list.Items.Count > 0 && _box.IsKeyboardFocused;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when _list.Items.Count > 0:
                _list.SelectedIndex = Math.Min(_list.Items.Count - 1, _list.SelectedIndex + 1);
                _list.ScrollIntoView(_list.SelectedItem);
                break;
            case Key.Up when _list.Items.Count > 0:
                _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 1);
                _list.ScrollIntoView(_list.SelectedItem);
                break;
            case Key.Tab when _list.SelectedItem is ListBoxItem { Tag: string tag }:
                Replace(tag + ", ");
                break;
            case Key.Enter:
                if (_list.SelectedItem is ListBoxItem { Tag: string pick } && _popup.IsOpen) Accept(pick);
                else Commit();
                break;
            case Key.Escape:
                _popup.IsOpen = false;
                Cancelled?.Invoke();
                break;
            default: return;
        }
        e.Handled = true;
    }

    void Replace(string tag)
    {
        var parts = _box.Text.Split(',').SkipLast(1).Select(p => p.Trim()).Where(p => p != "").ToList();
        parts.Add(tag);
        _box.Text = string.Join(", ", parts);
        _box.CaretIndex = _box.Text.Length;
    }

    void Accept(string tag)
    {
        Replace(tag);
        Commit();
    }

    void Commit()
    {
        _popup.IsOpen = false;
        var text = _box.Text.Trim().Trim(',');
        if (text == "") { Cancelled?.Invoke(); return; }
        _box.Text = "";
        Committed?.Invoke(text);
    }
}

/// <summary>Per-tag colour and category (stored in the user's settings, shared by all libraries).</summary>
public static class TagStyle
{
    /// <summary>Colours to pick from (name, hex).</summary>
    public static readonly (string Name, string Hex)[] Palette =
    {
        ("Red", "#E5534B"), ("Orange", "#E0823D"), ("Yellow", "#D9B43A"), ("Green", "#57AB5A"),
        ("Teal", "#39A5A5"), ("Blue", "#4A8FE0"), ("Purple", "#9D6BE0"), ("Pink", "#E05FA8"),
    };

    static string Key(string tag) => TagDb.AsciiLower(tag);

    public static Brush? ColorOf(string tag) =>
        Settings.Current.TagColors.TryGetValue(Key(tag), out var hex) && ColorConverter.ConvertFromString(hex) is Color c
            ? new SolidColorBrush(c) : null;

    public static void SetColor(string tag, string? hex)
    {
        if (hex == null) Settings.Current.TagColors.Remove(Key(tag)); else Settings.Current.TagColors[Key(tag)] = hex;
        Settings.Current.Save();
    }

    public static string? CategoryOf(string tag) => Settings.Current.TagCategories.GetValueOrDefault(Key(tag));

    public static void SetCategory(string tag, string? category)
    {
        if (string.IsNullOrWhiteSpace(category)) Settings.Current.TagCategories.Remove(Key(tag));
        else Settings.Current.TagCategories[Key(tag)] = category.Trim();
        Settings.Current.Save();
    }

    /// <summary>Split typed "category:tag" into its parts. Category is null when there is no colon, a side is
    /// empty before the tag, or the whole text is already a known tag (such as "re:zero").</summary>
    public static (string? Category, string Tag) SplitTyped(string typed, IEnumerable<string> known)
    {
        int at = typed.IndexOf(':');
        if (at <= 0 || known.Any(k => string.Equals(k, typed, StringComparison.OrdinalIgnoreCase))) return (null, typed);
        var cat = typed[..at].Trim();
        if (cat == "") return (null, typed);
        // Keep the spelling of a category that already exists.
        cat = Categories().FirstOrDefault(c => string.Equals(c, cat, StringComparison.OrdinalIgnoreCase)) ?? cat;
        return (cat, typed[(at + 1)..].Trim());
    }

    public static List<string> Categories() =>
        Settings.Current.TagCategories.Values.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Move a tag's colour and category to its new name (rename / merge).</summary>
    public static void Rename(string from, string to)
    {
        var s = Settings.Current;
        if (s.TagColors.Remove(Key(from), out var hex)) s.TagColors.TryAdd(Key(to), hex);
        if (s.TagCategories.Remove(Key(from), out var cat)) s.TagCategories.TryAdd(Key(to), cat);
        s.Save();
    }
}
