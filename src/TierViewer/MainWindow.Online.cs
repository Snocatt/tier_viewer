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

    void OpenAddress_Click(object sender, RoutedEventArgs e) => AskAddress();

    Library? _streaming, _local;

    /// <summary>The streaming library, loaded once and kept (also while a folder library is shown).</summary>
    Library Streaming => _streaming ??= Library.OpenOnline();

    void OnlineLibrary_Click(object sender, RoutedEventArgs e) => ShowStreaming(true);
    void Accounts_Click(object sender, RoutedEventArgs e) => OpenAccounts();

    /// <summary>Switch the list to the streaming library (or back to the last folder library). What plays keeps playing.</summary>
    void ShowStreaming(bool on)
    {
        if (on && _library?.IsStreaming != true) UseLibrary(Streaming, "Streaming", play: false);
        else if (!on && _library?.IsStreaming == true && _local != null) UseLibrary(_local, _local.Root, play: false);
        else if (!on && _local == null) Osd("No folder library open yet (File › Open folder)");
        Playlist.ShowStreaming(_library?.IsStreaming == true);
    }

    void ToggleStreaming() => ShowStreaming(_library?.IsStreaming != true);

    /// <summary>Ctrl+L: ask for an address (the clipboard's, if it holds one).</summary>
    void AskAddress()
    {
        var text = Dialogs.AskText(this, "Open address",
            "A YouTube or Dailymotion address: one video, a playlist or a channel. It is added to the open library (or to Online videos).",
            ClipboardAddress() ?? "");
        if (!string.IsNullOrWhiteSpace(text)) OpenAddress(text);
    }

    /// <summary>Ctrl+V: an address on the clipboard is opened.</summary>
    void PasteAddress()
    {
        if (ClipboardAddress() is { } url) OpenAddress(url);
        else Osd("The clipboard has no web address");
    }

    /// <summary>A playlist, channel or other page that holds several videos (not a single video).</summary>
    static bool IsCollection(string url) =>
        Regex.IsMatch(url, @"youtube\.com/(playlist\?|@|channel/|c/|user/)|dailymotion\.com/(playlist/|[^/?]+$)|[?&]list=", RegexOptions.IgnoreCase)
        && !Regex.IsMatch(url, @"[?&]v=", RegexOptions.IgnoreCase);

    int _addressBusy;

    /// <summary>Add one video (and play it) or every video of a playlist / channel to the library.</summary>
    async void OpenAddress(string text, StreamingAccount? account = null, string label = "")
    {
        if (_mpv == null) return;
        var url = AddressIn(text) ?? text.Trim();
        var single = IsCollection(url) ? null : VideoRef.FromUrl(url);
        if (single == null && YtDlp.Missing is { } missing) { Osd(missing); return; }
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
                if (_current == item) { Title = $"{AppInfo.Name} — {item.Name}"; UpdateInfo(); }
                Playlist.Rebuild();
            }
            catch (Exception ex) { Osd("Could not read the video's details: " + ex.Message); }
            return;
        }

        if (Interlocked.Exchange(ref _addressBusy, 1) == 1) { Osd("Still reading the last address…"); return; }
        try
        {
            Osd("Reading the playlist…");
            StatusText.Text = "Reading " + url;
            var (title, videos) = await YtDlp.Playlist(url, CancellationToken.None, account);
            if (label != "") title = label;
            else if (account != null) title = $"{title} · {account.Name}";
            if (videos.Count == 0) { Osd("No YouTube or Dailymotion videos found at that address"); return; }
            int before = lib.Items.Count(i => i.IsOnline);
            var items = lib.AddOnline(videos, title, url, account: account?.Name ?? "");
            int added = lib.Items.Count(i => i.IsOnline) - before;
            int skipped = videos.Count - items.Count;
            Osd((added == items.Count ? $"Added {added} videos{(title != "" ? " from " + title : "")} to Streaming"
                : $"Added {added} new videos to Streaming ({items.Count - added} were already there)")
                + (skipped > 0 ? $", {skipped} removed before left out" : ""));
            if (_library == null || _library == lib) { if (_library != lib) UseLibrary(lib, "Streaming", play: false); }
            if (_current == null && items.Count > 0 && _library == lib) Play(items[0]);
        }
        catch (Exception ex) { Osd("Could not read that address: " + ex.Message); }
        finally
        {
            _addressBusy = 0;
            StatusText.Text = _library?.IsStreaming == true ? "Streaming" : _library?.Root ?? "";
        }
    }

    /// <summary>"Check for new videos" on a source group: read its playlist / channel again (removed ones stay out).</summary>
    void RefreshSource(MediaItem sample)
    {
        if (sample.Online is not { Source.Length: > 0 } rec) return;
        var account = rec.Account != "" ? StreamingAccount.Find(rec.Account) : null;
        if (rec.Account != "" && account == null) { Osd($"The account \"{rec.Account}\" was removed (File › Streaming accounts)"); return; }
        OpenAddress(rec.Source, account, rec.Account != "" ? rec.Playlist : "");
    }

    /// <summary>File › Streaming accounts: manage accounts and load their liked videos, Watch later or playlists.</summary>
    async void OpenAccounts()
    {
        var win = new AccountsWindow { Owner = this };
        if (win.ShowDialog() != true || win.Request is not { } req) return;
        if (YtDlp.Missing is { } missing) { Osd(missing); return; }
        if (req.Url != "") { OpenAddress(req.Url, req.Account, $"{req.Label} · {req.Account.Name}"); return; }
        try
        {
            Osd($"Reading {req.Account.Name}'s playlists…");
            var lists = await YtDlp.Playlists(req.Account, CancellationToken.None);
            if (lists.Count == 0) { Osd("No playlists found (is the account signed in?)"); return; }
            foreach (var (title, url) in lists)
            {
                while (_addressBusy == 1) await Task.Delay(300); // one playlist at a time
                OpenAddress(url, req.Account, $"{title} · {req.Account.Name}");
                await Task.Delay(100);
            }
        }
        catch (Exception ex) { Osd("Could not read the playlists: " + ex.Message); }
    }
}
