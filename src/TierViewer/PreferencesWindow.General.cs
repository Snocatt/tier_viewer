using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>Preferences › General, Playback, Library and Insight, Shortcuts.</summary>
public sealed partial class PreferencesWindow
{
    readonly CheckBox _reopen = new() { Content = L.T("preferences.general.Open the last folder when Tier Player starts", "Open the last folder when Tier Player starts"), IsChecked = Settings.Current.ReopenLast };
    readonly CheckBox _alwaysPersonal = new() { Content = L.T("prefs.alwaysPersonal", "Always remember: every start is personal mode"), IsChecked = Settings.Current.AlwaysPersonal,
        ToolTip = L.T("prefs.alwaysPersonalTip", "The choice from the first start. On: no personal shortcut or trusted folder is needed.") };
    readonly CheckBox _keepRecent =new() { Content = L.T("preferences.general.Keep a list of recently opened folders and files", "Keep a list of recently opened folders and files"), IsChecked = Settings.Current.KeepRecent };
    readonly CheckBox _titleName = new() { Content = L.T("preferences.general.Show the playing file's name in the window title", "Show the playing file's name in the window title and taskbar"), IsChecked = Settings.Current.TitleShowsName };
    readonly CheckBox _explorerMenu = new() { Content = L.F("preferences.general.Right-click menu in Explorer: '{}' > Play, Add t", "Right-click menu in Explorer: \"{0}\" > Play, Add to current playlist, Make AI subtitles", AppInfo.Name), IsChecked = Settings.Current.ExplorerMenu };
    readonly ListBox _trusted = new();
    readonly ComboBox _language = Choice(160, L.Languages.Select(l => l.Name),
        Array.FindIndex(L.Languages, l => l.Code == Settings.Current.Language));

    readonly TextBox _seek = Num(Settings.Current.SeekStep), _seekLong = Num(Settings.Current.SeekStepLong), _seekHuge = Num(Settings.Current.SeekStepHuge),
        _skim = Num(Settings.Current.SkimSeconds);
    readonly CheckBox _resume = new() { Content = L.T("preferences.general.Continue files where I left off (personal mode)", "Continue files where I left off (personal mode)"), IsChecked = Settings.Current.Resume };

    readonly CheckBox _playOnOpen = new() { Content = L.T("preferences.general.Play immediately when a folder is opened (off: s", "Play immediately when a folder is opened (off: show the home screen first)"), IsChecked = Settings.Current.PlayOnOpen };
    readonly ComboBox _insightCards = Choice(200, new[] { L.T("preferences.general.Thumbnails", "Thumbnails"), L.T("preferences.general.File names only", "File names only") }, Settings.Current.InsightThumbnails ? 0 : 1);
    readonly ComboBox _openWhileLoaded = Choice(220, new[] { L.T("preferences.general.Ask every time", "Ask every time"), L.T("preferences.general.Add to the current list", "Add to the current list"), L.T("preferences.general.Open as a new list", "Open as a new list") },
        Settings.Current.OpenWhileLoaded switch { "add" => 1, "new" => 2, _ => 0 });
    readonly CheckBox _insightPreview = new() { Content = L.T("preferences.general.Play a short muted preview when the mouse rests", "Play a short muted preview when the mouse rests on a cover"), IsChecked = Settings.Current.InsightPreview };
    readonly TextBox _holdFolder = new() { Text = Settings.Current.HoldFolder, Width = 160 };
    readonly TextBox _fameDays = Num(Settings.Current.HallOfFameDays);

