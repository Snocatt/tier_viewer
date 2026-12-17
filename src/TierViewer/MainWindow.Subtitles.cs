using System.Globalization;
using System.IO;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>AI subtitles: Japanese transcript (Whisper), then Korean and English translations (AI), saved
/// beside the video as name.ja.srt / name.ko.srt / name.en.srt. One job at a time, in the background.
/// The language shown is translated while Whisper is still listening, 20 lines at a time, and the subtitle
/// file is reloaded after each batch, so the start of the video has subtitles within a minute or two.</summary>
public partial class MainWindow
{
    internal static readonly (string Lang, string Label)[] SubLanguages = { ("ko", L.T("main.subtitles.Korean", "Korean")), ("en", L.T("main.subtitles.English", "English")), ("ja", L.T("main.subtitles.Japanese", "Japanese")) };

    void AddAiSubtitleItems(MenuItem subs)
    {
        var size = new MenuItem { Header = L.T("main.subtitles.Subtitle size", "Subtitle size") };
        size.Items.Add(Item(L.T("main.subtitles.Bigger", "Bigger"), () => RunCommand("sub:bigger"), key: "sub:bigger"));
        size.Items.Add(Item(L.T("main.subtitles.Smaller", "Smaller"), () => RunCommand("sub:smaller"), key: "sub:smaller"));
        size.Items.Add(Item(L.F("main.subtitles.Normal size (now {}%)", "Normal size (now {0:0}%)", Settings.Current.SubtitleScale * 100), () => SetSubtitleScale(1)));
        size.Items.Add(new Separator());
        size.Items.Add(Item(L.T("main.subtitles.Grow and shrink with the window", "Grow and shrink with the window"), () =>
        {
            Settings.Current.SubtitleAutoSize = !Settings.Current.SubtitleAutoSize;
            Settings.Current.Save();
            ApplySubtitleLook();
            Osd(Settings.Current.SubtitleAutoSize ? L.T("main.subtitles.Subtitles follow the window size", "Subtitles follow the window size") : L.T("main.subtitles.Subtitles keep one size", "Subtitles keep one size"));
        }, Settings.Current.SubtitleAutoSize));
        subs.Items.Add(size);

        subs.Items.Add(new Separator());
        // The work itself runs in the background worker; these only put videos on its list and show how it goes.
        var queue = SubtitleQueue.Read();
        var mine = _current is { IsOnline: false } cur ? queue.Items.FirstOrDefault(i => string.Equals(i.Video, cur.FullPath, StringComparison.OrdinalIgnoreCase)) : null;
        var status = SubtitleQueue.Status();
        if (mine is { State: "working" or "waiting" })
            subs.Items.Add(Item(mine.State == "working" ? L.F("main.subtitles.AI subtitles for this video: {}", "AI subtitles for this video: {0}", status?.Text.Split(" · ")[0] ?? "starting") : L.T("main.subtitles.AI subtitles for this video: waiting in the list", "AI subtitles for this video: waiting in the list"),
                ShowSubtitleHelper));
        else
            subs.Items.Add(Item(_current is { IsOnline: false } c && SubtitleWork.Find(c.FullPath) is { } work
                    ? L.F("main.subtitles.Go on with AI subtitles for this video ({})", "Go on with AI subtitles for this video ({0})", (work.State.HeardDone ? "heard, translating" : $"heard {work.HeardPercent()}%"))
                    : L.T("main.subtitles.Make AI subtitles for this video", "Make AI subtitles for this video"), MakeAiSubtitles,
                enabled: _current is { IsOnline: false }));
        int waiting = queue.Items.Count(i => i.State is "waiting" or "working");
        subs.Items.Add(Item(waiting > 0 ? L.F("main.subtitles.AI subtitle helper… ({} in the list)", "AI subtitle helper… ({0} in the list)", waiting) : L.T("main.subtitles.AI subtitle helper…", "AI subtitle helper…"), ShowSubtitleHelper));
        var show = new MenuItem { Header = L.T("main.subtitles.Show AI subtitles in", "Show AI subtitles in") };
        foreach (var (lang, label) in SubLanguages)
            show.Items.Add(Item(label, () => ShowSubtitleLanguage(lang), Settings.Current.SubtitleShow == lang));
        subs.Items.Add(show);
    }

