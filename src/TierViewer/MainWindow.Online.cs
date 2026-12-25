using System.Text.RegularExpressions;
using System.Windows;

namespace TierViewer;

/// <summary>Online videos: open an address (paste, drop, Ctrl+L), add a playlist or channel in one go.</summary>
public partial class MainWindow
{
    static readonly Regex AddressRx = new(@"https?://\S+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>The first web address in a piece of text, or null.</summary>
    static string? AddressIn(string? text) => text == null ? null : AddressRx.Match(text) is { Success: true } m ? m.Value : null;

    static string? ClipboardAddress()
    {
        try { return Clipboard.ContainsText() ? AddressIn(Clipboard.GetText()) : null; }
        catch { return null; } // the clipboard is busy in another program
    }

    Library? _streaming, _local;

    /// <summary>The streaming library, loaded once and kept (also while a folder library is shown).</summary>
    Library Streaming => _streaming ??= Library.OpenOnline();

    /// <summary>Switch the list to the streaming library (or back to the last folder library). What plays keeps playing.</summary>
    void ShowStreaming(bool on)
    {
        if (on && _library?.IsStreaming != true) UseLibrary(Streaming, "Streaming", play: false);
        else if (!on && _library?.IsStreaming == true && _local != null) UseLibrary(_local, _local.Root, play: false);
        else if (!on && _local == null) Osd(L.T("main.online.No folder library open yet (File › Open folder)", "No folder library open yet (File › Open folder)"));
        Playlist.ShowStreaming(_library?.IsStreaming == true);
    }

    /// <summary>Ctrl+L: ask for an address (the clipboard's, if it holds one).</summary>
    void AskAddress()
    {
        var text = Dialogs.AskText(this, L.T("main.online.Open address", "Open address"),
            L.T("main.online.A YouTube or Dailymotion address: one video, a p", "A YouTube or Dailymotion address: one video, a playlist or a channel. It is added to the open library (or to Online videos)."),
            ClipboardAddress() ?? "");
        if (!string.IsNullOrWhiteSpace(text)) OpenAddress(text);
    }

    /// <summary>Ctrl+V: an address on the clipboard is opened.</summary>
    void PasteAddress()
    {
        if (ClipboardAddress() is { } url) OpenAddress(url);
        else Osd(L.T("main.online.The clipboard has no web address", "The clipboard has no web address"));
    }

    /// <summary>A playlist, channel or other page that holds several videos (not a single video).</summary>
    static bool IsCollection(string url) =>
        Regex.IsMatch(url, @"youtube\.com/(playlist\?|@|channel/|c/|user/)|dailymotion\.com/(playlist/|[^/?]+$)|[?&]list=", RegexOptions.IgnoreCase)
        && !Regex.IsMatch(url, @"[?&]v=", RegexOptions.IgnoreCase);

    int _addressBusy;

    static bool IsYouTubeOrDailymotion(string url) =>
        Regex.IsMatch(url, @"^https?://([a-z0-9-]+\.)*(youtube\.com|youtu\.be|youtube-nocookie\.com|dailymotion\.com|dai\.ly)/", RegexOptions.IgnoreCase);

    /// <summary>
    /// Any other website: find the video(s) on the page. One is added and played; several are offered to pick
    /// from, kept as a list (the ones not picked stay out when the page is read again).
    /// </summary>
    async Task OpenWebPage(string url)
    {
        var lib = Streaming;
        List<VideoInfo> videos;
        string title;
        Osd(L.T("main.online.Looking for videos on the page…", "Looking for videos on the page…"));
        try { (title, videos) = await YtDlp.Page(url, CancellationToken.None); }
        catch (Exception ex) { Osd(L.T("main.online.No video found on that page:", "No video found on that page: ") + ex.Message); return; }
        if (videos.Count == 0) { Osd(L.T("main.online.No video found on that page", "No video found on that page")); return; }
        if (videos.Count == 1)
        {
            var item = lib.AddOnline(videos, explicitly: true)[0];
            lib.UpdateOnline(item, videos[0]);
            if (_library != lib) UseLibrary(lib, "Streaming", play: false);
            Play(item);
            _center?.Refresh(null);
            return;
        }
        var picked = Dialogs.PickVideos(this, title == "" ? url : title, videos);
        if (picked == null) return;
        var list = lib.Db.Lists.GetValueOrDefault("|" + url) ?? new StreamList { Url = url, Title = title == "" ? new Uri(url).Host : title };
        // Not picked: left out now and when the page is read again.
        foreach (var v in videos.Where(v => !picked.Contains(v))) lib.Db.Removed.Add(v.Ref.Key);
        foreach (var v in picked) lib.Db.Removed.Remove(v.Ref.Key);
        lib.Db.StoreRemoved();
        int added = lib.SyncList(list, videos, listed: true);
        Osd(L.F("main.online.{}: {} videos, {} new", "{0}: {1} videos, {2} new", list.Title, list.Keys.Count, added));
        if (_library == null) UseLibrary(lib, "Streaming", play: false);
        if (_current == null && _library == lib && list.Keys.Count > 0 && lib.Items.FirstOrDefault(i => i.Key == list.Keys[0]) is { } first) Play(first);
        _center?.Refresh(list.Id);
    }

    /// <summary>Add one video (and play it) or every video of a playlist / channel to the library.</summary>
    async void OpenAddress(string text, StreamingAccount? account = null, string label = "")
    {
        if (!StartMpv()) return; // a light start (pictures only) starts the video engine now
        var url = AddressIn(text) ?? text.Trim();
        var single = IsCollection(url) ? null : VideoRef.FromUrl(url);
        if (YtDlp.Missing is { } missing)
        {
            if (!await OnlineTools.Offer(this)) { Osd(missing); return; }
            if (YtDlp.Prepare() is { } ytdl) _mpv.SetString("script-opts", "ytdl_hook-ytdl_path=" + ytdl);
        }
        // Online videos all live in the Streaming library.
        var lib = Streaming;

        if (single != null)
        {
            // Added and played at once; the title, channel and length arrive a moment later.
            var item = lib.AddOnline(new[] { new VideoInfo { Ref = single } }, explicitly: true)[0];
            if (_library != lib) UseLibrary(lib, "Streaming", play: false);
            Play(item);
            try
            {
                var info = await YtDlp.Info(single, CancellationToken.None);
                lib.UpdateOnline(item, info);
                if (_current == item) { Title = PlayingTitle(item); UpdateInfo(); }
                Playlist.Rebuild();
            }
            catch (Exception ex) { Osd(L.T("main.online.Could not read the video's details:", "Could not read the video's details: ") + ex.Message); }
            return;
        }

        if (!IsYouTubeOrDailymotion(url)) { await OpenWebPage(url); return; }
        // A playlist or channel pasted by itself is a public list in the Streaming Center.
        var list = lib.Db.Lists.GetValueOrDefault("|" + url) ?? new StreamList { Url = url };
        var note = await SyncList(list, listed: true);
        Osd(note);
        if (_library == null) UseLibrary(lib, "Streaming", play: false);
        if (_current == null && _library == lib && list.Keys.Count > 0 && lib.Items.FirstOrDefault(i => i.Key == list.Keys[0]) is { } first) Play(first);
        _center?.Refresh(list.Id);
    }

    /// <summary>
    /// Read a list from the site (with its account) into the Streaming library. One at a time; returns a short
    /// note for the screen. Removed videos stay out.
    /// </summary>
    /// <param name="listed">Also put the videos in the player's list (an address opened on purpose).</param>
    /// <param name="restore">From the Center: videos taken out of the Streaming Center before come back.</param>
    public async Task<string> SyncList(StreamList list, bool listed = false, bool restore = false)
    {
        if (YtDlp.Missing is { } missing && !await OnlineTools.Offer(this)) return missing;
        var account = list.Account != "" ? StreamingAccount.Find(list.Account) : null;
        if (list.Account != "" && account == null) return L.F("main.online.The account '{}' is gone (Streaming › Accounts)", "The account \"{0}\" is gone (Streaming › Accounts)", list.Account);
        if (account != null && !await YouTubeSignIn.Refresh(account)) return SignedOut(account);
        while (Interlocked.Exchange(ref _addressBusy, 1) == 1) await Task.Delay(300);
        try
        {
            StatusText.Text = L.T("main.online.Reading", "Reading ") + (list.Title != "" ? list.Title : list.Url);
            var (title, videos) = await YtDlp.Playlist(list.Url, CancellationToken.None, account);
            if (list.Title == "") list.Title = title;
            if (videos.Count == 0) return L.F("main.online.{}: no videos found", "{0}: no videos found", list.Title);
            var lib = Streaming;
            int added = lib.SyncList(list, videos, listed, restore);
            int skipped = videos.Count - list.Keys.Count;
            return L.F("main.online.{}: {} videos, {} new", "{0}: {1} videos, {2} new", list.Title, list.Keys.Count, added) + (skipped > 0 ? L.F("main.online., {} removed before left out (Sync brings them b", ", {0} removed before left out (Sync brings them back)", skipped) : "");
        }
        catch (Exception ex) { return L.F("main.online.Could not read {}: {}", "Could not read {0}: {1}", (list.Title != "" ? list.Title : "that address"), ex.Message); }
        finally
        {
            _addressBusy = 0;
            StatusText.Text = _library?.IsStreaming == true ? "Streaming" : _library?.Root ?? "";
        }
    }

    /// <summary>Rename an account (asks for the name). True when renamed.</summary>
    public bool RenameAccount(Window owner, StreamingAccount a)
    {
        var name = Dialogs.AskText(owner, L.T("main.online.Rename account", "Rename account"), a.Email != "" && !Modes.Private ? L.F("main.online.A name for {}:", "A name for {0}:", a.Email) : L.T("main.online.A name for this account:", "A name for this account:"), a.Name)?.Trim();
        if (string.IsNullOrEmpty(name) || name == a.Name) return false;
        if (Settings.Current.StreamingAccounts.Any(x => x != a && x.Name == name))
        {
            MessageBox.Show(owner, L.F("main.online.There is already an account called '{}'.", "There is already an account called \"{0}\".", name), AppInfo.Name);
            return false;
        }
        var old = a.Name;
        a.Name = name;
        if (Settings.Current.StreamingAccount == old) Settings.Current.StreamingAccount = name;
        Settings.Current.Save();
        Streaming.RenameAccount(old, name);
        return true;
    }

    static string SignedOut(StreamingAccount a) =>
        L.F("main.online.{} is no longer signed in: click the account but", "{0} is no longer signed in: click the account button at the top left of the Streaming Center › Sign in again", a.Shown);

    /// <summary>An account's playlists, as lists (new ones are added, unsynced).</summary>
    public async Task<string> FindPlaylists(StreamingAccount account)
    {
        if (YtDlp.Missing is { } missing) return missing;
        if (!await YouTubeSignIn.Refresh(account)) return SignedOut(account);
        try
        {
            var found = await YtDlp.Playlists(account, CancellationToken.None);
            var db = Streaming.Db;
            foreach (var (title, url) in found)
            {
                var l = db.Lists.GetValueOrDefault(account.Name + "|" + url) ?? new StreamList { Url = url, Account = account.Name };
                l.Title = title;
                db.Lists[l.Id] = l;
            }
            Streaming.Flush();
            return found.Count == 0 ? L.T("main.online.No playlists found (is the account signed in?)", "No playlists found (is the account signed in?)") : L.F("main.online.{} playlists", "{0} playlists", found.Count);
        }
        catch (Exception ex) { return L.T("main.online.Could not read the playlists:", "Could not read the playlists: ") + ex.Message; }
    }

    /// <summary>"Check for new videos" on a source group: read the list it came from again.</summary>
    async void RefreshSource(MediaItem sample)
    {
        var list = Streaming.Db.Lists.Values.FirstOrDefault(l => l.Keys.Contains(sample.Key));
        if (list == null) { Osd(L.T("main.online.This video is not part of a playlist", "This video is not part of a playlist")); return; }
        Osd(await SyncList(list));
        _center?.Refresh(list.Id);
    }

    StreamingCenter? _center;

    /// <summary>Streaming › Streaming Center (Shift+V).</summary>
    void OpenCenter()
    {
        if (_center is { IsLoaded: true }) { _center.Activate(); return; }
        _center = new StreamingCenter(this, Streaming) { Owner = this };
        _center.Closed += (_, _) => _center = null;
        _center.Show();
    }

    /// <summary>The Center asks to play these videos (in this order), starting at one of them.</summary>
    public void PlayStreaming(IReadOnlyList<MediaItem> items, MediaItem start, string label)
    {
        var lib = Streaming;
        lib.SetListed(items, true); // played from the Center: now in the player's list too
        if (_library != lib) UseLibrary(lib, "Streaming", play: false);
        Playlist.PlayOnly(items, label);
        Play(start);
        Activate();
    }

    /// <summary>The Center sends these videos to the arena.</summary>
    public void ArenaStreaming(IReadOnlyList<MediaItem> items, string title)
    {
        var lib = Streaming;
        if (items.Count < 2) { Osd(L.T("main.online.The arena needs at least 2 videos", "The arena needs at least 2 videos")); return; }
        // Choose the entrants by the site's numbers (channel, views, likes, upload day, length, hashtags) and the seeding.
        var pick = new ArenaPickWindow(lib, items, title) { Owner = OwnedWindows.OfType<StreamingCenter>().FirstOrDefault(w => w.IsVisible) as Window ?? this };
        if (pick.ShowDialog() != true || pick.Chosen is not { } chosen) return;
        if (_library != lib) UseLibrary(lib, "Streaming", play: false);
        if (_mpv != null && !_paused && _current != null) try { _mpv.SetString("pause", "yes"); } catch { }
        new TournamentWindow(lib, chosen.Entries, TournamentMode.Random, title, chosen.Labels, chosen.Seeded) { Owner = this }.ShowDialog();
        Playlist.Rebuild();
        UpdateInfo();
    }

    /// <summary>
    /// The Center asks to save these videos as files. Each one's license is read first when unknown; videos
    /// not allowed (no free license, and Preferences › Streaming doesn't allow every site) are skipped.
    /// </summary>
    public async Task<string> DownloadStreaming(IReadOnlyList<MediaItem> items, Action<string> status)
    {
        var lib = Streaming;
        int saved = 0, refused = 0;
        string? last = null, error = null;
        foreach (var (item, n) in items.Where(i => i.IsOnline).Select((i, n) => (i, n + 1)))
        {
            var rec = item.Online!;
            if (!Downloads.Allowed(rec) && rec.License == "")
            {
                try { lib.UpdateOnline(item, await YtDlp.Info(item.Video!, CancellationToken.None)); } catch { }
            }
            if (!Downloads.Allowed(rec) && !AskDownloadAnySite()) { refused++; continue; }
            try
            {
                var account = rec.Account != "" ? StreamingAccount.Find(rec.Account) : null;
                if (account != null) await YouTubeSignIn.Refresh(account);
                status(L.F("main.online.Saving {}/{}: {}…", "Saving {0}/{1}: {2}…", n, items.Count, item.Name));
                SetActivity("download", L.F("main.online.Saving {}/{}", "Saving {0}/{1}", n, items.Count), item.Name);
                last = await Downloads.Save(item.Video!, pct => Dispatcher.BeginInvoke(() =>
                {
                    status(L.F("main.online.Saving {}/{}: {} {}", "Saving {0}/{1}: {2}  {3}", n, items.Count, item.Name, pct));
                    SetActivity("download", L.F("main.online.Saving {}/{} · {}", "Saving {0}/{1} · {2}", n, items.Count, pct), item.Name);
                }), CancellationToken.None, account);
                saved++;
            }
            catch (Exception ex) { error = ex.Message; }
        }
        SetActivity("download", null);
        _askedAnySite = false;
        var parts = new List<string>();
        if (saved > 0) parts.Add(L.F("main.online.Saved {} to {}. Opened as a library, the files k", "Saved {0} to {1}. Opened as a library, the files keep their tiers and tags.", saved, Downloads.Folder));
        if (refused > 0) parts.Add(L.F("main.online.{} not saved: no free license stated (Preference", "{0} not saved: no free license stated (Preferences › Streaming can allow every site).", refused));
        if (error != null) parts.Add(L.T("main.online.Failed:", "Failed: ") + error);
        return string.Join(" ", parts);
    }

    /// <summary>Several online videos leave the library for good (a reread list skips them): ask first.</summary>
    bool ConfirmOnlineRemove(IReadOnlyList<MediaItem> items)
    {
        int n = items.Count(i => i.IsOnline);
        if (n < 2) return true;
        return MessageBox.Show(_center is { IsActive: true } c ? c : this,
            L.F("main.online.Take {} videos out of the Streaming Center? Sync", "Take {0} videos out of the Streaming Center?\nSyncing the list brings them back. u undoes.", n),
            AppInfo.Name, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
    }

    /// <summary>
    /// A video without a free license: ask once whether to allow downloads from any site (Preferences › Streaming).
    /// </summary>
    bool AskDownloadAnySite()
    {
        if (Settings.Current.DownloadAnySite) return true;
        if (_askedAnySite) return false;
        _askedAnySite = true;
        var ok = MessageBox.Show(_center is { IsVisible: true } c ? c : this,
            L.T("main.online.This video's site doesn't state a free license,", "This video's site doesn't state a free license, so Tier Player doesn't download it by itself.\n\nDownload videos from any site from now on? Check that you may save them (the site's terms and the owner's rights); that is your call. You can turn this off in Preferences › Streaming."),
            L.T("main.online.Download", "Download"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        if (ok) { Settings.Current.DownloadAnySite = true; Settings.Current.Save(); }
        return ok;
    }
    bool _askedAnySite;

    /// <summary>The Center took videos out of the library.</summary>
    public void RemoveStreaming(IReadOnlyList<MediaItem> items)
    {
        if (!ConfirmOnlineRemove(items)) return;
        if (_current != null && items.Contains(_current)) { try { _mpv?.Command("stop"); } catch { } _current = null; Streaming.Playing = null; }
        Streaming.Batch(L.T("main.online.Remove from Streaming", "Remove from Streaming"), () => { foreach (var i in items) Streaming.Remove(i); });
    }
}
