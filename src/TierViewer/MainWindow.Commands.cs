using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace TierViewer;

/// <summary>The command table (every named command and what it does) and RunCommand.</summary>
public partial class MainWindow
{
    // ---------------- command table ----------------

    /// <summary>Menu groups a command belongs to (the menu bar of the UX plan). Not shown yet.</summary>
    public static class Groups
    {
        public const string File = "File", Edit = "Edit", Playback = "Playback", Audio = "Audio", Video = "Video",
            Subtitles = "Subtitles", View = "View", Rate = "Rate", Tag = "Tag", Organize = "Organize", Enjoy = "Enjoy", Help = "Help",
            Viewer = "Viewer";
    }

    static string[] Ks(params string[] keys) => keys;
    static Hotkeys.Command Cmd(string id, string name, string group, string[] keys, Action<MainWindow> run, Func<MainWindow, bool>? on = null) =>
        new(id, name, group, keys, (w, _) => run(w), On: on);
    /// <summary>A command on the target file (or none: the method deals with that itself).</summary>
    static Hotkeys.Command Cmd(string id, string name, string group, string[] keys, Action<MainWindow, MediaItem?> run) =>
        new(id, name, group, keys, run);
    /// <summary>A command that needs a library and a file; without one it says "Play something first".</summary>
    static Hotkeys.Command ItemCmd(string id, string name, string group, string[] keys, Action<MainWindow, MediaItem> run) =>
        new(id, name, group, keys, (w, i) => run(w, i!), NeedsItem: true);

