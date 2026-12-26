using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>The right-click menus of the list: a file or a selection, a group header, the empty list; and the parts the View menu borrows.</summary>
public partial class PlaylistView
{
    void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = List.ContextMenu!;
        menu.Items.Clear();
        if (_library == null) { OpenMenuRequested?.Invoke(menu.Items); return; }
        var row = RowAt(e.OriginalSource);
        if (row == null) { BuildListMenu(menu); return; }
        // Right-click inside a multi-selection acts on all of it; elsewhere it picks the row.
        var many = row.Item != null && List.SelectedItems.Contains(row) ? SelectedFiles() : new();
        if (many.Count < 2) { List.SelectedItem = row; many.Clear(); }
        if (row.Page != null) BuildPageMenu(menu, row);
        else if (row.Series is { } series) BuildSeriesMenu(menu, series);
        else if (row.IsHeader) BuildGroupMenu(menu, row);
        else BuildFileMenu(menu, many.Count > 1 ? many : new List<MediaItem> { row.Item! });
    }

    /// <summary>Menu for one file or several selected files.</summary>
    void BuildFileMenu(ContextMenu menu, List<MediaItem> items)
    {
        bool many = items.Count > 1;
        var item = items[0];
        void Run(string cmd) => ItemCommand?.Invoke(items, cmd);

        menu.Items.Add(Title(many ? L.F("playlistview.menus.{} files selected", "{0} files selected", items.Count) : item.Name));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem(many ? L.T("playlistview.menus.Play the first one", "Play the first one") : L.T("playlistview.menus.Play", "Play"), () => PlayRequested?.Invoke(item), Glyph.Play, "Enter"));
        if (many) menu.Items.Add(MenuItem(L.T("playlistview.menus.Play only these", "Play only these"), () => PlayOnly(items, L.F("playlistview.menus.{} files", "{0} files", items.Count)), Glyph.Play));
        if (!many && item.IsFolder)
            menu.Items.Add(MenuItem(_pagesOpen.Contains(item) ? L.T("list.pagesHide", "Hide the pictures in this folder") : L.T("list.pagesShow", "Show the pictures in this folder"),
                () => TogglePages(item), _pagesOpen.Contains(item) ? Glyph.Up : Glyph.Down));
        menu.Items.Add(new Separator());

        menu.Items.Add(RateMenu(many ? L.F("playlistview.menus.Rate {} files", "Rate {0} files", items.Count) : L.T("playlistview.menus.Rate", "Rate"), items, Run));
        menu.Items.Add(MenuItem(L.T("playlistview.menus.One tier up", "One tier up"), () => Run("rate:up"), Glyph.Up, KeyOf("rate:up")));
        menu.Items.Add(MenuItem(L.T("playlistview.menus.One tier down", "One tier down"), () => Run("rate:down"), Glyph.Down, KeyOf("rate:down")));
        if (!many) menu.Items.Add(MenuItem(L.T("playlistview.menus.Tier history…", "Tier history…"), () => Run("tierhistory"), Glyph.Up, KeyOf("tierhistory")));
        menu.Items.Add(new Separator());

        // Top level, so tagging a whole selection is one click away (search box with autocomplete).
        menu.Items.Add(MenuItem(many ? L.F("playlistview.menus.Add tag to {} files…", "Add tag to {0} files…", items.Count) : L.T("playlistview.menus.Add tag…", "Add tag…"), () => Run("addtag"), Glyph.Add, KeyOf("addtag")));
        var tags = Sub(L.T("playlistview.menus.Tags", "Tags"), Glyph.Tag);
        foreach (var tag in _library!.Db.KnownTags())
        {
            var mi = MenuItem(tag, () => Run("tag:" + tag), Glyph.Tag, KeyOf("tag:" + tag));
            mi.IsChecked = items.All(i => HasTag(i, tag));
            tags.Items.Add(mi);
        }
        if (tags.Items.Count > 0) tags.Items.Add(new Separator());
        tags.Items.Add(MenuItem(L.T("playlistview.menus.Add tag…", "Add tag…"), () => Run("addtag"), Glyph.Add, KeyOf("addtag")));
        menu.Items.Add(tags);
        var present = items.SelectMany(i => i.Tags).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
        if (present.Count > 0)
        {
            var remove = Sub(L.T("playlistview.menus.Remove tag", "Remove tag"), Glyph.Clear);
            foreach (var tag in present)
                remove.Items.Add(MenuItem(many ? $"{tag}   ({items.Count(i => HasTag(i, tag))})" : tag, () => Run("untag:" + tag), Glyph.Tag));
            menu.Items.Add(remove);
        }
        if (!many && ArtistSearch.Menu(item.Tags) is { } artist) menu.Items.Add(artist);
        menu.Items.Add(new Separator());

        if (items.Any(i => !i.IsOnline))
        {
            menu.Items.Add(MenuItem(many ? L.F("playlistview.menus.Make AI subtitles for {} files", "Make AI subtitles for {0} files", items.Count(i => !i.IsOnline)) : L.T("playlistview.menus.Make AI subtitles", "Make AI subtitles"), () => Run("subtitles"), Glyph.Add));
            int subbed = items.Count(i => !i.IsOnline && SubtitleQueue.HasSubtitles(i.FullPath));
            if (subbed > 0)
                menu.Items.Add(MenuItem(many ? L.F("menu.delsubs.many", "Delete AI subtitles ({0})", subbed) : L.T("menu.delsubs", "Delete AI subtitles"),
                    () => Run("delsubs"), Glyph.Clear));
            menu.Items.Add(new Separator());
        }

        bool anyHeld = items.Any(i => WordMatches(i, "held")), anyFree = items.Any(i => !i.IsOnline && !WordMatches(i, "held"));
        if (anyFree) menu.Items.Add(MenuItem(L.F("playlistview.menus.Move to the hold folder ({})", "Move to the hold folder ({0})", Settings.Current.HoldFolder), () => Run("hold"), Glyph.Folder));
        if (anyHeld) menu.Items.Add(MenuItem(L.T("playlistview.menus.Return from the hold folder", "Return from the hold folder"), () => Run("unhold"), Glyph.Back));
        menu.Items.Add(MenuItem(items.All(i => i.IsOnline) ? (many ? L.T("playlistview.menus.Copy addresses", "Copy addresses") : L.T("playlistview.menus.Copy address", "Copy address")) : many ? L.T("playlistview.menus.Copy paths", "Copy paths") : L.T("playlistview.menus.Copy path", "Copy path"), () =>
        {
            try { Clipboard.SetText(string.Join(Environment.NewLine, items.Select(i => i.FullPath))); } catch { }
        }, Glyph.Copy));
        if (item.IsOnline)
            menu.Items.Add(MenuItem(L.T("playlistview.menus.Open on", "Open on ") + item.Video!.SiteName, () =>
                Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true }), Glyph.OpenFolder));
        else
            menu.Items.Add(MenuItem(L.T("playlistview.menus.Show in Explorer", "Show in Explorer"), () =>
                Process.Start("explorer.exe", $"/select,\"{item.FullPath}\""), Glyph.OpenFolder));
        if (!many && item.IsVolume) AddUnitItems(menu, item);
        menu.Items.Add(new Separator());
        if (items.All(i => i.IsOnline))
            menu.Items.Add(MenuItem(L.T("playlistview.menus.Take out of the list (stays in the Streaming Cen", "Take out of the list (stays in the Streaming Center)"), () => Run("remove"), Glyph.Remove, KeyOf("remove")));
        else
        {
            menu.Items.Add(MenuItem(L.T("playlistview.menus.Remove from the list", "Remove from the list"), () => Run("remove"), Glyph.Remove, KeyOf("remove")));
            menu.Items.Add(MenuItem(L.T("playlistview.menus.Move to the Recycle Bin", "Move to the Recycle Bin"), () => Run("trash"), Glyph.Delete, KeyOf("trash")));
        }
    }

    /// <summary>Menu for a group header (a tier, folder or tag).</summary>
    void BuildGroupMenu(ContextMenu menu, Row row)
    {
        var id = row.GroupId!;
        var files = BuildGroups().FirstOrDefault(g => g.Id == id)?.Items.Where(Matches).ToList() ?? new();
        bool alone = Scope.Count == 1 && Scope.ContainsKey(id);

        menu.Items.Add(Title($"{row.Label}   {row.Count}"));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem(alone ? L.T("playlistview.menus.Play everything", "Play everything") : L.T("playlistview.menus.Play only this group", "Play only this group"), () => SetScopeOnly(row), Glyph.Play, L.T("playlistview.menus.Double-click", "Double-click")));
        menu.Items.Add(MenuItem(Scope.ContainsKey(id) ? L.T("playlistview.menus.Remove from playing groups", "Remove from playing groups") : L.T("playlistview.menus.Add to playing groups", "Add to playing groups"),
            () => ToggleScope(row), Scope.ContainsKey(id) ? Glyph.Remove : Glyph.Add, "Ctrl+Click"));
        if (Scope.Count > 0 && !alone) menu.Items.Add(MenuItem(L.T("playlistview.menus.Play everything", "Play everything"), ClearScope, Glyph.List));
        menu.Items.Add(new Separator());

        if (_view == "folders" && files.FirstOrDefault(f => f.Online is { Source.Length: > 0 }) is { } src)
            menu.Items.Add(MenuItem(L.T("playlistview.menus.Check for new videos", "Check for new videos"), () => ItemCommand?.Invoke(new[] { src }, "source:refresh"), Glyph.Back));
        menu.Items.Add(MenuItem(L.F("playlistview.menus.Select all files in this group ({})", "Select all files in this group ({0})", files.Count), () => SelectGroup(id), Glyph.SelectAll));
        if (files.Count > 0) menu.Items.Add(RateMenu(L.F("playlistview.menus.Rate all in this group ({})", "Rate all in this group ({0})", files.Count), files, cmd => ItemCommand?.Invoke(files, cmd)));
        if (files.Any(f => !f.IsOnline)) menu.Items.Add(MenuItem(L.F("playlistview.menus.Make AI subtitles for this group ({})", "Make AI subtitles for this group ({0})", files.Count(f => !f.IsOnline)), () => ItemCommand?.Invoke(files, "subtitles"), Glyph.Add));
        menu.Items.Add(new Separator());

        menu.Items.Add(MenuItem(row.Folded ? L.T("playlistview.menus.Unfold", "Unfold") : L.T("playlistview.menus.Fold", "Fold"), () =>
        {
            if (!_folded.Remove(id)) _folded.Add(id);
            Rebuild();
        }, row.Folded ? Glyph.Down : Glyph.Up, row.Folded ? "→" : "←"));
        AddFoldAll(menu);
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem(L.T("playlistview.menus.Hide this group", "Hide this group"), () => Hide(row), Glyph.Hide));
        AddHiddenMenu(menu);
    }

    /// <summary>Menu for the empty part of the list.</summary>
    void BuildListMenu(ContextMenu menu)
    {
        OpenMenuRequested?.Invoke(menu.Items); // open files / folder / address / recent
        menu.Items.Add(new Separator());
        var playing = _library?.Items.FirstOrDefault(i => i.IsPlaying);
        var jump = MenuItem(L.T("playlistview.menus.Go to the playing video", "Go to the playing video"), () => { if (playing != null) RevealItem(playing); }, Glyph.Play);
        jump.IsEnabled = playing != null;
        menu.Items.Add(jump);
        menu.Items.Add(MenuItem(L.T("playlistview.menus.Select all", "Select all"), SelectAll, Glyph.SelectAll, KeyOf("selectall")));
        var none = MenuItem(L.T("playlistview.menus.Clear the selection", "Clear the selection"), () => List.SelectedItems.Clear(), Glyph.Clear);
        none.IsEnabled = List.SelectedItems.Count > 0;
        menu.Items.Add(none);
        AddFoldAll(menu);
        menu.Items.Add(new Separator());

        var view = Sub(L.T("playlistview.menus.View", "View"), Glyph.List);
        AddGroupingItems(view.Items);
        view.Items.Add(new Separator());
        view.Items.Add(MenuItem(L.T("playlistview.menus.Next view", "Next view"), CycleView, null, KeyOf("view")));
        menu.Items.Add(view);
        var saved = Sub(L.T("views.menu", "Saved views"), Glyph.List);
        AddViewItems(saved.Items);
        menu.Items.Add(saved);

        menu.Items.Add(SortMenu());

        menu.Items.Add(MenuItem(L.T("playlistview.menus.Filters and clean-up…", "Filters and clean-up…"), OpenFilterMenu, Glyph.Search, KeyOf("filters")));
        menu.Items.Add(MenuItem(L.T("playlistview.menus.Search the list", "Search the list"), FocusSearch, Glyph.Search, KeyOf("search")));
        AddHiddenMenu(menu);
        menu.Items.Add(new Separator());
        var all = Shown.ToList();
        var clear = MenuItem(L.T("playlistview.menus.Clear the list…", "Clear the list…"), () =>
        {
            if (MessageBox.Show(Window.GetWindow(this), L.F("playlistview.menus.Take all {} videos out of the list? Files stay o", "Take all {0} videos out of the list? Files stay on disk (u undoes it).", all.Count),
                    AppInfo.Name, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                ItemCommand?.Invoke(all, "remove");
        }, Glyph.Remove);
        clear.IsEnabled = all.Count > 0;
        menu.Items.Add(clear);
    }

    /// <summary>Sort by: a column, or reverse the order. Also View › Sort by.</summary>
    public MenuItem SortMenu()
    {
        var sort = Sub(L.T("playlistview.menus.Sort by", "Sort by"), Glyph.Up);
        foreach (var def in PlaylistColumns.All)
        {
            var k = def.Id;
            var mi = MenuItem(k == "number" ? L.T("list.listOrder", "List order (#)") : def.Header, () => SortBy(k, toggle: false));
            mi.IsChecked = _sortKey == k;
            sort.Items.Add(mi);
        }
        sort.Items.Add(new Separator());
        var rev = MenuItem(L.T("playlistview.menus.Reverse order", "Reverse order"), () => { _sortDescending = !_sortDescending; Rebuild(); });
        rev.IsChecked = _sortDescending;
        sort.Items.Add(rev);
        return sort;
    }

    /// <summary>Unfold the item's group if needed, then select and scroll to it.</summary>
    void RevealItem(MediaItem item)
    {
        var row = (List.ItemsSource as List<Row>)?.FirstOrDefault(r => r.Item == item);
        if (row == null && _folded.Count > 0) { _folded.Clear(); Rebuild(); }
        List.SelectedItems.Clear();
        ShowCurrent(item);
    }

    MenuItem RateMenu(string header, List<MediaItem> items, Action<string> run)
    {
        var rate = Sub(header, Glyph.Star);
        foreach (var tier in Config.Tiers)
        {
            var mi = MenuItem($"{tier.Label}   {Config.StarsText(tier.Stars)}", () => run($"rate:{tier.Stars}"),
                TierBadge(tier.Stars, tier.Label), KeyOf($"rate:{tier.Stars}"));
            mi.IsChecked = items.All(i => i.Stars == tier.Stars);
            rate.Items.Add(mi);
        }
        rate.Items.Add(new Separator());
        rate.Items.Add(MenuItem(L.T("playlistview.menus.Clear rating", "Clear rating"), () => run("rate:clear"), TierBadge(null, "?"), KeyOf("rate:clear")));
        return rate;
    }

    void AddFoldAll(ContextMenu menu)
    {
        menu.Items.Add(MenuItem(L.T("playlistview.menus.Fold all groups", "Fold all groups"), () => FoldAll(true), Glyph.Up));
        menu.Items.Add(MenuItem(L.T("playlistview.menus.Unfold all groups", "Unfold all groups"), () => FoldAll(false), Glyph.Down));
    }

    void AddHiddenMenu(ContextMenu menu)
    {
        if (Hidden.Count == 0) return;
        var shown = Sub(L.F("playlistview.menus.Hidden groups ({})", "Hidden groups ({0})", Hidden.Count), Glyph.Show);
        AddHiddenItems(shown.Items);
        menu.Items.Add(shown);
    }

    /// <summary>Show all hidden groups, or one of them. Also View › Hidden groups.</summary>
    public void AddHiddenItems(ItemCollection items)
    {
        if (Hidden.Count == 0) { items.Add(Menus.Item(L.T("playlistview.menus.(no hidden groups)", "(no hidden groups)"), () => { }, enabled: false)); return; }
        items.Add(MenuItem(L.T("playlistview.menus.Show all", "Show all"), () => { Hidden.Clear(); ScopeChanged(); }, Glyph.Show));
        items.Add(new Separator());
        foreach (var (hid, label) in Hidden.ToList())
            items.Add(MenuItem(L.T("playlistview.menus.Show", "Show ") + label, () => { Hidden.Remove(hid); ScopeChanged(); }, Glyph.Show));
    }

    public void FoldAll(bool fold)
    {
        _folded.Clear();
        if (fold) foreach (var g in BuildGroups()) _folded.Add(g.Id);
        Rebuild();
    }

    /// <summary>Select every file of a group (unfolding it first) and put the focus there.</summary>
    void SelectGroup(string id)
    {
        if (_folded.Remove(id)) Rebuild();
        var rows = ((List<Row>)List.ItemsSource).Where(r => r.GroupId == id && r.Item != null).ToList();
        if (rows.Count == 0) return;
        List.ScrollIntoView(rows[0]);
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromItem(rows[0]) as ListViewItem)?.Focus();
        List.SelectedItems.Clear();
        foreach (var r in rows) List.SelectedItems.Add(r);
    }

    static bool HasTag(MediaItem item, string tag) =>
        item.Tags.Any(t => TagDb.AsciiLower(t) == TagDb.AsciiLower(tag));

    /// <summary>The first key of a command, as menus show it on the right ("" when it has none).</summary>
    static string KeyOf(string command) => Hotkeys.FirstKey(command);

    /// <summary>Icons (Segoe Fluent / MDL2 glyphs) shared by the list menus.</summary>
    static class Glyph
    {
        public const string Play = "", Star = "", Up = "", Down = "", Tag = "",
            Add = "", Clear = "", Folder = "", Back = "", Copy = "",
            OpenFolder = "", Remove = "", Delete = "", SelectAll = "", List = "",
            Hide = "", Show = "", Search = "";
    }

    static MenuItem Title(string text) => new()
    {
        Header = new TextBlock { Text = text.Length > 60 ? text[..57] + "…" : text, FontWeight = FontWeights.SemiBold },
        IsHitTestVisible = false, Focusable = false,
    };

    static MenuItem Sub(string header, string glyph) => new() { Header = header, Icon = Icon(glyph) };

    static TextBlock Icon(string glyph) => new()
    {
        Text = glyph, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center,
        FontFamily = (System.Windows.Media.FontFamily)Application.Current.FindResource("IconFont"),
        Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("MutedBrush"),
    };

    /// <summary>A small coloured tier letter, like the badges in the list.</summary>
    static Border TierBadge(int? stars, string label) => new()
    {
        Width = 18, Height = 16, CornerRadius = new CornerRadius(3), Background = Theme.TierBrush(stars),
        Child = new TextBlock
        {
            Text = label.Length > 2 ? label[..2] : label, FontSize = 10, FontWeight = FontWeights.Bold,
            Foreground = System.Windows.Media.Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        },
    };

    /// <summary>Shorthand for list menus: an icon glyph and the key text to show.</summary>
    static MenuItem MenuItem(string header, Action action, object? icon = null, string? key = null) =>
        Menus.Item(header, action, gesture: key, icon: icon is string glyph ? Icon(glyph) : icon);

}