    /// <summary>Preferred subtitle language (mpv picks that track when a file opens; Japanese is the fallback) and size.</summary>
    void ApplySubtitleLanguage()
    {
        TrySet("slang", Settings.Current.SubtitleShow == "ja" ? "ja,jpn" : Settings.Current.SubtitleShow + ",ja,jpn");
        ApplySubtitleLook();
    }

    void ApplySubtitleLook()
    {
        TrySet("sub-scale", Settings.Current.SubtitleScale.ToString("0.##", CultureInfo.InvariantCulture));
        TrySet("sub-scale-by-window", Settings.Current.SubtitleAutoSize ? "yes" : "no");
    }

    void SetSubtitleScale(double scale)
    {
        Settings.Current.SubtitleScale = Math.Round(Math.Clamp(scale, 0.3, 3), 2);
        Settings.Current.Save();
        ApplySubtitleLook();
        Osd(L.F("main.subtitles.Subtitle size: {}%", "Subtitle size: {0:0}%", Settings.Current.SubtitleScale * 100));
    }

    void StepSubtitleScale(int dir) => SetSubtitleScale(Settings.Current.SubtitleScale + dir * 0.1);

    void ShowSubtitleLanguage(string lang)
    {
        Settings.Current.SubtitleShow = lang;
        Settings.Current.Save();
        ApplySubtitleLanguage();
        if (_current is { IsOnline: false } item && File.Exists(Srt.PathFor(item.FullPath, lang))) ShowSrt(Srt.PathFor(item.FullPath, lang), true);
    }

