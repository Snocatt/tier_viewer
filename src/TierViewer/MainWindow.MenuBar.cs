using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// The menu bar, built from the command table. Player menus on the left, the gold "flow" menus
/// (rate → tag → organize → enjoy) after them, Help last. Each menu is rebuilt when it opens, so keys,
/// checks and track lists are always current.
/// </summary>
public partial class MainWindow
{
    /// <summary>
    /// The layout: a command id (optionally "id=Menu label"), "-" for a separator, "#TEXT" for a small heading,
    /// "Name>" … "<" for a submenu, or "@part" for a part that is built on the spot.
    /// </summary>
    static readonly (string Header, bool Flow, string[] Items)[] MenuLayout =
    {
        ("_File", false, new[] { "openfiles", "openfolder", "@recent", "openurl=Open address…", "paste=Open the address on the clipboard", "@gallery", "-",
            "#STREAMING", "streaming", "streaming:list", "streaming:local", "accounts", "-", "prefs", "exit" }),
        ("_Edit", false, new[] { "undo", "redo", "history", "-", "search", "selectall=Select all in the list", "-",
            "remove=Remove from the list", "trash=Move to the Recycle Bin" }),
        ("_Playback", false, new[] { "pause=Play / Pause", "stop=Stop", "next=Next", "prev=Previous",
            "group:first=First of the group", "group:last=Last of the group", "-",
            "Speed>", "speed:down", "speed:up", "speed:reset", "<", "Step>", "frame:prev=Previous frame", "frame:next=Next frame",
            "chapter:prev", "chapter:next", "<", "-",
            "random=Random", "@repeat", "abloop=A-B loop (start, end, off)", "clearscope", "-", "moment=Mark a moment", "moment:remove", "-",
            "panic=Boss key (pause, mute, minimize)", "reset" }),
        ("_Audio", false, new[] { "@audiotracks", "audio:next", "loudnorm=Even out loudness", "mute=Mute", "volume:up", "volume:down", "-",
            "Sound timing>", "audio:earlier=0.1 s earlier", "audio:later=0.1 s later", "audio:intime=Back to normal", "<" }),
        ("_Video", false, new[] { "@picture", "@quality", "-", "screenshot=Save a screenshot", "-", "reset=Reset video settings" }),
        ("_Subtitles", false, new[] { "@subtracks", "sub:next", "sub:toggle=Show subtitles", "sub:load",
            "Subtitle timing>", "sub:earlier=0.1 s earlier", "sub:later=0.1 s later", "sub:intime=Back to normal", "<", "@aisubs" }),
        ("_View", false, new[] { "panel=Playlist panel", "detach=Playlist in its own window", "@panelshows", "-", "@groupby", "Saved views>", "@views", "<",
            "Columns>", "@columns", "<", "@sort", "list:series=Comic series as one line", "Hidden groups>", "@hidden", "<", "-", "fullscreen=Fullscreen" }),
        // Shown only while reading, in place of Playback, Audio, Video and Subtitles (they do nothing on a page).
        ("_Page", false, new[] { "view:next=Next page", "view:prev=Previous page", "view:first=First page", "view:last=Last page",
            "view:goto=Go to page…", "-", "view:nextvol=Next volume", "view:prevvol=Previous volume", "-",
            "view:grid=Page grid", "view:slideshow=Slideshow", "view:faster=Slideshow faster", "view:slower=Slideshow slower", "-",
            "view:clickturn=Click the left / right half to turn pages", "view:askrate=Rating card at the end of a volume" }),
        // Three headed groups: how pages are laid out and sized, changes to the picture, and tools for the page shown.
        ("_Image", false, new[] { "#VIEW", "view:layout=1 page / 2 pages / vertical scroll", "view:shift=Move the pairs by one page",
            "view:direction=Right to left", "view:fit=Next fit mode", "view:fitback=Previous fit mode", "view:actual=Original size",
            "view:enlarge=Enlarge small pages", "Zoom>", "view:zoomin=Zoom in", "view:zoomout=Zoom out", "view:zoomfit=Zoom: fit",
            "view:keepzoom=Keep zoom when turning pages", "<", "-",
            "#PICTURE", "view:rotate=Rotate 90° right", "view:rotateleft=Rotate 90° left",
            "view:mirror=Mirror", "view:background=Next background colour", "Brightness and contrast>", "brightness:up", "brightness:down",
            "contrast:up", "contrast:down", "picture:reset", "<", "reset=Reset zoom, rotation and picture", "-",
            "#THIS PAGE", "view:select=Select tool", "view:copy=Copy the page", "view:savepage=Save the page as a file…", "view:cover=Use the page as the cover",
            "view:explorer=Show in Explorer", "view:openwith=Open with…", "view:info=Image information" }),
        ("_Rate", true, new[] { "@rate", "rate:up", "rate:down", "rate:clear", "-", "#RATE IN A ROW",
            "unrated=Unrated only (rating moves on)", "skim=Quick skim", "-", "tierhistory", "-", "coverboard", "exportimage", "tiernames" }),
        ("_Tag", true, new[] { "addtag=Add tag…", "tagpick=Quick tag (most used)", "tagsearch=Tag search (online)…", "-",
            "#FILL IN MANY FILES", "tagnames", "tagspread", "import=Folder names to tags…", "comictags=Tags from comic names and info files…", "-",
            "#KEEP TAGS TIDY", "tagmanager", "tagcleanup", "tagai" }),
        ("_Organize", true, new[] { "filters", "collections=Collections…", "-", "hold", "unhold", "-",
            "duplicates", "reorganize=Reorganize folders…" }),
        ("E_njoy", true, new[] { "home=Insight home", "-", "#ARENA", "tournament=Tournament…", "tournament:tags=Tag vs tag…", "-",
            "#TROPHY ROOM", "trophy=Hall of Fame…", "trophy:tags=Tags of the week / month…", "trophy:moves=Promotions and demotions…", "-",
            "#NUMBERS", "stats", "dashboard=Dashboard…" }),
        ("_Help", false, new[] { "finder", "shortcuts", "tour", "guide", "feedback", "about" }),
    };

