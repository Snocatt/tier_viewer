using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace TierViewer;

/// <summary>Menu, control bar and library actions.</summary>
public partial class MainWindow
{
    // ---------------- menu and control bar ----------------

    void Exit_Click(object sender, RoutedEventArgs e) => Close();
    void PlayPause_Click(object sender, RoutedEventArgs e) { if (_current == null) PlayFirst(); else if (_stopped) ResumeAfterStop(); else TryCycle("pause"); }
    void Stop_Click(object sender, RoutedEventArgs e) => Stop();
    void Next_Click(object sender, RoutedEventArgs e) => RunCommand("next");
    void Prev_Click(object sender, RoutedEventArgs e) => RunCommand("prev");
    void RandomMenu_Click(object sender, RoutedEventArgs e) => SetRandom(!_random);
    void Fullscreen_Click(object sender, RoutedEventArgs e) => SetFullscreen(!_fullscreen);
    void ImportTags_Click(object sender, RoutedEventArgs e) => RunCommand("import");
    void CycleView_Click(object sender, RoutedEventArgs e) => RunCommand("view");
    /// <summary>Resume: keep where the current file was left (forget it if it was near the start or end).</summary>
    static readonly double[] Speeds = { 0.25, 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4 };

    void StepSpeed(int dir)
    {
        if (_mpv == null) return;
        double now = double.TryParse(_mpv.GetString("speed"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 1;
        double next = dir > 0 ? Speeds.FirstOrDefault(v => v > now + 0.001, Speeds[^1])
                              : Speeds.LastOrDefault(v => v < now - 0.001, Speeds[0]);
        TrySet("speed", next.ToString(CultureInfo.InvariantCulture));
        Osd("Speed: " + next.ToString("0.##", CultureInfo.InvariantCulture) + "\u00D7");
    }

    void SpeedButton_Click(object sender, RoutedEventArgs e) => RunCommand("speed:reset");
    void Slower_Click(object sender, RoutedEventArgs e) => RunCommand("speed:down");
    void Faster_Click(object sender, RoutedEventArgs e) => RunCommand("speed:up");
    void FramePrev_Click(object sender, RoutedEventArgs e) => RunCommand("frame:prev");
    void FrameNext_Click(object sender, RoutedEventArgs e) => RunCommand("frame:next");

    void RememberPosition()
    {
        if (!Settings.Current.Resume || _current == null) return;
        bool middle = _timePos > 10 && (_duration <= 0 || _duration - _timePos > 10);
        Settings.Current.SetPosition(_current.Fingerprint ?? _current.Key, middle ? _timePos : null);
        Settings.Current.Save();
    }

    void SeekBy(double seconds)
    {
        try { _mpv?.Command("seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), "relative+exact"); } // exact: keyframes can be far apart
        catch { /* nothing loaded */ }
    }

    void OpenPreferences()
    {
        var dlg = new PreferencesWindow(_library) { Owner = this };
        if (dlg.ShowDialog() != true) { if (dlg.ShortcutsChanged) ApplyHotkeys(); return; }
        _streamHeight = null; // the new default wins over a quality picked from the video menu
        Config.Apply(Settings.Current);
        ApplyHotkeys();
        BuildTierSegments(); // tier names, colours and added tiers may have changed
        _library?.RefreshAll();
        OnLibraryChanged();
        UpdateBadges();
    }

    void Preferences_Click(object sender, RoutedEventArgs e) => RunCommand("prefs");

    void ResetSettings_Click(object sender, RoutedEventArgs e) => RunCommand("reset");
    void Search_Click(object sender, RoutedEventArgs e) => RunCommand("search");

    void TryCycle(string property)
    {
        try { _mpv?.Command("cycle", property); } catch (InvalidOperationException) { }
    }

    void Shortcuts_Click(object sender, RoutedEventArgs e) => ShowShortcuts();

    /// <summary>Help → Keyboard shortcuts (F1): see and change every shortcut; changes apply at once.</summary>
    void ShowShortcuts()
    {
        new ShortcutsWindow(() => { ApplyHotkeys(); UpdateBadges(); }) { Owner = this }.ShowDialog();
    }

    void Guide_Click(object sender, RoutedEventArgs e)
    {
        // English, or Korean on a Korean Windows.
        var name = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko" ? "GUIDE-ko.html" : "GUIDE.html";
        var guide = System.IO.Path.Combine(AppContext.BaseDirectory, name);
        var target = System.IO.File.Exists(guide) ? guide : AboutWindow.RepoUrl;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Osd("Could not open the guide: " + ex.Message); }
    }

    void About_Click(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    void ClearScope_Click(object sender, RoutedEventArgs e) => Playlist.ClearScope();

    void RemoveTag_Click(object sender, RoutedEventArgs e)
    {
        if (_current != null && (sender as Button)?.Tag is string tag) _library?.ToggleTag(_current, tag);
    }

    void AddTag_Click(object sender, RoutedEventArgs e) => RunCommand("addtag");


    // ---------------- library actions ----------------

    void ReorganizeFolders()
    {
        if (_library == null || _library.IsStreaming) { Osd("Open a folder first"); return; }
        new FolderReorganizeWindow(_library, HoldDir) { Owner = this }.ShowDialog();
    }

    void TierMigration_Click(object sender, RoutedEventArgs e)
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        if (!_library.NeedsTierMigration) { Osd("Tiers in this library already live in the database"); return; }
        MigrateTiers(_library);
    }

    /// <summary>Move a library's tiers out of folder names. Nothing to write: done quietly. Otherwise show the plan
    /// and run it only on Sean's OK (on opening, "Not now" keeps the old behaviour and asks again next time).</summary>
    void MigrateTiers(Library lib)
    {
        if (!lib.NeedsTierMigration) return;
        var plan = lib.PlanTierMigration();
        if (plan.Writes.Count > 0 && !Dialogs.AskTierMigration(this, lib, plan)) return;
        try
        {
            var backups = lib.RunTierMigration(plan);
            if (plan.Writes.Count > 0)
                Osd($"Tiers moved into the database: {plan.Writes.Count} files written. Backups: {string.Join(", ", backups.Select(Path.GetFileName))}");
        }
        catch (Exception ex) { Osd("Could not back up the databases, nothing was changed: " + ex.Message); }
    }

    void ImportFolderTags()
    {
        if (_library == null) return;
        new FolderTagsWindow(_library, offer: false) { Owner = this }.ShowDialog();
    }

    /// <summary>After a library opens: offer its new folder names as tags once (never names the user declined).</summary>
    void OfferFolderTags(Library library)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_library != library || !IsActive || !FolderTagsWindow.HasNewNames(library)) return;
            new FolderTagsWindow(library, offer: true) { Owner = this }.ShowDialog();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

}
