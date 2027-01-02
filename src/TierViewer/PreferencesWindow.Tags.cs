using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>Preferences › Tags and tag search, and Streaming.</summary>
public sealed partial class PreferencesWindow
{
    readonly TextBox _tagKeys = new() { Text = Settings.Current.TagKeys };
    // Masked: a key on screen would end up in screenshots.
    readonly PasswordBox _tmdbKey = KeyBox(SiteKeys.Tmdb), _r34User = KeyBox(SiteKeys.Rule34User), _r34Key = KeyBox(SiteKeys.Rule34), _stashKey = KeyBox(SiteKeys.StashDb);
    static PasswordBox KeyBox(string site) => new() { Password = SiteKeys.Get(site), Width = 380 };
    readonly CheckBox _adultSources = new()
    {
        Content = L.T("prefs.adultSources", "Show sources for adult content (18+) in tag search"),
        IsChecked = Settings.Current.ShowAdultSources,
    };
    readonly CheckBox _galleryOpen = new()
    {
        Content = L.T("prefs.galleryOpen", "Open galleries by number or address (hitomi.la, nhentai, E-Hentai)"),
        IsChecked = Settings.Current.GalleryOpen,
    };

    static readonly int[] QualityChoices = { 0, 2160, 1440, 1080, 720, 480, 360 };
    readonly ComboBox _quality = Choice(160, QualityChoices.Select(MainWindow.QualityLabel),
        Array.IndexOf(QualityChoices, Settings.Current.StreamQuality));
    readonly CheckBox _downloadAny = new()
    {
        Content = L.T("preferences.tags.Show Download for every site, not only videos wh", "Show Download for every site, not only videos whose license allows it"),
        IsChecked = Settings.Current.DownloadAnySite,
    };
    readonly TextBox _downloadFolder = new() { Text = Settings.Current.DownloadFolder, Width = 300 };

    StackPanel BuildTags()
    {
        var page = new StackPanel();
        page.Children.Add(Section(L.T("preferences.tags.Quick tags", "Quick tags")));
        page.Children.Add(Ui.Muted(L.T("preferences.tags.quickKeys", "Quick-tag keys (key:tag, separated by commas; - for a tag without a key)")));
        page.Children.Add(_tagKeys);

        page.Children.Add(Section(L.T("preferences.tags.Tag search", "Tag search")));
        page.Children.Add(Ui.Spaced(_adultSources));
        page.Children.Add(Ui.Note(L.T("prefs.adultSourcesNote2", "For adults only. Off: no adult site is listed or asked. Anime and manga (AniList, MangaDex) need no key and work either way.")));
        // Adult feature: hidden until adult sources are on, off by default.
        var gallery = new StackPanel { Margin = new Thickness(20, 0, 0, 0) };
        gallery.Children.Add(Ui.Note(L.T("prefs.adultSitesNote", "Comics: E-Hentai, also found by a hitomi.la or nhentai number in the name. Videos: Rule34 and StashDB (below), and R18.dev and rule34video, which need no key. Only titles and tags are read, never pages.")));
        gallery.Children.Add(Ui.Spaced(_galleryOpen));
        gallery.Children.Add(Ui.Note(L.T("prefs.galleryOpenNote", "Adds File › Open a gallery by number or address. Pages are fetched by gallery-dl, a free helper downloaded on first use (about 15 MB). Read now keeps them only until the app closes; Save to library puts the gallery folder in the open library. Other sites are refused.")));
        // The sites' names and key boxes too: with adult sources off nothing here mentions them.
        var adultKeys = new StackPanel();
        void ShowGallery() => gallery.Visibility = adultKeys.Visibility = _adultSources.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _adultSources.Checked += (_, _) => ShowGallery();
        _adultSources.Unchecked += (_, _) => ShowGallery();
        ShowGallery();
        page.Children.Add(Own(gallery));
        page.Children.Add(Ui.Note(L.T("prefs.tmdbNote", "Movies and TV are looked up on TMDB, which needs a free API key: sign up at themoviedb.org, then Settings → API. Paste the API key or the read access token here. Keys are kept encrypted by Windows (Credential Manager) and only sent to their own site.")));
        page.Children.Add(Ui.Row(L.T("preferences.tags.TMDB API key", "TMDB API key"), _tmdbKey));
        adultKeys.Children.Add(Ui.Note(L.T("preferences.tags.Rule34 videos (rule34.xxx) need a free account:", "Rule34 videos (rule34.xxx) need a free account: log in, then My Account → Options → API Access Credentials.")));
        adultKeys.Children.Add(Ui.Row(L.T("preferences.tags.Rule34 user id", "Rule34 user id"), _r34User));
        adultKeys.Children.Add(Ui.Row(L.T("preferences.tags.Rule34 API key", "Rule34 API key"), _r34Key));
        adultKeys.Children.Add(Ui.Note(L.T("preferences.tags.Western scenes: StashDB (stashdb.org, invite-onl", "Western scenes: StashDB (stashdb.org, invite-only account → profile → API key).")));
        adultKeys.Children.Add(Ui.Row(L.T("preferences.tags.StashDB API key", "StashDB API key"), _stashKey));
        page.Children.Add(Own(adultKeys));
        page.Children.Add(Related(Cmd(L.T("preferences.tags.Manage tags…", "Manage tags…"), "tagmanager"), Cmd(L.T("preferences.tags.Clean up similar tags…", "Clean up similar tags…"), "tagcleanup"),
            Cmd(L.T("preferences.ai.Sort tags into categories with AI…", "Sort tags into categories with AI…"), "tagai"), Cmd(L.T("preferences.tags.Folder names to tags", "Folder names to tags"), "import")));
        return page;
    }

