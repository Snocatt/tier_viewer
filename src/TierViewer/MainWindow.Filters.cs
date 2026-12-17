using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace TierViewer;

/// <summary>The Filters menu: clean-up presets, saved filters, and actions on every file the filter matches.</summary>
public partial class MainWindow
{
    /// <summary>Built-in presets: a name and the search words they type.</summary>
    static readonly (string Name, string Query)[] FilterPresets =
    {
        (L.T("main.filters.Low win rate (under 40 %)", "Low win rate (under 40 %)"), "win<40"),
        (L.T("main.filters.Low Elo (under 1450)", "Low Elo (under 1450)"), "elo<1450"),
        (L.T("main.filters.Often skipped (2+ times)", "Often skipped (2+ times)"), "skips>=2"),
        (L.T("main.filters.Rarely finished (under 30 %)", "Rarely finished (under 30 %)"), "finish<30"),
        (L.T("main.filters.Played 3+ times, no favourite moments", "Played 3+ times, no favourite moments"), "plays>=3 marks=0"),
        (L.T("main.filters.Not watched for a month", "Not watched for a month"), "days>30"),
        (L.T("main.filters.Never played", "Never played"), "plays=0"),
        (L.T("main.filters.Untagged", "Untagged"), "untagged"),
        (L.T("main.filters.Unrated", "Unrated"), "?"),
        (L.T("main.filters.In the hold folder", "In the hold folder"), "held"),
        (L.T("main.filters.Missing info (unrated, untagged or no actor)", "Missing info (unrated, untagged or no actor)"), "?|untagged|no:actor"),
        (L.T("main.filters.No subtitles", "No subtitles"), "nosubs"),
        (L.T("main.filters.No Korean subtitles", "No Korean subtitles"), "nosubs:ko"),
        (L.T("main.filters.Promoted this month", "Promoted this month"), "up<31"),
        (L.T("main.filters.Demoted this month", "Demoted this month"), "down<31"),
    };

    string? HoldDir => _library == null ? null : Path.Combine(_library.Root, Settings.Current.HoldFolder);

