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
    CancellationTokenSource? _subJob;
    string _subJobState = "";

    static readonly (string Lang, string Label)[] SubLanguages = { ("ko", "Korean"), ("en", "English"), ("ja", "Japanese") };

    void AddAiSubtitleItems(MenuItem subs)
    {
        var size = new MenuItem { Header = "Subtitle size" };
        size.Items.Add(Item("Bigger", () => RunCommand("sub:bigger"), key: "sub:bigger"));
        size.Items.Add(Item("Smaller", () => RunCommand("sub:smaller"), key: "sub:smaller"));
        size.Items.Add(Item($"Normal size (now {Settings.Current.SubtitleScale * 100:0}%)", () => SetSubtitleScale(1)));
        size.Items.Add(new Separator());
        size.Items.Add(Item("Grow and shrink with the window", () =>
        {
            Settings.Current.SubtitleAutoSize = !Settings.Current.SubtitleAutoSize;
            Settings.Current.Save();
            ApplySubtitleLook();
            Osd(Settings.Current.SubtitleAutoSize ? "Subtitles follow the window size" : "Subtitles keep one size");
        }, Settings.Current.SubtitleAutoSize));
        subs.Items.Add(size);

        subs.Items.Add(new Separator());
        if (_subJob != null)
            subs.Items.Add(Item($"Stop AI subtitles ({_subJobState})", () => _subJob?.Cancel()));
        else
            subs.Items.Add(Item(_current is { IsOnline: false } cur && SubtitleWork.Find(cur.FullPath) is { } work
                    ? $"Continue AI subtitles ({(work.State.HeardDone ? "heard, translating" : $"heard {work.HeardPercent()}%")})"
                    : "Make AI subtitles (Japanese → Korean, English)", MakeAiSubtitles,
                enabled: _current is { IsOnline: false }));
        var show = new MenuItem { Header = "Show AI subtitles in" };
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
        Osd($"Subtitle size: {Settings.Current.SubtitleScale * 100:0}%");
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

    async void MakeAiSubtitles()
    {
        if (_current is not { IsOnline: false } item || _subJob != null) return;
        var video = item.FullPath;
        var name = Path.GetFileName(video);
        bool listen = SubtitleWork.Find(video) is { } w ? !w.State.HeardDone : !File.Exists(Srt.PathFor(video, "ja"));
        if (listen && Whisper.Find() == null)
        {
            System.Windows.MessageBox.Show(this,
                "The speech recognition engine is not installed.\n\nPut Faster-Whisper-XXL (github.com/Purfview/whisper-standalone-win) in\n" +
                Path.Combine(OnlineTools.UserDir, "Faster-Whisper-XXL"), "AI subtitles");
            return;
        }
        var cts = _subJob = new CancellationTokenSource();
        var show = Settings.Current.SubtitleShow;
        try
        {
            Osd("AI subtitles: " + name + "…");
            var result = await SubtitleJob.RunAsync(new SubtitleJob.Options
            {
                Video = video, Length = item.Duration, Client = Ai.For("subtitles"),
                // The language on screen first, while Whisper is still listening; then the others.
                Languages = Settings.Current.SubtitleLanguages.OrderByDescending(l => l == show).ToList(),
                Status = s => _subJobState = s, TranslateWhileListening = true,
                Wrote = (lang, path, replaces) => Dispatcher.BeginInvoke(() =>
                {
                    if (!IsPlaying(video)) return;
                    if (replaces != null) DropSrt(replaces);
                    ShowSrt(path, lang == show);
                }),
            }, cts.Token);
            Osd((result.Unfinished ? "AI subtitles not finished (run again to go on): " : "AI subtitles done: ") + result.Summary);
        }
        catch (OperationCanceledException) { Osd("AI subtitles stopped. What was made is saved; run again to go on"); }
        catch (Exception ex) { Osd("AI subtitles failed: " + ex.Message); }
        finally { _subJob = null; _subJobState = ""; cts.Dispose(); }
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
    /// <summary>A video with half-made subtitles opened: show what there is so far (the files in its work folder).</summary>
    void ShowWorkSubtitles()
    {
        if (_current is not { IsOnline: false } item || SubtitleWork.Find(item.FullPath) is not { } work) return;
        foreach (var (lang, _) in SubLanguages)
            if (File.Exists(work.Path(lang)) && !File.Exists(Srt.PathFor(item.FullPath, lang)))
                ShowSrt(work.Path(lang), lang == Settings.Current.SubtitleShow);
    }
    bool IsPlaying(string path) => string.Equals(_current?.FullPath, path, StringComparison.OrdinalIgnoreCase);
}
