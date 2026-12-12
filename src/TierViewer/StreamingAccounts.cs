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
    /// <summary>A Netscape-format cookies.txt (exported from any browser).</summary>
    public string CookiesFile { get; set; } = "";

    /// <summary>yt-dlp's arguments for this account.</summary>
    public IEnumerable<string> Args() =>
        FirefoxProfile != "" ? new[] { "--cookies-from-browser", "firefox:" + FirefoxProfile }
        : CookiesFile != "" ? new[] { "--cookies", CookiesFile }
        : Array.Empty<string>();

    public string Kind => FirefoxProfile != "" ? "Firefox profile" : "cookies.txt";

    public static StreamingAccount? Find(string name) =>
        Settings.Current.StreamingAccounts.FirstOrDefault(a => a.Name == name);

    /// <summary>What can be loaded from an account: a label and the address yt-dlp reads.</summary>
    public static readonly (string Label, string Url)[] Feeds =
    {
        ("Liked videos", "https://www.youtube.com/playlist?list=LL"),
        ("Watch later", "https://www.youtube.com/playlist?list=WL"),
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
        Title = "Streaming accounts";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("PanelBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        var muted = (Brush)Application.Current.FindResource("MutedBrush");
        _list.Background = Brushes.Transparent;
        _list.Foreground = Foreground;
        _hint.Foreground = muted;
        SourceInitialized += (_, _) => Theme.UseDarkTitleBar(this);

        var intro = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "Tier Player never sees your password: it borrows the sign-in of a Firefox profile, or of a cookies.txt " +
                   "file exported from any browser. Public playlists and channels work without an account.",
        };
        var addFirefox = Btn("Add Firefox profile…", AddFirefox);
        var addFile = Btn("Add cookies.txt…", AddCookiesFile);
        var remove = Btn("Remove", () =>
        {
            if (_list.SelectedItem is ListBoxItem { Tag: StreamingAccount a })
            {
                Settings.Current.StreamingAccounts.Remove(a);
                Settings.Current.Save();
                Fill();
            }
        });
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { addFirefox, addFile, remove } };

        foreach (var (label, url) in StreamingAccount.Feeds) _load.Children.Add(Btn("Load " + label.ToLowerInvariant(), () => Load(url, label)));
        _load.Children.Add(Btn("Load my playlists", () => Load("", "My playlists")));
        _list.SelectionChanged += (_, _) => _load.IsEnabled = _list.SelectedItem != null;

        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        Content = new StackPanel { Margin = new Thickness(14), Children = { intro, top, _list, _load, _hint, close } };
        Fill();
        bool firefox = FirefoxProfiles.List().Count > 0;
        addFirefox.IsEnabled = firefox;
        _hint.Text = (firefox ? "" : "Firefox was not found on this PC. Sign in to YouTube in any browser, export its cookies with a " +
                     "\"cookies.txt\" extension (Netscape format), then use \"Add cookies.txt\". ") +
                     "Sign-ins expire after a while; sign in again in the browser (and export again) when loading stops working.";
    }

    static Button Btn(string text, Action click)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 3, 8, 3) };
        b.Click += (_, _) => click();
        return b;
    }

    void Fill()
    {
        _list.Items.Clear();
        foreach (var a in Settings.Current.StreamingAccounts)
            _list.Items.Add(new ListBoxItem { Content = $"{a.Name}   ·   {a.Kind}", Tag = a, Foreground = Foreground });
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        _load.IsEnabled = _list.SelectedItem != null;
    }

    string? AskName(string suggestion) => Dialogs.AskText(this, "Account name", "A short name for this account (shown in the Sources list):", suggestion);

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
        var dlg = new OpenFileDialog { Title = "Choose a cookies.txt", Filter = "Cookies (*.txt)|*.txt|All files|*.*" };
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