    /// <summary>Load a subtitle file, or reload it when it is already a track (it grew since).</summary>
    void ShowSrt(string path, bool select)
    {
        if (_mpv == null) return;
        try
        {
            int count = int.TryParse(_mpv.GetString("track-list/count"), out var c) ? c : 0;
            for (int i = 0; i < count; i++)
                if (_mpv.GetString($"track-list/{i}/type") == "sub" &&
                    string.Equals(Path.GetFullPath(_mpv.GetString($"track-list/{i}/external-filename") ?? "x:"), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                {
                    var id = _mpv.GetString($"track-list/{i}/id") ?? "";
                    _mpv.Command("sub-reload", id);
                    if (select) TrySet("sid", id);
                    return;
                }
            _mpv.Command("sub-add", path, select ? "select" : "auto");
        }
        catch (Exception) { }
    }

    /// <summary>Put this video on the AI subtitle list with the languages and speed last used; the background worker does the rest.</summary>
    void MakeAiSubtitles()
    {
        if (_current is { IsOnline: false } item) QueueSubtitles(new[] { item });
    }

    /// <summary>Put videos on the AI subtitle list (from the list's right-click menu, a group, or the playing video).
    /// Videos that have all their subtitle files already are left out.</summary>
    void QueueSubtitles(IReadOnlyList<MediaItem> items)
    {
        if (!WhisperReady()) return;
        var langs = Settings.Current.SubtitleLanguages.ToList();
        var files = langs.Prepend("ja").ToList();
        var local = items.Where(i => !i.IsOnline && !i.IsVolume && File.Exists(i.FullPath)).ToList();
        var todo = local.Where(i => !files.All(l => File.Exists(Srt.PathFor(i.FullPath, l)))).ToList();
        // Some have them already: offer to make those again (Sean: otherwise the only way was deleting files by hand).
        var made = local.Except(todo).ToList();
        if (made.Count > 0 && System.Windows.MessageBox.Show(this,
                made.Count == 1
                    ? L.F("subs.redo.one", "\"{0}\" has AI subtitles already.\n\nMake them again? The old subtitle files go to the Recycle Bin.", Path.GetFileName(made[0].FullPath))
                    : L.F("subs.redo.many", "{0} of these videos have AI subtitles already.\n\nMake them again? The old subtitle files go to the Recycle Bin.\nNo = only the videos without subtitles.", made.Count),
                L.T("subs.redo.title", "AI subtitles"), System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) == System.Windows.MessageBoxResult.Yes)
        {
            foreach (var i in made) SubtitleQueue.DeleteSubtitles(i.FullPath);
            todo = local;
        }
        if (todo.Count == 0)
        {
            Osd(local.Count == 0 ? L.T("main.subtitles.AI subtitles: no video file to work on", "AI subtitles: no video file to work on") : local.Count == 1 ? L.T("main.subtitles.AI subtitles: this video has its subtitles alrea", "AI subtitles: this video has its subtitles already") : L.F("main.subtitles.AI subtitles: all {} videos have their subtitles", "AI subtitles: all {0} videos have their subtitles already", local.Count));
            return;
        }
        SubtitleQueue.Add(todo.Select(i => i.FullPath), langs, Settings.Current.WhisperBatch);
        SubtitleQueue.StartWorker();
        UpdateSubtitleActivity();
        Osd(L.F("main.subtitles.AI subtitles: {} added to the list", "AI subtitles: {0} added to the list", (todo.Count == 1 ? Path.GetFileName(todo[0].FullPath) : todo.Count + " videos")) +
            (local.Count > todo.Count ? L.F("main.subtitles.({} have subtitles already)", " ({0} have subtitles already)", local.Count - todo.Count) : ""));
    }

    /// <summary>Delete the AI subtitles of videos (to the Recycle Bin), after asking.</summary>
    void DeleteSubtitles(IReadOnlyList<MediaItem> items)
    {
        var with = items.Where(i => !i.IsOnline && SubtitleQueue.HasSubtitles(i.FullPath)).ToList();
        if (with.Count == 0) { Osd(L.T("subs.delete.none", "AI subtitles: none to delete")); return; }
        var ask = with.Count == 1
            ? L.F("subs.delete.one", "Delete the subtitles of \"{0}\"?\n\nThe .ja / .ko / .en .srt files beside it go to the Recycle Bin.", Path.GetFileName(with[0].FullPath))
            : L.F("subs.delete.many", "Delete the subtitles of {0} videos?\n\nThe .ja / .ko / .en .srt files beside them go to the Recycle Bin.", with.Count);
        if (System.Windows.MessageBox.Show(this, ask, L.T("subs.delete.title", "Delete AI subtitles"), System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
        int files = with.Sum(i => SubtitleQueue.DeleteSubtitles(i.FullPath));
        if (_current is { } cur && with.Contains(cur)) try { _mpv.Command("sub-remove"); } catch (Exception) { }
        UpdateSubtitleActivity();
        Osd(L.F("subs.delete.done", "AI subtitles: {0} files moved to the Recycle Bin", files));
    }

    bool WhisperReady()
    {
        if (Whisper.Find() != null) return true;
        System.Windows.MessageBox.Show(this,
            L.T("main.subtitles.The speech recognition engine is not installed.", "The speech recognition engine is not installed.\n\nPut Faster-Whisper-XXL (github.com/Purfview/whisper-standalone-win) in\n") +
            Path.Combine(OnlineTools.UserDir, "Faster-Whisper-XXL"), L.T("main.subtitles.AI subtitles", "AI subtitles"));
        return false;
    }

    SubtitleQueueWindow? _subWindow;

    void ShowSubtitleHelper()
    {
        if (!WhisperReady()) return;
        _subFinished = false;
        UpdateSubtitleActivity();
        if (_subWindow != null) { _subWindow.Activate(); return; }
        _subWindow = new SubtitleQueueWindow(_current, Playlist.SelectedFiles(), Playlist.MatchingItems()) { Owner = this };
        _subWindow.Closed += (_, _) => _subWindow = null;
        _subWindow.Show();
    }


    System.Windows.Threading.DispatcherTimer? _subTimer;
    readonly Dictionary<string, DateTime> _subSeen = new(StringComparer.OrdinalIgnoreCase);
    string _subWas = "";
    bool _subFinished;

    /// <summary>Every 2 s (the worker may be started from here, from the tray icon's helper, or be left from an earlier
    /// run): keep the button in the top row up to date, load or reload the playing video's subtitle files as they
    /// grow, and say so when a video is finished.</summary>
    void WatchSubtitleWork()
    {
        _subTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(2), System.Windows.Threading.DispatcherPriority.Background, (_, _) =>
        {
            var status = SubtitleQueue.Status();
            var now = status?.Video ?? "";
            if (_subWas != "" && !string.Equals(_subWas, now, StringComparison.OrdinalIgnoreCase))
            {
                var done = SubtitleQueue.Read().Items.FirstOrDefault(i => string.Equals(i.Video, _subWas, StringComparison.OrdinalIgnoreCase));
                if (done != null && done.State != "working")
                    Osd(L.F("main.subtitles.AI subtitles {}: {} ({})", "AI subtitles {0}: {1} ({2})", (done.State == "done" ? "done" : done.State == "stopped" ? "stopped" : "not finished"), Path.GetFileName(_subWas), done.Message));
                if (now == "") _subFinished = true;
            }
            _subWas = now;
            UpdateSubtitleActivity();
            ShowWorkSubtitles();
        }, Dispatcher);
        _subTimer.Start();
    }

    /// <summary>The activity chip: shown while AI subtitles are being made (what the worker is
    /// doing, how many wait) and after the list is finished until it is clicked; a click opens the helper.</summary>
    void UpdateSubtitleActivity()
    {
        var queue = SubtitleQueue.Read();
        var working = queue.Items.FirstOrDefault(i => i.State == "working");
        int waiting = queue.Items.Count(i => i.State == "waiting");
        if (working == null && waiting == 0)
        {
            SetActivity("subs", _subFinished ? L.T("main.subtitles.AI subtitles: finished", "AI subtitles: finished") : null, L.T("main.subtitles.Open the AI subtitle helper", "Open the AI subtitle helper"), ShowSubtitleHelper);
            return;
        }
        var text = queue.Paused ? "paused" : working == null ? "starting" : SubtitleQueue.Status()?.Text.Split(" · ")[0] ?? "starting";
        SetActivity("subs", L.T("main.subtitles.AI subtitles:", "AI subtitles: ") + text + (waiting > 0 ? $"  +{waiting}" : ""),
            (working == null ? "" : Path.GetFileName(working.Video) + "\n") + (waiting > 0 ? waiting + " waiting\n" : "") + L.T("main.subtitles.Open the AI subtitle helper", "Open the AI subtitle helper"),
            ShowSubtitleHelper);
    }

    /// <summary>Take a subtitle file out of the track list (a work file that a finished one replaces).</summary>
    void DropSrt(string path)
    {
        if (_mpv == null) return;
        try
        {
            int count = int.TryParse(_mpv.GetString("track-list/count"), out var c) ? c : 0;
            for (int i = 0; i < count; i++)
                if (_mpv.GetString($"track-list/{i}/type") == "sub" &&
                    string.Equals(Path.GetFullPath(_mpv.GetString($"track-list/{i}/external-filename") ?? "x:"), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                {
                    _mpv.Command("sub-remove", _mpv.GetString($"track-list/{i}/id") ?? "");
                    return;
                }
        }
        catch (Exception) { }
    }

    /// <summary>Show the playing video's AI subtitles: for a video still being worked on the growing files in its work
    /// folder, reloaded when they change, then the finished files beside it. (Finished files that are there when a
    /// video opens are loaded by mpv itself.)</summary>
    void ShowWorkSubtitles(bool opened = false)
    {
        if (_current is not { IsOnline: false } item) return;
        if (opened || _subShownFor != item.FullPath) { _subSeen.Clear(); _subShownFor = item.FullPath; opened = true; }
        var work = SubtitleWork.Find(item.FullPath);
        foreach (var (lang, _) in SubLanguages)
        {
            var final = Srt.PathFor(item.FullPath, lang);
            var part = work?.Path(lang);
            bool whole = File.Exists(final);
            if (whole && part != null && _subSeen.Remove(part)) DropSrt(part);
            var path = whole ? final : part != null && File.Exists(part) ? part : null;
            if (path == null) continue;
            var written = File.GetLastWriteTimeUtc(path);
            if (_subSeen.TryGetValue(path, out var seen) && seen == written) continue;
            _subSeen[path] = written;
            if (whole && opened) continue;
            ShowSrt(path, lang == Settings.Current.SubtitleShow);
        }
    }

    string _subShownFor = "";

    bool IsPlaying(string path) => string.Equals(_current?.FullPath, path, StringComparison.OrdinalIgnoreCase);
}
