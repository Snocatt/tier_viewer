using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>Preferences › General, Playback, Library and Insight, Shortcuts.</summary>
public sealed partial class PreferencesWindow
{
    readonly CheckBox _reopen = new() { Content = "Open the last folder when Tier Player starts", IsChecked = Settings.Current.ReopenLast };
    readonly CheckBox _keepRecent = new() { Content = "Keep a list of recently opened folders and files", IsChecked = Settings.Current.KeepRecent };
    readonly CheckBox _titleName = new() { Content = "Show the playing file's name in the window title and taskbar", IsChecked = Settings.Current.TitleShowsName };
    readonly CheckBox _explorerMenu = new() { Content = $"Right-click menu in Explorer: \"{AppInfo.Name}\" > Play, Add to current playlist, Make AI subtitles", IsChecked = Settings.Current.ExplorerMenu };
    readonly ListBox _trusted = new();
    readonly ComboBox _language = Choice(160, L.Languages.Select(l => l.Name),
        Array.FindIndex(L.Languages, l => l.Code == Settings.Current.Language));

    readonly TextBox _seek = Num(Settings.Current.SeekStep), _seekLong = Num(Settings.Current.SeekStepLong), _seekHuge = Num(Settings.Current.SeekStepHuge),
        _skim = Num(Settings.Current.SkimSeconds);
    readonly CheckBox _resume = new() { Content = "Continue files where I left off (personal mode)", IsChecked = Settings.Current.Resume };

    readonly CheckBox _playOnOpen = new() { Content = "Play immediately when a folder is opened (off: show the home screen first)", IsChecked = Settings.Current.PlayOnOpen };
    readonly ComboBox _insightCards = Choice(200, new[] { "Thumbnails", "File names only" }, Settings.Current.InsightThumbnails ? 0 : 1);
    readonly ComboBox _openWhileLoaded = Choice(220, new[] { "Ask every time", "Add to the current list", "Open as a new list" },
        Settings.Current.OpenWhileLoaded switch { "add" => 1, "new" => 2, _ => 0 });
    readonly CheckBox _insightPreview = new() { Content = "Play a short muted preview when the mouse rests on a cover", IsChecked = Settings.Current.InsightPreview };
    readonly TextBox _holdFolder = new() { Text = Settings.Current.HoldFolder, Width = 160 };
    readonly TextBox _fameDays = Num(Settings.Current.HallOfFameDays);