    StackPanel BuildGeneral()
    {
        var page = new StackPanel();
        page.Children.Add(Section(L.T("prefs.language", "Language")));
        page.Children.Add(Ui.Row(L.T("prefs.uiLanguage", "Menus and windows"), _language));
        page.Children.Add(Ui.Note(L.T("prefs.languageNote", "Applies the next time Tier Player starts. Text that is not translated yet stays in English."), top: 4));
        page.Children.Add(Section(L.T("preferences.general.Privacy and personal mode", "Privacy and personal mode")));
        page.Children.Add(Ui.Note(L.F("preferences.general.Started from the desktop, the Start menu or Win+", "Started from the desktop, the Start menu or Win+R, {0} is in Privacy mode: nothing is reopened, remembered or shown that you didn't open this time. Personal mode starts from a personal shortcut, or when you open something inside a trusted folder. B (boss key) pauses, mutes and hides the player in either mode.", AppInfo.Name), top: 4));
        page.Children.Add(new TextBlock { Text = L.T("preferences.general.This session:", "This session: ") + Modes.Name, Margin = new Thickness(0, 2, 0, 6), FontWeight = FontWeights.SemiBold });
        page.Children.Add(Ui.Spaced(_alwaysPersonal));
        var shortcut = Ui.Btn(L.T("preferences.general.Make a personal shortcut…", "Make a personal shortcut…"), () => _error.Text = Modes.AskShortcut(this) ?? "",
            L.T("preferences.general.A shortcut that always starts in personal mode.", "A shortcut that always starts in personal mode. You choose where it goes and what it's called."));
        shortcut.HorizontalAlignment = HorizontalAlignment.Left;
        page.Children.Add(shortcut);

        page.Children.Add(Ui.Muted(L.T("preferences.general.Trusted folders (opening anything inside starts", "Trusted folders (opening anything inside starts personal mode):"), top: 10));
        _trusted.Height = 90;
        _trusted.Background = Ui.Res("CardBrush");
        _trusted.Foreground = Ui.Res("TextBrush");
        _trusted.BorderBrush = Ui.Res("BorderBrush");
        _trusted.Margin = new Thickness(0, 0, 0, 4);
        foreach (var t in Settings.Current.TrustedFolders) _trusted.Items.Add(t);
        var addTrusted = Ui.Btn(L.T("preferences.general.Add…", "Add…"), () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = L.T("preferences.general.Trusted folder", "Trusted folder"), AddToRecent = false };
            if (dlg.ShowDialog(this) == true && !_trusted.Items.Contains(dlg.FolderName)) _trusted.Items.Add(dlg.FolderName);
        });
        var dropTrusted = Ui.Btn(L.T("preferences.general.Remove", "Remove"), () => { if (_trusted.SelectedItem is { } sel) _trusted.Items.Remove(sel); });
        page.Children.Add(_trusted);
        page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { addTrusted, dropTrusted } });

        page.Children.Add(Section(L.T("preferences.general.In personal mode", "In personal mode")));
        page.Children.Add(Ui.Spaced(_reopen));
        page.Children.Add(Ui.Spaced(_keepRecent));
        page.Children.Add(Ui.Spaced(_titleName));
        page.Children.Add(Ui.Note(L.T("preferences.general.Also personal mode only: 'Continue files where I", "Also personal mode only: \"Continue files where I left off\" (Playback) and Insight cover pictures and previews (Library and Insight)."), top: 4));

        page.Children.Add(Section(L.T("preferences.general.Windows", "Windows")));
        page.Children.Add(Ui.Spaced(_explorerMenu));
        page.Children.Add(Ui.Note(L.T("preferences.general.On media files and folders. On Windows 11 it is", "On media files and folders. On Windows 11 it is under \"Show more options\" (or Shift+right-click).")));
        page.Children.Add(Ui.Muted(L.T("preferences.general.Default player", "Default player"), top: 10));
        page.Children.Add(Ui.Note(L.F("preferences.general.Adds {} to 'Open with' for videos and music. Win", "Adds {0} to \"Open with\" for videos and music. Windows then opens its Default apps page: pick {1} there (Windows doesn't let apps set this themselves).", AppInfo.Name, AppInfo.Name)));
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
        void ShowStatus() => status.Text = FileAssociations.IsRegistered ? L.T("preferences.general.Registered with Windows.", "Registered with Windows.") : L.T("preferences.general.Not registered.", "Not registered.");
        var set = Ui.Btn(L.T("preferences.general.Set as default player…", "Set as default player…"), () =>
        {
            try { FileAssociations.Register(); FileAssociations.OpenDefaultAppsSettings(); }
            catch (Exception ex) { _error.Text = L.T("preferences.general.Could not register:", "Could not register: ") + ex.Message; }
            ShowStatus();
        });
        var remove = Ui.Btn(L.T("preferences.general.Remove from Windows", "Remove from Windows"), () =>
        {
            try { FileAssociations.Unregister(); }
            catch (Exception ex) { _error.Text = L.T("preferences.general.Could not remove:", "Could not remove: ") + ex.Message; }
            ShowStatus();
        });
        ShowStatus();
        page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { set, remove } });
        page.Children.Add(status);
        page.Children.Add(Related(Cmd(L.T("preferences.general.User guide", "User guide"), "guide"), Cmd(L.T("preferences.general.About Tier Player", "About Tier Player"), "about")));
        return page;
    }

    StackPanel BuildPlayback()
    {
        var page = new StackPanel();
        page.Children.Add(Section(L.T("preferences.general.Seeking", "Seeking")));
        page.Children.Add(Ui.Row(L.T("preferences.general.Arrow keys ← →", "Arrow keys ← →"), _seek, L.T("preferences.general.seconds", "seconds")));
        page.Children.Add(Ui.Row(L.T("preferences.general.Shift + arrow keys", "Shift + arrow keys"), _seekLong, L.T("preferences.general.seconds", "seconds")));
        page.Children.Add(Ui.Row(L.T("preferences.general.Right Ctrl + arrow keys", "Right Ctrl + arrow keys"), _seekHuge, L.T("preferences.general.seconds", "seconds")));
        page.Children.Add(Ui.Row(L.T("preferences.general.Quick skim shows", "Quick skim shows"), _skim, L.T("preferences.general.seconds at 5 points of each file", "seconds at 5 points of each file")));
        page.Children.Add(Section(L.T("preferences.general.Files", "Files")));
        page.Children.Add(Ui.Spaced(_resume));
        page.Children.Add(Related(Cmd(L.T("preferences.general.Reset player settings (Ctrl+R)", "Reset player settings  (Ctrl+R)"), "reset"), Cmd(L.T("preferences.general.Keyboard shortcuts…", "Keyboard shortcuts…"), "shortcuts")));
        return page;
    }

    StackPanel BuildLibrary()
    {
        var page = new StackPanel();
        page.Children.Add(Section(L.T("preferences.general.Opening a folder", "Opening a folder")));
        page.Children.Add(Ui.Spaced(_playOnOpen));
        page.Children.Add(Ui.Row(L.T("preferences.general.When a list is already open", "When a list is already open"), _openWhileLoaded, labelWidth: 200));
        page.Children.Add(Section(L.T("preferences.general.Home screen", "Home screen")));
        _insightCards.SelectionChanged += (_, _) => _insightPreview.IsEnabled = _insightCards.SelectedIndex == 0;
        _insightPreview.IsEnabled = _insightCards.SelectedIndex == 0;
        page.Children.Add(Ui.Row(L.T("preferences.general.Insight cards show", "Insight cards show"), _insightCards));
        page.Children.Add(Ui.Spaced(_insightPreview));
        page.Children.Add(Section(L.T("preferences.general.Clean-up", "Clean-up")));
        page.Children.Add(Ui.Row(L.T("preferences.general.Hold folder", "Hold folder"), _holdFolder, L.T("preferences.general.inside the library", "inside the library")));
        page.Children.Add(Ui.Note(L.T("preferences.general.Where 'Move to the hold folder' sets files aside", "Where \"Move to the hold folder\" sets files aside. Files already in the old folder stay there.")));
        page.Children.Add(Section(L.T("preferences.general.Trophy Room", "Trophy Room")));
        page.Children.Add(Ui.Row(L.T("preferences.general.Hall of Fame after", "Hall of Fame after"), _fameDays, L.T("preferences.general.days in the top tier", "days in the top tier")));
        page.Children.Add(Related(Cmd(L.T("preferences.general.Collections…", "Collections…"), "collections"), Cmd(L.T("preferences.general.Find duplicates…", "Find duplicates…"), "duplicates"), Cmd(L.T("preferences.general.Trophy Room…", "Trophy Room…"), "trophy")));
        return page;
    }

    StackPanel BuildShortcuts()
    {
        var page = new StackPanel();
        page.Children.Add(Ui.Note(L.T("preferences.general.Every command with its keys, a search and a keyb", "Every command with its keys, a search and a keyboard map. Changes there are saved at once."), top: 8));
        var open = Ui.Btn(L.T("preferences.general.Keyboard shortcuts… (F1)", "Keyboard shortcuts…   (F1)"), () => new ShortcutsWindow(() => ShortcutsChanged = true) { Owner = this }.ShowDialog());
        open.HorizontalAlignment = HorizontalAlignment.Left;
        page.Children.Add(open);
        return page;
    }

    bool CheckPlayback() =>
        TryNum(_seek, out _) && TryNum(_seekLong, out _) && TryNum(_seekHuge, out _) && TryNum(_skim, out _)
        || Fail("Playback", L.T("preferences.general.Seek steps must be numbers above 0.", "Seek steps must be numbers above 0."));

    bool CheckLibrary()
    {
        var hold = _holdFolder.Text.Trim();
        if (hold == "" || hold.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return Fail("Library and Insight", L.T("preferences.general.The hold folder needs a plain folder name (no /", "The hold folder needs a plain folder name (no \\ / : * ? \" < > |)."));
        if (!TryInt(_fameDays, 1, 3650, out _))
            return Fail("Library and Insight", L.T("preferences.general.Hall of Fame days must be a whole number from 1", "Hall of Fame days must be a whole number from 1 to 3650."));
        return true;
    }

    void SavePlayback(Settings s)
    {
        TryNum(_seek, out var seek); TryNum(_seekLong, out var seekLong); TryNum(_seekHuge, out var seekHuge); TryNum(_skim, out var skim);
        s.SeekStep = seek;
        s.SeekStepLong = seekLong;
        s.SeekStepHuge = seekHuge;
        s.SkimSeconds = skim;
        s.AlwaysPersonal = _alwaysPersonal.IsChecked == true;
        if (s.AlwaysPersonal) Modes.SetPrivate(false);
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
