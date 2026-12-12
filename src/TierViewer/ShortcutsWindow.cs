using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// Help → Keyboard shortcuts: every command by category, with its keys drawn as key caps.
/// Click a command's keys, then press a key to change it. Changes are saved at once.
/// </summary>
public sealed class ShortcutsWindow : Window
{
    /// <summary>Called after a change was saved, so the main window can bind the new keys.</summary>
    readonly Action _applied;
    readonly StackPanel _body = new() { Margin = new Thickness(20, 4, 20, 16) };
    readonly TextBox _search = new() { Width = 220, VerticalAlignment = VerticalAlignment.Center };
    readonly Dictionary<string, List<string>> _keys = new();
    string? _capturing;   // command whose keys are being recorded
    bool _fresh;          // the next key replaces the old ones (then later keys add to them)

    static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    static readonly (string Name, Func<string, bool> Has)[] Categories =
    {
        ("Playback", id => id is "pause" or "fullscreen" or "exitfs" or "skim" || id.StartsWith("seek:") ||
                           id.StartsWith("volume:") || id.StartsWith("speed:") || id.StartsWith("frame:")),
        ("Moving around", id => id is "next" or "prev" or "group:first" or "group:last" or "random" or "repeat" or "unrated"),
        ("Rating", id => id.StartsWith("rate:")),
        ("Tags and moments", id => id.StartsWith("tag:") || id is "addtag" or "tagpick" or "moment" or "moment:remove"),
        ("List", id => id is "selectall" or "search" or "view" or "filters" or "remove" or "trash"),
        ("Edit", id => id is "undo" or "redo" or "history"),
        ("Tools", _ => true),
    };

    /// <summary>Mouse and list actions that aren't rebindable, shown for reference.</summary>
    static readonly (string What, string[] Keys)[] Fixed =
    {
        ("Play a file", new[] { "Double-click", "Enter" }),
        ("Play only this group", new[] { "Double-click a header" }),
        ("Add a group to the playing groups", new[] { "Ctrl+Click a header" }),
        ("Select several files", new[] { "Ctrl+Click", "Shift+Click", "Drag" }),
        ("Fold / unfold a group (or every selected group)", new[] { "←", "→" }),
        ("Fold every group", new[] { "Ctrl+A", "←" }),
        ("Menu for a file, a selection, a group or the list", new[] { "Right-click" }),
    };

    public ShortcutsWindow(Action applied)
    {
        _applied = applied;
        Title = "Keyboard shortcuts";
        Width = 760;
        Height = 780;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "Shortcuts");
        ShowInTaskbar = false;
        Background = Res("PanelBrush");
        Foreground = Res("TextBrush");
        SourceInitialized += (_, _) => Theme.UseDarkTitleBar(this);

        foreach (var c in Hotkeys.All()) _keys[c.Id] = Hotkeys.KeysFor(c).ToList();