    StackPanel BuildStreaming()
    {
        var page = new StackPanel();
        page.Children.Add(Section(L.T("preferences.tags.Playing", "Playing")));
        page.Children.Add(Ui.Row(L.T("preferences.tags.Streaming quality", "Streaming quality"), _quality));
        page.Children.Add(Ui.Note(L.T("preferences.tags.Highest quality for online videos. While one pla", "Highest quality for online videos. While one plays, right-click the video › Quality to change it.")));
        page.Children.Add(Section(L.T("preferences.tags.Downloading", "Downloading")));
        page.Children.Add(Ui.Note(L.T("preferences.tags.Download in the Streaming Center is on for video", "Download in the Streaming Center is on for videos under a free license (Creative Commons, public domain). Many sites, YouTube included, don't allow downloading in their terms; turning this on is your decision and responsibility.")));
        page.Children.Add(Ui.Spaced(_downloadAny));
        var browse = Ui.Btn(L.T("preferences.tags.Browse…", "Browse…"), () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog
            {
                Title = L.T("preferences.tags.Folder for downloaded videos", "Folder for downloaded videos"),
                InitialDirectory = Directory.Exists(_downloadFolder.Text.Trim()) ? _downloadFolder.Text.Trim() : Downloads.DefaultFolder,
            };
            if (dlg.ShowDialog(this) == true) _downloadFolder.Text = dlg.FolderName;
        });
        browse.Margin = new Thickness(6, 0, 0, 0);
        var folderRow = Ui.Row(L.T("preferences.tags.Download folder", "Download folder"), _downloadFolder);
        folderRow.Children.Add(browse);
        page.Children.Add(folderRow);
        page.Children.Add(Ui.Note(L.T("preferences.tags.Empty =", "Empty = ") + Downloads.DefaultFolder));
        page.Children.Add(Related(Cmd(L.T("preferences.tags.Streaming Center…", "Streaming Center…"), "streaming"), Cmd(L.T("preferences.tags.Streaming accounts…", "Streaming accounts…"), "accounts")));
        return page;
    }

    bool CheckTags() =>
        string.IsNullOrWhiteSpace(_tagKeys.Text) || Config.ParseTags(_tagKeys.Text).Count > 0
        || Fail("Tags and tag search", L.T("preferences.tags.Quick-tag keys look like a:action, s:scenery", "Quick-tag keys look like  a:action, s:scenery"));

    /// <summary>False (with the reason shown) when Windows would not store a key.</summary>
    bool SaveTags(Settings s)
    {
        try
        {
            SiteKeys.Set(SiteKeys.Tmdb, _tmdbKey.Password);
            SiteKeys.Set(SiteKeys.Rule34User, _r34User.Password);
            SiteKeys.Set(SiteKeys.Rule34, _r34Key.Password);
            SiteKeys.Set(SiteKeys.StashDb, _stashKey.Password);
        }
        catch (Exception ex) { _error.Text = ex.Message; return false; }
        s.TagKeys = string.Join(",", Config.ParseTags(_tagKeys.Text).Select(p => $"{p.Item1}:{p.Item2}"));
        s.AdultSources = _adultSources.IsChecked == true;
        s.GalleryOpen = _galleryOpen.IsChecked == true;
        return true;
    }

    void SaveStreaming(Settings s)
    {
        s.DownloadAnySite = _downloadAny.IsChecked == true;
        s.StreamQuality = QualityChoices[Math.Max(0, _quality.SelectedIndex)];
        s.DownloadFolder = _downloadFolder.Text.Trim();
    }
}
