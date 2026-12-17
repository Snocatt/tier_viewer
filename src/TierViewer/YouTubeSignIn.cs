using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace TierViewer;

/// <summary>
/// Signing in to YouTube inside the app: a browser window (WebView2) with its own profile per account.
/// The password goes to Google only; the app keeps the profile (so the sign-in lasts) and writes the
/// youtube.com cookies to a cookies.txt that yt-dlp reads. The cookies are written again before each read,
/// because YouTube renews them.
/// </summary>
public sealed class YouTubeSignIn : Window
{
    static string AccountsRoot => Path.Combine(AppInfo.DataDir, "Accounts");
    const string SignInUrl = "https://accounts.google.com/ServiceLogin?service=youtube&passive=true&continue=" +
                             "https%3A%2F%2Fwww.youtube.com%2Fsignin%3Faction_handle_signin%3Dtrue%26next%3D%252F";

    readonly WebView2 _web = new();
    readonly TextBlock _status = new() { Margin = new Thickness(10, 6, 10, 6), TextWrapping = TextWrapping.Wrap };
    readonly string _folder;
    readonly bool _silent;
    bool _done;

    /// <summary>The account made or refreshed (null if the window was closed before signing in).</summary>
    public StreamingAccount? Account { get; private set; }

    YouTubeSignIn(string folder, bool silent)
    {
        _folder = folder;
        _silent = silent;
        Title = L.T("youtubesignin.Sign in to YouTube", "Sign in to YouTube");
        Width = 520;
        Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Ui.Dress(this);
        _status.Foreground = (Brush)Application.Current.FindResource("MutedBrush");
        _status.Text = L.T("youtubesignin.Your password goes to Google only. Tier Player k", "Your password goes to Google only. Tier Player keeps this sign-in on this PC to read your liked videos, Watch later and playlists.");
        SourceInitialized += (_, _) => Theme.UseDarkTitleBar(this);
        var dock = new DockPanel();
        DockPanel.SetDock(_status, Dock.Top);
        dock.Children.Add(_status);
        dock.Children.Add(_web);
        Content = dock;
        if (silent)
        {
            // Out of sight: only refreshes the cookies of a profile that is already signed in.
            ShowInTaskbar = false;
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -32000;
            Top = -32000;
            Width = 400;
            Height = 300;
        }
        Loaded += async (_, _) => await Start();
    }

