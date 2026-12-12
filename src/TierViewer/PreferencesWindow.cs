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
    readonly Dictionary<int, TextBox> _tierNames = new();
    readonly TextBox _tagKeys = new() { Text = Settings.Current.TagKeys };
    readonly TextBox _tmdbKey = new() { Text = Settings.Current.TmdbKey, Width = 380 };
    readonly TextBox _r34User = new() { Text = Settings.Current.Rule34UserId, Width = 120 };
    readonly TextBox _r34Key = new() { Text = Settings.Current.Rule34ApiKey, Width = 380 };
    readonly TextBox _stashKey = new() { Text = Settings.Current.StashDbKey, Width = 380 };
    readonly TextBox _tpdbKey = new() { Text = Settings.Current.TpdbKey, Width = 380 };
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

        body.Children.Add(Heading("Tag search"));
        body.Children.Add(Note("Movies and TV are looked up on TMDB, which needs a free API key: sign up at themoviedb.org, " +
            "then Settings → API. Paste the API key or the read access token here. JAV codes (R18.dev) need no key."));
        body.Children.Add(Row("TMDB API key", _tmdbKey, null));
        body.Children.Add(Note("Rule34 videos (rule34.xxx) need a free account: log in, then My Account → Options → API Access Credentials."));
        body.Children.Add(Row("Rule34 user id", _r34User, null));
        body.Children.Add(Row("Rule34 API key", _r34Key, null));
        body.Children.Add(Note("Western scenes: StashDB (stashdb.org, invite-only account → profile → API key) and ThePornDB (theporndb.net, free account → API tokens)."));
        body.Children.Add(Row("StashDB API key", _stashKey, null));
        body.Children.Add(Row("ThePornDB API key", _tpdbKey, null));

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
        s.SeekStep = seek;
        s.SeekStepLong = seekLong;
        s.SeekStepHuge = seekHuge;
        s.SkimSeconds = skim;
        s.Resume = _resume.IsChecked == true;
        if (!s.Resume) s.Positions.Clear();

        s.TierNames.Clear();
        foreach (var (stars, box) in _tierNames)
        {
            var name = box.Text.Trim();
            if (name != "" && name != Config.DefaultLabel(stars)) s.TierNames[stars] = name;
        }
        s.TagKeys = string.Join(",", tagPairs.Select(p => $"{p.Item1}:{p.Item2}"));
        s.TmdbKey = _tmdbKey.Text.Trim();
        s.Rule34UserId = _r34User.Text.Trim();
        s.Rule34ApiKey = _r34Key.Text.Trim();
        s.StashDbKey = _stashKey.Text.Trim();
        s.TpdbKey = _tpdbKey.Text.Trim();
        s.DownloadAnySite = _downloadAny.IsChecked == true;
        s.StreamQuality = QualityChoices[Math.Max(0, _quality.SelectedIndex)];
        s.DownloadFolder = _downloadFolder.Text.Trim();

        Config.Apply(s);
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
