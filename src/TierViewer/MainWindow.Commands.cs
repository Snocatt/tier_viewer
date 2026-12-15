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

/// <summary>RunCommand: every named command and what it does.</summary>
public partial class MainWindow
{
    // ---------------- commands ----------------

    /// <summary>Run a command on an item (default: the one playing).</summary>
    public void RunCommand(string cmd, MediaItem? target = null)
    {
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
        // In fullscreen any shortcut brings the controls back, e.g. to show a new rating.
        if (_fullscreen && cmd is not ("fullscreen" or "exitfs")) ShowOverlay();
        switch (cmd)
        {
            case "next": Step(+1); return;
            case "prev": Step(-1); return;
            case "random": SetRandom(!_random); return;
            case "unrated": SetUnratedOnly(!_unratedOnly); return;
            case "skim": SetSkim(!_skim); return;
            case "repeat": CycleRepeat(); return;
            case "view": Playlist.CycleView(); return;
            case "undo":
                if (_library?.Undo() is { } undone) Playlist.ShowCurrent(_current ?? undone);
                return;
            case "redo":
                if (_library?.Redo() is { } redone) Playlist.ShowCurrent(_current ?? redone);
                return;
            case "history": ShowHistory(); return;
            case "tagsearch": OpenTagSearch(); return;
            case "moment": AddMoment(); return;
            case "moment:remove": RemoveNearestMoment(); return;
            case "tournament": StartTournament(); return;
            case "tournament:tags": StartTournament(TournamentMode.Tags); return;
            case "import": ImportFolderTags(); return;
            case "reorganize": ReorganizeFolders(); return;
            case "fullscreen": SetFullscreen(!_fullscreen); return;
            case "exitfs": SetFullscreen(false); return;
            case "search": Playlist.FocusSearch(); return;
            case "selectall": Playlist.SelectAll(); return;
            case "reset": ResetSettings(); return;
            case "prefs": OpenPreferences(); return;
            case "openurl": AskAddress(); return;
            case "streaming": OpenCenter(); return;
            case "paste": PasteAddress(); return;
            case "shortcuts": ShowShortcuts(); return;
            case "pause": if (_current == null) PlayFirst(); else if (_stopped) ResumeAfterStop(); else _mpv?.Command("cycle", "pause"); return;
            case "stop": Stop(); return;
            case "panic": Panic(); return;
            case "mute": TryCycle("mute"); return;
            case "speed:up": StepSpeed(+1); return;
            case "speed:down": StepSpeed(-1); return;
            case "speed:reset": TrySet("speed", "1"); Osd("Speed: 1\u00D7"); return;
            case "frame:next": try { _mpv?.Command("frame-step"); } catch { } return;
            case "frame:prev": try { _mpv?.Command("frame-back-step"); } catch { } return;
            case "chapter:prev": StepChapter(-1); return;
            case "chapter:next": StepChapter(+1); return;
            case "audio:next": NextTrack("aid", "Audio"); return;
            case "sub:next": NextTrack("sid", "Subtitles"); return;
            case "sub:toggle": ToggleSubtitles(); return;
            case "sub:bigger": StepSubtitleScale(1); return;
            case "sub:smaller": StepSubtitleScale(-1); return;
            case "loudnorm": ToggleLoudnorm(); return;
            case "aspect": NextAspect(); return;
            case "zoom:in": ZoomBy(+0.1); return;
            case "zoom:out": ZoomBy(-0.1); return;
            case "zoom:reset": ResetZoom(); return;
            case "rotate": RotateBy(90); return;
            case "contrast:down": StepPicture("contrast", -5); return;
            case "contrast:up": StepPicture("contrast", +5); return;
            case "brightness:down": StepPicture("brightness", -5); return;
            case "brightness:up": StepPicture("brightness", +5); return;
            case "picture:reset": TrySet("brightness", "0"); TrySet("contrast", "0"); Osd("Brightness and contrast: reset"); return;
            case "seek:back": SeekBy(-Settings.Current.SeekStep); return;
            case "seek:fwd": SeekBy(Settings.Current.SeekStep); return;
            case "seek:back-long": SeekBy(-Settings.Current.SeekStepLong); return;
            case "seek:fwd-long": SeekBy(Settings.Current.SeekStepLong); return;
            case "seek:back-huge": SeekBy(-Settings.Current.SeekStepHuge); return;
            case "seek:fwd-huge": SeekBy(Settings.Current.SeekStepHuge); return;
            case "volume:up": VolumeSlider.Value = Math.Min(VolumeSlider.Maximum, VolumeSlider.Value + 5); Osd($"Volume {VolumeSlider.Value:0}"); return;
            case "volume:down": VolumeSlider.Value = Math.Max(0, VolumeSlider.Value - 5); Osd($"Volume {VolumeSlider.Value:0}"); return;
            case "filters": Playlist.OpenFilterMenu(); return;
            case "collections": ShowCollections(); return;
            case "home": ToggleHome(); return;
            case "trophy": ShowTrophyRoom(TrophyRoomWindow.HallOfFame); return;
            case "trophy:tags": ShowTrophyRoom(TrophyRoomWindow.Tags); return;
            case "trophy:moves": ShowTrophyRoom(TrophyRoomWindow.Moves); return;
            case "dashboard": ShowDashboard(); return;
            case "tagpick": StartTagPick(); return;
            case "group:first": JumpInGroup(first: true); return;
            case "group:last": JumpInGroup(first: false); return;
            case "rate:up": StepTier(item, +1); return;
            case "rate:down": StepTier(item, -1); return;
            case "tierhistory":
                if (item == null) { Osd("Play or pick a file first"); return; }
                new TierHistoryWindow(item) { Owner = this }.ShowDialog();
                return;
        }
        if (_library == null || item == null) { Osd("Play something first"); return; }

        if (cmd == "rate:clear") _library.Rate(item, null);
        else if (cmd.StartsWith("rate:")) _library.Rate(item, int.Parse(cmd[5..]));
        if (cmd.StartsWith("rate:") && cmd != "rate:clear") AfterRating(item);
        else if (cmd.StartsWith("tag:")) _library.ToggleTag(item, cmd[4..]);
        else if (cmd == "addtag") PromptTag(item);
        else if (cmd == "remove") RemoveItem(item, trash: false);
        else if (cmd == "trash") RemoveItem(item, trash: true);
    }