    async Task Start()
    {
        try
        {
            Directory.CreateDirectory(_folder);
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(_folder, "web"));
            await _web.EnsureCoreWebView2Async(env);
        }
        catch (Exception ex)
        {
            Finish(null, L.T("youtubesignin.The sign-in window needs the Microsoft Edge WebV", "The sign-in window needs the Microsoft Edge WebView2 Runtime (part of Windows 11): ") + ex.Message);
            return;
        }
        _web.CoreWebView2.NavigationCompleted += async (_, _) => await Check();
        _web.CoreWebView2.Navigate(_silent ? "https://www.youtube.com/" : SignInUrl);
        if (_silent) _ = Task.Delay(20000).ContinueWith(_ => Dispatcher.BeginInvoke(() => Finish(null, "")));
    }

    /// <summary>On youtube.com with a sign-in cookie: write the cookies, find the account's name, done.</summary>
    async Task Check()
    {
        if (_done || _web.CoreWebView2 == null) return;
        var uri = _web.CoreWebView2.Source;
        if (!uri.StartsWith("https://www.youtube.com", StringComparison.OrdinalIgnoreCase)) return;
        var cookies = await _web.CoreWebView2.CookieManager.GetCookiesAsync("https://www.youtube.com");
        if (!cookies.Any(c => c.Name is "SAPISID" or "__Secure-3PAPISID" or "LOGIN_INFO"))
        {
            if (_silent) Finish(null, "");
            else if (!uri.Contains("/signin")) _web.CoreWebView2.Navigate(SignInUrl);
            return;
        }
        WriteCookies(cookies, Path.Combine(_folder, "cookies.txt"));
        // A quiet refresh only renews the cookies; a sign-in also reads who it is.
        var (name, email, handle, photo) = _silent ? ("", "", "", "") : await AccountName();
        var avatar = await SavePhoto(photo);
        Finish(new StreamingAccount
        {
            Name = name,
            Email = email,
            Handle = handle,
            Avatar = avatar,
            WebProfile = _folder,
            CookiesFile = Path.Combine(_folder, "cookies.txt"),
        }, "");
    }

    /// <summary>
    /// Asks YouTube (in the signed-in page) who is signed in: the account menu, else the account switcher.
    /// A script's promise is not awaited by ExecuteScriptAsync, so the answer comes back as a web message.
    /// </summary>
    const string WhoAmIScript = """
        (async () => {
          let text = '';
          try {
            const sapisid = (document.cookie.match(/(?:^|; )(?:__Secure-3PAPISID|SAPISID)=([^;]+)/) || [])[1];
            const headers = { 'Content-Type': 'application/json', 'X-Goog-AuthUser': '0', 'X-Origin': location.origin };
            if (sapisid) {
              const ts = Math.floor(Date.now() / 1000);
              const buf = await crypto.subtle.digest('SHA-1', new TextEncoder().encode(ts + ' ' + sapisid + ' ' + location.origin));
              const hex = [...new Uint8Array(buf)].map(b => b.toString(16).padStart(2, '0')).join('');
              headers['Authorization'] = 'SAPISIDHASH ' + ts + '_' + hex;
            }
            const context = (window.ytcfg && ytcfg.get('INNERTUBE_CONTEXT')) || { client: { clientName: 'WEB', clientVersion: '2.20250101.00.00' } };
            const r = await fetch('/youtubei/v1/account/account_menu?prettyPrint=false', { method: 'POST', credentials: 'include', headers, body: JSON.stringify({ context }) });
            text = await r.text();
          } catch (e) { }
          if (!/accountName/.test(text)) {
            try { text = await (await fetch('/getAccountSwitcherEndpoint', { credentials: 'include' })).text(); } catch (e) { }
          }
          window.chrome.webview.postMessage('whoami:' + text.slice(0, 300000));
        })();
        """;

    async Task<(string Name, string Email, string Handle, string Photo)> AccountName()
    {
        try
        {
            var answer = new TaskCompletionSource<string>();
            void Got(object? s, CoreWebView2WebMessageReceivedEventArgs e)
            {
                try { if (e.TryGetWebMessageAsString() is { } m && m.StartsWith("whoami:")) answer.TrySetResult(m[7..]); } catch { }
            }
            _web.CoreWebView2.WebMessageReceived += Got;
            await _web.CoreWebView2.ExecuteScriptAsync(WhoAmIScript);
            var text = await Task.WhenAny(answer.Task, Task.Delay(8000)) == answer.Task ? answer.Task.Result : "";
            _web.CoreWebView2.WebMessageReceived -= Got;
            string Find(string field) =>
                Regex.Match(text, "\"" + field + @"""\s*:\s*\{\s*(?:""simpleText""\s*:\s*""((?:[^""\\]|\\.)*)""|""runs""\s*:\s*\[\s*\{\s*""text""\s*:\s*""((?:[^""\\]|\\.)*)"")")
                    is { Success: true } m ? Regex.Unescape(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : "";
            var name = Find("accountName");
            var handle = Find("channelHandle");
            var email = Find("email");
            if (email == "" && Regex.Match(text, @"[\w.+-]+@[\w-]+\.[\w.-]+") is { Success: true } e2) email = e2.Value;
            var photo = Regex.Match(text, @"""accountPhoto""\s*:\s*\{\s*""thumbnails""\s*:\s*\[\s*\{\s*""url""\s*:\s*""([^""]+)""") is { Success: true } p
                ? Regex.Unescape(p.Groups[1].Value) : "";
            if (photo.StartsWith("//")) photo = "https:" + photo;
            return (name != "" ? name : handle, email, handle, photo);
        }
        catch { return ("", "", "", ""); }
    }

    /// <summary>Save the profile picture in the sign-in folder (shown only in personal mode). Returns its path, or "".</summary>
    async Task<string> SavePhoto(string url)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return "";
        try
        {
            var bytes = await Http.Client.GetByteArrayAsync(url);
            var path = Path.Combine(_folder, "avatar.jpg");
            await File.WriteAllBytesAsync(path, bytes);
            return path;
        }
        catch { return ""; }
    }

    void Finish(StreamingAccount? account, string message)
    {
        if (_done) return;
        _done = true;
        Account = account;
        if (message != "" && !_silent) MessageBox.Show(this, message, L.T("youtubesignin.Sign in to YouTube", "Sign in to YouTube"), MessageBoxButton.OK, MessageBoxImage.Warning);
        Close();
    }

    /// <summary>Netscape cookies.txt, the format yt-dlp reads.</summary>
    static void WriteCookies(IEnumerable<CoreWebView2Cookie> cookies, string path)
    {
        var sb = new StringBuilder("# Netscape HTTP Cookie File\n# Written by Tier Player from its YouTube sign-in. Keep it private.\n\n");
        foreach (var c in cookies)
        {
            var domain = c.Domain;
            bool sub = domain.StartsWith('.');
            long expires = c.IsSession ? 0 : new DateTimeOffset(c.Expires).ToUnixTimeSeconds();
            sb.Append(c.IsHttpOnly ? "#HttpOnly_" : "").Append(domain).Append('\t')
              .Append(sub ? "TRUE" : "FALSE").Append('\t').Append(c.Path).Append('\t')
              .Append(c.IsSecure ? "TRUE" : "FALSE").Append('\t').Append(Math.Max(0, expires)).Append('\t')
              .Append(c.Name).Append('\t').Append(c.Value).Append('\n');
        }
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, sb.ToString());
        File.Move(tmp, path, true);
    }

    // ---------------- entry points ----------------

    /// <summary>Sign in to a new account. Returns it, added to the settings, or null.</summary>
    public static StreamingAccount? AddAccount(Window owner)
    {
        var folder = Path.Combine(AccountsRoot, Guid.NewGuid().ToString("N")[..12]);
        var w = new YouTubeSignIn(folder, silent: false) { Owner = owner };
        w.ShowDialog();
        if (w.Account is not { } a)
        {
            TryDelete(folder);
            return null;
        }
        var accounts = Settings.Current.StreamingAccounts;
        // The same Google account signed in again: keep the old entry's name (its lists use it), drop the new copy.
        if (a.Email != "" && accounts.FirstOrDefault(x => x.Email == a.Email && x.WebProfile != "") is { } same)
        {
            TryDelete(same.WebProfile);
            same.WebProfile = a.WebProfile;
            same.CookiesFile = a.CookiesFile;
            TakeDetails(same, a);
            return same;
        }
        var name = a.Name != "" ? a.Name : a.Email;
        // YouTube didn't say: the user names it (it can be renamed later in Streaming › Accounts).
        if (name == "") name = Dialogs.AskText(owner, L.T("youtubesignin.Account name", "Account name"), L.T("youtubesignin.Signed in. A short name for this account:", "Signed in. A short name for this account:"), "YouTube account")?.Trim() ?? "";
        if (name == "") name = "YouTube account";
        var unique = name;
        for (int n = 2; accounts.Any(x => x.Name == unique); n++) unique = $"{name} ({n})";
        a.Name = unique;
        accounts.Add(a);
        Settings.Current.Save();
        StreamingAccount.RaiseChanged();
        return a;
    }

    /// <summary>A fresh sign-in of a known account: its picture, handle and e-mail are updated, and it counts as signed in.</summary>
    static void TakeDetails(StreamingAccount to, StreamingAccount from)
    {
        if (from.Email != "") to.Email = from.Email;
        if (from.Handle != "") to.Handle = from.Handle;
        if (from.Avatar != "") to.Avatar = from.Avatar;
        to.SignedOut = false;
        _fresh[to.WebProfile] = DateTime.Now;
        Settings.Current.Save();
        StreamingAccount.RaiseChanged();
    }

    /// <summary>Sign an account in again (its sign-in ran out). True when it worked.</summary>
    public static bool SignInAgain(Window owner, StreamingAccount account)
    {
        if (account.WebProfile == "") return false;
        var w = new YouTubeSignIn(account.WebProfile, silent: false) { Owner = owner };
        w.ShowDialog();
        if (w.Account is not { } a) return false;
        TakeDetails(account, a);
        return true;
    }

    static readonly Dictionary<string, DateTime> _fresh = new();

    /// <summary>
    /// Before yt-dlp reads an account: write its cookies again from the kept sign-in (at most every few
    /// minutes). False when the account is no longer signed in.
    /// </summary>
    public static async Task<bool> Refresh(StreamingAccount account)
    {
        if (account.WebProfile == "" || !Directory.Exists(account.WebProfile)) return true;
        if (_fresh.TryGetValue(account.WebProfile, out var when) && DateTime.Now - when < TimeSpan.FromMinutes(5)) return true;
        var w = new YouTubeSignIn(account.WebProfile, silent: true);
        var done = new TaskCompletionSource<bool>();
        w.Closed += (_, _) => done.TrySetResult(w.Account != null);
        w.Show();
        var ok = await done.Task;
        if (ok) _fresh[account.WebProfile] = DateTime.Now;
        if (account.SignedOut == ok) { account.SignedOut = !ok; Settings.Current.Save(); StreamingAccount.RaiseChanged(); }
        return ok;
    }

    /// <summary>Signing out: the account's kept sign-in and cookies are deleted.</summary>
    public static void Forget(StreamingAccount account)
    {
        if (account.WebProfile != "" && account.WebProfile.StartsWith(AccountsRoot, StringComparison.OrdinalIgnoreCase))
            TryDelete(account.WebProfile);
    }

    /// <summary>Sign out and forget the account: its kept sign-in, cookies and picture are deleted (its lists stay in the Center).</summary>
    public static void SignOut(StreamingAccount account)
    {
        Forget(account);
        Settings.Current.StreamingAccounts.Remove(account);
        if (Settings.Current.StreamingAccount == account.Name) Settings.Current.StreamingAccount = "";
        Settings.Current.Save();
        StreamingAccount.RaiseChanged();
    }

    static void TryDelete(string folder)
    {
        // The browser process may still hold its files for a moment.
        Task.Run(async () =>
        {
            for (int i = 0; i < 10; i++)
            {
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); return; }
                catch { await Task.Delay(500); }
            }
        });
    }
}