    /// <summary>Right-click on the video (fullscreen and Show in Explorer are added before the last two entries).</summary>
    static readonly string[] VideoMenuLayout =
    {
        "@rate", "addtag=Add tag…", "tagsearch=Tag search online…", "moment=Mark this moment", "-",
        "Subtitles>", "@subtracks", "sub:next", "sub:toggle=Show subtitles", "sub:load", "@aisubs", "<",
        "Audio>", "@audiotracks", "audio:next", "loudnorm=Even out loudness", "mute=Mute", "<",
        "@picture", "@quality", "-", "reset=Reset video settings",
    };

    /// <summary>The menu bar is built for reading (true) or for videos (false).</summary>
    bool _menuForReader;
    static readonly string[] VideoMenus = { "_Playback", "_Audio", "_Video", "_Subtitles" }, ReaderMenus = { "_Page", "_Image" };

    /// <summary>Reading a volume shows the Page and Image menus in place of the video ones, and the other way back.</summary>
    void UpdateMenuBar()
    {
        if (_menuForReader != ReaderOpen) BuildMenuBar();
    }

    void BuildMenuBar()
    {
        MainMenu.Items.Clear();
        _menuForReader = ReaderOpen;
        var layout = MenuLayout.Where(m => !ReaderMenus.Contains(m.Header)).SelectMany(m =>
            m.Header == "_Playback" && _menuForReader ? MenuLayout.Where(r => ReaderMenus.Contains(r.Header))
            : VideoMenus.Contains(m.Header) && _menuForReader ? Enumerable.Empty<(string, bool, string[])>() : new[] { m });
        foreach (var (header, flow, items) in layout)
        {
            if (header == "_Rate" || header == "_Help")
                MainMenu.Items.Add(new Separator { Style = (Style)FindResource(ToolBar.SeparatorStyleKey), Margin = new Thickness(6, 3, 6, 3) });
            var top = new MenuItem { Header = L.T("menu." + header.Replace("_", ""), header) };
            if (flow) top.Foreground = (Brush)FindResource("AccentBrush");
            top.Items.Add(new MenuItem()); // a placeholder so the menu can open; filled in on opening
            top.SubmenuOpened += (s, e) =>
            {
                if (e.OriginalSource != s) return; // a submenu opening
                top.Items.Clear();
                FillMenu(top.Items, items);
            };
            MainMenu.Items.Add(top);
        }
    }

    void FillMenu(ItemCollection target, string[] layout)
    {
        var stack = new Stack<ItemCollection>();
        foreach (var entry in layout)
        {
            if (entry == "-") target.Add(new Separator());
            else if (entry.StartsWith('#'))
                target.Add(new MenuItem { Header = L.T("menu." + entry[1..], entry[1..]), IsEnabled = false, FontSize = 11, Foreground = (Brush)FindResource("AccentBrush") });
            else if (entry.EndsWith('>'))
            {
                var sub = new MenuItem { Header = L.T("menu." + entry[..^1], entry[..^1]) };
                target.Add(sub);
                stack.Push(target);
                target = sub.Items;
            }
            else if (entry == "<") target = stack.Pop();
            else if (entry.StartsWith('@')) FillPart(target, entry[1..]);
            else target.Add(CommandItem(entry));
        }
        // No two separators in a row, none first or last (a part may have added nothing).
        for (int i = target.Count - 1; i >= 0; i--)
            if (target[i] is Separator && (i == 0 || i == target.Count - 1 || target[i - 1] is Separator)) target.RemoveAt(i);
    }