        // Header: title, hint, search.
        var header = new DockPanel { Margin = new Thickness(20, 16, 20, 8) };
        var searchBox = new Grid { VerticalAlignment = VerticalAlignment.Center };
        var hint = new TextBlock
        {
            Text = "Search commands or keys", Foreground = Res("MutedBrush"), IsHitTestVisible = false,
            Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        searchBox.Children.Add(_search);
        searchBox.Children.Add(hint);
        _search.TextChanged += (_, _) =>
        {
            hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Build();
        };
        DockPanel.SetDock(searchBox, Dock.Right);
        header.Children.Add(searchBox);
        header.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "Keyboard shortcuts", FontSize = 20, FontWeight = FontWeights.SemiBold },
                new TextBlock
                {
                    Text = "Click a command's keys, then press the new key. Press more keys to add them (up to three). " +
                           "Backspace clears, Esc cancels. Changes are saved at once.",
                    Foreground = Res("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 16, 0),
                },
            },
        });

        // Footer: restore defaults, close.
        var restore = new Button { Content = "Restore all defaults", MinWidth = 140 };
        restore.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Put every shortcut back to its default key?", "Keyboard shortcuts",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            foreach (var c in Hotkeys.All()) _keys[c.Id] = c.DefaultKeys.ToList();
            Save();
        };
        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 90 };
        close.Click += (_, _) => Close();
        var footer = new DockPanel { Margin = new Thickness(20, 10, 20, 14) };
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        footer.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { restore } });

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += (_, _) => _search.Focus();
        Build();
    }

    // ---------------- layout ----------------

    void Build()
    {
        _body.Children.Clear();
        var filter = _search.Text.Trim();
        bool Match(string name, IEnumerable<string> keys) => filter.Length == 0 ||
            name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
            keys.Any(k => Hotkeys.Display(k).Contains(filter, StringComparison.OrdinalIgnoreCase));

        var clashes = Clashes();
        var left = Hotkeys.All();
        foreach (var (name, has) in Categories)
        {
            var mine = left.Where(c => has(c.Id)).ToList();
            left = left.Except(mine).ToList();
            var shown = mine.Where(c => Match(c.Name, _keys[c.Id])).ToList();
            if (shown.Count == 0) continue;
            var card = Section(name);
            foreach (var c in shown) card.Children.Add(CommandRow(c, clashes));
        }

        var fixedRows = Fixed.Where(f => Match(f.What, f.Keys)).ToList();
        if (fixedRows.Count > 0)
        {
            var card = Section("Mouse and list (fixed)");
            foreach (var (what, keys) in fixedRows) card.Children.Add(Row(what, Caps(keys, null), null, false));
        }
        if (_body.Children.Count == 0)
            _body.Children.Add(new TextBlock { Text = "No command or key matches the search.", Foreground = Res("MutedBrush"), Margin = new Thickness(0, 12, 0, 0) });
    }

    StackPanel Section(string title)
    {
        _body.Children.Add(new TextBlock
        {
            Text = title.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Res("AccentBrush"),
            Margin = new Thickness(2, 14, 0, 6),
        });
        var rows = new StackPanel();
        _body.Children.Add(new Border
        {
            Background = Res("CardBrush"), BorderBrush = Res("BorderBrush"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(4), Child = rows,
        });
        return rows;
    }

    FrameworkElement CommandRow(Hotkeys.Command c, Dictionary<string, List<string>> clashes)
    {
        // Quick-tag keys come from the tag settings, so they are changed in Preferences.
        bool editable = !c.Id.StartsWith("tag:");
        var keys = _keys[c.Id];
        bool capturing = _capturing == c.Id;
        var caps = capturing
            ? new TextBlock { Text = keys.Count == 0 || _fresh ? "Press a key…" : string.Join("  ", keys.Select(Hotkeys.Display)) + "  + …",
                              Foreground = Res("AccentBrush"), VerticalAlignment = VerticalAlignment.Center }
            : Caps(keys.Select(Hotkeys.Display), k => clashes.TryGetValue(keys.First(x => Hotkeys.Display(x) == k), out var other)
                ? "Also used by: " + string.Join(", ", other.Where(o => o != c.Id).Select(NameOf)) : null);

        var keyBox = new Border
        {
            MinWidth = 190, Padding = new Thickness(6, 3, 6, 3), CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(1), Child = caps,
            BorderBrush = capturing ? Res("AccentBrush") : Brushes.Transparent,
            Background = capturing ? Res("AccentSoftBrush") : Brushes.Transparent,
            Cursor = editable ? Cursors.Hand : null,
            ToolTip = editable ? "Click, then press a key" : "Quick-tag keys are set in Preferences → Tiers and tags",
        };
        if (capturing) _captureBox = keyBox;
        if (editable)
        {
            keyBox.MouseEnter += (_, _) => { if (_capturing != c.Id) keyBox.BorderBrush = Res("BorderBrush"); };
            keyBox.MouseLeave += (_, _) => { if (_capturing != c.Id) keyBox.BorderBrush = Brushes.Transparent; };
            keyBox.MouseLeftButtonDown += (_, e) => { StartCapture(c.Id); e.Handled = true; };
        }

        Button? reset = null;
        if (editable && !keys.SequenceEqual(c.DefaultKeys))
        {
            reset = new Button
            {
                Content = "", FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 11,
                Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Back to the default: " + (c.DefaultKeys.Length == 0 ? "none" : string.Join(", ", c.DefaultKeys.Select(Hotkeys.Display))),
            };
            reset.Click += (_, _) => { _keys[c.Id] = c.DefaultKeys.ToList(); Save(); };
        }
        return Row(c.Name, keyBox, reset, !keys.SequenceEqual(c.DefaultKeys));
    }

    FrameworkElement Row(string name, FrameworkElement keys, Button? reset, bool changed)
    {
        var row = new DockPanel { Margin = new Thickness(8, 1, 6, 1), MinHeight = 32 };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(keys);
        right.Children.Add(reset ?? (FrameworkElement)new Border { Width = 31 }); // keep the key column lined up
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (changed) label.Inlines.Add(new System.Windows.Documents.Run("   changed") { Foreground = Res("MutedBrush"), FontSize = 11 });
        row.Children.Add(label);
        return row;
    }

    /// <summary>Keys drawn as key caps. A key with a clash tooltip is drawn in red.</summary>
    static FrameworkElement Caps(IEnumerable<string> keys, Func<string, string?>? clash)
    {
        var panel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var list = keys.ToList();
        if (list.Count == 0) panel.Children.Add(new TextBlock { Text = "—", Foreground = Res("MutedBrush"), Margin = new Thickness(4, 0, 0, 0) });
        foreach (var k in list)
        {
            var warn = clash?.Invoke(k);
            var parts = k.Length > 1 && k.Contains('+') && !k.EndsWith("+") ? k.Split('+') : new[] { k };
            var cap = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 8, 2) };
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) cap.Children.Add(new TextBlock { Text = "+", Foreground = Res("MutedBrush"), Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center });
                cap.Children.Add(new Border
                {
                    MinWidth = 24, Padding = new Thickness(7, 1, 7, 2), CornerRadius = new CornerRadius(4),
                    Background = Res("BgBrush"), BorderThickness = new Thickness(1, 1, 1, 2),
                    BorderBrush = warn != null ? Brushes.IndianRed : Res("BorderBrush"),
                    Child = new TextBlock
                    {
                        Text = parts[i], FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = warn != null ? Brushes.IndianRed : Res("TextBrush"),
                    },
                });
            }
            if (warn != null) cap.ToolTip = warn;
            panel.Children.Add(cap);
        }
        return panel;
    }

    static string NameOf(string id) => Hotkeys.All().FirstOrDefault(c => c.Id == id)?.Name ?? id;

    /// <summary>Key → the commands that use it, for keys used more than once.</summary>
    Dictionary<string, List<string>> Clashes() => _keys
        .SelectMany(kv => kv.Value.Select(k => (Key: k, Id: kv.Key)))
        .GroupBy(x => x.Key).Where(g => g.Count() > 1)
        .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());

    // ---------------- recording keys ----------------

    void StartCapture(string id)
    {
        _capturing = id;
        _fresh = true;
        Keyboard.Focus(this);
        Build();
    }

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_capturing == null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;
        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) { _capturing = null; Build(); return; }
        var list = _keys[_capturing];
        if (key is Key.Back && Keyboard.Modifiers == ModifierKeys.None)
        {
            list.Clear();
            _capturing = null;
            Save();
            return;
        }
        if (Hotkeys.Names(e).FirstOrDefault() is not { } name) return; // a lone modifier: wait for the key
        if (_fresh) { list.Clear(); _fresh = false; }
        if (!list.Contains(name))
        {
            if (list.Count >= 3) list.RemoveAt(0);
            list.Add(name);
        }
        Save(keepCapturing: true);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        // A click anywhere else ends recording (a click on another key box starts that one).
        if (_capturing != null && _captureBox is not { IsMouseOver: true }) { _capturing = null; Build(); }
    }
    Border? _captureBox;

    // ---------------- saving ----------------

    /// <summary>Store only shortcuts that differ from the defaults, then bind them.</summary>
    void Save(bool keepCapturing = false)
    {
        var s = Settings.Current;
        foreach (var c in Hotkeys.All().Where(c => !c.Id.StartsWith("tag:")))
        {
            if (_keys[c.Id].SequenceEqual(c.DefaultKeys)) s.Hotkeys.Remove(c.Id);
            else s.Hotkeys[c.Id] = _keys[c.Id].ToList();
        }
        s.Save();
        _applied();
        if (!keepCapturing) _capturing = null;
        Build();
    }
}
