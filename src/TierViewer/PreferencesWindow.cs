using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// Preferences: playback, tiers and tags, shortcuts. Changes apply on Save.
/// App-wide values go to <see cref="Settings"/>; auto-move belongs to the open library.
/// </summary>
public sealed class PreferencesWindow : Window
{
    readonly Library? _library;
    readonly TextBox _seek = Num(Settings.Current.SeekStep), _seekLong = Num(Settings.Current.SeekStepLong);
    readonly CheckBox _resume = new() { Content = "Continue files where I left off", IsChecked = Settings.Current.Resume };
    readonly ComboBox _end = new() { Width = 240, HorizontalAlignment = HorizontalAlignment.Left };
    readonly Dictionary<int, TextBox> _tierNames = new();
    readonly TextBox _tagKeys = new() { Text = Settings.Current.TagKeys };
    readonly CheckBox _move = new() { Content = "Rating moves the file into its tier folder (this library)" };
    readonly Dictionary<string, List<string>> _keys = new();
    readonly Dictionary<string, TextBlock> _keyLabels = new();
    readonly TextBlock _conflicts = new() { Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock _error = new() { Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap };
    StackPanel _shortcutRows = new();

    static readonly (EndAction Value, string Text)[] EndChoices =
    {
        (EndAction.Next, "Play the next item"),
        (EndAction.Stop, "Stop"),
        (EndAction.Repeat, "Repeat the same item"),
    };

    public PreferencesWindow(Library? library)
    {
        _library = library;
        Title = "Preferences";
        Width = 640;
        Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("PanelBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");

        foreach (var (_, text) in EndChoices) _end.Items.Add(text);
        _end.SelectedIndex = Array.FindIndex(EndChoices, c => c.Value == Settings.Current.EndAction);

        _move.IsChecked = library?.Db.MoveOnRate == true;
        _move.IsEnabled = library != null;
        if (library == null) _move.ToolTip = "Open a library first";

        foreach (var c in Hotkeys.All()) _keys[c.Id] = Hotkeys.KeysFor(c).ToList();

        var body = new StackPanel { Margin = new Thickness(18, 8, 18, 18) };

        body.Children.Add(Heading("Playback"));
        body.Children.Add(Row("Arrow keys ← →", _seek, "seconds"));
        body.Children.Add(Row("Shift + arrow keys", _seekLong, "seconds"));
        body.Children.Add(Spaced(_resume));
        body.Children.Add(Row("When a file ends", _end, null));

        body.Children.Add(Heading("Tiers and tags"));
        body.Children.Add(Note("Tier names are what the list shows. Folder names on disk (1_S, 2_A, …) stay the same."));
        var tiers = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var t in Config.Tiers)
        {
            var box = new TextBox { Text = t.Label, Width = 70, Margin = new Thickness(0, 0, 6, 0) };
            _tierNames[t.Stars] = box;
            tiers.Children.Add(new StackPanel
            {
                Margin = new Thickness(0, 0, 14, 6),
                Children = { Muted($"{t.Stars}★  ({t.Folder})"), box },
            });
        }
        body.Children.Add(tiers);
        body.Children.Add(Muted("Quick-tag keys (key:tag, separated by commas)", top: 8));
        body.Children.Add(_tagKeys);
        body.Children.Add(Spaced(_move));

        body.Children.Add(Heading("Shortcuts"));
        body.Children.Add(Note("Click a shortcut, then press the new key. Backspace clears it. Each command can have up to three keys."));
        body.Children.Add(_shortcutRows);
        body.Children.Add(_conflicts);
        var resetKeys = new Button { Content = "Restore default shortcuts", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        resetKeys.Click += (_, _) =>
        {
            foreach (var c in Hotkeys.All()) _keys[c.Id] = c.DefaultKeys.ToList();
            BuildShortcutRows();
        };
        body.Children.Add(resetKeys);
        BuildShortcutRows();

        var save = new Button { Content = "Save", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        save.Click += (_, _) => Save();

        var footer = new DockPanel { Margin = new Thickness(18, 10, 18, 14), LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { save, cancel } };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(_error);

        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }

    // ---------------- shortcuts ----------------

    void BuildShortcutRows()
    {
        _shortcutRows.Children.Clear();
        _keyLabels.Clear();
        foreach (var c in Hotkeys.All().Where(c => !c.Id.StartsWith("tag:"))) // quick-tag keys are set above
        {
            var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            _keyLabels[c.Id] = label;
            var field = new Border
            {
                Width = 200, Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Focusable = true,
                Background = (Brush)Application.Current.FindResource("CardBrush"),
                BorderBrush = (Brush)Application.Current.FindResource("BorderBrush"),
                Child = label, ToolTip = "Click, then press a key. Backspace clears.",
            };
            var accent = (Brush)Application.Current.FindResource("AccentBrush");
            var normal = field.BorderBrush;
            field.MouseLeftButtonDown += (_, e) => { field.Focus(); e.Handled = true; };
            field.GotKeyboardFocus += (_, _) => field.BorderBrush = accent;
            field.LostKeyboardFocus += (_, _) => field.BorderBrush = normal;
            field.PreviewKeyDown += (_, e) => { CaptureKey(c.Id, e); };

            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            DockPanel.SetDock(field, Dock.Right);
            row.Children.Add(field);
            row.Children.Add(new TextBlock { Text = c.Name, VerticalAlignment = VerticalAlignment.Center });
            _shortcutRows.Children.Add(row);
        }
        UpdateKeyLabels();
    }

    void CaptureKey(string id, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab) return; // keep Tab for moving between fields
        e.Handled = true;
        var list = _keys[id];
        if (key is Key.Back or Key.Delete && Keyboard.Modifiers == ModifierKeys.None) list.Clear();
        else if (Hotkeys.Name(key, Keyboard.Modifiers) is { } name && !list.Contains(name))
        {
            if (list.Count >= 3) list.RemoveAt(0);
            list.Add(name);
        }
        UpdateKeyLabels();
    }

    void UpdateKeyLabels()
    {
        foreach (var (id, label) in _keyLabels)
        {
            var keys = _keys[id];
            label.Text = keys.Count == 0 ? "—" : string.Join("   ", keys.Select(Hotkeys.Display));
        }
        var names = Hotkeys.All().ToDictionary(c => c.Id, c => c.Name);
        var clashes = _keys.SelectMany(kv => kv.Value.Select(k => (Key: k, Id: kv.Key)))
            .GroupBy(x => x.Key).Where(g => g.Count() > 1)
            .Select(g => $"{Hotkeys.Display(g.Key)}: {string.Join(", ", g.Select(x => names.GetValueOrDefault(x.Id, x.Id)))}")
            .ToList();
        _conflicts.Text = clashes.Count == 0 ? "" : "Same key used twice (only the first one will work):\n" + string.Join("\n", clashes);
    }

    // ---------------- save ----------------

    void Save()
    {
        if (!TryNum(_seek, out var seek) || !TryNum(_seekLong, out var seekLong))
        {
            _error.Text = "Seek steps must be numbers above 0.";
            return;
        }
        var tagPairs = Config.ParseTags(_tagKeys.Text);
        if (!string.IsNullOrWhiteSpace(_tagKeys.Text) && tagPairs.Count == 0)
        {
            _error.Text = "Quick-tag keys look like  a:action, s:scenery";
            return;
        }

        var s = Settings.Current;
        s.SeekStep = seek;
        s.SeekStepLong = seekLong;
        s.Resume = _resume.IsChecked == true;
        if (!s.Resume) s.Positions.Clear();
        s.EndAction = EndChoices[Math.Max(0, _end.SelectedIndex)].Value;

        s.TierNames.Clear();
        foreach (var (stars, box) in _tierNames)
        {
            var name = box.Text.Trim();
            if (name != "" && name != Config.DefaultLabel(stars)) s.TierNames[stars] = name;
        }
        s.TagKeys = string.Join(",", tagPairs.Select(p => $"{p.Item1}:{p.Item2}"));

        // Store only shortcuts that differ from the defaults. Tag commands follow the new tag keys,
        // so changes to them are kept only for tags that still exist.
        Config.Apply(s);
        var commands = Hotkeys.All();
        s.Hotkeys.Clear();
        foreach (var c in commands)
            if (_keys.TryGetValue(c.Id, out var keys) && !keys.SequenceEqual(c.DefaultKeys) && !c.Id.StartsWith("tag:"))
                s.Hotkeys[c.Id] = keys.ToList();
        s.Save();

        if (_library != null && _library.Db.MoveOnRate != (_move.IsChecked == true)) _library.ToggleMoveOnRate();
        DialogResult = true;
    }

    // ---------------- layout helpers ----------------

    static TextBox Num(double value) =>
        new() { Text = value.ToString(CultureInfo.InvariantCulture), Width = 70 };

    static bool TryNum(TextBox box, out double value) =>
        double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value > 0;

    static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6),
    };

    static TextBlock Note(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6),
        Foreground = (Brush)Application.Current.FindResource("MutedBrush"),
    };

    static TextBlock Muted(string text, double top = 0) => new()
    {
        Text = text, Margin = new Thickness(0, top, 0, 3),
        Foreground = (Brush)Application.Current.FindResource("MutedBrush"),
    };

    static FrameworkElement Spaced(FrameworkElement e)
    {
        e.Margin = new Thickness(0, 8, 0, 4);
        if (e is Control c) c.Foreground = (Brush)Application.Current.FindResource("TextBrush");
        return e;
    }

    static DockPanel Row(string label, FrameworkElement input, string? unit)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), LastChildFill = false };
        row.Children.Add(new TextBlock { Text = label, Width = 170, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(input);
        if (unit != null)
            row.Children.Add(new TextBlock
            {
                Text = unit, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Application.Current.FindResource("MutedBrush"),
            });
        return row;
    }
}