    void ShowFilterMenu(FrameworkElement anchor)
    {
        if (_library == null) { Osd(L.T("main.filters.Open a folder first", "Open a folder first")); return; }
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        var current = Playlist.FilterText.Trim();

        void Apply(string query) { Playlist.FilterText = query; Osd(L.F("main.filters.Filter: {} ({} files)", "Filter: {0}  ({1} files)", query, Playlist.MatchingItems().Count)); }

        MenuItem Heading(string text) => new() { Header = text, IsEnabled = false, FontSize = 11, Foreground = (System.Windows.Media.Brush)FindResource("AccentBrush") };

        // FIND: presets with how many files each finds, numbered for the keyboard (_1 … _9, _0).
        menu.Items.Add(Heading(L.T("filters.FIND", "FIND")));
        int n = 0;
        foreach (var (name, query) in FilterPresets)
        {
            string key = ++n <= 9 ? $"_{n} " : n == 10 ? "_0 " : "";
            menu.Items.Add(Item($"{key}{name}", () => Apply(query), current == query, gesture: PlaylistView.CountMatching(_library.Items, query).ToString(), tip: query, accessKey: true));
        }

        menu.Items.Add(new Separator());
        if (Settings.Current.Filters.Count > 0)
        {
            var saved = new MenuItem { Header = "C_ollections", InputGestureText = Hotkeys.FirstKey("collections") };
            foreach (var f in Settings.Current.Filters)
                saved.Items.Add(Item(f.Name, () => Apply(f.Query), current == f.Query, tip: f.Query, accessKey: true));
            menu.Items.Add(saved);
        }
        var save = Item(L.T("main.filters._Save as a collection…", "_Save as a collection…"), () => SaveCollection(current), accessKey: true);
        save.IsEnabled = current != "";
        menu.Items.Add(save);
        if (Settings.Current.Filters.Count > 0)
        {
            var del = new MenuItem { Header = L.T("main.filters._Delete a collection", "_Delete a collection") };
            foreach (var f in Settings.Current.Filters.ToList())
                del.Items.Add(Item(f.Name, () => { Settings.Current.Filters.Remove(f); Settings.Current.Save(); }));
            menu.Items.Add(del);
        }
        var clear = Item(L.T("main.filters._Clear filter", "_Clear filter"), () => Playlist.FilterText = "", accessKey: true);
        clear.IsEnabled = current != "";
        menu.Items.Add(clear);

        // Actions on everything the filter matches.
        var matching = current == "" ? new List<MediaItem>() : Playlist.MatchingItems();
        menu.Items.Add(new Separator());
        menu.Items.Add(Heading(current == "" ? L.T("main.filters.DO: SET A FILTER FIRST", "DO: SET A FILTER FIRST") : L.F("main.filters.DO WITH THE {} MATCHING FILES", "DO WITH THE {0} MATCHING FILES", matching.Count)));
        void AddAct(MenuItem mi) { mi.IsEnabled = matching.Count > 0; menu.Items.Add(mi); }
        AddAct(Item(L.F("main.filters.Move to the _hold folder ({})", "Move to the _hold folder ({0})", Settings.Current.HoldFolder), () =>
            { var free = matching.Where(i => !PlaylistView.WordMatches(i, "held")).ToList(); _library.RememberHeldFrom(free); _library.MoveToFolder(free, HoldDir!, L.T("main.filters.Moved to hold folder", "Moved to hold folder")); },
            tip: L.T("main.filters.Set them aside instead of deleting. They stay in", "Set them aside instead of deleting. They stay in the list; the \"held\" filter shows them. u undoes.")));
        AddAct(Item(L.T("main.filters._Return from the hold folder", "_Return from the hold folder"), () =>
        {
            var held = matching.Where(i => PlaylistView.WordMatches(i, "held")).ToList();
            foreach (var g in held.GroupBy(_library.HomeFolder)) _library.MoveToFolder(g.ToList(), g.Key, L.T("main.filters.Returned from hold folder", "Returned from hold folder"));
        }, tip: L.T("main.filters.Back to the folder each file came from", "Back to the folder each file came from")));
        AddAct(Item(L.T("main.filters._Look up tags online, one by one…", "_Look up tags online, one by one…"), () => LookUpTagsBatch(matching),
            tip: L.T("main.filters.Tag search for each file in turn. Exact matches", "Tag search for each file in turn. Exact matches are added by themselves; Esc skips a file, Stop ends.")));
        AddAct(Item(L.T("main.filters.Make AI _subtitles for them", "Make AI _subtitles for them"), () => QueueSubtitles(matching),
            tip: L.T("main.filters.Adds the video files to the AI subtitle list (th", "Adds the video files to the AI subtitle list (those that already have the subtitles are skipped).")));
        AddAct(Item(L.T("main.filters.One tier lo_wer", "One tier lo_wer"), () => { using (_library.Source("cleanup")) foreach (var i in matching) StepTier(i, -1); }));
        AddAct(Item(L.T("main.filters.Add a _tag…", "Add a _tag…"), () =>
        {
            var text = Dialogs.AskTag(this, L.F("main.filters.{} files", "{0} files", matching.Count), _library.TagCounts(), Array.Empty<string>());
            if (!string.IsNullOrWhiteSpace(text)) foreach (var i in matching) _library.AddTags(i, text);
        }));
        AddAct(Item(L.T("main.filters.Move to the Recycle _Bin…", "Move to the Recycle _Bin…"), () =>
        {
            if (MessageBox.Show(this, L.F("main.filters.Move {} files to the Recycle Bin? You can restor", "Move {0} files to the Recycle Bin?\nYou can restore them from the Recycle Bin.", matching.Count), L.T("main.filters.Recycle", "Recycle"),
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
            foreach (var i in matching) RemoveItem(i, trash: true);
        }));

        menu.Items.Add(new Separator());
        menu.Items.Add(Item(L.T("main.filters.Filter words…", "Filter words…"), () => MessageBox.Show(this,
            L.T("main.filters.Type these in the search box (all words must mat", "Type these in the search box (all words must match):\n\n  S, A … / ?          a tier / unrated\n  #action             has the tag\n  untagged, held      no tags / in the hold folder\n  no:actor            no tag in that category (genre, studio …)\n  nosubs, subs        no subtitles / has subtitles (files beside it or inside)\n  nosubs:ko, subs:ko  no / has a Korean subtitle file\n  a|b                 either one\n  -word               not\n\n  plays  watched (min)  marks  w  l  win (%)  elo\n  skips  finish (%)  days (since played)  len (min)  size (MB)\n  up  down  tierdays   days since promoted / demoted / in this tier\n  with < > = <= >=,  e.g.  win<40 plays>2 -#rewatch"),
            L.T("main.filters.Filter words", "Filter words"))));
        menu.IsOpen = true;
    }


    /// <summary>w: the saved collections (auto-updating filters), numbered for one hand. Picking the active one turns it off.</summary>
    void ShowCollections()
    {
        if (_library == null) { Osd(L.T("main.filters.Open a folder first", "Open a folder first")); return; }
        var anchor = Playlist.FilterAnchor;
        var menu = anchor.IsVisible
            ? new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom }
            : new ContextMenu { PlacementTarget = this, Placement = PlacementMode.Center };
        var current = Playlist.FilterText.Trim();
        menu.Items.Add(new MenuItem { Header = L.T("main.filters.Collections", "Collections"), IsEnabled = false });
        int n = 0;
        foreach (var f in Settings.Current.Filters)
        {
            string key = ++n <= 9 ? $"_{n} " : "";
            bool on = current == f.Query;
            var mi = new MenuItem
            {
                Header = $"{key}{f.Name}   ({PlaylistView.CountMatching(_library.Items, f.Query)})",
                IsCheckable = on, IsChecked = on, ToolTip = f.Query,
            };
            mi.Click += (_, _) =>
            {
                Playlist.FilterText = on ? "" : f.Query;
                Osd(on ? L.T("main.filters.Collection off: all files", "Collection off: all files") : L.F("main.filters.Collection: {} ({} files)", "Collection: {0}  ({1} files)", f.Name, Playlist.MatchingItems().Count));
            };
            menu.Items.Add(mi);
        }
        if (n == 0) menu.Items.Add(new MenuItem { Header = L.T("main.filters.None yet: set a filter (F or /), then save it he", "None yet: set a filter (F or /), then save it here"), IsEnabled = false });
        menu.Items.Add(new Separator());
        var save = new MenuItem { Header = L.T("main.filters._Save the current filter as a collection…", "_Save the current filter as a collection…"), IsEnabled = current != "" };
        save.Click += (_, _) => SaveCollection(current);
        menu.Items.Add(save);
        var all = new MenuItem { Header = L.T("main.filters._0 All files (no collection)", "_0 All files (no collection)"), IsEnabled = current != "" };
        all.Click += (_, _) => Playlist.FilterText = "";
        menu.Items.Add(all);
        // Saved views (whole layouts) in a second section; their numbers go on after the collections (slice 15).
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = L.T("views.heading", "Views"), IsEnabled = false });
        Playlist.AddViewItems(menu.Items, n + 1);
        menu.IsOpen = true;
    }

    void SaveCollection(string query)
    {
        if (query == "") return;
        var name = Dialogs.AskText(this, L.T("main.filters.Save collection", "Save collection"),
            L.F("main.filters.Name for the collection '{}'. It stays up to dat", "Name for the collection \"{0}\".\nIt stays up to date: files join and leave it as they change.", query), query);
        if (string.IsNullOrWhiteSpace(name)) return;
        Settings.Current.Filters.RemoveAll(f => f.Name == name);
        Settings.Current.Filters.Add(new Settings.SavedFilter(name, query));
        Settings.Current.Save();
        Osd(L.F("main.filters.Saved collection: {}", "Saved collection: {0}", name));
    }


    void ShowDashboard()
    {
        if (_library == null) { Osd(L.T("main.filters.Open a folder first", "Open a folder first")); return; }
        new DashboardWindow(_library, FilterPresets, query =>
        {
            Playlist.FilterText = query;
            Osd(L.F("main.filters.Filter: {} ({} files)", "Filter: {0}  ({1} files)", query, Playlist.MatchingItems().Count));
        }) { Owner = this }.ShowDialog();
    }
}
