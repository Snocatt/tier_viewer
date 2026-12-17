using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace TierViewer;

/// <summary>
/// A YouTube account the app borrows the sign-in of: a Firefox profile (yt-dlp reads its cookies) or a
/// cookies.txt file. No password ever reaches the app. Chrome, Edge and Brave lock their cookies to
/// themselves, so they can only be used through an exported cookies.txt.
/// </summary>
public sealed class StreamingAccount
{
    public string Name { get; set; } = "";
    /// <summary>Firefox profile folder (when signed in through Firefox).</summary>
    public string FirefoxProfile { get; set; } = "";
    /// <summary>A Netscape-format cookies.txt (exported from any browser, or written from the in-app sign-in).</summary>
    public string CookiesFile { get; set; } = "";
    /// <summary>The in-app sign-in's browser profile folder (see <see cref="YouTubeSignIn"/>).</summary>
    public string WebProfile { get; set; } = "";
    /// <summary>The Google account's e-mail, when known (in-app sign-in).</summary>
    public string Email { get; set; } = "";
    /// <summary>The channel handle ("@name") and the profile picture saved in the sign-in folder, when known.</summary>
    public string Handle { get; set; } = "";
    public string Avatar { get; set; } = "";
    /// <summary>The kept sign-in ran out (the last refresh found no sign-in); cleared by signing in again.</summary>
    public bool SignedOut { get; set; }

    /// <summary>The name shown on screen. Privacy mode shows only "YouTube account 1" (no name, e-mail or picture); personal mode shows the real one.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Shown => Modes.Private ? L.F("streamingaccounts.YouTube account {}", "YouTube account {0}", Settings.Current.StreamingAccounts.IndexOf(this) + 1) : Name;

    /// <summary>A line about the account for menus and tooltips (empty in privacy mode).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Details => Modes.Private ? "" : string.Join("  ·  ", new[] { Handle, Email }.Where(s => s != ""));

    /// <summary>Raised when an account signs in, out, or its sign-in runs out, so open windows redraw it.</summary>
    public static event Action? Changed;
    public static void RaiseChanged() => Changed?.Invoke();

    /// <summary>yt-dlp's arguments for this account.</summary>
    public IEnumerable<string> Args() =>
        FirefoxProfile != "" ? new[] { "--cookies-from-browser", "firefox:" + FirefoxProfile }
        : CookiesFile != "" ? new[] { "--cookies", CookiesFile }
        : Array.Empty<string>();

    public string Kind => WebProfile != "" ? (SignedOut ? L.T("streamingaccounts.signed out", "signed out") : Details != "" ? Details : L.T("streamingaccounts.signed in", "signed in")) : FirefoxProfile != "" ? L.T("streamingaccounts.Firefox profile", "Firefox profile") : "cookies.txt";

    public static StreamingAccount? Find(string name) =>
        Settings.Current.StreamingAccounts.FirstOrDefault(a => a.Name == name);

    /// <summary>What can be loaded from an account: a label and the address yt-dlp reads.</summary>
    public static readonly (string Label, string Url)[] Feeds =
    {
        (L.T("streamingaccounts.Liked videos", "Liked videos"), "https://www.youtube.com/playlist?list=LL"),
        (L.T("streamingaccounts.Watch later", "Watch later"), "https://www.youtube.com/playlist?list=WL"),
    };
    public const string PlaylistsFeed = "https://www.youtube.com/feed/playlists";
}

/// <summary>Firefox's profiles, read from profiles.ini.</summary>
public static class FirefoxProfiles
{
    static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Mozilla", "Firefox");

    public static List<(string Name, string Folder)> List()
    {
        var list = new List<(string, string)>();
        var ini = Path.Combine(Root, "profiles.ini");
        if (!File.Exists(ini)) return list;
        string? name = null, path = null;
        bool relative = true;
        void Flush()
        {
            if (name != null && path != null)
            {
                var full = relative ? Path.GetFullPath(Path.Combine(Root, path.Replace('/', '\\'))) : path;
                if (Directory.Exists(full)) list.Add((name, full));
            }
            name = path = null;
            relative = true;
        }
        foreach (var raw in File.ReadAllLines(ini))
        {
            var line = raw.Trim();
            if (line.StartsWith('[')) { Flush(); continue; }
            var eq = line.IndexOf('=');
            if (eq < 0) continue;
            var (k, v) = (line[..eq], line[(eq + 1)..]);
            if (k == "Name") name = v;
            else if (k == "Path") path = v;
            else if (k == "IsRelative") relative = v != "0";
        }
        Flush();
        return list;
    }
}

/// <summary>Streaming → Accounts: add / remove accounts and load their liked videos, Watch later and playlists.</summary>
public sealed class AccountsWindow : Window
{
    readonly ListBox _list = new() { MinHeight = 120, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    readonly StackPanel _load = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };

    /// <summary>Set when the window closes with a load request: the account and the address to read ("" = its playlists).</summary>
    public (StreamingAccount Account, string Url, string Label)? Request { get; private set; }

