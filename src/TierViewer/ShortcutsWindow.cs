using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// Find a command (Tab, Ctrl+P, F1): every command from the command table by menu group, with its keys drawn as
/// key caps. Type to filter, ↑↓ to pick, Enter to run, F2 (or a click on the keys) to change the key.
/// A second tab draws the keyboard with what each key does. Changes are saved at once.
/// </summary>
public sealed class ShortcutsWindow : Window
{
    /// <summary>Called after a change was saved, so the main window can bind the new keys.</summary>
    readonly Action _applied;
    /// <summary>Runs a command by id (null when opened from Preferences: then nothing runs).</summary>
    readonly Action<string>? _run;
    readonly StackPanel _body = new() { Margin = new Thickness(20, 4, 20, 16) };
    readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBox _search = new() { Width = 220, VerticalAlignment = VerticalAlignment.Center };
    readonly ToggleButton _listTab = new() { Content = L.T("shortcuts.Commands", "Commands"), Padding = new Thickness(12, 3, 12, 3) };
    readonly ToggleButton _mapTab = new() { Content = L.T("shortcuts.Keyboard map", "Keyboard map"), Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0) };
    readonly Dictionary<string, List<string>> _keys = new();
    readonly List<Hotkeys.Command> _shown = new();
    int _selected;
    FrameworkElement? _selectedRow;
    string? _capturing;   // command whose keys are being recorded
    bool _fresh;          // the next key replaces the old ones (then later keys add to them)

    static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    /// <summary>Menu groups in menu-bar order, with a Korean word each so Korean searches find them too.</summary>
    static readonly (string Group, string Korean)[] GroupOrder =
    {
        (MainWindow.Groups.File, "파일 열기"), (MainWindow.Groups.Edit, "편집"), (MainWindow.Groups.Playback, "재생"),
        (MainWindow.Groups.Audio, "소리 오디오"), (MainWindow.Groups.Video, "화면 비디오"), (MainWindow.Groups.Subtitles, "자막"),
        (MainWindow.Groups.View, "보기"), (MainWindow.Groups.Rate, "평가 티어"), (MainWindow.Groups.Tag, "태그"),
        (MainWindow.Groups.Organize, "정리"), (MainWindow.Groups.Enjoy, "즐기기"), (MainWindow.Groups.Viewer, "뷰어 만화 이미지"), (MainWindow.Groups.Help, "도움말"),
    };

    /// <summary>The colour of a group's stage on the keyboard map: watch (the player menus), rate, tag, organize, enjoy.</summary>
    static Brush StageBrush(string group) => group switch
    {
        MainWindow.Groups.Rate => Res("AccentBrush"),
        MainWindow.Groups.Tag => new SolidColorBrush(Color.FromRgb(0x3F, 0xB8, 0xAF)),
        MainWindow.Groups.Organize => new SolidColorBrush(Color.FromRgb(0x9B, 0x7F, 0xD4)),
        MainWindow.Groups.Enjoy => new SolidColorBrush(Color.FromRgb(0xE0, 0x7A, 0x5F)),
        MainWindow.Groups.Help or MainWindow.Groups.File or MainWindow.Groups.Edit => Res("MutedBrush"),
        _ => new SolidColorBrush(Color.FromRgb(0x5B, 0x9B, 0xD5)),
    };

    /// <summary>Mouse and list actions that aren't rebindable, shown for reference.</summary>
    static readonly (string What, string[] Keys)[] Fixed =
    {
        (L.T("shortcuts.Play a file", "Play a file"), new[] { L.T("shortcuts.Double-click", "Double-click"), "Enter" }),
        (L.T("shortcuts.Play only this group", "Play only this group"), new[] { L.T("shortcuts.Double-click a header", "Double-click a header") }),
        (L.T("shortcuts.Add a group to the playing groups", "Add a group to the playing groups"), new[] { L.T("shortcuts.Ctrl+Click a header", "Ctrl+Click a header") }),
        (L.T("shortcuts.Select several files", "Select several files"), new[] { "Ctrl+Click", "Shift+Click", L.T("shortcuts.Drag", "Drag") }),
        (L.T("shortcuts.Fold / unfold a group (or every selected group)", "Fold / unfold a group (or every selected group)"), new[] { "←", "→" }),
        (L.T("shortcuts.Fold every group", "Fold every group"), new[] { "Ctrl+A", "←" }),
        (L.T("shortcuts.Menu for a file, a selection, a group or the lis", "Menu for a file, a selection, a group or the list"), new[] { L.T("shortcuts.Right-click", "Right-click") }),
    };

    public ShortcutsWindow(Action applied, Action<string>? run = null)
    {
        _applied = applied;
        _run = run;
        Title = run != null ? L.T("shortcuts.Find a command", "Find a command") : L.T("shortcuts.Keyboard shortcuts", "Keyboard shortcuts");
        Width = 900;
        Height = 780;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "Shortcuts");
        ShowInTaskbar = false;
        Background = Res("PanelBrush");
        Foreground = Res("TextBrush");
        SourceInitialized += (_, _) => Theme.UseDarkTitleBar(this);

        foreach (var c in Hotkeys.All()) _keys[c.Id] = Hotkeys.KeysFor(c).ToList();

        // Header: title, hint, search, tabs.
        var header = new DockPanel { Margin = new Thickness(20, 16, 20, 8) };
        var searchBox = new Grid { VerticalAlignment = VerticalAlignment.Top };
        var hint = new TextBlock
        {
            Text = L.T("shortcuts.Search commands or keys", "Search commands or keys"), Foreground = Res("MutedBrush"), IsHitTestVisible = false,
            Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        searchBox.Children.Add(_search);
        searchBox.Children.Add(hint);
        _search.TextChanged += (_, _) =>
        {
            hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _selected = 0;
            ShowTab(map: false);
        };
        DockPanel.SetDock(searchBox, Dock.Right);
        header.Children.Add(searchBox);
        _listTab.Click += (_, _) => ShowTab(map: false);
        _mapTab.Click += (_, _) => ShowTab(map: true);
        header.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = Title, FontSize = 20, FontWeight = FontWeights.SemiBold },
                new TextBlock
                {
                    Text = (run != null ? L.T("shortcuts.Type to filter, ↑↓ to pick, Enter to run.", "Type to filter, ↑↓ to pick, Enter to run. ") : "") +
                           L.T("shortcuts.To change a key, press F2 or click the keys, the", "To change a key, press F2 or click the keys, then press the new key. Press more keys to add them (up to three). Backspace clears, Esc cancels. Changes are saved at once."),
                    Foreground = Res("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 16, 8),
                },
                new StackPanel { Orientation = Orientation.Horizontal, Children = { _listTab, _mapTab } },
            },
        });

        // Footer: restore defaults, close.
        var restore = new Button { Content = L.T("shortcuts.Restore all defaults", "Restore all defaults"), MinWidth = 140 };
        restore.Click += (_, _) =>
        {
            if (MessageBox.Show(this, L.T("shortcuts.Put every shortcut back to its default key?", "Put every shortcut back to its default key?"), L.T("shortcuts.Keyboard shortcuts", "Keyboard shortcuts"),
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            foreach (var c in Hotkeys.All()) _keys[c.Id] = c.DefaultKeys.ToList();
            Save();
        };
        var close = new Button { Content = L.T("shortcuts.Close", "Close"), IsCancel = true, MinWidth = 90 };
        close.Click += (_, _) => Close();
        var footer = new DockPanel { Margin = new Thickness(20, 10, 20, 14) };
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        footer.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                restore,
                new TextBlock
                {
                    Text = run != null ? L.T("shortcuts.↑↓ move Enter run F2 change the key Esc close", "↑↓ move   Enter run   F2 change the key   Esc close") : L.T("shortcuts.↑↓ move F2 change the key Esc close", "↑↓ move   F2 change the key   Esc close"),
                    Foreground = Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0),
                },
            },
        });

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(footer);
        _scroll.Content = _body;
        root.Children.Add(_scroll);
        Content = root;

        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += (_, _) => _search.Focus();
        ShowTab(map: false);
    }

    void ShowTab(bool map)
    {
        _listTab.IsChecked = !map;
        _mapTab.IsChecked = map;
        Build();
    }

    // ---------------- layout ----------------

    void Build()
    {
        _body.Children.Clear();
        _selectedRow = null;
        if (_capturing == null && IsLoaded && !_search.IsKeyboardFocused) _search.Focus();
        if (_mapTab.IsChecked == true) { BuildMap(); return; }
        var filter = _search.Text.Trim();
        bool Match(string text, IEnumerable<string> keys) => filter.Length == 0 ||
            text.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
            keys.Any(k => Hotkeys.Display(k).Equals(filter, StringComparison.OrdinalIgnoreCase));

        var clashes = Clashes();
        var all = Hotkeys.All();
        _shown.Clear();
        foreach (var (group, korean) in GroupOrder)
        {
            var shown = all.Where(c => c.Group == group && Match($"{c.Name} {c.Id} {group} {korean}", _keys[c.Id])).ToList();
            if (shown.Count == 0) continue;
            var card = Section(L.T("group." + group, group));
            foreach (var c in shown)
            {
                _shown.Add(c);
                card.Children.Add(CommandRow(c, clashes, _shown.Count - 1));
            }
        }
        if (_selected >= _shown.Count) _selected = Math.Max(0, _shown.Count - 1);

        var fixedRows = Fixed.Where(f => Match(f.What, f.Keys)).ToList();
        if (fixedRows.Count > 0)
        {
            var card = Section(L.T("shortcuts.Mouse and list (fixed)", "Mouse and list (fixed)"));
            foreach (var (what, keys) in fixedRows) card.Children.Add(Row(what, Caps(keys, null), null, false));
        }
        if (_body.Children.Count == 0)
            _body.Children.Add(new TextBlock { Text = L.T("shortcuts.No command or key matches the search.", "No command or key matches the search."), Foreground = Res("MutedBrush"), Margin = new Thickness(0, 12, 0, 0) });
        if (_selectedRow is { } row) Dispatcher.BeginInvoke(() => row.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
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

    FrameworkElement CommandRow(Hotkeys.Command c, Dictionary<string, List<string>> clashes, int index)
    {
        // Quick-tag keys come from the tag settings, so they are changed in Preferences.
        bool editable = !c.Id.StartsWith("tag:");
        var keys = _keys[c.Id];
        bool capturing = _capturing == c.Id;
        var caps = capturing
            ? new TextBlock { Text = keys.Count == 0 || _fresh ? L.T("shortcuts.Press a key…", "Press a key…") : string.Join("  ", keys.Select(Hotkeys.Display)) + "  + …",
                              Foreground = Res("AccentBrush"), VerticalAlignment = VerticalAlignment.Center }
            : Caps(keys.Select(Hotkeys.Display), k => clashes.TryGetValue(Layer(c.Id) + keys.First(x => Hotkeys.Display(x) == k), out var other)
                ? L.T("shortcuts.Also used by:", "Also used by: ") + string.Join(", ", other.Where(o => o != c.Id).Select(NameOf)) : null);

        var keyBox = new Border
        {
            MinWidth = 190, Padding = new Thickness(6, 3, 6, 3), CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(1), Child = caps,
            BorderBrush = capturing ? Res("AccentBrush") : Brushes.Transparent,
            Background = capturing ? Res("AccentSoftBrush") : Brushes.Transparent,
            Cursor = editable ? Cursors.Hand : null,
            ToolTip = editable ? L.T("shortcuts.Click, then press a key", "Click, then press a key") : L.T("shortcuts.Quick-tag keys are set in Preferences → Tiers an", "Quick-tag keys are set in Preferences → Tiers and tags"),
        };
        if (capturing) _captureBox = keyBox;
        if (editable)
        {
            keyBox.MouseEnter += (_, _) => { if (_capturing != c.Id) keyBox.BorderBrush = Res("BorderBrush"); };
            keyBox.MouseLeave += (_, _) => { if (_capturing != c.Id) keyBox.BorderBrush = Brushes.Transparent; };
            keyBox.MouseLeftButtonDown += (_, e) => { _selected = index; StartCapture(c.Id); e.Handled = true; };
        }

        Button? reset = null;
        if (editable && !keys.SequenceEqual(c.DefaultKeys))
        {
            reset = new Button
            {
                Content = "", FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 11,
                Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = L.T("shortcuts.Back to the default:", "Back to the default: ") + (c.DefaultKeys.Length == 0 ? "none" : string.Join(", ", c.DefaultKeys.Select(Hotkeys.Display))),
            };
            reset.Click += (_, _) => { _keys[c.Id] = c.DefaultKeys.ToList(); Save(); };
        }
        var row = Row(c.Name, keyBox, reset, !keys.SequenceEqual(c.DefaultKeys));
        if (index == _selected) { ((Panel)row).Background = Res("AccentSoftBrush"); _selectedRow = row; }
        // Click picks the row; a double-click runs it.
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2 && _run != null) { RunSelected(); return; }
            _selected = index;
            Build();
        };
        return row;
    }

    void RunSelected()
    {
        if (_run == null || _selected >= _shown.Count) return;
        var id = _shown[_selected].Id;
        Close();
        _run(id);
    }

    // ---------------- keyboard map ----------------

    static readonly string[] MapRows = { "`1234567890-=", "qwertyuiop[]\\", "asdfghjkl;'", "zxcvbnm,./" };
    const string Shifted = "~!@#$%^&*()_+QWERTYUIOP{}|ASDFGHJKL:\"ZXCVBNM<>?";

    /// <summary>The keyboard, drawn from the current keys: the big line is the key alone, the small one with Shift.</summary>
    void BuildMap()
    {
        var byKey = new Dictionary<string, Hotkeys.Command>(StringComparer.Ordinal);
        foreach (var c in Hotkeys.All().Where(c => c.Group != MainWindow.Groups.Viewer)) // the map shows the video layer
            foreach (var k in _keys[c.Id]) byKey.TryAdd(k, c);
        var plain = string.Concat(MapRows);

        _body.Children.Add(new TextBlock
        {
            Text = L.T("shortcuts.Each key: what it does alone, and below it, with", "Each key: what it does alone, and below it, with Shift. Dim keys are free. Hover for the full name."),
            Foreground = Res("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 10, 0, 10),
        });
        int row = 0;
        foreach (var line in MapRows)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(row * 18, 0, 0, 4) };
            foreach (var ch in line)
            {
                var key = ch.ToString();
                var shiftChar = Shifted[plain.IndexOf(ch)].ToString();
                byKey.TryGetValue(key, out var alone);
                var withShift = byKey.GetValueOrDefault(char.IsDigit(ch) ? "Shift+" + key : shiftChar);
                panel.Children.Add(MapKey(key, alone, withShift));
            }
            _body.Children.Add(panel);
            row++;
        }

        var legend = new WrapPanel { Margin = new Thickness(2, 12, 0, 0) };
        foreach (var (label, group) in new[] { (L.T("shortcuts.Watch", "Watch"), MainWindow.Groups.Playback), (L.T("shortcuts.Rate", "Rate"), MainWindow.Groups.Rate),
                     (L.T("shortcuts.Tag", "Tag"), MainWindow.Groups.Tag), (L.T("shortcuts.Organize", "Organize"), MainWindow.Groups.Organize), (L.T("shortcuts.Enjoy", "Enjoy"), MainWindow.Groups.Enjoy),
                     (L.T("shortcuts.Common", "Common"), MainWindow.Groups.Help) })
            legend.Children.Add(new TextBlock { Text = "■ " + label, Foreground = StageBrush(group), Margin = new Thickness(0, 0, 16, 0) });
        _body.Children.Add(legend);
    }

    FrameworkElement MapKey(string key, Hotkeys.Command? alone, Hotkeys.Command? withShift)
    {
        static string Short(Hotkeys.Command? c) => c?.Name ?? "";
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = key.ToUpperInvariant(), FontSize = 11, Foreground = Res("MutedBrush") });
        stack.Children.Add(new TextBlock { Text = Short(alone), FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis,
                                           Foreground = alone != null ? StageBrush(alone.Group) : Res("MutedBrush") });
        stack.Children.Add(new TextBlock { Text = Short(withShift), FontSize = 9, TextTrimming = TextTrimming.CharacterEllipsis,
                                           Foreground = withShift != null ? StageBrush(withShift.Group) : Res("MutedBrush") });
        var tip = string.Join("\n", new[] { alone != null ? $"{key}: {alone.Name}" : null,
                                            withShift != null ? L.F("shortcuts.Shift+{}: {}", "Shift+{0}: {1}", key, withShift.Name) : null }.Where(t => t != null));
        return new Border
        {
            Width = 62, Height = 52, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(4, 2, 3, 2), CornerRadius = new CornerRadius(5),
            Background = Res("CardBrush"), BorderThickness = new Thickness(1),
            BorderBrush = alone == null && withShift == null
                ? new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)) : Res("BorderBrush"),
            Child = stack, ToolTip = tip.Length > 0 ? tip : L.T("shortcuts.Free", "Free"),
        };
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
        if (changed) label.Inlines.Add(new System.Windows.Documents.Run(L.T("shortcuts.changed", "   changed")) { Foreground = Res("MutedBrush"), FontSize = 11 });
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
    /// <summary>Keys bound to more than one command, keyed "layer|key": comic reader keys (view:) are a layer of their own,
    /// so a reader key that is also a video key is not a clash.</summary>
    Dictionary<string, List<string>> Clashes() => _keys
        .SelectMany(kv => kv.Value.Select(k => (Key: Layer(kv.Key) + k, Id: kv.Key)))
        .GroupBy(x => x.Key).Where(g => g.Count() > 1)
        .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());

    static string Layer(string id) => id.StartsWith("view:") ? "view|" : "";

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
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_capturing == null)
        {
            if (_mapTab.IsChecked == true || _shown.Count == 0) return;
            if (key is Key.Up or Key.Down) { _selected = Math.Clamp(_selected + (key == Key.Up ? -1 : 1), 0, _shown.Count - 1); Build(); e.Handled = true; }
            else if (key == Key.Enter) { RunSelected(); e.Handled = true; }
            else if (key == Key.F2 && !_shown[_selected].Id.StartsWith("tag:")) { StartCapture(_shown[_selected].Id); e.Handled = true; }
            return;
        }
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
