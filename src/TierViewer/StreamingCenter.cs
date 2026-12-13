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
    readonly ComboBox _account = new() { MinWidth = 220, Margin = new Thickness(6, 0, 8, 0) };
    readonly ListBox _sections = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly ListView _videos = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, SelectionMode = SelectionMode.Extended };
    readonly TextBlock _title = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 6, 14, 10) };
    readonly Button _sync, _addToList, _play, _arena, _remove, _findLists, _download;
    const string Manage = "Manage accounts…";
    const string SignIn = "Sign in to YouTube…";
    const string NoAccount = "No account (public videos)";

    /// <summary>One entry on the left: a list, the loose videos, or a heading.</summary>
    sealed record Section(string Label, StreamList? List, bool Loose = false, bool Heading = false, string Kind = "");

    public StreamingCenter(MainWindow main, Library streaming)
    {
        _main = main;
        _lib = streaming;
        Title = "Streaming Center";
        Width = 1100;
        Height = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "StreamingCenter");
        Background = (Brush)Application.Current.FindResource("PanelBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        var muted = (Brush)Application.Current.FindResource("MutedBrush");
        var border = (Brush)Application.Current.FindResource("BorderBrush");
        _status.Foreground = muted;
        _sections.Foreground = Foreground;
        _videos.Foreground = Foreground;
        SourceInitialized += (_, _) => Theme.UseDarkTitleBar(this);

        // ---- top: account picker and address box ----
        var addr = Btn("Open address…  (Ctrl+L)", () => _main.RunCommand("openurl"));
        _findLists = Btn("Find my playlists", FindLists);
        var top = new DockPanel { Margin = new Thickness(14, 12, 14, 8) };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(new TextBlock { Text = "Account", VerticalAlignment = VerticalAlignment.Center, Foreground = muted });
        left.Children.Add(_account);
        left.Children.Add(_findLists);
        DockPanel.SetDock(addr, Dock.Right);
        top.Children.Add(addr);
        top.Children.Add(left);

        // ---- right: the section's videos ----
        _sync = Btn("Sync", () => SyncSelected());
        _sync.ToolTip = "Read this list from the site again (F5): new videos come in, and videos removed here come back";
        _addToList = Btn("Add to list", AddToList);
        _addToList.ToolTip = "Put the selected videos (none selected: the whole section) in the player's list";
        _play = Btn("Play", () => Play(null));
        _arena = Btn("Arena", Arena);
        _arena.ToolTip = "A tournament with this list's videos (up to 64, drawn at random)";
        _remove = Btn("Remove", RemoveSelected);
        _remove.ToolTip = "Take the selected videos out of the Streaming Center (Del). Sync brings them back.";
        _download = Btn("Download", Download);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { _sync, _addToList, _play, _arena, _download, _remove } };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        head.Children.Add(_title);

        var grid = new GridView();
        grid.Columns.Add(CoverCol());
        grid.Columns.Add(Col("Tier", nameof(MediaItem.TierLabel), 50));
        grid.Columns.Add(Col("In list", nameof(MediaItem.ListedMark), 55));
        grid.Columns.Add(Col("Title", nameof(MediaItem.Name), 420));
        grid.Columns.Add(Col("Channel", nameof(MediaItem.Channel), 150));
        grid.Columns.Add(Col("Time", nameof(MediaItem.DurationText), 70));
        grid.Columns.Add(Col("Tags", nameof(MediaItem.TagsText), 180));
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

        _account.SelectionChanged += (_, _) => AccountChanged();
        _sections.SelectionChanged += (_, _) => ShowSection();
        _lib.Changed += LibraryChanged;
        Closed += (_, _) => _lib.Changed -= LibraryChanged;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _main.RunCommand("openurl"); }
            else if (e.Key == Key.Escape) Close();
            else if (Keyboard.FocusedElement is TextBox) { }
            else if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _videos.Focus(); _videos.SelectAll(); }
            else if (e.Key == Key.F5) { e.Handled = true; SyncSelected(); }
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && Picked() is { Count: > 0 } c)
            { e.Handled = true; try { Clipboard.SetText(string.Join(Environment.NewLine, c.Select(i => i.FullPath))); _status.Text = $"Copied {c.Count} address(es)."; } catch { } }
            else if (Keyboard.Modifiers == ModifierKeys.None && RatingKey(e.Key) is (true, var stars) && Picked() is { Count: > 0 } r)
            {
                // 1-5 rate, 0 / ` clear: like the player.
                e.Handled = true;
                _lib.Batch("Rate", () => { foreach (var i in r) _lib.Rate(i, stars); });
            }
            else if (Keyboard.FocusedElement is not TextBox && (e.Key == Key.U && Keyboard.Modifiers == ModifierKeys.None
                     || e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control))
            { e.Handled = true; _lib.Undo(); _status.Text = _lib.LastMessage ?? ""; }
        };
        FillAccounts(Settings.Current.StreamingAccount);
        // Right-click the account box: rename or sign in again.
        _account.ContextMenu = new ContextMenu();
        _account.ContextMenuOpening += (_, e) =>
        {
            _account.ContextMenu.Items.Clear();
            if (StreamingAccount.Find(Account) is not { } acc) { e.Handled = true; return; }
            _account.ContextMenu.Items.Add(Mi("Rename this account…", () => { if (_main.RenameAccount(this, acc)) FillAccounts(acc.Name); }));
            if (acc.WebProfile != "") _account.ContextMenu.Items.Add(Mi("Sign in again", () => YouTubeSignIn.SignInAgain(this, acc)));
        };
    }

    static Button Btn(string text, Action click)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 3, 10, 3) };
        b.Click += (_, _) => click();
        return b;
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

    string Account => _account.SelectedItem is string s && s != NoAccount && s != Manage && s != SignIn ? s : "";

    void FillAccounts(string select)
    {
        _account.Items.Clear();
        _account.Items.Add(NoAccount);
        foreach (var a in Settings.Current.StreamingAccounts) _account.Items.Add(a.Name);
        _account.Items.Add(SignIn);
        _account.Items.Add(Manage);
        _account.SelectedItem = _account.Items.Contains(select) && select != "" ? select : NoAccount;
    }

    void AccountChanged()
    {
        if (_account.SelectedItem as string == SignIn)
        {
            var added = YouTubeSignIn.AddAccount(this);
            FillAccounts(added?.Name ?? Settings.Current.StreamingAccount);
            if (added != null) FindLists(); // its playlists right away; Liked / Watch later sync when opened
            return;
        }
        if (_account.SelectedItem as string == Manage)
        {
            new AccountsWindow { Owner = this }.ShowDialog();
            FillAccounts(Settings.Current.StreamingAccounts.LastOrDefault()?.Name ?? "");
            return;
        }
        if (Settings.Current.StreamingAccount != Account)
        {
            Settings.Current.StreamingAccount = Account;
            Settings.Current.Save();
        }
        _findLists.Visibility = Account != "" ? Visibility.Visible : Visibility.Collapsed;
        FillSections(null);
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
            Add(new Section("Liked videos", ListFor("liked", "Liked videos", StreamingAccount.Feeds[0].Url), Kind: "liked"));
            Add(new Section("Watch later", ListFor("later", "Watch later", StreamingAccount.Feeds[1].Url), Kind: "later"));
            Add(new Section("Playlists", null, Heading: true));
            var own = lists.Where(l => l.Kind == "playlist").OrderBy(l => l.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (var l in own) Add(new Section(l.Title.Replace(" · " + Account, ""), l));
            if (own.Count == 0) Add(new Section("(none yet: Find my playlists)", null, Heading: true));
        }
        else
        {
            Add(new Section("Added by address", null, Loose: true));
            Add(new Section("Playlists and channels", null, Heading: true));
            foreach (var l in lists.OrderBy(l => l.Title, StringComparer.CurrentCultureIgnoreCase)) Add(new Section(l.Title, l));
        }
        var match = _sections.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is Section { List: { } l } && l.Id == keep)
                    ?? _sections.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.IsEnabled);
        _sections.SelectedItem = match;
    }

    void Add(Section s)
    {
        int n = s.Loose ? _lib.LooseOnline().Count() : s.List?.Keys.Count(k => _lib.Items.Any(i => i.Key == k)) ?? 0;
        var label = s.Heading ? s.Label : s.List is { Synced: null } && !s.Loose ? s.Label + "   ·  not synced" : $"{s.Label}   ({n})";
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
        else _status.Text = s?.List?.Synced is { } when ? $"Synced {when:g}. Enter plays, 1-5 rates, Ctrl+A selects all, Del removes, F5 syncs." : "Enter plays, 1-5 rates, Ctrl+A selects all, Del removes, F5 syncs.";
    }

    bool _syncing;
    readonly HashSet<string> _tried = new();

    /// <summary>Read the list from the site: new videos come in and videos removed from the Center come back.</summary>
    async void SyncSelected()
    {
        if (Current?.List is not { } list || _syncing) return;
        _syncing = true;
        _sync.IsEnabled = false;
        _status.Text = $"Reading {list.Title} from the site…";
        try { _status.Text = await _main.SyncList(list, restore: true); }
        finally { _syncing = false; _sync.IsEnabled = true; }
        FillSections(list.Id);
    }

    async void FindLists()
    {
        if (Settings.Current.StreamingAccounts.FirstOrDefault(a => a.Name == Account) is not { } acc) return;
        _findLists.IsEnabled = false;
        _status.Text = $"Looking for {acc.Name}'s playlists…";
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
        _download.ToolTip = any ? "Save the selected videos as files (allowed for every site in Preferences)"
            : "Save the selected videos as files. Free-licensed videos (Creative Commons, public domain) save right away; for others you are asked first.";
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
        if (picked.Count == 0) { _status.Text = "Select the videos to remove first."; return; }
        _main.RemoveStreaming(picked);
        _status.Text = picked.Count == 1 ? $"Removed \"{picked[0].Name}\"." : $"Removed {picked.Count} videos.";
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
        _status.Text = $"{items.Count} {(items.Count == 1 ? "video is" : "videos are")} in the player's list (Streaming › Show the streaming videos in the list).";
    }

    // ---------------- right-click menus ----------------

    static MenuItem Mi(string header, Action click, bool enabled = true, string? key = null)
    {
        var mi = new MenuItem { Header = header, IsEnabled = enabled, InputGestureText = key ?? "" };
        mi.Click += (_, _) => click();
        return mi;
    }

    bool FillVideoMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        var picked = _videos.SelectedItems.OfType<MediaItem>().ToList();
        if (picked.Count == 0) return false;
        var one = picked.Count == 1 ? picked[0] : null;
        menu.Items.Add(Mi(one != null ? "Play from here" : $"Play these {picked.Count}", () =>
        {
            if (one != null) Play(one);
            else _main.PlayStreaming(picked, picked[0], $"{picked.Count} picked");
        }, key: "Enter"));
        if (picked.Count >= 2) menu.Items.Add(Mi($"Arena with these {picked.Count}", () => _main.ArenaStreaming(picked, $"{picked.Count} picked")));
        var rate = new MenuItem { Header = "Rate" };
        foreach (var t in Config.Tiers)
            rate.Items.Add(Mi(t.Label, () => _lib.Batch("Rate", () => { foreach (var i in picked) _lib.Rate(i, t.Stars); }), key: t.Stars.ToString()));
        rate.Items.Add(new Separator());
        rate.Items.Add(Mi("Clear the rating", () => _lib.Batch("Rate", () => { foreach (var i in picked) _lib.Rate(i, null); }), key: "0"));
        menu.Items.Add(rate);
        menu.Items.Add(Mi("Add a tag…", () =>
        {
            var text = Dialogs.AskTag(this, one?.Name ?? $"{picked.Count} videos", _lib.TagCounts(), Array.Empty<string>());
            if (!string.IsNullOrWhiteSpace(text)) _lib.Batch("Add tag", () => { foreach (var i in picked) _lib.AddTags(i, text); });
        }));
        menu.Items.Add(new Separator());
        bool allListed = picked.All(i => i.Online is { Listed: true });
        menu.Items.Add(allListed
            ? Mi("Take out of the player's list", () => _lib.SetListed(picked, false))
            : Mi("Add to the player's list", () => _lib.SetListed(picked, true)));
        menu.Items.Add(Mi(picked.Count == 1 ? "Download" : $"Download {picked.Count}", Download, !_downloading));
        if (one?.Video is { } v)
            menu.Items.Add(Mi("Open on " + v.SiteName, () =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(one.FullPath) { UseShellExecute = true }); } catch { }
            }));
        menu.Items.Add(Mi(picked.Count == 1 ? "Copy address" : "Copy addresses", () =>
        {
            try { Clipboard.SetText(string.Join(Environment.NewLine, picked.Select(i => i.FullPath))); } catch { }
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Mi("Remove from the Streaming Center", RemoveSelected, key: "Del"));
        return true;
    }

    bool FillSectionMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        if (Current is not { } s) return false;
        if (s.List != null)
        {
            menu.Items.Add(Mi("Sync", () => SyncSelected(), !_syncing, "F5"));
        }
        menu.Items.Add(Mi("Add all to the player's list", () => _lib.SetListed(ItemsOf(s), true)));
        menu.Items.Add(Mi("Play all", () => Play(ItemsOf(s).FirstOrDefault())));
        menu.Items.Add(Mi("Arena", Arena));
        if (s.List is { } l)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Mi("Open on the site", () =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(l.Url) { UseShellExecute = true }); } catch { }
            }));
            menu.Items.Add(Mi("Copy address", () => { try { Clipboard.SetText(l.Url); } catch { } }));
            menu.Items.Add(new Separator());
            menu.Items.Add(Mi("Remove this list", RemoveList, key: "Del"));
        }
        return true;
    }

    /// <summary>Take the selected list away (its videos too, unless another list holds them). u undoes.</summary>
    void RemoveList()
    {
        if (Current?.List is not { } list) return;
        int n = ItemsOf(Current).Count;
        if (MessageBox.Show(this, $"Remove the list \"{Current.Label}\" and its {n} videos from the library?\n" +
                "Videos another list also holds stay. Ratings and tags are kept, so adding the list again brings them back. u undoes.",
                "Streaming Center", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _lib.RemoveList(list);
        _tried.Remove(list.Id);
        FillSections(null);
        var note = $"Removed the list {list.Title}. u undoes.";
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
