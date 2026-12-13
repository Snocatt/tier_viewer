using System.Globalization;
using System.IO;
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
    readonly TextBox _seek = Num(Settings.Current.SeekStep), _seekLong = Num(Settings.Current.SeekStepLong), _seekHuge = Num(Settings.Current.SeekStepHuge),
        _skim = Num(Settings.Current.SkimSeconds);
    readonly CheckBox _resume = new() { Content = "Continue files where I left off", IsChecked = Settings.Current.Resume };
    readonly CheckBox _reopen = new() { Content = "Open the last folder when Tier Player starts", IsChecked = Settings.Current.ReopenLast };
    readonly CheckBox _playOnOpen = new() { Content = "Play immediately when a folder is opened (off: show Insight first)", IsChecked = Settings.Current.PlayOnOpen };
    readonly ComboBox _insightCards = new() { Width = 200 };
    readonly CheckBox _insightPreview = new() { Content = "Insight: play a short muted preview when the mouse rests on a cover", IsChecked = Settings.Current.InsightPreview };
    /// <summary>A tier as edited here. Old is the tier before this window (null for one added here).</summary>
    sealed class TierRow
    {
        public Config.Tier? Old;
        public string Folder = "";
        public bool Extra;
        public string? Color;
        public bool Hooked;
        public TextBox Name = new() { Width = 130, Margin = new Thickness(6, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
    }
    readonly List<TierRow> _tierRows = new();
    /// <summary>Added tiers deleted here, and the tier (old stars) their files move to (null = unrated).</summary>
    readonly List<(Config.Tier Tier, int? To)> _deletedTiers = new();
    readonly StackPanel _tierList = new() { Margin = new Thickness(0, 4, 0, 0) };
    readonly Button _addTier = new() { HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 4, 0, 0) };
    readonly TextBox _tagKeys = new() { Text = Settings.Current.TagKeys };
    readonly TextBox _tmdbKey = new() { Text = Settings.Current.TmdbKey, Width = 380 };
    readonly TextBox _r34User = new() { Text = Settings.Current.Rule34UserId, Width = 120 };
    readonly TextBox _r34Key = new() { Text = Settings.Current.Rule34ApiKey, Width = 380 };
    readonly TextBox _stashKey = new() { Text = Settings.Current.StashDbKey, Width = 380 };
    readonly CheckBox _downloadAny = new()
    {
        Content = "Show Download for every site, not only videos whose license allows it",
        IsChecked = Settings.Current.DownloadAnySite,
    };
    readonly TextBox _downloadFolder = new() { Text = Settings.Current.DownloadFolder, Width = 380 };
    readonly ComboBox _quality = new() { Width = 160 };
    static readonly int[] QualityChoices = { 0, 2160, 1440, 1080, 720, 480, 360 };
    readonly CheckBox _move = new() { Content = "Rating moves the file into its tier folder (this library)" };
    readonly TextBlock _error = new() { Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap };
    /// <summary>The shortcuts window saved a change (the main window binds keys again).</summary>
    public bool ShortcutsChanged { get; private set; }

    public PreferencesWindow(Library? library)
    {
        _library = library;
        Title = "Preferences";
        Width = 640;
        Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "Preferences");
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("PanelBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");

        _move.IsChecked = library?.Db.MoveOnRate == true;
        _move.IsEnabled = library != null;
        if (library == null) _move.ToolTip = "Open a library first";

        var body = new StackPanel { Margin = new Thickness(18, 8, 18, 18) };

        body.Children.Add(Heading("Playback"));
        body.Children.Add(Row("Arrow keys ← →", _seek, "seconds"));
        body.Children.Add(Row("Shift + arrow keys", _seekLong, "seconds"));
        body.Children.Add(Row("Right Ctrl + arrow keys", _seekHuge, "seconds"));
        body.Children.Add(Row("Quick skim shows", _skim, "seconds at 5 points of each file"));
        body.Children.Add(Spaced(_resume));
        body.Children.Add(Spaced(_reopen));
        body.Children.Add(Spaced(_playOnOpen));
        _insightCards.Items.Add("Thumbnails");
        _insightCards.Items.Add("File names only");
        _insightCards.SelectedIndex = Settings.Current.InsightThumbnails ? 0 : 1;
        _insightCards.SelectionChanged += (_, _) => _insightPreview.IsEnabled = _insightCards.SelectedIndex == 0;
        _insightPreview.IsEnabled = _insightCards.SelectedIndex == 0;
        body.Children.Add(Row("Insight cards show", _insightCards, null));
        body.Children.Add(Spaced(_insightPreview));

        body.Children.Add(Heading("Tiers and tags"));
        body.Children.Add(Note("Tier names are what the list shows; folder names on disk (1_S, 2_A, …) stay the same. " +
            $"S to D are fixed. Up to {Config.MaxExtraTiers} more tiers can follow D (number keys 6–9). Click a colour to change it."));
        foreach (var t in Config.Tiers)
        {
            var row = new TierRow { Old = t, Folder = t.Folder, Extra = t.Extra };
            if (Settings.Current.TierColors.TryGetValue(t.Folder, out var hex)) row.Color = hex;
            row.Name.Text = t.Label;
            _tierRows.Add(row);
        }
        _addTier.Click += (_, _) => AddTier();
        FillTiers();
        body.Children.Add(_tierList);
        body.Children.Add(_addTier);
        body.Children.Add(Muted("Quick-tag keys (key:tag, separated by commas)", top: 8));
        body.Children.Add(_tagKeys);
        body.Children.Add(Spaced(_move));

        body.Children.Add(Heading("Tag search"));
        body.Children.Add(Note("Movies and TV are looked up on TMDB, which needs a free API key: sign up at themoviedb.org, " +
            "then Settings → API. Paste the API key or the read access token here. JAV codes (R18.dev) need no key."));
        body.Children.Add(Row("TMDB API key", _tmdbKey, null));
        body.Children.Add(Note("Rule34 videos (rule34.xxx) need a free account: log in, then My Account → Options → API Access Credentials."));
        body.Children.Add(Row("Rule34 user id", _r34User, null));
        body.Children.Add(Row("Rule34 API key", _r34Key, null));
        body.Children.Add(Note("Western scenes: StashDB (stashdb.org, invite-only account → profile → API key)."));
        body.Children.Add(Row("StashDB API key", _stashKey, null));

        body.Children.Add(Heading("Streaming"));
        foreach (var q in QualityChoices) _quality.Items.Add(MainWindow.QualityLabel(q));
        _quality.SelectedIndex = Math.Max(0, Array.IndexOf(QualityChoices, Settings.Current.StreamQuality));
        body.Children.Add(Row("Streaming quality", _quality, null));
        body.Children.Add(Note("Highest quality for online videos. While one plays, right-click the video › Quality to change it."));
        body.Children.Add(Note("Download in the Streaming Center is on for videos under a free license (Creative Commons, public domain). " +
            "Many sites, YouTube included, don't allow downloading in their terms; turning this on is your decision and responsibility."));
        body.Children.Add(Spaced(_downloadAny));
        var browse = new Button { Content = "Browse…", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
        browse.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "Folder for downloaded videos",
                InitialDirectory = Directory.Exists(_downloadFolder.Text.Trim()) ? _downloadFolder.Text.Trim() : Downloads.DefaultFolder,
            };
            if (dlg.ShowDialog(this) == true) _downloadFolder.Text = dlg.FolderName;
        };
        _downloadFolder.Width = 300;
        var folderRow = Row("Download folder", _downloadFolder, null);
        folderRow.Children.Add(browse);
        body.Children.Add(folderRow);
        body.Children.Add(Note("Empty = " + Downloads.DefaultFolder));

        body.Children.Add(Heading("Default player"));
        body.Children.Add(Note($"Adds {AppInfo.Name} to \"Open with\" for videos and music, and \"Open in {AppInfo.Name}\" to the folder right-click menu. " +
            $"Windows then opens its Default apps page: pick {AppInfo.Name} there (Windows doesn't let apps set this themselves)."));
        var setDefault = new Button { Content = "Set as default player…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 8, 0) };
        var removeDefault = new Button { Content = "Remove from Windows", HorizontalAlignment = HorizontalAlignment.Left };
        var defaultStatus = new TextBlock { Margin = new Thickness(0, 4, 0, 0), Foreground = (Brush)Application.Current.FindResource("MutedBrush") };
        void ShowStatus() => defaultStatus.Text = FileAssociations.IsRegistered ? "Registered with Windows." : "Not registered.";
        setDefault.Click += (_, _) =>
        {
            try { FileAssociations.Register(); FileAssociations.OpenDefaultAppsSettings(); }
            catch (Exception ex) { _error.Text = "Could not register: " + ex.Message; }
            ShowStatus();
        };
        removeDefault.Click += (_, _) =>
        {
            try { FileAssociations.Unregister(); }
            catch (Exception ex) { _error.Text = "Could not remove: " + ex.Message; }
            ShowStatus();
        };
        ShowStatus();
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { setDefault, removeDefault } });
        body.Children.Add(defaultStatus);

        body.Children.Add(Heading("Shortcuts"));
        body.Children.Add(Note("Every shortcut, by category, with search. Changes there are saved at once."));
        var openKeys = new Button { Content = "Keyboard shortcuts…   (F1)", HorizontalAlignment = HorizontalAlignment.Left };
        openKeys.Click += (_, _) => new ShortcutsWindow(() => ShortcutsChanged = true) { Owner = this }.ShowDialog();
        body.Children.Add(openKeys);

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

    // ---------------- save ----------------

    void Save()
    {
        if (!TryNum(_seek, out var seek) || !TryNum(_seekLong, out var seekLong) || !TryNum(_seekHuge, out var seekHuge) || !TryNum(_skim, out var skim))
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
        if (!SaveTiers(s)) return;
        s.SeekStep = seek;
        s.SeekStepLong = seekLong;
        s.SeekStepHuge = seekHuge;
        s.SkimSeconds = skim;
        s.Resume = _resume.IsChecked == true;
        s.ReopenLast = _reopen.IsChecked == true;
        s.PlayOnOpen = _playOnOpen.IsChecked == true;
        s.InsightPreview = _insightPreview.IsChecked == true;
        s.InsightThumbnails = _insightCards.SelectedIndex == 0;
        if (!s.Resume) s.Positions.Clear();

        s.TagKeys = string.Join(",", tagPairs.Select(p => $"{p.Item1}:{p.Item2}"));
        s.TmdbKey = _tmdbKey.Text.Trim();
        s.Rule34UserId = _r34User.Text.Trim();
        s.Rule34ApiKey = _r34Key.Text.Trim();
        s.StashDbKey = _stashKey.Text.Trim();
        s.DownloadAnySite = _downloadAny.IsChecked == true;
        s.StreamQuality = QualityChoices[Math.Max(0, _quality.SelectedIndex)];
        s.DownloadFolder = _downloadFolder.Text.Trim();

        Config.Apply(s);
        s.Save();

        if (_library != null && _library.Db.MoveOnRate != (_move.IsChecked == true)) _library.ToggleMoveOnRate();
        DialogResult = true;
    }

    // ---------------- tiers ----------------

    void FillTiers()
    {
        _tierList.Children.Clear();
        int extra = 0;
        foreach (var row in _tierRows)
        {
            int key = row.Extra ? 6 + extra++ : row.Old!.Key;
            var r = new DockPanel { Margin = new Thickness(0, 2, 0, 2), LastChildFill = false };
            var color = row.Color ?? DefaultColor(row);
            var swatch = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(3), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Theme.Parse(color) ?? Colors.Gray),
                BorderBrush = (Brush)Application.Current.FindResource("BorderBrush"), BorderThickness = new Thickness(1),
                ToolTip = "Click: pick a colour. Right-click: default colour.",
            };
            var current = row;
            swatch.MouseLeftButtonUp += (_, _) => PickColor(current);
            swatch.MouseRightButtonUp += (_, e) => { current.Color = null; FillTiers(); e.Handled = true; };
            r.Children.Add(swatch);
            if (!current.Hooked) { current.Hooked = true; current.Name.TextChanged += (_, _) => UpdateAddTier(); }
            if (current.Name.Parent is Panel oldRow) oldRow.Children.Remove(current.Name); // kept across refills
            r.Children.Add(current.Name);
            r.Children.Add(new TextBlock
            {
                Text = $"folder {row.Folder}   ·   key {key}" + (row.Old == null ? "   ·   new" : ""), Width = 230,
                VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)Application.Current.FindResource("MutedBrush"),
            });
            if (row.Extra)
            {
                var del = new Button { Content = "Delete…", Padding = new Thickness(8, 1, 8, 1) };
                del.Click += (_, _) => DeleteTier(current, del);
                r.Children.Add(del);
            }
            _tierList.Children.Add(r);
        }
        UpdateAddTier();
    }

    void UpdateAddTier()
    {
        int extras = _tierRows.Count(r => r.Extra);
        var last = _tierRows[^1].Name.Text.Trim();
        _addTier.Content = $"+ Add a tier after {(last == "" ? "the last" : last)}";
        _addTier.IsEnabled = extras < Config.MaxExtraTiers;
        _addTier.ToolTip = _addTier.IsEnabled ? null : $"At most {Config.MaxExtraTiers} tiers after D";
    }

    string DefaultColor(TierRow row)
    {
        if (!row.Extra) return Theme.DefaultTierColor(row.Old!);
        int i = _tierRows.Where(r => r.Extra).ToList().IndexOf(row);
        return Theme.ExtraTierColors[Math.Clamp(i, 0, Theme.ExtraTierColors.Length - 1)];
    }

    void AddTier()
    {
        if (_tierRows.Count(r => r.Extra) >= Config.MaxExtraTiers) return;
        var folder = Config.NewTierFolder(_tierRows.Select(r => new Config.Tier(0, r.Folder, r.Name.Text)).ToList());
        var row = new TierRow { Folder = folder, Extra = true };
        row.Name.Text = Config.BareTier(folder);
        _tierRows.Add(row);
        FillTiers();
        row.Name.Focus();
        row.Name.SelectAll();
    }

    void PickColor(TierRow row)
    {
        var c = Theme.Parse(row.Color ?? DefaultColor(row)) ?? Colors.Gray;
        using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B) };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        row.Color = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
        FillTiers();
    }

    /// <summary>Delete an added tier. Files of the open library rated with it move to a tier the user picks (on Save).</summary>
    void DeleteTier(TierRow row, Button anchor)
    {
        int count = row.Old is { } old && _library != null ? _library.Items.Count(i => i.Stars == old.Stars) : 0;
        if (row.Old == null || count == 0)
        {
            if (row.Old != null) Remove(null);
            else { _tierRows.Remove(row); FillTiers(); }
            return;
        }
        var menu = new ContextMenu { PlacementTarget = anchor };
        menu.Items.Add(new MenuItem { Header = $"Move its {count} file{(count == 1 ? "" : "s")} to:", IsEnabled = false });
        foreach (var other in _tierRows.Where(r => r != row && r.Old != null))
        {
            var target = other.Old!.Stars;
            var mi = new MenuItem { Header = other.Name.Text.Trim() is { Length: > 0 } n ? n : other.Folder };
            mi.Click += (_, _) => Remove(target);
            menu.Items.Add(mi);
        }
        var unrated = new MenuItem { Header = "Unrated" };
        unrated.Click += (_, _) => Remove(null);
        menu.Items.Add(unrated);
        menu.IsOpen = true;

        void Remove(int? to)
        {
            var gone = row.Old!;
            // Earlier deletions that moved files into this tier now move them on.
            for (int i = 0; i < _deletedTiers.Count; i++)
                if (_deletedTiers[i].To == gone.Stars) _deletedTiers[i] = (_deletedTiers[i].Tier, to);
            _deletedTiers.Add((gone, to));
            _tierRows.Remove(row);
            FillTiers();
        }
    }

    /// <summary>Check the tier names, move files out of deleted tiers, and store names, added tiers and colours.</summary>
    bool SaveTiers(Settings s)
    {
        var names = _tierRows.Select(r => r.Name.Text.Trim()).ToList();
        if (names.Any(n => n == "")) { _error.Text = "Every tier needs a name."; return false; }
        if (names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } dup)
        { _error.Text = $"Two tiers are named \"{dup.Key}\"."; return false; }

        // Files move while the old tiers still apply (stars change once added tiers are renumbered).
        if (_library != null && _deletedTiers.Count > 0)
        {
            var moves = _deletedTiers
                .SelectMany(d => _library.Items.Where(i => i.Stars == d.Tier.Stars).ToList().Select(i => (Item: i, d.To)))
                .ToList();
            if (moves.Count > 0)
                _library.Batch("Delete tier " + string.Join(", ", _deletedTiers.Select(d => d.Tier.Label)),
                    () => { using (_library.Source("tier deleted")) foreach (var (item, to) in moves) _library.Rate(item, to); });
        }

        s.TierNames.Clear();
        foreach (var row in _tierRows.Where(r => !r.Extra))
        {
            var name = row.Name.Text.Trim();
            if (name != Config.DefaultLabel(row.Old!.Stars)) s.TierNames[row.Old.Stars] = name;
        }
        s.ExtraTiers = _tierRows.Where(r => r.Extra).Select(r => new Settings.ExtraTier(r.Folder, r.Name.Text.Trim())).ToList();
        s.TierColors = _tierRows.Where(r => r.Color != null && !string.Equals(r.Color, DefaultColor(r), StringComparison.OrdinalIgnoreCase))
            .ToDictionary(r => r.Folder, r => r.Color!);
        return true;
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