    /// <summary>Commands only the list menu sends; they always go through <see cref="RunOnMany"/>.</summary>
    static bool IsListOnlyCommand(string cmd) => cmd is "hold" or "unhold" || cmd.StartsWith("untag:");

    static bool IsItemCommand(string cmd) =>
        cmd.StartsWith("rate:") || cmd.StartsWith("tag:") || cmd is "addtag" or "remove" or "trash";

    /// <summary>A rating, tag or remove command on several selected files, undone as one step.</summary>
    void RunOnMany(IReadOnlyList<MediaItem> items, string cmd)
    {
        if (_library == null || items.Count == 0) return;
        var lib = _library;
        switch (cmd)
        {
            case "hold":
                var free = items.Where(i => !PlaylistView.WordMatches(i, "held")).ToList();
                if (free.Count > 0) { lib.RememberHeldFrom(free); lib.MoveToFolder(free, HoldDir!, "Moved to hold folder"); }
                return;
            case "unhold":
                foreach (var g in items.Where(i => PlaylistView.WordMatches(i, "held")).GroupBy(lib.HomeFolder))
                    lib.MoveToFolder(g.ToList(), g.Key, "Returned from hold folder");
                return;
            case "remove": RemoveItems(items, trash: false); return;
            case "source:refresh": RefreshSource(items[0]); return;
            case "trash":
                if (MessageBox.Show(this, $"Move {items.Count} files to the Recycle Bin?", AppInfo.Name,
                        MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                    RemoveItems(items, trash: true);
                return;
            case "addtag":
                var text = Dialogs.AskTag(this, $"{items.Count} files", lib.TagCounts(), Array.Empty<string>());
                if (!string.IsNullOrWhiteSpace(text)) lib.Batch("Add tag", () => { foreach (var i in items) lib.AddTags(i, text); });
                return;
        }
        if (cmd.StartsWith("untag:"))
        {
            var tag = cmd[6..];
            lib.Batch("Remove tag " + tag, () =>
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
            lib.Batch(all ? "Remove tag " + tag : "Add tag " + tag, () =>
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
            lib.Batch(delta > 0 ? "One tier up" : "One tier down", () =>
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
        if (cmd == "rate:clear") lib.Batch("Clear rating", () => { foreach (var i in items) lib.Rate(i, null); });
        else if (cmd.StartsWith("rate:") && int.TryParse(cmd[5..], out var n))
            lib.Batch("Rate " + (Config.ByStars(n)?.Label ?? n.ToString()), () => { foreach (var i in items) lib.Rate(i, n); });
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
        lib.Batch(trash ? "Recycle Bin" : "Remove from the list", () => { foreach (var i in removed) lib.Remove(i); });
        var what = removed.Count == 1 ? removed[0].Name : $"{removed.Count} files";
        Osd(error != null && removed.Count == 0 ? "Could not move to the Recycle Bin: " + error
            : (trash ? "Moved to the Recycle Bin: " : "Removed from the list: ") + what
              + (error != null ? $"  ({items.Count - removed.Count} failed: {error})" : ""));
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
        try { _mpv?.Command("show-text", text, "2000"); } catch (InvalidOperationException) { }
    }

}