    /// <summary>
    /// Every fixed command: id, name, menu group, default keys, what it does. This is the one place commands are
    /// defined; keys, menus and buttons all run them by id. The order is the Preferences order. Rating and quick-tag
    /// commands are added from the tier / tag settings (<see cref="Hotkeys.All"/>).
    /// </summary>
    internal static readonly Hotkeys.Command[] CommandTable =
    {
        Cmd("pause", "Play / pause", Groups.Playback, Ks("SPACE", "KP0"), w => w.TogglePause()),
        Cmd("stop", "Stop (clear the screen)", Groups.Playback, Ks("q"), w => w.Stop()),
        Cmd("panic", "Boss key: pause, mute and minimize", Groups.Playback, Ks("b"), w => w.Panic()),
        Cmd("mute", "Mute on / off", Groups.Audio, Ks("m"), w => w.TryCycle("mute")),
        Cmd("seek:back", "Seek back (short)", Groups.Playback, Ks("LEFT"), w => w.SeekBy(-Settings.Current.SeekStep)),
        Cmd("seek:fwd", "Seek forward (short)", Groups.Playback, Ks("RIGHT"), w => w.SeekBy(Settings.Current.SeekStep)),
        Cmd("seek:back-long", "Seek back (long)", Groups.Playback, Ks("Shift+LEFT"), w => w.SeekBy(-Settings.Current.SeekStepLong)),
        Cmd("seek:fwd-long", "Seek forward (long)", Groups.Playback, Ks("Shift+RIGHT"), w => w.SeekBy(Settings.Current.SeekStepLong)),
        Cmd("seek:back-huge", "Seek back (very long)", Groups.Playback, Ks("RCtrl+LEFT"), w => w.SeekBy(-Settings.Current.SeekStepHuge)),
        Cmd("seek:fwd-huge", "Seek forward (very long)", Groups.Playback, Ks("RCtrl+RIGHT"), w => w.SeekBy(Settings.Current.SeekStepHuge)),
        Cmd("volume:up", "Volume up", Groups.Audio, Ks("UP", "KP_ADD"), w => w.StepVolume(+5)),
        Cmd("volume:down", "Volume down", Groups.Audio, Ks("DOWN", "KP_SUBTRACT"), w => w.StepVolume(-5)),
        Cmd("speed:down", "Slower", Groups.Playback, Ks("["), w => w.StepSpeed(-1)),
        Cmd("speed:up", "Faster", Groups.Playback, Ks("]"), w => w.StepSpeed(+1)),
        Cmd("speed:reset", "Normal speed", Groups.Playback, Ks("BS"), w => { w.TrySet("speed", "1"); w.Osd(L.T("main.commands.Speed: 1u00D7", "Speed: 1\u00D7")); }),
        Cmd("frame:prev", "Previous frame (pauses)", Groups.Playback, Ks(","), w => w.MpvCommand("frame-back-step")),
        Cmd("frame:next", "Next frame (pauses)", Groups.Playback, Ks("."), w => w.MpvCommand("frame-step")),
        Cmd("chapter:prev", "Previous chapter", Groups.Playback, Ks("Shift+PGUP"), w => w.StepChapter(-1)),
        Cmd("chapter:next", "Next chapter", Groups.Playback, Ks("Shift+PGDWN"), w => w.StepChapter(+1)),
        Cmd("audio:next", "Next audio track", Groups.Audio, Ks("y"), w => w.NextTrack("aid", L.T("main.commands.Audio", "Audio"))),
        Cmd("loudnorm", "Even out loudness on / off", Groups.Audio, Ks("N"), w => w.ToggleLoudnorm(), w => w.LoudnormOn),
        Cmd("sub:next", "Next subtitle track", Groups.Subtitles, Ks("x"), w => w.NextTrack("sid", L.T("main.commands.Subtitles", "Subtitles"))),
        Cmd("sub:toggle", "Subtitles on / off", Groups.Subtitles, Ks("X"), w => w.ToggleSubtitles()),
        Cmd("sub:bigger", "Bigger subtitles", Groups.Subtitles, Ks("Z"), w => w.StepSubtitleScale(1)),
        Cmd("sub:smaller", "Smaller subtitles", Groups.Subtitles, Ks("z"), w => w.StepSubtitleScale(-1)),
        Cmd("sub:earlier", "Subtitles 0.1 s earlier", Groups.Subtitles, Ks("Alt+LEFT"), w => w.StepDelay("sub-delay", -0.1)),
        Cmd("sub:later", "Subtitles 0.1 s later", Groups.Subtitles, Ks("Alt+RIGHT"), w => w.StepDelay("sub-delay", +0.1)),
        Cmd("sub:intime", "Subtitle timing: back to normal", Groups.Subtitles, Ks(), w => w.SetDelay("sub-delay", 0)),
        Cmd("audio:earlier", "Sound 0.1 s earlier", Groups.Audio, Ks(), w => w.StepDelay("audio-delay", -0.1)),
        Cmd("audio:later", "Sound 0.1 s later", Groups.Audio, Ks(), w => w.StepDelay("audio-delay", +0.1)),
        Cmd("audio:intime", "Sound timing: back to normal", Groups.Audio, Ks(), w => w.SetDelay("audio-delay", 0)),
        Cmd("screenshot", "Save a screenshot", Groups.Video, Ks("Ctrl+s"), w => w.Screenshot()),
        Cmd("abloop", "A-B loop: mark the start, mark the end, off", Groups.Playback, Ks("L"), w => w.AbLoop(), w => w.AbLoopOn),
        Cmd("aspect", "Next aspect ratio", Groups.Video, Ks("A"), w => w.NextAspect()),
        Cmd("zoom:in", "Zoom in", Groups.Video, Ks("Ctrl+="), w => w.ZoomBy(+0.1)),
        Cmd("zoom:out", "Zoom out", Groups.Video, Ks("Ctrl+-"), w => w.ZoomBy(-0.1)),
        Cmd("zoom:reset", "Reset zoom", Groups.Video, Ks("Ctrl+0"), w => w.ResetZoom()),
        Cmd("rotate", "Rotate 90°", Groups.Video, Ks("Ctrl+t"), w => w.RotateBy(90)),
        Cmd("contrast:down", "Less contrast", Groups.Video, Ks("Ctrl+1"), w => w.StepPicture("contrast", -5)),
        Cmd("contrast:up", "More contrast", Groups.Video, Ks("Ctrl+2"), w => w.StepPicture("contrast", +5)),
        Cmd("brightness:down", "Darker", Groups.Video, Ks("Ctrl+3"), w => w.StepPicture("brightness", -5)),
        Cmd("brightness:up", "Brighter", Groups.Video, Ks("Ctrl+4"), w => w.StepPicture("brightness", +5)),
        Cmd("picture:reset", "Reset brightness and contrast", Groups.Video, Ks("Ctrl+5"),
            w => { w.TrySet("brightness", "0"); w.TrySet("contrast", "0"); w.Osd(L.T("main.commands.Brightness and contrast: reset", "Brightness and contrast: reset")); }),
        Cmd("next", "Next item", Groups.Playback, Ks("n", "d", ">", "PGDWN", "KP_ENTER"), w => w.Step(+1)),
        Cmd("prev", "Previous item", Groups.Playback, Ks("p", "a", "<", "PGUP", "KP_DEC"), w => w.Step(-1)),
        Cmd("group:first", "First file of this group", Groups.Playback, Ks("HOME"), w => w.JumpInGroup(first: true)),
        Cmd("group:last", "Last file of this group", Groups.Playback, Ks("END"), w => w.JumpInGroup(first: false)),
        // Comic reader (group Viewer): these keys win while a volume is open; elsewhere they do nothing.
        Cmd("view:next", "Next page", Groups.Viewer, Ks("RIGHT", "d", "PGDWN"), w => w.TurnPage(+1)),
        Cmd("view:prev", "Previous page", Groups.Viewer, Ks("LEFT", "a", "PGUP"), w => w.TurnPage(-1)),
        Cmd("view:screendown", "Next screen (scrolls a tall page, then turns)", Groups.Viewer, Ks("SPACE", "KP0"), w => w.ScreenStep(+1)),
        Cmd("view:screenup", "Previous screen", Groups.Viewer, Ks("Shift+SPACE", "KP_DEC"), w => w.ScreenStep(-1)),
        Cmd("view:down", "Scroll down (turns at the bottom)", Groups.Viewer, Ks("DOWN"), w => w.ScreenStep(+1, 0.15)),
        Cmd("view:up", "Scroll up (turns at the top)", Groups.Viewer, Ks("UP"), w => w.ScreenStep(-1, 0.15)),
        Cmd("view:first", "First page", Groups.Viewer, Ks("HOME"), w => w.PageTo(0)),
        Cmd("view:last", "Last page", Groups.Viewer, Ks("END"), w => w.PageTo(-1)),
        Cmd("view:fwd10", "10 pages forward", Groups.Viewer, Ks("Shift+RIGHT"), w => w.PageJump(+10)),
        Cmd("view:back10", "10 pages back", Groups.Viewer, Ks("Shift+LEFT"), w => w.PageJump(-10)),
        Cmd("view:nextvol", "Next volume", Groups.Viewer, Ks("]", "KP_ENTER"), w => w.Step(+1)),
        Cmd("view:prevvol", "Previous volume", Groups.Viewer, Ks("["), w => w.Step(-1)),
        Cmd("view:layout", "1 page / 2 pages / vertical scroll", Groups.Viewer, Ks("w"), w => w.CycleLayout()),
        Cmd("view:shift", "Two pages: move the pairs by one page", Groups.Viewer, Ks("W"), w => w.ToggleShift(), w => w._view.Shift == true),
        Cmd("view:direction", "Reading direction: left to right / right to left", Groups.Viewer, Ks("y"), w => w.ToggleDirection(), w => w.Rtl),
        Cmd("view:fit", "Next fit mode (page, width, height, original)", Groups.Viewer, Ks("s"), w => w.CycleFit(+1)),
        Cmd("view:fitback", "Previous fit mode", Groups.Viewer, Ks(), w => w.CycleFit(-1)),
        Cmd("view:enlarge", "Enlarge small pages to the window", Groups.Viewer, Ks(), w => w.ToggleEnlarge(), w => Settings.Current.ReaderEnlarge),
        Cmd("view:zoomin", "Zoom in", Groups.Viewer, Ks("=", "+", "KP_ADD"), w => w.ZoomStep(+1)),
        Cmd("view:zoomout", "Zoom out", Groups.Viewer, Ks("-", "KP_SUBTRACT"), w => w.ZoomStep(-1)),
        Cmd("view:zoomfit", "Zoom: back to fit", Groups.Viewer, Ks("Ctrl+0"), w => w.ZoomTo(1)),
        Cmd("view:keepzoom", "Keep the zoom when turning pages", Groups.Viewer, Ks(), w => w.ToggleKeepZoom(), w => Settings.Current.ReaderKeepZoom),
        Cmd("view:magnify", "Magnifier (while held)", Groups.Viewer, Ks("z"), w => w.Magnify()),
        Cmd("view:rotate", "Rotate 90° (screen only)", Groups.Viewer, Ks("Ctrl+t"), w => w.RotateReader(90)),
        Cmd("view:mirror", "Mirror left ↔ right (screen only)", Groups.Viewer, Ks(), w => w.MirrorReader(), w => w._reader?.Mirrored == true),
        Cmd("view:background", "Background colour: black, gray, white, page edge", Groups.Viewer, Ks(), w => w.CycleBackground()),
        Cmd("view:askrate", "Ask for a rating at the end of a volume", Groups.Viewer, Ks(), w => w.ToggleAskRating(), w => Settings.Current.ReaderAskRating),
        Cmd("view:slideshow", "Slideshow on / off (vertical scroll: scrolls by itself)", Groups.Viewer, Ks("S"), w => w.ToggleSlideshow(), w => w._slideshow),
        Cmd("view:slower", "Slideshow slower", Groups.Viewer, Ks(","), w => w.SlidePace(-1)),
        Cmd("view:faster", "Slideshow faster", Groups.Viewer, Ks("."), w => w.SlidePace(+1)),
        Cmd("view:copy", "Copy this page's picture", Groups.Viewer, Ks("Ctrl+c"), w => w.CopyPage()),
        Cmd("view:explorer", "Show this page in Explorer", Groups.Viewer, Ks(), w => w.ShowPageInExplorer()),
        Cmd("view:cover", "Use this page as the cover", Groups.Viewer, Ks(), w => w.UsePageAsCover()),
        Cmd("view:grid", "Page grid (all pages as pictures)", Groups.Viewer, Ks("g"), w => w.TogglePageGrid()),
        Cmd("view:goto", "Go to page number…", Groups.Viewer, Ks("Ctrl+g"), w => w.GoToPage()),
        Cmd("view:clickturn", "Click the left / right half to turn pages", Groups.Viewer, Ks(), w => w.ToggleClickTurn(), w => Settings.Current.ReaderClickTurn),
        Cmd("view:select", "Select tool (every drag selects a part of the page)", Groups.Viewer, Ks(), w => w.ToggleSelectTool(), w => w._reader?.SelectTool == true),
        Cmd("view:rotateleft", "Rotate 90° left (screen only)", Groups.Viewer, Ks(), w => w.RotateReader(-90)),
        Cmd("view:actual", "Original size / fit page", Groups.Viewer, Ks(), w => w.ToggleActualSize(), w => w.ReaderReady && w.Fit == ReaderFit.Original),
        Cmd("view:savepage", "Save this page as a file…", Groups.Viewer, Ks(), w => w.SavePage()),
        Cmd("view:copypath", "Copy this page's path", Groups.Viewer, Ks(), w => w.CopyPagePath()),
        Cmd("view:openwith", "Open this page with another program…", Groups.Viewer, Ks(), w => w.OpenPageWith()),
        Cmd("view:trashpage", "Move this page to the Recycle Bin", Groups.Viewer, Ks(), w => w.TrashPage()),
        Cmd("view:info", "Image information", Groups.Viewer, Ks(), w => w.ShowPageInfo()),
        Cmd("view:fullscreen", "Fullscreen on / off (reader)", Groups.Viewer, Ks("ENTER"), w => w.SetFullscreen(!w._fullscreen)),
        Cmd("rate:up", "One tier up", Groups.Rate, Ks("Shift+UP"), (w, i) => w.StepTier(i, +1)),
        Cmd("rate:down", "One tier down", Groups.Rate, Ks("Shift+DOWN"), (w, i) => w.StepTier(i, -1)),
        Cmd("unrated", "Unrated only on / off (rating advances to the next)", Groups.Rate, Ks("U"), w => w.SetUnratedOnly(!w._unratedOnly), w => w._unratedOnly),
        Cmd("skim", "Quick skim on / off", Groups.Rate, Ks("k"), w => w.SetSkim(!w._skim), w => w._skim),
        Cmd("random", "Random mode on / off", Groups.Playback, Ks("r"), w => w.SetRandom(!w._random), w => w._random),
        Cmd("repeat", "Repeat: off / all / group / one file", Groups.Playback, Ks("l"), w => w.CycleRepeat()),
        Cmd("fullscreen", "Fullscreen on / off", Groups.View, Ks("f"), w => w.SetFullscreen(!w._fullscreen), w => w._fullscreen),
        Cmd("exitfs", "Leave fullscreen", Groups.View, Ks("ESC"), w => w.SetFullscreen(false)),
        ItemCmd("rate:clear", "Clear rating", Groups.Rate, Ks("0", "`"), (w, i) => w._library!.Rate(i, null)),
        Cmd("moment", "Mark a favourite moment (again within 2 s of one: remove it)", Groups.Playback, Ks("c", "KP_MULTIPLY"), w => w.AddMoment()),
        Cmd("moment:remove", "Remove the nearest favourite moment", Groups.Playback, Ks("C"), w => w.RemoveNearestMoment()),
        ItemCmd("addtag", "Add a tag…", Groups.Tag, Ks("t"), (w, i) => w.PromptTag(i)),
        Cmd("tagsearch", "Tag search (online database)…", Groups.Tag, Ks("e"), w => w.OpenTagSearch()),
        Cmd("comictags", "Tags from comic names and info files…", Groups.Tag, Ks(), w => w.OfferComicTags(auto: false)),
        Cmd("tierhistory", "Tier history of the file…", Groups.Rate, Ks("H"), (w, i) => w.ShowTierHistory(i)),
        Cmd("undo", "Undo", Groups.Edit, Ks("u", "Ctrl+z"), w => w.UndoStep(redo: false)),
        Cmd("redo", "Redo", Groups.Edit, Ks("Ctrl+y"), w => w.UndoStep(redo: true)),
        Cmd("tournament", "Tournament (pick the better of two)…", Groups.Enjoy, Ks("T"), w => w.StartTournament()),
        Cmd("tournament:tags", "Tournament: tag vs tag…", Groups.Enjoy, Ks(), w => w.StartTournament(TournamentMode.Tags)),
        Cmd("history", "Recent changes…", Groups.Edit, Ks("Ctrl+h"), w => w.ShowHistory()),
        ItemCmd("remove", "Remove from the list (file stays)", Groups.Edit, Ks("DEL"), (w, i) => w.RemoveItem(i, trash: false)),
        ItemCmd("trash", "Move the file to the Recycle Bin", Groups.Edit, Ks("Shift+DEL"), (w, i) => w.RemoveItem(i, trash: true)),
        ItemCmd("hold", "Move to the hold folder", Groups.Organize, Ks("W"), (w, i) => w.RunOnMany(new[] { i }, "hold")),
        ItemCmd("unhold", "Return from the hold folder", Groups.Organize, Ks(), (w, i) => w.RunOnMany(new[] { i }, "unhold")),
        Cmd("view", "Switch list view (tiers / folders / tags)", Groups.View, Ks("v"), w => w.Playlist.CycleView()),
        Cmd("sort", "Sort the list by a column…", Groups.View, Ks("o"), w => w.Playlist.ShowSortMenu()),
        Cmd("list:series", "Comic series as one line (tiers view)", Groups.View, Ks(), w => w.ToggleSeriesLines(), w => Settings.Current.SeriesCollapse),
        Cmd("search", "Search the list", Groups.Edit, Ks("/", "Ctrl+f"), w => w.Playlist.FocusSearch()),
        Cmd("selectall", "Select everything in the list", Groups.Edit, Ks("Ctrl+a"), w => w.Playlist.SelectAll()),
        Cmd("filters", "Filters and clean-up…", Groups.Organize, Ks("F"), w => w.Playlist.OpenFilterMenu()),
        Cmd("home", "Insight home screen on / off", Groups.Enjoy, Ks("i"), w => w.ToggleHome()),
        Cmd("collections", "Collections (saved filters)…", Groups.Organize, Ks("w"), w => w.ShowCollections()),
        Cmd("trophy", "Trophy Room: Hall of Fame…", Groups.Enjoy, Ks("O"), w => w.ShowTrophyRoom(TrophyRoomWindow.HallOfFame)),
        Cmd("trophy:tags", "Trophy Room: tags of the week / month…", Groups.Enjoy, Ks(), w => w.ShowTrophyRoom(TrophyRoomWindow.Tags)),
        Cmd("trophy:moves", "Trophy Room: promotions and demotions…", Groups.Enjoy, Ks(), w => w.ShowTrophyRoom(TrophyRoomWindow.Moves)),
        Cmd("dashboard", "Dashboard: tiers, favourite tags, clean-up candidates", Groups.Enjoy, Ks("D"), w => w.ShowDashboard()),
        Cmd("tagpick", "Quick tag: the 9 most used tags, then 1-9", Groups.Tag, Ks("KP_DIVIDE"), w => w.StartTagPick()),
        Cmd("import", "Folder names to tags", Groups.Tag, Ks("I"), w => w.ImportFolderTags()),
        Cmd("reorganize", "Reorganize folders by tags…", Groups.Organize, Ks("R"), w => w.ReorganizeFolders()),
        Cmd("openurl", "Open a YouTube / Dailymotion address…", Groups.File, Ks("Ctrl+l"), w => w.AskAddress()),
        Cmd("paste", "Open the address on the clipboard", Groups.File, Ks("Ctrl+v"), w => w.PasteAddress()),
        Cmd("streaming", "Streaming Center…", Groups.File, Ks("V"), w => w.OpenCenter()),
        Cmd("reset", "Reset player settings", Groups.Playback, Ks("Ctrl+r"), w => w.ResetSettings()),
        Cmd("prefs", "Preferences…", Groups.File, Ks("Ctrl+,"), w => w.OpenPreferences()),
        Cmd("finder", "Find a command…", Groups.Help, Ks("TAB", "Ctrl+p"), w => w.ShowShortcuts()),
        Cmd("shortcuts", "Keyboard shortcuts…", Groups.Help, Ks("F1"), w => w.ShowShortcuts()),
        // Menu commands without a default key (any can be given one in Preferences).
        Cmd("openfiles", "Open files…", Groups.File, Ks("Ctrl+Shift+o"), w => w.OpenFiles()),
        Cmd("openfolder", "Open folder…", Groups.File, Ks("Ctrl+o"), w => w.AskFolder()),
        Cmd("streaming:list", "Show the streaming videos in the list", Groups.File, Ks(), w => w.ShowStreaming(true)),
        Cmd("streaming:local", "Back to the folder library", Groups.File, Ks(), w => w.ShowStreaming(false)),
        Cmd("accounts", "Streaming accounts…", Groups.File, Ks(), w => new AccountsWindow { Owner = w }.ShowDialog()),
        Cmd("exit", "Exit", Groups.File, Ks(), w => w.Close()),
        Cmd("clearscope", "Play everything", Groups.Playback, Ks(), w => w.Playlist.ClearScope()),
        Cmd("sub:load", "Load a subtitle file…", Groups.Subtitles, Ks(), w => w.LoadSubtitle()),
        Cmd("panel", "Playlist panel on / off", Groups.View, Ks("Ctrl+b"), w => w.TogglePanel(), w => w.PlaylistToggle.IsChecked == true),
        Cmd("detach", "Playlist in its own window on / off", Groups.View, Ks(), w => w.ToggleDetached(), w => w._playlistWindow != null),
        Cmd("exportimage", "Export tier list image…", Groups.Rate, Ks(), w => w.ExportImage()),
        Cmd("coverboard", "Cover tier board…", Groups.Rate, Ks(), w => w.ShowCoverBoard()),
        Cmd("tiernames", "Tier in file names…", Groups.Rate, Ks(), w => w.RenameTier()),
        Cmd("tagnames", "Suggest tags from file names…", Groups.Tag, Ks(), w => w.ShowTagSuggest(TagSuggestWindow.Mode.FileNames)),
        Cmd("tagspread", "Spread names within folders…", Groups.Tag, Ks(), w => w.ShowTagSuggest(TagSuggestWindow.Mode.Spread)),
        Cmd("tagmanager", "Manage tags…", Groups.Tag, Ks(), w => w.ShowTagManager()),
        Cmd("tagcleanup", "Clean up similar tags…", Groups.Tag, Ks(), w => w.ShowTagCleanup()),
        Cmd("tagai", "Sort tags into categories with AI…", Groups.Tag, Ks(), w => w.ShowTagAi()),
        Cmd("duplicates", "Find duplicates…", Groups.Organize, Ks(), w => w.ShowDuplicates()),
        Cmd("stats", "Statistics…", Groups.Enjoy, Ks(), w => w.ShowStats()),
        Cmd("tour", "Guided tour (1 minute)", Groups.Help, Ks(), w => w.StartTour()),
        Cmd("guide", "User guide", Groups.Help, Ks(), w => w.OpenGuide()),
        Cmd("feedback", "Send feedback…", Groups.Help, Ks(), w => new FeedbackWindow { Owner = w }.ShowDialog()),
        Cmd("about", "About Tier Player", Groups.Help, Ks(), w => new AboutWindow { Owner = w }.ShowDialog()),
    };

