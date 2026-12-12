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

    void OnlineLibrary_Click(object sender, RoutedEventArgs e)
    {
        UseLibrary(Library.OpenOnline(), "Online videos");
    }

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
    async void OpenAddress(string text)
    {
        if (_mpv == null) return;
        var url = AddressIn(text) ?? text.Trim();
        var single = IsCollection(url) ? null : VideoRef.FromUrl(url);
        if (single == null && YtDlp.Missing is { } missing) { Osd(missing); return; }
        if (_library == null) UseLibrary(Library.OpenOnline(), "Online videos", play: false);
        var lib = _library!;

        if (single != null)
        {
            // Added and played at once; the title, channel and length arrive a moment later.
            var item = lib.AddOnline(new[] { new VideoInfo { Ref = single } })[0];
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
            var (title, videos) = await YtDlp.Playlist(url, CancellationToken.None);
            if (videos.Count == 0) { Osd("No YouTube or Dailymotion videos found at that address"); return; }
            int before = lib.Items.Count(i => i.IsOnline);
            var items = lib.AddOnline(videos, title);
            int added = lib.Items.Count(i => i.IsOnline) - before;
            Osd(added == items.Count ? $"Added {added} videos{(title != "" ? " from " + title : "")}"
                : $"Added {added} new videos ({items.Count - added} were already here)");
            if (_current == null) Play(items[0]);
        }
        catch (Exception ex) { Osd("Could not read that address: " + ex.Message); }
        finally
        {
            _addressBusy = 0;
            StatusText.Text = _library?.Root ?? "";
        }
    }
}