    /// <summary>A menu entry for a command: its menu label (or its name), current key and on/off state.</summary>
    MenuItem CommandItem(string entry)
    {
        var (id, label) = entry.IndexOf('=') is var eq and > 0 ? (entry[..eq], entry[(eq + 1)..]) : (entry, null);
        var c = CommandsById[id];
        var on = c.On?.Invoke(this) == true;
        // A menu label without its own translation falls back to the translated command name, then to the English label.
        return Item(label != null ? L.T("menu." + id, L.Has("cmd." + id) ? c.Name : label) : c.Name, () => RunCommand(id), on, key: id);
    }

    void FillPart(ItemCollection items, string part)
    {
        switch (part)
        {
            case "gallery":
                if (Settings.Current.ShowGalleryOpen) items.Add(Item(L.T("menu.gallery", "Open a gallery by number or address…"), OpenGallery));
                return;
            case "recent":
                var recent = new MenuItem { Header = L.T("menu.Open recent", "Open recent") };
                AddRecentItems(recent.Items);
                recent.IsEnabled = recent.Items.Count > 0;
                items.Add(recent);
                return;
            case "repeat":
                items.Add(Item(RepeatLooks[(int)_repeat].Text, () => RunCommand("repeat"), _repeat != RepeatMode.Off, key: "repeat"));
                return;
            case "audiotracks":
                var audio = Tracks().Where(t => t.Type == "audio").ToList();
                if (audio.Count == 0) { items.Add(Item(L.T("main.menubar.(no audio tracks)", "(no audio tracks)"), () => { }, enabled: false)); items.Add(new Separator()); return; }
                foreach (var t in audio) items.Add(Item(t.Label, () => TrySet("aid", t.Id), t.Selected));
                items.Add(Item(L.T("main.menubar.No audio", "No audio"), () => TrySet("aid", "no"), !audio.Any(t => t.Selected)));
                items.Add(new Separator());
                return;
            case "subtracks":
                var subs = Tracks().Where(t => t.Type == "sub").ToList();
                foreach (var t in subs) items.Add(Item(t.Label, () => TrySet("sid", t.Id), t.Selected));
                items.Add(Item(L.T("main.menubar.Off", "Off"), () => TrySet("sid", "no"), !subs.Any(t => t.Selected)));
                items.Add(new Separator());
                return;
            case "aisubs":
                var holder = new MenuItem();
                AddAiSubtitleItems(holder);
                foreach (var child in holder.Items.Cast<object>().ToList()) { holder.Items.Remove(child); items.Add(child); }
                return;
            case "picture": AddPictureItems(items); return;
            case "quality": AddQualityItems(items); return;
            case "groupby":
                items.Add(Item(L.T("main.menubar.Switch list view (tiers / folders / tags)", "Switch list view (tiers / folders / tags)"), () => RunCommand("view"), key: "view"));
                var groupBy = new MenuItem { Header = L.T("menu.Group by", "Group by") };
                Playlist.AddGroupingItems(groupBy.Items);
                items.Add(groupBy);
                return;
            case "views": Playlist.AddViewItems(items); return;
            case "panelshows":
                var shows = new MenuItem { Header = L.T("main.menubar.Panel shows", "Panel shows") };
                shows.Items.Add(Item(L.T("main.menubar.Playlist", "Playlist"), () => Playlist.ShowInsight(false), !Playlist.InsightShown));
                shows.Items.Add(Item(L.T("main.menubar.Insight", "Insight"), () => Playlist.ShowInsight(true), Playlist.InsightShown));
                items.Add(shows);
                return;
            case "columns": Playlist.AddColumnItems(items); return;
            case "sort":
                var sort = Playlist.SortMenu();
                sort.Icon = null; // the menu bar has no icons
                items.Add(sort);
                return;
            case "hidden": Playlist.AddHiddenItems(items); return;
            case "rate":
                var rate = new MenuItem { Header = L.T("main.menubar.Rate", "Rate") };
                foreach (var t in Config.Tiers) rate.Items.Add(Item(L.F("main.menubar.Rate {}", "Rate {0}", t.Label), () => RunCommand($"rate:{t.Stars}"), key: $"rate:{t.Stars}"));
                items.Add(rate);
                return;
        }
    }
}
