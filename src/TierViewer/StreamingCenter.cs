using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// Streaming Center: the online videos as the sites list them. Pick an account (or none), then a section
/// (Liked videos, Watch later, a playlist, or videos added by address) to see, sync, play, send to the
/// arena or remove its videos. Everything lives in the Streaming library, so tiers and tags are shared.
/// </summary>
public sealed class StreamingCenter : Window
{
    readonly MainWindow _main;
    readonly Library _lib;
    // The account button: picture and name (personal mode), or "YouTube account 1" (privacy mode); a click opens the account menu.
    readonly Button _account = new() { MinWidth = 200, Margin = new Thickness(6, 0, 8, 0), Padding = new Thickness(6, 3, 8, 3), HorizontalContentAlignment = HorizontalAlignment.Left };
    string _accountName = "";
    readonly ListBox _sections = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly ListView _videos = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, SelectionMode = SelectionMode.Extended };
    readonly TextBlock _title = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 6, 14, 10) };
    readonly Button _sync, _addToList, _play, _arena, _remove, _findLists, _download;
    static readonly string SignIn = L.T("streamingcenter.Sign in to YouTube…", "Sign in to YouTube…");
    static readonly string NoAccount = L.T("streamingcenter.No account (public videos)", "No account (public videos)");

    /// <summary>One entry on the left: a list, the loose videos, or a heading.</summary>
    sealed record Section(string Label, StreamList? List, bool Loose = false, bool Heading = false, string Kind = "");

    public StreamingCenter(MainWindow main, Library streaming)
    {
        _main = main;
        _lib = streaming;
        Title = L.T("streamingcenter.Streaming Center", "Streaming Center");
        Width = 1100;
        Height = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "StreamingCenter");
        Ui.Dress(this);
        var muted = (Brush)Application.Current.FindResource("MutedBrush");
        var border = (Brush)Application.Current.FindResource("BorderBrush");
        _status.Foreground = muted;
        _sections.Foreground = Foreground;
        _videos.Foreground = Foreground;
        SourceInitialized += (_, _) => Theme.UseDarkTitleBar(this);

        // ---- top: account picker and address box ----
        var addr = Ui.Btn(L.T("streamingcenter.Open address… (Ctrl+L)", "Open address…  (Ctrl+L)"), () => _main.RunCommand("openurl"));
        _findLists = Ui.Btn(L.T("streamingcenter.Find my playlists", "Find my playlists"), FindLists);
        var top = new DockPanel { Margin = new Thickness(14, 12, 14, 8) };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(new TextBlock { Text = L.T("streamingcenter.Account", "Account"), VerticalAlignment = VerticalAlignment.Center, Foreground = muted });
        left.Children.Add(_account);
        left.Children.Add(_findLists);
        DockPanel.SetDock(addr, Dock.Right);
        top.Children.Add(addr);
        top.Children.Add(left);

        // ---- right: the section's videos ----
        _sync = Ui.Btn(L.T("streamingcenter.Sync", "Sync"), () => SyncSelected());
        _sync.ToolTip = L.T("streamingcenter.Read this list from the site again (F5): new vid", "Read this list from the site again (F5): new videos come in, and videos removed here come back");
        _addToList = Ui.Btn(L.T("streamingcenter.Add to list", "Add to list"), AddToList);
        _addToList.ToolTip = L.T("streamingcenter.Put the selected videos (none selected: the whol", "Put the selected videos (none selected: the whole section) in the player's list");
        _play = Ui.Btn(L.T("streamingcenter.Play", "Play"), () => Play(null));
        _arena = Ui.Btn(L.T("streamingcenter.Arena", "Arena"), Arena);
        _arena.ToolTip = L.T("streamingcenter.A tournament with this list's videos (up to 64,", "A tournament with this list's videos (up to 64, drawn at random)");
        _remove = Ui.Btn(L.T("streamingcenter.Remove", "Remove"), RemoveSelected);
        _remove.ToolTip = L.T("streamingcenter.Take the selected videos out of the Streaming Ce", "Take the selected videos out of the Streaming Center (Del). Sync brings them back.");
        _download = Ui.Btn(L.T("streamingcenter.Download", "Download"), Download);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { _sync, _addToList, _play, _arena, _download, _remove } };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        head.Children.Add(_title);

        var grid = new GridView();
        grid.Columns.Add(CoverCol());
        grid.Columns.Add(Col(L.T("streamingcenter.Tier", "Tier"), nameof(MediaItem.TierLabel), 50));
        grid.Columns.Add(Col(L.T("streamingcenter.In list", "In list"), nameof(MediaItem.ListedMark), 55));
        grid.Columns.Add(Col(L.T("streamingcenter.Title", "Title"), nameof(MediaItem.Name), 420));
        grid.Columns.Add(Col(L.T("streamingcenter.Channel", "Channel"), nameof(MediaItem.Channel), 150));
        grid.Columns.Add(Col(L.T("streamingcenter.Time", "Time"), nameof(MediaItem.DurationText), 70));
        grid.Columns.Add(Col(L.T("streamingcenter.Tags", "Tags"), nameof(MediaItem.TagsText), 180));
        _videos.View = grid;
        _videos.ItemContainerStyle = RowStyle();
        _videos.ContextMenu = new ContextMenu();
        _videos.ContextMenuOpening += (_, e) => { if (!FillVideoMenu(_videos.ContextMenu)) e.Handled = true; };
        _sections.ContextMenu = new ContextMenu();
        _sections.ContextMenuOpening += (_, e) => { if (!FillSectionMenu(_sections.ContextMenu)) e.Handled = true; };
        _sections.PreviewMouseRightButtonDown += (_, e) =>
        {
            // Right-click picks the list under the mouse first.
            for (var d = e.OriginalSource as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d))
                if (d is ListBoxItem { IsEnabled: true } li) { li.IsSelected = true; break; }
        };
        _sections.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete) { e.Handled = true; RemoveList(); }
        };
        _videos.MouseDoubleClick += (_, e) =>
        {
            if ((e.OriginalSource as FrameworkElement)?.DataContext is MediaItem m) Play(m);
        };
        _videos.SelectionChanged += (_, _) => UpdateDownload();
        _videos.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete) { e.Handled = true; RemoveSelected(); }
            else if (e.Key == Key.Enter && _videos.SelectedItem is MediaItem m) { e.Handled = true; Play(m); }
        };
        var right = new DockPanel { Margin = new Thickness(12, 0, 14, 0) };
        DockPanel.SetDock(head, Dock.Top);
        right.Children.Add(head);
        right.Children.Add(_videos);

        var sectionsBorder = new Border
        {
            Child = _sections, BorderBrush = border, BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(0, 0, 8, 0), Margin = new Thickness(14, 0, 0, 0),
        };
        var middle = new Grid();
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        middle.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(right, 1);
        middle.Children.Add(sectionsBorder);
        middle.Children.Add(right);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(_status);
        root.Children.Add(middle);
        Content = root;

        _account.Click += (_, _) => ShowAccountMenu();
        _sections.SelectionChanged += (_, _) => ShowSection();
        _lib.Changed += LibraryChanged;
        Action accountsChanged = () => Dispatcher.BeginInvoke(() =>
            UseAccount(StreamingAccount.Find(_accountName) != null ? _accountName : Settings.Current.StreamingAccount));
        StreamingAccount.Changed += accountsChanged;
        Closed += (_, _) => StreamingAccount.Changed -= accountsChanged;
        Closed += (_, _) => _lib.Changed -= LibraryChanged;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _main.RunCommand("openurl"); }
            else if (e.Key == Key.Escape) Close();
            else if (Keyboard.FocusedElement is TextBox) { }
            else if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _videos.Focus(); _videos.SelectAll(); }
            else if (e.Key == Key.F5) { e.Handled = true; SyncSelected(); }
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && Picked() is { Count: > 0 } c)
            { e.Handled = true; try { Clipboard.SetText(string.Join(Environment.NewLine, c.Select(i => i.FullPath))); _status.Text = L.F("streamingcenter.Copied {} address(es).", "Copied {0} address(es).", c.Count); } catch { } }
            else if (Keyboard.Modifiers == ModifierKeys.None && RatingKey(e.Key) is (true, var stars) && Picked() is { Count: > 0 } r)
            {
                // 1-5 rate, 0 / ` clear: like the player.
                e.Handled = true;
                _lib.Batch(L.T("streamingcenter.Rate", "Rate"), () => { foreach (var i in r) _lib.Rate(i, stars); });
            }
            else if (Keyboard.FocusedElement is not TextBox && (e.Key == Key.U && Keyboard.Modifiers == ModifierKeys.None
                     || e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control))
            { e.Handled = true; _lib.Undo(); _status.Text = _lib.LastMessage ?? ""; }
        };
        UseAccount(Settings.Current.StreamingAccount);
        _account.ContextMenuOpening += (_, e) => { e.Handled = true; ShowAccountMenu(); };
        _account.ContextMenu = new ContextMenu();
    }

    static GridViewColumn Col(string header, string path, double width) =>
        new() { Header = header, Width = width, DisplayMemberBinding = new Binding(path) };

    /// <summary>The video's thumbnail, downloaded in the background and decoded small.</summary>
    static GridViewColumn CoverCol()
    {
        var img = new FrameworkElementFactory(typeof(Image));
        img.SetValue(Image.WidthProperty, 96.0);
        img.SetValue(Image.HeightProperty, 54.0);
        img.SetValue(Image.StretchProperty, Stretch.UniformToFill);
        img.SetBinding(Image.SourceProperty, new Binding(nameof(MediaItem.CoverUrl)) { Converter = new CoverConverter() });
        return new() { Header = "", Width = 106, CellTemplate = new DataTemplate { VisualTree = img } };
    }

    sealed class CoverConverter : IValueConverter
    {
        public object? Convert(object value, Type t, object p, System.Globalization.CultureInfo c)
        {
            if (value is not string url || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
            try
            {
                var b = new System.Windows.Media.Imaging.BitmapImage();
                b.BeginInit();
                b.UriSource = uri;
                b.DecodePixelWidth = 192;
                b.EndInit(); // a web address downloads asynchronously; the cell fills in when it arrives
                return b;
            }
            catch { return null; }
        }
        public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
    }

    string Account => _accountName;

    /// <summary>Show this account (or none) on the account button and its lists on the left.</summary>
    void UseAccount(string name)
    {
        var acc = StreamingAccount.Find(name);
        _accountName = acc?.Name ?? "";
        if (Settings.Current.StreamingAccount != _accountName)
        {
            Settings.Current.StreamingAccount = _accountName;
            Settings.Current.Save();
        }
        DrawAccountButton(acc);
        _findLists.Visibility = acc != null && !acc.SignedOut ? Visibility.Visible : Visibility.Collapsed;
        FillSections(null);
    }

    void DrawAccountButton(StreamingAccount? acc)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Avatar(acc, 22));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        text.Children.Add(new TextBlock { Text = acc == null ? L.T("streamingcenter.Not signed in", "Not signed in") : acc.Shown, FontWeight = FontWeights.SemiBold });
        if (acc is { SignedOut: true })
            text.Children.Add(new TextBlock { Text = L.T("streamingcenter.Signed out · click to sign in again", "Signed out · click to sign in again"), FontSize = 11, Foreground = Ui.Res("AccentBrush") });
        else if (acc == null)
            text.Children.Add(new TextBlock { Text = L.T("streamingcenter.Public videos · click to sign in", "Public videos · click to sign in"), FontSize = 11, Foreground = Ui.MutedBrush });
        row.Children.Add(text);
        row.Children.Add(new TextBlock { Text = "  ", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.MutedBrush });
        _account.Content = row;
        _account.ToolTip = acc == null ? L.T("streamingcenter.Sign in to YouTube to see your liked videos, Wat", "Sign in to YouTube to see your liked videos, Watch later and playlists")
            : acc.Details != "" ? acc.Details : null;
    }

    /// <summary>The account's picture in a circle (personal mode only), else its first letter, else a person icon.</summary>
    static FrameworkElement Avatar(StreamingAccount? acc, double size)
    {
        if (acc != null && !Modes.Private && acc.Avatar != "" && System.IO.File.Exists(acc.Avatar))
        {
            try
            {
                var b = new System.Windows.Media.Imaging.BitmapImage();
                b.BeginInit();
                b.UriSource = new Uri(acc.Avatar);
                b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; // don't keep the file open (sign-out deletes it)
                b.DecodePixelWidth = (int)(size * 2);
                b.EndInit();
                return new System.Windows.Shapes.Ellipse { Width = size, Height = size, Fill = new ImageBrush(b) { Stretch = Stretch.UniformToFill } };
            }
            catch { }
        }
        var g = new Grid { Width = size, Height = size };
        g.Children.Add(new System.Windows.Shapes.Ellipse { Fill = Ui.Res(acc == null ? "BorderBrush" : "AccentBrush") });
        g.Children.Add(new TextBlock
        {
            Text = acc == null || Modes.Private ? "" : (acc.Name + "?")[..1].ToUpperInvariant(),
            FontFamily = acc == null || Modes.Private ? new FontFamily("Segoe MDL2 Assets") : SystemFonts.MessageFontFamily,
            FontSize = size * 0.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White,
        });
        return g;
    }

    /// <summary>The account menu: switch account, sign in, sign in again, rename, sign out, and the older ways (Firefox, cookies.txt).</summary>
    void ShowAccountMenu()
    {
        var menu = new ContextMenu { PlacementTarget = _account, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var current = StreamingAccount.Find(_accountName);
        foreach (var a in Settings.Current.StreamingAccounts)
        {
            var acc = a;
            var mi = Menus.Item(acc.Shown + (acc.SignedOut ? L.T("streamingcenter.(signed out)", "  (signed out)") : ""), () => UseAccount(acc.Name), isChecked: acc == current, tip: acc.Details != "" ? acc.Details : null);
            menu.Items.Add(mi);
        }
        menu.Items.Add(Menus.Item(NoAccount, () => UseAccount(""), isChecked: current == null));
        menu.Items.Add(new Separator());
        var signIn = Menus.Item(Settings.Current.StreamingAccounts.Count == 0 ? SignIn : L.T("streamingcenter.Sign in to another account…", "Sign in to another account…"), SignInNew);
        signIn.FontWeight = FontWeights.SemiBold;
        menu.Items.Add(signIn);
        if (current != null)
        {
            if (current.WebProfile != "") menu.Items.Add(Menus.Item(L.T("streamingcenter.Sign in again", "Sign in again"), () => { if (YouTubeSignIn.SignInAgain(this, current)) UseAccount(current.Name); }));
            menu.Items.Add(Menus.Item(L.T("streamingcenter.Rename this account…", "Rename this account…"), () => { if (_main.RenameAccount(this, current)) UseAccount(current.Name); }));
            menu.Items.Add(Menus.Item(L.F("streamingcenter.Sign out of {}…", "Sign out of {0}…", current.Shown), () => SignOut(current)));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Menus.Item(L.T("streamingcenter.Other ways to sign in (Firefox, cookies.txt)…", "Other ways to sign in (Firefox, cookies.txt)…"), () =>
        {
            new AccountsWindow { Owner = this }.ShowDialog();
            UseAccount(StreamingAccount.Find(_accountName) != null ? _accountName : Settings.Current.StreamingAccounts.LastOrDefault()?.Name ?? "");
        }, tip: L.T("streamingcenter.For when Google refuses the sign-in window", "For when Google refuses the sign-in window")));
        menu.IsOpen = true;
    }

    void SignInNew()
    {
        var added = YouTubeSignIn.AddAccount(this);
        if (added == null) return;
        UseAccount(added.Name);
        FindLists(); // its playlists right away; Liked / Watch later sync when opened
    }

    void SignOut(StreamingAccount acc)
    {
        if (MessageBox.Show(this, L.F("streamingcenter.Sign out of {}? Tier Player forgets this sign-in", "Sign out of {0}?\n\nTier Player forgets this sign-in on this PC. Its lists and videos stay in the Streaming Center; signing in again brings the account back.", acc.Shown),
                L.T("streamingcenter.Sign out", "Sign out"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        var shown = acc.Shown;
        YouTubeSignIn.SignOut(acc);
        UseAccount("");
        _status.Text = L.F("streamingcenter.Signed out of {}.", "Signed out of {0}.", shown);
    }

    StreamList ListFor(string kind, string label, string url)
    {
        var id = Account + "|" + url;
        return _lib.Db.Lists.GetValueOrDefault(id) ?? new StreamList { Kind = kind, Title = $"{label} · {Account}", Url = url, Account = Account };
    }

    void FillSections(string? selectId)
    {
        var keep = selectId ?? Current?.List?.Id;
        _sections.Items.Clear();
        var lists = _lib.Db.Lists.Values.Where(l => l.Account == Account).ToList();
        if (Account != "")
        {
            Add(new Section(L.T("streamingcenter.Liked videos", "Liked videos"), ListFor("liked", L.T("streamingcenter.Liked videos", "Liked videos"), StreamingAccount.Feeds[0].Url), Kind: "liked"));
            Add(new Section(L.T("streamingcenter.Watch later", "Watch later"), ListFor("later", L.T("streamingcenter.Watch later", "Watch later"), StreamingAccount.Feeds[1].Url), Kind: "later"));
            Add(new Section(L.T("streamingcenter.Playlists", "Playlists"), null, Heading: true));
            var own = lists.Where(l => l.Kind == "playlist").OrderBy(l => l.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (var l in own) Add(new Section(l.Title.Replace(" · " + Account, ""), l));
            if (own.Count == 0) Add(new Section(L.T("streamingcenter.(none yet: Find my playlists)", "(none yet: Find my playlists)"), null, Heading: true));
        }
        else
        {
            Add(new Section(L.T("streamingcenter.Added by address", "Added by address"), null, Loose: true));
            Add(new Section(L.T("streamingcenter.Playlists and channels", "Playlists and channels"), null, Heading: true));
            foreach (var l in lists.OrderBy(l => l.Title, StringComparer.CurrentCultureIgnoreCase)) Add(new Section(l.Title, l));
        }
        var match = _sections.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is Section { List: { } l } && l.Id == keep)
                    ?? _sections.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.IsEnabled);
        _sections.SelectedItem = match;
    }

    void Add(Section s)
    {
        int n = s.Loose ? _lib.LooseOnline().Count() : s.List?.Keys.Count(k => _lib.Items.Any(i => i.Key == k)) ?? 0;
        var label = s.Heading ? s.Label : s.List is { Synced: null } && !s.Loose ? s.Label + L.T("streamingcenter.· not synced", "   ·  not synced") : $"{s.Label}   ({n})";
        _sections.Items.Add(new ListBoxItem
        {
            Content = label, Tag = s, IsEnabled = !s.Heading, Foreground = s.Heading ? (Brush)Application.Current.FindResource("MutedBrush") : Foreground,
            FontWeight = s.Heading ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(s.Heading ? 0 : 8, s.Heading ? 8 : 0, 0, 0),
        });
    }

    Section? Current => (_sections.SelectedItem as ListBoxItem)?.Tag as Section;

    List<MediaItem> ItemsOf(Section s)
    {
        if (s.Loose) return _lib.LooseOnline().ToList();
        if (s.List == null) return new();
        var byKey = _lib.Items.Where(i => i.IsOnline).ToDictionary(i => i.Key);
        return s.List.Keys.Select(k => byKey.GetValueOrDefault(k)).OfType<MediaItem>().ToList();
    }

    void ShowSection()
    {
        var s = Current;
        _videos.ItemsSource = s == null ? null : ItemsOf(s);
        _title.Text = s?.Label ?? "";
        _sync.IsEnabled = s?.List != null;
        _addToList.IsEnabled = s != null;
        _remove.IsEnabled = _play.IsEnabled = _arena.IsEnabled = s != null;
        if (s?.List is { Synced: null } l && !_syncing && _tried.Add(l.Id)) SyncSelected(); // first look at a list reads it
        else _status.Text = s?.List?.Synced is { } when ? L.F("streamingcenter.Synced {}. Enter plays, 1-5 rates, Ctrl+A select", "Synced {0:g}. Enter plays, 1-5 rates, Ctrl+A selects all, Del removes, F5 syncs.", when) : L.T("streamingcenter.Enter plays, 1-5 rates, Ctrl+A selects all, Del", "Enter plays, 1-5 rates, Ctrl+A selects all, Del removes, F5 syncs.");
    }

    bool _syncing;
    readonly HashSet<string> _tried = new();

    /// <summary>Read the list from the site: new videos come in and videos removed from the Center come back.</summary>
    async void SyncSelected()
    {
        if (Current?.List is not { } list || _syncing) return;
        _syncing = true;
        _sync.IsEnabled = false;
        _status.Text = L.F("streamingcenter.Reading {} from the site…", "Reading {0} from the site…", list.Title);
        try { _status.Text = await _main.SyncList(list, restore: true); }
        finally { _syncing = false; _sync.IsEnabled = true; }
        FillSections(list.Id);
    }

    async void FindLists()
    {
        if (Settings.Current.StreamingAccounts.FirstOrDefault(a => a.Name == Account) is not { } acc) return;
        _findLists.IsEnabled = false;
        _status.Text = L.F("streamingcenter.Looking for {}'s playlists…", "Looking for {0}'s playlists…", acc.Name);
        _status.Text = await _main.FindPlaylists(acc);
        _findLists.IsEnabled = true;
        FillSections(null);
    }

    void Play(MediaItem? start)
    {
        if (Current is not { } s) return;
        var items = ItemsOf(s);
        if (items.Count == 0) return;
        _main.PlayStreaming(items, start ?? (_videos.SelectedItem as MediaItem) ?? items[0], s.Label);
    }

    void Arena()
    {
        if (Current is not { } s) return;
        _main.ArenaStreaming(ItemsOf(s), s.Label);
    }

    /// <summary>On for a free-licensed pick, or for anything when Preferences allow every site; else hidden.</summary>
    void UpdateDownload()
    {
        var picked = _videos.SelectedItems.OfType<MediaItem>().ToList();
        bool any = Settings.Current.DownloadAnySite;
        bool free = picked.Any(i => i.Online is { } r && Downloads.IsFree(r.License));
        bool unknown = picked.Any(i => i.Online is { License: "" });
        _download.Visibility = Visibility.Visible;
        _download.IsEnabled = picked.Count > 0 && !_downloading;
        _download.ToolTip = any ? L.T("streamingcenter.Save the selected videos as files (allowed for e", "Save the selected videos as files (allowed for every site in Preferences)")
            : L.T("streamingcenter.Save the selected videos as files. Free-licensed", "Save the selected videos as files. Free-licensed videos (Creative Commons, public domain) save right away; for others you are asked first.");
    }

    bool _downloading;

    async void Download()
    {
        var picked = _videos.SelectedItems.OfType<MediaItem>().ToList();
        if (picked.Count == 0 || _downloading) return;
        _downloading = true;
        UpdateDownload();
        try { _status.Text = await _main.DownloadStreaming(picked, t => _status.Text = t); }
        finally { _downloading = false; UpdateDownload(); }
    }

    void RemoveSelected()
    {
        var picked = _videos.SelectedItems.OfType<MediaItem>().ToList();
        if (picked.Count == 0) { _status.Text = L.T("streamingcenter.Select the videos to remove first.", "Select the videos to remove first."); return; }
        _main.RemoveStreaming(picked);
        _status.Text = picked.Count == 1 ? L.F("streamingcenter.Removed '{}'.", "Removed \"{0}\".", picked[0].Name) : L.F("streamingcenter.Removed {} videos.", "Removed {0} videos.", picked.Count);
    }

    /// <summary>Dark rows like the playlist's (the default selection is a light bar with unreadable text).</summary>
    static Style RowStyle() => (Style)System.Windows.Markup.XamlReader.Parse(@"
<Style TargetType='ListViewItem' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
  <Setter Property='Foreground' Value='{DynamicResource TextBrush}' />
  <Setter Property='FocusVisualStyle' Value='{x:Null}' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' />
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ListViewItem'>
        <Border x:Name='Row' Background='Transparent' CornerRadius='4' Padding='0,4' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
          <GridViewRowPresenter VerticalAlignment='Center' />
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Row' Property='Background' Value='#1A212C' /></Trigger>
          <Trigger Property='IsSelected' Value='True'><Setter TargetName='Row' Property='Background' Value='{DynamicResource SelectedRowBrush}' /></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");

    List<MediaItem> Picked() => _videos.SelectedItems.OfType<MediaItem>().ToList();

    /// <summary>What a number key does: (true, stars) rates, (true, null) clears, (false, _) is not a rating key.</summary>
    static (bool Rate, int? Stars) RatingKey(Key k)
    {
        int digit = k is >= Key.D0 and <= Key.D9 ? k - Key.D0 : k is >= Key.NumPad0 and <= Key.NumPad9 ? k - Key.NumPad0 : -1;
        if (digit == 0 || k == Key.Oem3) return (true, null);
        return Config.ByKey(digit) is { } t ? (true, t.Stars) : (false, null);
    }

    /// <summary>The selected videos (none selected: the whole section) go into the player's list.</summary>
    void AddToList()
    {
        if (Current is not { } s) return;
        var picked = _videos.SelectedItems.OfType<MediaItem>().ToList();
        var items = picked.Count > 0 ? picked : ItemsOf(s);
        _lib.SetListed(items, true);
        _status.Text = L.F("streamingcenter.{} {} in the player's list (Streaming › Show the", "{0} {1} in the player's list (Streaming › Show the streaming videos in the list).", items.Count, (items.Count == 1 ? "video is" : "videos are"));
    }

    // ---------------- right-click menus ----------------

    bool FillVideoMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        var picked = _videos.SelectedItems.OfType<MediaItem>().ToList();
        if (picked.Count == 0) return false;
        var one = picked.Count == 1 ? picked[0] : null;
        menu.Items.Add(Menus.Item(one != null ? L.T("streamingcenter.Play from here", "Play from here") : L.F("streamingcenter.Play these {}", "Play these {0}", picked.Count), () =>
        {
            if (one != null) Play(one);
            else _main.PlayStreaming(picked, picked[0], L.F("streamingcenter.{} picked", "{0} picked", picked.Count));
        }, key: "Enter"));
        if (picked.Count >= 2) menu.Items.Add(Menus.Item(L.F("streamingcenter.Arena with these {}", "Arena with these {0}", picked.Count), () => _main.ArenaStreaming(picked, L.F("streamingcenter.{} picked", "{0} picked", picked.Count))));
        var rate = new MenuItem { Header = L.T("streamingcenter.Rate", "Rate") };
        foreach (var t in Config.Tiers)
            rate.Items.Add(Menus.Item(t.Label, () => _lib.Batch(L.T("streamingcenter.Rate", "Rate"), () => { foreach (var i in picked) _lib.Rate(i, t.Stars); }), gesture: t.Stars.ToString()));
        rate.Items.Add(new Separator());
        rate.Items.Add(Menus.Item(L.T("streamingcenter.Clear the rating", "Clear the rating"), () => _lib.Batch(L.T("streamingcenter.Rate", "Rate"), () => { foreach (var i in picked) _lib.Rate(i, null); }), gesture: "0"));
        menu.Items.Add(rate);
        menu.Items.Add(Menus.Item(L.T("streamingcenter.Add a tag…", "Add a tag…"), () =>
        {
            var text = Dialogs.AskTag(this, one?.Name ?? L.F("streamingcenter.{} videos", "{0} videos", picked.Count), _lib.TagCounts(), Array.Empty<string>());
            if (!string.IsNullOrWhiteSpace(text)) _lib.Batch(L.T("streamingcenter.Add tag", "Add tag"), () => { foreach (var i in picked) _lib.AddTags(i, text); });
        }));
        menu.Items.Add(new Separator());
        bool allListed = picked.All(i => i.Online is { Listed: true });
        menu.Items.Add(allListed
            ? Menus.Item(L.T("streamingcenter.Take out of the player's list", "Take out of the player's list"), () => _lib.SetListed(picked, false))
            : Menus.Item(L.T("streamingcenter.Add to the player's list", "Add to the player's list"), () => _lib.SetListed(picked, true)));
        menu.Items.Add(Menus.Item(picked.Count == 1 ? L.T("streamingcenter.Download", "Download") : L.F("streamingcenter.Download {}", "Download {0}", picked.Count), Download, enabled: !_downloading));
        if (one?.Video is { } v)
            menu.Items.Add(Menus.Item(L.T("streamingcenter.Open on", "Open on ") + v.SiteName, () =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(one.FullPath) { UseShellExecute = true }); } catch { }
            }));
        menu.Items.Add(Menus.Item(picked.Count == 1 ? L.T("streamingcenter.Copy address", "Copy address") : L.T("streamingcenter.Copy addresses", "Copy addresses"), () =>
        {
            try { Clipboard.SetText(string.Join(Environment.NewLine, picked.Select(i => i.FullPath))); } catch { }
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Menus.Item(L.T("streamingcenter.Remove from the Streaming Center", "Remove from the Streaming Center"), RemoveSelected, gesture: "Del"));
        return true;
    }

    bool FillSectionMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        if (Current is not { } s) return false;
        if (s.List != null)
        {
            menu.Items.Add(Menus.Item(L.T("streamingcenter.Sync", "Sync"), () => SyncSelected(), enabled: !_syncing, gesture: "F5"));
        }
        menu.Items.Add(Menus.Item(L.T("streamingcenter.Add all to the player's list", "Add all to the player's list"), () => _lib.SetListed(ItemsOf(s), true)));
        menu.Items.Add(Menus.Item(L.T("streamingcenter.Play all", "Play all"), () => Play(ItemsOf(s).FirstOrDefault())));
        menu.Items.Add(Menus.Item(L.T("streamingcenter.Arena", "Arena"), Arena));
        if (s.List is { } l)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Menus.Item(L.T("streamingcenter.Open on the site", "Open on the site"), () =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(l.Url) { UseShellExecute = true }); } catch { }
            }));
            menu.Items.Add(Menus.Item(L.T("streamingcenter.Copy address", "Copy address"), () => { try { Clipboard.SetText(l.Url); } catch { } }));
            menu.Items.Add(new Separator());
            menu.Items.Add(Menus.Item(L.T("streamingcenter.Remove this list", "Remove this list"), RemoveList, gesture: "Del"));
        }
        return true;
    }

    /// <summary>Take the selected list away (its videos too, unless another list holds them). u undoes.</summary>
    void RemoveList()
    {
        if (Current?.List is not { } list) return;
        int n = ItemsOf(Current).Count;
        if (MessageBox.Show(this, L.F("streamingcenter.Remove the list '{}' and its {} videos from the", "Remove the list \"{0}\" and its {1} videos from the library?\nVideos another list also holds stay. Ratings and tags are kept, so adding the list again brings them back. u undoes.", Current.Label, n),
                L.T("streamingcenter.Streaming Center", "Streaming Center"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _lib.RemoveList(list);
        _tried.Remove(list.Id);
        FillSections(null);
        var note = L.F("streamingcenter.Removed the list {}. u undoes.", "Removed the list {0}. u undoes.", list.Title);
        Dispatcher.BeginInvoke(() => _status.Text = note, System.Windows.Threading.DispatcherPriority.Background);
    }

    void LibraryChanged() => Dispatcher.BeginInvoke(() => Refresh(null));

    /// <summary>Something changed (a sync, a rating, a removal): redraw, keeping the section.</summary>
    public void Refresh(string? listId)
    {
        if (!IsLoaded) return;
        var sel = _videos.SelectedItem;
        FillSections(listId);
        if (sel != null) _videos.SelectedItem = sel;
    }
}