    public AccountsWindow()
    {
        Title = L.T("streamingaccounts.Streaming accounts", "Streaming accounts");
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Ui.Dress(this);
        var muted = (Brush)Application.Current.FindResource("MutedBrush");
        _list.Background = Brushes.Transparent;
        _list.Foreground = Foreground;
        _hint.Foreground = muted;
        SourceInitialized += (_, _) => Theme.UseDarkTitleBar(this);

        var intro = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = L.T("streamingaccounts.Sign in to YouTube here to see your liked videos", "Sign in to YouTube here to see your liked videos, Watch later and playlists in the Streaming Center. Your password goes to Google only. Public playlists and channels work without an account."),
        };
        var signIn = Ui.Btn(L.T("streamingaccounts.Sign in to YouTube…", "Sign in to YouTube…"), () => { if (YouTubeSignIn.AddAccount(this) is { } a) { Fill(); Select(a); } });
        signIn.FontWeight = FontWeights.SemiBold;
        var again = Ui.Btn(L.T("streamingaccounts.Sign in again", "Sign in again"), () =>
        {
            if (_list.SelectedItem is ListBoxItem { Tag: StreamingAccount a } && a.WebProfile != "") YouTubeSignIn.SignInAgain(this, a);
        });
        var remove = Ui.Btn(L.T("streamingaccounts.Sign out / remove", "Sign out / remove"), () =>
        {
            if (_list.SelectedItem is ListBoxItem { Tag: StreamingAccount a })
            {
                YouTubeSignIn.SignOut(a);
                Fill();
            }
        });
        var rename = Ui.Btn(L.T("streamingaccounts.Rename…", "Rename…"), () =>
        {
            if (_list.SelectedItem is ListBoxItem { Tag: StreamingAccount a } && Application.Current.MainWindow is MainWindow m && m.RenameAccount(this, a)) { Fill(); Select(a); }
        });
        _list.SelectionChanged += (_, _) => again.IsEnabled = _list.SelectedItem is ListBoxItem { Tag: StreamingAccount { WebProfile.Length: > 0 } };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { signIn, rename, again, remove } };
        var addFirefox = Ui.Btn(L.T("streamingaccounts.Firefox profile…", "Firefox profile…"), AddFirefox);
        var addFile = Ui.Btn("cookies.txt…", AddCookiesFile);
        var other = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0),
            Children = { new TextBlock { Text = L.T("streamingaccounts.If Google refuses the sign-in window, use instea", "If Google refuses the sign-in window, use instead:"), Foreground = muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, addFirefox, addFile },
        };

        foreach (var (label, url) in StreamingAccount.Feeds) _load.Children.Add(Ui.Btn(L.T("streamingaccounts.Load", "Load ") + label.ToLowerInvariant(), () => Load(url, label)));
        _load.Children.Add(Ui.Btn(L.T("streamingaccounts.Load my playlists", "Load my playlists"), () => Load("", L.T("streamingaccounts.My playlists", "My playlists"))));
        _list.SelectionChanged += (_, _) => _load.IsEnabled = _list.SelectedItem != null;

        var close = new Button { Content = L.T("streamingaccounts.Close", "Close"), IsCancel = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        Content = new StackPanel { Margin = new Thickness(14), Children = { intro, top, _list, other, _hint, close } };
        Fill();
        bool firefox = FirefoxProfiles.List().Count > 0;
        addFirefox.IsEnabled = firefox;
        _hint.Text = (firefox ? "" : L.T("streamingaccounts.Firefox was not found on this PC. For cookies.tx", "Firefox was not found on this PC. For cookies.txt: sign in to YouTube in any browser, export its cookies with a \"cookies.txt\" extension (Netscape format) and pick the file. ")) +
                     L.T("streamingaccounts.If loading stops working, the sign-in ran out: u", "If loading stops working, the sign-in ran out: use \"Sign in again\".");
    }

    void Fill()
    {
        _list.Items.Clear();
        foreach (var a in Settings.Current.StreamingAccounts)
            _list.Items.Add(new ListBoxItem { Content = $"{a.Shown}   ·   {a.Kind}", Tag = a, Foreground = Foreground });
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        _load.IsEnabled = _list.SelectedItem != null;
    }

    void Select(StreamingAccount a) =>
        _list.SelectedItem = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag == a);

    string? AskName(string suggestion) => Dialogs.AskText(this, L.T("streamingaccounts.Account name", "Account name"), L.T("streamingaccounts.A short name for this account (shown in the Sour", "A short name for this account (shown in the Sources list):"), suggestion);

    void AddFirefox()
    {
        var profiles = FirefoxProfiles.List();
        var menu = new ContextMenu();
        foreach (var (name, folder) in profiles)
        {
            var mi = new MenuItem { Header = name.Replace("_", "__"), ToolTip = folder };
            mi.Click += (_, _) =>
            {
                if (AskName(name) is not { Length: > 0 } n) return;
                Add(new StreamingAccount { Name = n, FirefoxProfile = folder });
            };
            menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }

    void AddCookiesFile()
    {
        var dlg = new OpenFileDialog { Title = L.T("streamingaccounts.Choose a cookies.txt", "Choose a cookies.txt"), Filter = "Cookies (*.txt)|*.txt|All files|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        if (AskName(Path.GetFileNameWithoutExtension(dlg.FileName)) is not { Length: > 0 } n) return;
        Add(new StreamingAccount { Name = n, CookiesFile = dlg.FileName });
    }

    void Add(StreamingAccount a)
    {
        Settings.Current.StreamingAccounts.RemoveAll(x => x.Name == a.Name);
        Settings.Current.StreamingAccounts.Add(a);
        Settings.Current.Save();
        Fill();
        _list.SelectedIndex = _list.Items.Count - 1;
    }

    void Load(string url, string label)
    {
        if (_list.SelectedItem is not ListBoxItem { Tag: StreamingAccount a }) return;
        Request = (a, url, label);
        DialogResult = true;
    }
}
