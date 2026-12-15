using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>Preferences › General, Playback, Library and Insight, Shortcuts.</summary>
public sealed partial class PreferencesWindow
{
    readonly CheckBox _reopen = new() { Content = "Open the last folder when Tier Player starts", IsChecked = Settings.Current.ReopenLast };

    readonly TextBox _seek = Num(Settings.Current.SeekStep), _seekLong = Num(Settings.Current.SeekStepLong), _seekHuge = Num(Settings.Current.SeekStepHuge),
        _skim = Num(Settings.Current.SkimSeconds);
    readonly CheckBox _resume = new() { Content = "Continue files where I left off", IsChecked = Settings.Current.Resume };

    readonly CheckBox _playOnOpen = new() { Content = "Play immediately when a folder is opened (off: show the home screen first)", IsChecked = Settings.Current.PlayOnOpen };
    readonly ComboBox _insightCards = Choice(200, new[] { "Thumbnails", "File names only" }, Settings.Current.InsightThumbnails ? 0 : 1);
    readonly CheckBox _insightPreview = new() { Content = "Play a short muted preview when the mouse rests on a cover", IsChecked = Settings.Current.InsightPreview };
    readonly TextBox _holdFolder = new() { Text = Settings.Current.HoldFolder, Width = 160 };
    readonly TextBox _fameDays = Num(Settings.Current.HallOfFameDays);

    StackPanel BuildGeneral()
    {
        var page = new StackPanel();
        page.Children.Add(Section("Starting"));
        page.Children.Add(Ui.Spaced(_reopen));

        page.Children.Add(Section("Default player"));
        page.Children.Add(Ui.Note($"Adds {AppInfo.Name} to \"Open with\" for videos and music, and \"Open in {AppInfo.Name}\" to the folder right-click menu. " +
            $"Windows then opens its Default apps page: pick {AppInfo.Name} there (Windows doesn't let apps set this themselves)."));
        var status = new TextBlock { Margin = new Thickness(0, 4, 0, 0), Foreground = Ui.MutedBrush };
        void ShowStatus() => status.Text = FileAssociations.IsRegistered ? "Registered with Windows." : "Not registered.";
        var set = Ui.Btn("Set as default player…", () =>
        {
            try { FileAssociations.Register(); FileAssociations.OpenDefaultAppsSettings(); }
            catch (Exception ex) { _error.Text = "Could not register: " + ex.Message; }
            ShowStatus();
        });
        var remove = Ui.Btn("Remove from Windows", () =>
        {
            try { FileAssociations.Unregister(); }
            catch (Exception ex) { _error.Text = "Could not remove: " + ex.Message; }
            ShowStatus();
        });
        ShowStatus();
        page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { set, remove } });
        page.Children.Add(status);
        page.Children.Add(Related(Cmd("User guide", "guide"), Cmd("About Tier Player", "about")));
        return page;
    }

    StackPanel BuildPlayback()
    {
        var page = new StackPanel();
        page.Children.Add(Section("Seeking"));
        page.Children.Add(Ui.Row("Arrow keys ← →", _seek, "seconds"));
        page.Children.Add(Ui.Row("Shift + arrow keys", _seekLong, "seconds"));
        page.Children.Add(Ui.Row("Right Ctrl + arrow keys", _seekHuge, "seconds"));
        page.Children.Add(Ui.Row("Quick skim shows", _skim, "seconds at 5 points of each file"));
        page.Children.Add(Section("Files"));
        page.Children.Add(Ui.Spaced(_resume));
        page.Children.Add(Related(Cmd("Reset player settings  (Ctrl+R)", "reset"), Cmd("Keyboard shortcuts…", "shortcuts")));
        return page;
    }

    StackPanel BuildLibrary()
    {
        var page = new StackPanel();
        page.Children.Add(Section("Opening a folder"));
        page.Children.Add(Ui.Spaced(_playOnOpen));
        page.Children.Add(Section("Home screen"));
        _insightCards.SelectionChanged += (_, _) => _insightPreview.IsEnabled = _insightCards.SelectedIndex == 0;
        _insightPreview.IsEnabled = _insightCards.SelectedIndex == 0;
        page.Children.Add(Ui.Row("Insight cards show", _insightCards));
        page.Children.Add(Ui.Spaced(_insightPreview));
        page.Children.Add(Section("Clean-up"));
        page.Children.Add(Ui.Row("Hold folder", _holdFolder, "inside the library"));
        page.Children.Add(Ui.Note("Where \"Move to the hold folder\" sets files aside. Files already in the old folder stay there."));
        page.Children.Add(Section("Trophy Room"));
        page.Children.Add(Ui.Row("Hall of Fame after", _fameDays, "days in the top tier"));
        page.Children.Add(Related(Cmd("Collections…", "collections"), Cmd("Find duplicates…", "duplicates"), Cmd("Trophy Room…", "trophy")));
        return page;
    }

    StackPanel BuildShortcuts()
    {
        var page = new StackPanel();
        page.Children.Add(Ui.Note("Every command with its keys, a search and a keyboard map. Changes there are saved at once.", top: 8));
        var open = Ui.Btn("Keyboard shortcuts…   (F1)", () => new ShortcutsWindow(() => ShortcutsChanged = true) { Owner = this }.ShowDialog());
        open.HorizontalAlignment = HorizontalAlignment.Left;
        page.Children.Add(open);
        return page;
    }

    bool CheckPlayback() =>
        TryNum(_seek, out _) && TryNum(_seekLong, out _) && TryNum(_seekHuge, out _) && TryNum(_skim, out _)
        || Fail("Playback", "Seek steps must be numbers above 0.");

    bool CheckLibrary()
    {
        var hold = _holdFolder.Text.Trim();
        if (hold == "" || hold.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return Fail("Library and Insight", "The hold folder needs a plain folder name (no \\ / : * ? \" < > |).");
        if (!TryInt(_fameDays, 1, 3650, out _))
            return Fail("Library and Insight", "Hall of Fame days must be a whole number from 1 to 3650.");
        return true;
    }

    void SavePlayback(Settings s)
    {
        TryNum(_seek, out var seek); TryNum(_seekLong, out var seekLong); TryNum(_seekHuge, out var seekHuge); TryNum(_skim, out var skim);
        s.SeekStep = seek;
        s.SeekStepLong = seekLong;
        s.SeekStepHuge = seekHuge;
        s.SkimSeconds = skim;
        s.Resume = _resume.IsChecked == true;
        if (!s.Resume) s.Positions.Clear();
        s.ReopenLast = _reopen.IsChecked == true;
    }

    void SaveLibrary(Settings s)
    {
        s.PlayOnOpen = _playOnOpen.IsChecked == true;
        s.InsightPreview = _insightPreview.IsChecked == true;
        s.InsightThumbnails = _insightCards.SelectedIndex == 0;
        s.HoldFolder = _holdFolder.Text.Trim();
        TryInt(_fameDays, 1, 3650, out var days);
        s.HallOfFameDays = days;
    }
}