    /// <summary>The playlist panel button, from a key or the View menu.</summary>
    void TogglePanel()
    {
        PlaylistToggle.IsChecked = PlaylistToggle.IsChecked != true;
        PlaylistToggle_Click(PlaylistToggle, new RoutedEventArgs());
    }

    static readonly Dictionary<string, Hotkeys.Command> CommandsById = CommandTable.ToDictionary(c => c.Id);

    void TogglePause()
    {
        if (_current == null) PlayFirst(); else if (_stopped) ResumeAfterStop(); else TryCycle("pause");
    }

    void StepVolume(int delta)
    {
        VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + delta, 0, VolumeSlider.Maximum);
        Osd(L.F("main.commands.Volume {}", "Volume {0:0}", VolumeSlider.Value));
    }

    void MpvCommand(string command) { try { _mpv?.Command(command); } catch { } }

    void UndoStep(bool redo)
    {
        if ((redo ? _library?.Redo() : _library?.Undo()) is { } changed) Playlist.ShowCurrent(_current ?? changed);
    }

    void ShowTierHistory(MediaItem? item)
    {
        if (item == null) { Osd(L.T("main.commands.Play or pick a file first", "Play or pick a file first")); return; }
        new TierHistoryWindow(item) { Owner = this }.ShowDialog();
    }

    // ---------------- commands ----------------

    /// <summary>Run a command on an item (default: the one playing).</summary>
    public void RunCommand(string cmd, MediaItem? target = null)
    {
        // Pictures of an opened folder volume selected in the list: the keys mean those files, never the whole folder.
        if (target == null && _tagPick == null && cmd is ("remove" or "trash") && Playlist.FocusedPages() is { Count: > 0 } pages)
        {
            if (cmd == "trash") TrashPages(pages);
            else Osd(L.T("list.pageRemove", "Pictures of a folder can't be taken out one by one (Shift+Del moves them to the Recycle Bin)"));
            return;
        }
        if (target == null && _tagPick == null && cmd is "remove" or "trash" && RemoveGroups(cmd == "trash")) return;
        if (target == null && _tagPick == null && SeriesCommand(cmd)) return;
        // Several files selected in the focused list: rating, tag and remove keys act on all of them.
        if (target == null && _tagPick == null && IsItemCommand(cmd) && Playlist.FocusedFiles() is { Count: > 1 } many)
        {
            RunOnMany(many, cmd);
            return;
        }
        var item = target ?? (cmd is "remove" or "trash" ? Playlist.FocusedItem : null) ?? _current;
        // Picking a tag (Num /): a digit picks, anything else cancels.
        if (_tagPick != null && cmd != "tagpick")
        {
            int? digit = cmd.StartsWith("digit:") ? int.Parse(cmd[6..]) : cmd.StartsWith("rate:") && int.TryParse(cmd[5..], out var r) ? Config.ByStars(r)?.Key : null;
            if (digit != null && TagPickDigit(digit.Value)) return;
            _tagPick = null;
        }
        if (cmd.StartsWith("digit:")) return;
        if (cmd.StartsWith("view:") && !ReaderOpen) return; // reader keys mean nothing elsewhere
        if (ReaderOpen && !_homeVisible && ReaderPicture(cmd)) return;
        if (ReaderOpen && !_homeVisible && VideoOnly(cmd)) return;
        // In fullscreen any shortcut brings the controls back, e.g. to show a new rating.
        if (_fullscreen && cmd is not ("fullscreen" or "exitfs")) ShowOverlay();
        var c = CommandsById.GetValueOrDefault(cmd);
        if (c?.Run != null && !c.NeedsItem) { c.Run(this, item); return; }
        if (_library == null || item == null) { Osd(L.T("main.commands.Play something first", "Play something first")); return; }
        if (c?.Run != null) c.Run(this, item);
        else if (cmd.StartsWith("rate:") && int.TryParse(cmd[5..], out var stars)) { _library.Rate(item, stars); AfterRating(item); }
        else if (cmd.StartsWith("tag:")) _library.ToggleTag(item, cmd[4..]);
    }

    /// <summary>List-menu commands that always go through <see cref="RunOnMany"/>, even for one file.</summary>
    static bool IsListOnlyCommand(string cmd) => cmd is "hold" or "unhold" || cmd.StartsWith("untag:");

    static bool IsItemCommand(string cmd) =>
        cmd.StartsWith("rate:") || cmd.StartsWith("tag:") || cmd is "addtag" or "remove" or "trash" or "hold" or "unhold";

    /// <summary>A rating, tag or remove command on several selected files, undone as one step.</summary>
    void RunOnMany(IReadOnlyList<MediaItem> items, string cmd)
    {
        if (_library == null || items.Count == 0) return;
        var lib = _library;
        switch (cmd)
        {
            case "hold":
                var free = items.Where(i => !PlaylistView.WordMatches(i, "held")).ToList();
                if (free.Count > 0) { lib.RememberHeldFrom(free); lib.MoveToFolder(free, HoldDir!, L.T("main.commands.Moved to hold folder", "Moved to hold folder")); }
                return;
            case "unhold":
                foreach (var g in items.Where(i => PlaylistView.WordMatches(i, "held")).GroupBy(lib.HomeFolder))
                    lib.MoveToFolder(g.ToList(), g.Key, L.T("main.commands.Returned from hold folder", "Returned from hold folder"));
                return;
            case "remove": RemoveItems(items, trash: false); return;
            case "source:refresh": RefreshSource(items[0]); return;
            case "trash":
                if (MessageBox.Show(this, L.F("main.commands.Move {} files to the Recycle Bin?", "Move {0} files to the Recycle Bin?", items.Count), AppInfo.Name,
                        MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                    RemoveItems(items, trash: true);
                return;
            case "addtag":
                var text = Dialogs.AskTag(this, L.F("main.commands.{} files", "{0} files", items.Count), lib.TagCounts(), Array.Empty<string>());
                if (!string.IsNullOrWhiteSpace(text)) lib.Batch(L.T("main.commands.Add tag", "Add tag"), () => { foreach (var i in items) lib.AddTags(i, text); });
                return;
        }
        if (cmd.StartsWith("untag:"))
        {
            var tag = cmd[6..];
            lib.Batch(L.T("main.commands.Remove tag", "Remove tag ") + tag, () =>
            {
                foreach (var i in items)
                    if (i.Tags.Any(t => TagDb.AsciiLower(t) == TagDb.AsciiLower(tag))) lib.ToggleTag(i, tag);
            });
            return;
        }
        if (cmd.StartsWith("tag:"))
        {
            // All have it: take it off all. Otherwise add it where it's missing.
            var tag = cmd[4..];
            bool all = items.All(i => i.Tags.Any(t => TagDb.AsciiLower(t) == TagDb.AsciiLower(tag)));
            lib.Batch(all ? L.T("main.commands.Remove tag", "Remove tag ") + tag : L.T("main.commands.Add tag#2", "Add tag ") + tag, () =>
            {
                foreach (var i in items)
                    if (all == i.Tags.Any(t => TagDb.AsciiLower(t) == TagDb.AsciiLower(tag))) lib.ToggleTag(i, tag);
            });
            return;
        }
        if (cmd is "rate:up" or "rate:down")
        {
            int delta = cmd == "rate:up" ? +1 : -1;
            var stars = Config.Tiers.Select(t => t.Stars).OrderBy(s => s).ToList();
            lib.Batch(delta > 0 ? L.T("main.commands.One tier up", "One tier up") : L.T("main.commands.One tier down", "One tier down"), () =>
            {
                foreach (var i in items)
                {
                    int? next = i.Stars is not { } now ? (delta > 0 ? stars[0] : null)
                        : delta > 0 ? stars.Where(s => s > now).Cast<int?>().Min() : stars.Where(s => s < now).Cast<int?>().Max();
                    if (next != null) lib.Rate(i, next);
                }
            });
            return;
        }
        if (cmd == "rate:clear") lib.Batch(L.T("main.commands.Clear rating", "Clear rating"), () => { foreach (var i in items) lib.Rate(i, null); });
        else if (cmd.StartsWith("rate:") && int.TryParse(cmd[5..], out var n))
            lib.Batch(L.T("main.commands.Rate", "Rate ") + (Config.ByStars(n)?.Label ?? n.ToString()), () => { foreach (var i in items) lib.Rate(i, n); });
    }

    /// <summary>
    /// Del / Shift+Del with a group header or series line selected in the list: act on every file of those groups
    /// (and any files selected beside them). Recycling a whole group always asks first. False when no group row
    /// is selected.
    /// </summary>
    bool RemoveGroups(bool trash)
    {
        if (_library == null || Playlist.FocusedGroupFiles() is not { } files) return false;
        if (files.Count == 0) { Osd(L.T("list.groupEmpty", "Nothing to remove in this group")); return true; }
        if (trash && MessageBox.Show(this, L.F("list.trashGroup", "Move all {0} files of the selected group to the Recycle Bin?", files.Count),
                AppInfo.Name, MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return true;
        RemoveItems(files, trash);
        return true;
    }

    /// <summary>Del: take the item out of the list. Shift+Del: also send the file to the Recycle Bin.</summary>
    void RemoveItem(MediaItem item, bool trash) => RemoveItems(new[] { item }, trash);

    async void RemoveItems(IReadOnlyList<MediaItem> items, bool trash)
    {
        if (_library == null) return;
        var lib = _library;
        // Online videos count too: taking out the one playing stops it, like a local file.
        bool playing = _current != null && items.Contains(_current);
        MediaItem? next = null;
        if (playing)
        {
            // The next file in the list order that isn't being removed.
            var order = Playlist.PlayOrder();
            int at = order.IndexOf(_current!);
            var gone = items;
            next = order.Skip(at + 1).Concat(order.Take(Math.Max(at, 0))).FirstOrDefault(i => !gone.Contains(i));
            // Let go of the file before it moves.
            try { _mpv?.Command("stop"); } catch { }
            _current = null;
            lib.Playing = null;
        }
        // Online videos only leave the player's list; they stay in the Streaming Center.
        var online = items.Where(i => i.IsOnline).ToList();
        if (online.Count > 0)
        {
            lib.SetListed(online, false);
            items = items.Where(i => !i.IsOnline).ToList();
            if (items.Count == 0)
            {
                Playlist.Rebuild();
                if (playing && next != null && lib.Items.Contains(next)) Play(next);
                else if (playing) { UpdateInfo(); Title = AppInfo.Name; }
                return;
            }
        }

        var removed = new List<MediaItem>();
        string? error = null;
        foreach (var item in items)
        {
            if (trash && !item.IsOnline) // an online video has no file: it just leaves the list
            {
                string? fail = null;
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    try
                    {
                        if (item.IsFolder) // a folder volume goes as a whole
                            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(item.FullPath,
                                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                        else
                            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(item.FullPath,
                                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                        fail = null;
                        break;
                    }
                    catch (Exception ex) { fail = ex.Message; await Task.Delay(200); }
                }
                if (fail != null) { error = fail; continue; }
            }
            removed.Add(item);
        }

        // The rating stays in the database, so a file restored from the Recycle Bin keeps it.
        lib.Batch(trash ? L.T("main.commands.Recycle Bin", "Recycle Bin") : L.T("main.commands.Remove from the list", "Remove from the list"), () => { foreach (var i in removed) lib.Remove(i); });
        var what = removed.Count == 1 ? removed[0].Name : L.F("main.commands.{} files", "{0} files", removed.Count);
        Osd(error != null && removed.Count == 0 ? L.T("main.commands.Could not move to the Recycle Bin:", "Could not move to the Recycle Bin: ") + error
            : (trash ? L.T("main.commands.Moved to the Recycle Bin:", "Moved to the Recycle Bin: ") : L.T("main.commands.Removed from the list:", "Removed from the list: ")) + what
              + (error != null ? L.F("main.commands.({} failed: {})", "  ({0} failed: {1})", items.Count - removed.Count, error) : ""));
        if (playing)
        {
            // A file that could not go to the Recycle Bin is still here: keep playing it.
            var failed = items.FirstOrDefault(i => !removed.Contains(i) && lib.Items.Contains(i));
            if (failed != null && items.Count == 1) Play(failed);
            else if (next != null && lib.Items.Contains(next)) Play(next);
            else { UpdateInfo(); Title = AppInfo.Name; }
        }
    }

    void Osd(string text)
    {
        StatusText.Text = text.Replace('\n', ' ');
        if (ReaderOpen && _reader != null) { _reader.ShowMode(text.Replace('\n', ' ')); return; } // mpv's picture is hidden while reading
        try { _mpv?.Command("show-text", text, "2000"); } catch (InvalidOperationException) { }
    }

}