    StackPanel BuildGeneral()
    {
        var page = new StackPanel();
        page.Children.Add(Section(L.T("prefs.language", "Language")));
        page.Children.Add(Ui.Row(L.T("prefs.uiLanguage", "Menus and windows"), _language));
        page.Children.Add(Ui.Note(L.T("prefs.languageNote", "Applies the next time Tier Player starts. Text that is not translated yet stays in English."), top: 4));
        page.Children.Add(Section("Privacy and personal mode"));
        page.Children.Add(Ui.Note($"Started from the desktop, the Start menu or Win+R, {AppInfo.Name} is in Privacy mode: nothing is reopened, " +
            "remembered or shown that you didn't open this time. Personal mode starts from a personal shortcut, or when you open " +
            "something inside a trusted folder. B (boss key) pauses, mutes and hides the player in either mode.", top: 4));
        page.Children.Add(new TextBlock { Text = "This session: " + Modes.Name, Margin = new Thickness(0, 2, 0, 6), FontWeight = FontWeights.SemiBold });
        var shortcut = Ui.Btn("Make a personal shortcut…", () => _error.Text = Modes.AskShortcut(this) ?? "",
            "A shortcut that always starts in personal mode. You choose where it goes and what it's called.");
        shortcut.HorizontalAlignment = HorizontalAlignment.Left;
        page.Children.Add(shortcut);

        page.Children.Add(Ui.Muted("Trusted folders (opening anything inside starts personal mode):", top: 10));
        _trusted.Height = 90;
        _trusted.Background = Ui.Res("CardBrush");
        _trusted.Foreground = Ui.Res("TextBrush");
        _trusted.BorderBrush = Ui.Res("BorderBrush");
        _trusted.Margin = new Thickness(0, 0, 0, 4);
        foreach (var t in Settings.Current.TrustedFolders) _trusted.Items.Add(t);
        var addTrusted = Ui.Btn("Add…", () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Trusted folder", AddToRecent = false };
            if (dlg.ShowDialog(this) == true && !_trusted.Items.Contains(dlg.FolderName)) _trusted.Items.Add(dlg.FolderName);
        });
        var dropTrusted = Ui.Btn("Remove", () => { if (_trusted.SelectedItem is { } sel) _trusted.Items.Remove(sel); });
        page.Children.Add(_trusted);
        page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { addTrusted, dropTrusted } });

        page.Children.Add(Section("In personal mode"));
        page.Children.Add(Ui.Spaced(_reopen));
        page.Children.Add(Ui.Spaced(_keepRecent));
        page.Children.Add(Ui.Spaced(_titleName));
        page.Children.Add(Ui.Note("Also personal mode only: \"Continue files where I left off\" (Playback) and Insight cover pictures and previews (Library and Insight).", top: 4));

        page.Children.Add(Section("Windows"));
        page.Children.Add(Ui.Spaced(_explorerMenu));
        page.Children.Add(Ui.Note("On media files and folders. On Windows 11 it is under \"Show more options\" (or Shift+right-click)."));
        page.Children.Add(Ui.Muted("Default player", top: 10));
        page.Children.Add(Ui.Note($"Adds {AppInfo.Name} to \"Open with\" for videos and music. " +
            $"Windows then opens its Default apps page: pick {AppInfo.Name} there (Windows doesn't let apps set this themselves)."));
        // Pictures and comic archives are chosen apart from videos (image viewer spec); plain .zip never.
        var images = new CheckBox { Content = L.T("prefs.assocImages", "Also for pictures (jpg, png, webp, avif, …): the folder opens as a comic at that picture"),
            IsChecked = Settings.Current.AssocImages, Margin = new Thickness(0, 6, 0, 0) };
        var comics = new CheckBox { Content = L.T("prefs.assocComics", "Also for comic archives (.cbz, .cbr, .cb7)"),
            IsChecked = Settings.Current.AssocComics, Margin = new Thickness(0, 4, 0, 4) };
        images.Click += (_, _) => Settings.Current.AssocImages = images.IsChecked == true;
        comics.Click += (_, _) => Settings.Current.AssocComics = comics.IsChecked == true;
        page.Children.Add(images);
        page.Children.Add(comics);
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
        page.Children.Add(Ui.Row("When a list is already open", _openWhileLoaded, labelWidth: 200));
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
        s.KeepRecent = _keepRecent.IsChecked == true;
        if (!s.KeepRecent) s.Recent.Clear();
        s.TitleShowsName = _titleName.IsChecked == true;
        s.Language = L.Languages[Math.Max(0, _language.SelectedIndex)].Code;
        s.TrustedFolders = _trusted.Items.Cast<string>().ToList();
        if (s.ExplorerMenu != (_explorerMenu.IsChecked == true))
        {
            s.ExplorerMenu = _explorerMenu.IsChecked == true;
            try { if (s.ExplorerMenu) ExplorerMenu.Register(); else ExplorerMenu.Unregister(); } catch (Exception) { }
        }
    }

    void SaveLibrary(Settings s)
    {
        s.PlayOnOpen = _playOnOpen.IsChecked == true;
        s.OpenWhileLoaded = _openWhileLoaded.SelectedIndex switch { 1 => "add", 2 => "new", _ => "ask" };
        s.InsightPreview = _insightPreview.IsChecked == true;
        s.InsightThumbnails = _insightCards.SelectedIndex == 0;
        s.HoldFolder = _holdFolder.Text.Trim();
        TryInt(_fameDays, 1, 3650, out var days);
        s.HallOfFameDays = days;
    }
}
