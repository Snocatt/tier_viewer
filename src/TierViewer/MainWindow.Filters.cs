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
        ("Low win rate (under 40 %)", "win<40"),
        ("Low Elo (under 1450)", "elo<1450"),
        ("Often skipped (2+ times)", "skips>=2"),
        ("Rarely finished (under 30 %)", "finish<30"),
        ("Played 3+ times, no favourite moments", "plays>=3 marks=0"),
        ("Not watched for a month", "days>30"),
        ("Never played", "plays=0"),
        ("Untagged", "untagged"),
        ("Unrated", "?"),
        ("In the hold folder", "held"),
        ("Missing info (unrated, untagged or no actor)", "?|untagged|no:actor"),
        ("No subtitles", "nosubs"),
        ("No Korean subtitles", "nosubs:ko"),
        ("Promoted this month", "up<31"),
        ("Demoted this month", "down<31"),
    };

    string? HoldDir => _library == null ? null : Path.Combine(_library.Root, Settings.Current.HoldFolder);

    void ShowFilterMenu(FrameworkElement anchor)
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        var current = Playlist.FilterText.Trim();

        void Apply(string query) { Playlist.FilterText = query; Osd($"Filter: {query}  ({Playlist.MatchingItems().Count} files)"); }

        MenuItem Heading(string text) => new() { Header = text, IsEnabled = false, FontSize = 11, Foreground = (System.Windows.Media.Brush)FindResource("AccentBrush") };

        // FIND: presets with how many files each finds, numbered for the keyboard (_1 … _9, _0).
        menu.Items.Add(Heading("FIND"));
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
        var save = Item("_Save as a collection…", () => SaveCollection(current), accessKey: true);
        save.IsEnabled = current != "";
        menu.Items.Add(save);
        if (Settings.Current.Filters.Count > 0)
        {
            var del = new MenuItem { Header = "_Delete a collection" };
            foreach (var f in Settings.Current.Filters.ToList())
                del.Items.Add(Item(f.Name, () => { Settings.Current.Filters.Remove(f); Settings.Current.Save(); }));
            menu.Items.Add(del);
        }
        var clear = Item("_Clear filter", () => Playlist.FilterText = "", accessKey: true);
        clear.IsEnabled = current != "";
        menu.Items.Add(clear);

        // Actions on everything the filter matches.
        var matching = current == "" ? new List<MediaItem>() : Playlist.MatchingItems();
        menu.Items.Add(new Separator());
        menu.Items.Add(Heading(current == "" ? "DO: SET A FILTER FIRST" : $"DO WITH THE {matching.Count} MATCHING FILES"));
        void AddAct(MenuItem mi) { mi.IsEnabled = matching.Count > 0; menu.Items.Add(mi); }
        AddAct(Item($"Move to the _hold folder ({Settings.Current.HoldFolder})", () =>
            { var free = matching.Where(i => !PlaylistView.WordMatches(i, "held")).ToList(); _library.RememberHeldFrom(free); _library.MoveToFolder(free, HoldDir!, "Moved to hold folder"); },
            tip: "Set them aside instead of deleting. They stay in the list; the \"held\" filter shows them. u undoes."));
        AddAct(Item("_Return from the hold folder", () =>
        {
            var held = matching.Where(i => PlaylistView.WordMatches(i, "held")).ToList();
            foreach (var g in held.GroupBy(_library.HomeFolder)) _library.MoveToFolder(g.ToList(), g.Key, "Returned from hold folder");
        }, tip: "Back to the folder each file came from"));
        AddAct(Item("_Look up tags online, one by one…", () => LookUpTagsBatch(matching),
            tip: "Tag search for each file in turn. Exact matches are added by themselves; Esc skips a file, Stop ends."));
        AddAct(Item("Make AI _subtitles for them", () => QueueSubtitles(matching),
            tip: "Adds the video files to the AI subtitle list (those that already have the subtitles are skipped)."));
        AddAct(Item("One tier lo_wer", () => { using (_library.Source("cleanup")) foreach (var i in matching) StepTier(i, -1); }));
        AddAct(Item("Add a _tag…", () =>
        {
            var text = Dialogs.AskTag(this, $"{matching.Count} files", _library.TagCounts(), Array.Empty<string>());
            if (!string.IsNullOrWhiteSpace(text)) foreach (var i in matching) _library.AddTags(i, text);
        }));
        AddAct(Item("Move to the Recycle _Bin…", () =>
        {
            if (MessageBox.Show(this, $"Move {matching.Count} files to the Recycle Bin?\nYou can restore them from the Recycle Bin.", "Recycle",
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
            foreach (var i in matching) RemoveItem(i, trash: true);
        }));

        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Filter words…", () => MessageBox.Show(this,
            "Type these in the search box (all words must match):\n\n" +
            "  S, A … / ?          a tier / unrated\n" +
            "  #action             has the tag\n" +
            "  untagged, held      no tags / in the hold folder\n" +
            "  no:actor            no tag in that category (genre, studio …)\n" +
            "  nosubs, subs        no subtitles / has subtitles (files beside it or inside)\n" +
            "  nosubs:ko, subs:ko  no / has a Korean subtitle file\n" +
            "  a|b                 either one\n" +
            "  -word               not\n\n" +
            "  plays  watched (min)  marks  w  l  win (%)  elo\n" +
            "  skips  finish (%)  days (since played)  len (min)  size (MB)\n" +
            "  up  down  tierdays   days since promoted / demoted / in this tier\n" +
            "  with < > = <= >=,  e.g.  win<40 plays>2 -#rewatch",
            "Filter words")));
        menu.IsOpen = true;
    }


    /// <summary>w: the saved collections (auto-updating filters), numbered for one hand. Picking the active one turns it off.</summary>
    void ShowCollections()
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        var anchor = Playlist.FilterAnchor;
        var menu = anchor.IsVisible
            ? new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom }
            : new ContextMenu { PlacementTarget = this, Placement = PlacementMode.Center };
        var current = Playlist.FilterText.Trim();
        menu.Items.Add(new MenuItem { Header = "Collections", IsEnabled = false });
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
                Osd(on ? "Collection off: all files" : $"Collection: {f.Name}  ({Playlist.MatchingItems().Count} files)");
            };
            menu.Items.Add(mi);
        }
        if (n == 0) menu.Items.Add(new MenuItem { Header = "None yet: set a filter (F or /), then save it here", IsEnabled = false });
        menu.Items.Add(new Separator());
        var save = new MenuItem { Header = "_Save the current filter as a collection…", IsEnabled = current != "" };
        save.Click += (_, _) => SaveCollection(current);
        menu.Items.Add(save);
        var all = new MenuItem { Header = "_0 All files (no collection)", IsEnabled = current != "" };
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
        var name = Dialogs.AskText(this, "Save collection",
            $"Name for the collection \"{query}\".\nIt stays up to date: files join and leave it as they change.", query);
        if (string.IsNullOrWhiteSpace(name)) return;
        Settings.Current.Filters.RemoveAll(f => f.Name == name);
        Settings.Current.Filters.Add(new Settings.SavedFilter(name, query));
        Settings.Current.Save();
        Osd($"Saved collection: {name}");
    }


    void ShowDashboard()
    {
        if (_library == null) { Osd("Open a folder first"); return; }
        new DashboardWindow(_library, FilterPresets, query =>
        {
            Playlist.FilterText = query;
            Osd($"Filter: {query}  ({Playlist.MatchingItems().Count} files)");
        }) { Owner = this }.ShowDialog();
    }
}
