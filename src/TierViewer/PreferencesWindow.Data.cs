using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>Preferences › Data and backup: automatic backups of the central database, back up / restore now,
/// and whether libraries write .tags.json into their folders.</summary>
public sealed partial class PreferencesWindow
{
    readonly CheckBox _backupAuto = new()
    {
        Content = L.T("prefs.backup.auto", "Back up the library database once a day"), IsChecked = Settings.Current.BackupAuto,
    };
    readonly TextBox _backupKeep = Num(Settings.Current.BackupKeep);
    readonly ListBox _backupList = new() { Height = 150, Margin = new Thickness(0, 6, 0, 6) };
    readonly CheckBox _noFolderDb = new()
    {
        Content = L.T("prefs.data.noFolderDb", "Don't write .tags.json into folders (keep everything in this PC only)"),
        IsChecked = Settings.Current.NoFolderDb,
    };

    StackPanel BuildData()
    {
        var page = new StackPanel();
        page.Children.Add(Section(L.T("prefs.backup.section", "Backups")));
        page.Children.Add(Ui.Spaced(_backupAuto));
        page.Children.Add(Ui.Row(L.T("prefs.backup.keep", "Keep"), _backupKeep, L.T("prefs.backup.keepUnit", "backups (the oldest are deleted)")));
        page.Children.Add(Ui.Note(L.T("prefs.backup.note",
            "Ratings, tags, play history and tier history from every library are in one file, library.json. "
            + L.T("preferences.data.Backups are zip files in the backups folder next", "Backups are zip files in the backups folder next to it. If library.json is ever damaged, Tier Player puts back the newest copy that still reads by itself and tells you."))));

        _backupList.Foreground = Ui.Res("TextBrush");
        _backupList.Background = Ui.Res("BgBrush");
        FillBackups();
        page.Children.Add(_backupList);
        page.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                Ui.Btn(L.T("prefs.backup.now", "Back up now"), BackupNow),
                Ui.Btn(L.T("prefs.backup.restore", "Restore the selected backup…"), RestoreBackup),
                Ui.Btn(L.T("prefs.backup.openFolder", "Open the backups folder"), () =>
                {
                    Directory.CreateDirectory(Backups.Dir);
                    Process.Start(new ProcessStartInfo(Backups.Dir) { UseShellExecute = true });
                }),
            },
        });

        page.Children.Add(Section(L.T("prefs.data.folders", "Files in your folders")));
        page.Children.Add(Ui.Spaced(_noFolderDb));
        page.Children.Add(Ui.Note(L.T("prefs.data.noFolderDbNote",
            "Off (default): each library keeps a hidden .tags.json in its folder, so ratings and tags travel with the "
            + L.T("preferences.data.folder to another PC or an external drive, and t", "folder to another PC or an external drive, and the old mpv script can read them.\nOn: nothing is written into your folders; each library's data goes to the folders directory next to library.json and is included in the backups. Ratings then stay on this PC only, and other PCs and the mpv script won't see them. Existing .tags.json files are left as they are and still read; switching back later writes the newest data into the folder again."))));
        return page;
    }

    void FillBackups()
    {
        _backupList.Items.Clear();
        var list = Backups.List();
        foreach (var b in list)
            _backupList.Items.Add(new ListBoxItem
            {
                Content = L.F("preferences.data.{} · {} KB", "{0:yyyy-MM-dd HH:mm}   ·   {1:N0} KB", b.Made, b.Size / 1024.0)
                          + (b.BeforeRestore ? "   ·   " + L.T("prefs.backup.beforeRestore", "made before a restore") : ""),
                Tag = b.Path,
            });
        if (list.Count == 0) _backupList.Items.Add(new ListBoxItem { Content = L.T("prefs.backup.none", "No backups yet."), IsEnabled = false });
        else _backupList.SelectedIndex = 0;
    }

    void BackupNow()
    {
        try
        {
            CentralDb.Current.SaveIfChanged();
            Backups.Make();
            FillBackups();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L.T("prefs.backup.failed", "The backup failed:") + "\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void RestoreBackup()
    {
        if ((_backupList.SelectedItem as ListBoxItem)?.Tag is not string path) return;
        if (Backups.ReadCentral(path) == null)
        {
            MessageBox.Show(this, L.T("prefs.backup.unreadable", "This backup can't be read."), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var when = File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm");
        if (MessageBox.Show(this, L.F("prefs.backup.confirm",
                "Put back the library database from {0}?\n\nChanges made since then (ratings, tags, play history kept in this PC) "
                + L.T("preferences.data.are replaced. Tier Player first backs up the dat", "are replaced. Tier Player first backs up the data as it is now, so this can be undone, then restarts."), when),
                Title, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try { Backups.Restore(path); }
        catch (Exception ex)
        {
            MessageBox.Show(this, L.T("prefs.backup.restoreFailed", "The restore failed:") + "\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Backups.RestartApp();
    }

    bool CheckData() =>
        TryInt(_backupKeep, 2, 100, out _) || Fail("Data and backup", L.T("prefs.backup.keepError", "Keep: a whole number from 2 to 100."));

    void SaveData(Settings s)
    {
        s.BackupAuto = _backupAuto.IsChecked == true;
        TryInt(_backupKeep, 2, 100, out var keep);
        s.BackupKeep = keep;
        s.NoFolderDb = _noFolderDb.IsChecked == true;
    }
}
