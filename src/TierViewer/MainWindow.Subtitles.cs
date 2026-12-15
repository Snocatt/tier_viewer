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
            subs.Items.Add(Item("Make AI subtitles (Japanese → Korean, English)", MakeAiSubtitles,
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
        var ja = Srt.PathFor(video, "ja");
        bool listen = !File.Exists(ja);
        if (listen && Whisper.Find() == null)
        {
            System.Windows.MessageBox.Show(this,
                "The speech recognition engine is not installed.\n\nPut Faster-Whisper-XXL (github.com/Purfview/whisper-standalone-win) in\n" +
                Path.Combine(OnlineTools.UserDir, "Faster-Whisper-XXL"), "AI subtitles");
            return;
        }
        var client = Ai.For("subtitles");
        var cts = _subJob = new CancellationTokenSource();
        var ct = cts.Token;
        var heard = new List<Cue>();
        Task<string?>? listening = null;
        int heardPercent = 0;
        var report = new List<string>();
        try
        {
            if (listen)
            {
                Osd("AI subtitles: listening to " + name + "…");
                listening = Task.Run(() => Whisper.TranscribeAsync(video, ja, item.Duration,
                    cue => { lock (heard) heard.Add(cue); }, new Progress<int>(p => heardPercent = p), ct));
            }
            else heard.AddRange(Srt.Read(ja));

            // The language on screen first, while Whisper is still listening; then the others.
            var langs = Settings.Current.SubtitleLanguages.Where(l => l != "ja").ToList();
            if (client == null) langs.Clear();
            var show = Settings.Current.SubtitleShow;
            langs = langs.OrderByDescending(l => l == show).ToList();
            if (show == "ja" && listen) langs.Insert(0, "ja");

            foreach (var lang in langs)
            {
                var label = SubLanguages.FirstOrDefault(s => s.Lang == lang).Label ?? lang;
                var path = Srt.PathFor(video, lang);
                var output = new List<Cue>();
                int kept = 0, next = 0;
                string? error = null;
                while (true)
                {
                    bool heardAll = listening == null || listening.IsCompleted;
                    List<Cue> source;
                    lock (heard) source = heard.ToList();
                    if (next >= source.Count && heardAll) break;
                    int n = Math.Min(SubtitleTranslator.BatchSize, source.Count - next);
                    if (n <= 0 || (n < SubtitleTranslator.BatchSize && !heardAll))
                    {
                        _subJobState = $"listening {heardPercent}%, {label} {output.Count} lines";
                        await Task.Delay(1000, ct);
                        continue;
                    }
                    Dictionary<int, string> lines;
                    if (lang == "ja") (lines, error) = (Enumerable.Range(next, n).ToDictionary(i => i, i => source[i].Text), null);
                    else
                    {
                        (lines, error) = await SubtitleTranslator.TranslateBatchAsync(source, next, n, lang, client!, ct);
                        // The very first batch got nothing back: the AI is not reachable, skip this language.
                        if (next == 0 && lines.Count == 0 && error != null && error != "blocked") { kept = -1; break; }
                    }
                    for (int i = next; i < next + n; i++)
                    {
                        if (!lines.TryGetValue(i, out var text)) { text = source[i].Text; kept++; }
                        output.Add(new Cue { Start = source[i].Start, End = source[i].End, Text = text });
                    }
                    next += n;
                    Srt.Write(path, output);
                    if (IsPlaying(video)) ShowSrt(path, lang == show);
                    _subJobState = listening is { IsCompleted: false } ? $"listening {heardPercent}%, {label} {output.Count} lines" : $"{label} {next * 100 / Math.Max(1, source.Count)}%";
                }
                report.Add(kept < 0 ? $"{label} failed ({error})" : kept > 0 ? $"{label}: {kept} lines kept in Japanese" : label);
            }

            if (listening != null)
            {
                _subJobState = $"listening {heardPercent}%";
                var err = await listening;
                if (err != null && heard.Count == 0) { Osd(err); return; }
                // The lines as they came in are the ones the translations follow.
                if (heard.Count > 0) Srt.Write(ja, heard);
                if (IsPlaying(video) && File.Exists(ja)) ShowSrt(ja, show == "ja");
            }
            if (heard.Count == 0) { Osd("AI subtitles: no speech found in " + name); return; }
            report.Insert(0, $"{heard.Count} lines");
            if (client == null) report.Add("Japanese only: turn AI on in Preferences › AI to translate");
            Osd("AI subtitles done: " + string.Join(" · ", report));
        }
        catch (OperationCanceledException) { Osd("AI subtitles stopped"); }
        catch (Exception ex) { Osd("AI subtitles failed: " + ex.Message); }
        finally { _subJob = null; _subJobState = ""; cts.Dispose(); }
    }

    bool IsPlaying(string path) => string.Equals(_current?.FullPath, path, StringComparison.OrdinalIgnoreCase);
}
