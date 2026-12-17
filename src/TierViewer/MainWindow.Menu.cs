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

    /// <summary>Resume: keep where the current file was left (forget it if it was near the start or end).</summary>
    static readonly double[] Speeds = { 0.25, 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4 };

    void StepSpeed(int dir)
    {
        if (_mpv == null) return;
        double now = double.TryParse(_mpv.GetString("speed"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 1;
        double next = dir > 0 ? Speeds.FirstOrDefault(v => v > now + 0.001, Speeds[^1])
                              : Speeds.LastOrDefault(v => v < now - 0.001, Speeds[0]);
        TrySet("speed", next.ToString(CultureInfo.InvariantCulture));
        Osd(L.T("main.menu.Speed:", "Speed: ") + next.ToString("0.##", CultureInfo.InvariantCulture) + "\u00D7");
    }

    void RememberPosition()
    {
        if (!Modes.Resume || _current == null) return;
        bool middle = _timePos > 10 && (_duration <= 0 || _duration - _timePos > 10);
        Settings.Current.SetPosition(_current.Fingerprint ?? _current.Key, middle ? _timePos : null);
        Settings.Current.Save();
    }

    void SeekBy(double seconds)
    {
        try { _mpv?.Command("seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), "relative+exact"); } // exact: keyframes can be far apart
        catch { /* nothing loaded */ }
    }

    void OpenPreferences(string? page = null)
    {
        var dlg = new PreferencesWindow(_library, id => { if (id == "subhelper") ShowSubtitleHelper(); else RunCommand(id); }, page) { Owner = this };
        if (dlg.ShowDialog() != true) { if (dlg.ShortcutsChanged) ApplyHotkeys(); return; }
        _streamHeight = null; // the new default wins over a quality picked from the video menu
        Config.Apply(Settings.Current);
        ApplyHotkeys();
        BuildTierSegments(); // tier names, colours and added tiers may have changed
        ApplySubtitleLanguage();
        _library?.RefreshAll();
        OnLibraryChanged();
        UpdateBadges();
    }

    void Search_Click(object sender, RoutedEventArgs e) => RunCommand("search");

    void TryCycle(string property)
    {
        try { _mpv?.Command("cycle", property); } catch (InvalidOperationException) { }
    }

    /// <summary>Find a command (Tab, Ctrl+P, F1): search, run, and change keys; changes apply at once.</summary>
    void ShowShortcuts()
    {
        TourSaw("finder");
        new ShortcutsWindow(() => { ApplyHotkeys(); UpdateBadges(); }, id => RunCommand(id)) { Owner = this }.ShowDialog();
    }

    void OpenGuide()
    {
        // English, or Korean on a Korean Windows.
        var name = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko" ? "GUIDE-ko.html" : "GUIDE.html";
        var guide = System.IO.Path.Combine(AppContext.BaseDirectory, name);
        var target = System.IO.File.Exists(guide) ? guide : AboutWindow.RepoUrl;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Osd(L.T("main.menu.Could not open the guide:", "Could not open the guide: ") + ex.Message); }
    }

    void RemoveTag_Click(object sender, RoutedEventArgs e)
    {
        if (_current != null && (sender as Button)?.Tag is string tag) _library?.ToggleTag(_current, tag);
    }

    // ---------------- library actions ----------------

    void ReorganizeFolders()
    {
        if (_library == null || _library.IsStreaming) { Osd(L.T("main.menu.Open a folder first", "Open a folder first")); return; }
        new FolderReorganizeWindow(_library, HoldDir) { Owner = this }.ShowDialog();
    }

    void ImportFolderTags()
    {
        if (_library == null) return;
        new FolderTagsWindow(_library, offer: false) { Owner = this }.ShowDialog();
    }

    /// <summary>After a library opens: offer its new folder names as tags once (never names the user declined).</summary>
    void OfferFolderTags(Library library)
    {
        if (_quietReopen) return; // opened again after a folder unit change, or for one picture: no offers
        Dispatcher.BeginInvoke(() =>
        {
            if (_library != library || !IsActive) return;
            if (FolderTagsWindow.HasNewNames(library)) new FolderTagsWindow(library, offer: true) { Owner = this }.ShowDialog();
            // Comics: the tags in their names and info files, offered once per library.
            if (_library == library && !library.ComicTagsOffered && library.Items.Any(i => i.IsVolume)) OfferComicTags(auto: true);
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

}
