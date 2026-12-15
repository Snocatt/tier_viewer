using System.IO;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>AI subtitles: Japanese transcript (Whisper), then Korean and English translations (AI), saved
/// beside the video as name.ja.srt / name.ko.srt / name.en.srt. One job at a time, in the background.</summary>
public partial class MainWindow
{
    CancellationTokenSource? _subJob;
    string _subJobState = "";

    static readonly (string Lang, string Label)[] SubLanguages = { ("ko", "Korean"), ("en", "English"), ("ja", "Japanese") };

    void AddAiSubtitleItems(MenuItem subs)
    {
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

    /// <summary>mpv picks the track in the preferred language when a file opens; Japanese is the fallback.</summary>
    void ApplySubtitleLanguage() => TrySet("slang", Settings.Current.SubtitleShow == "ja" ? "ja,jpn" : Settings.Current.SubtitleShow + ",ja,jpn");

    void ShowSubtitleLanguage(string lang)
    {
        Settings.Current.SubtitleShow = lang;
        Settings.Current.Save();
        ApplySubtitleLanguage();
        if (_current is { IsOnline: false } item && File.Exists(Srt.PathFor(item.FullPath, lang))) LoadSrt(Srt.PathFor(item.FullPath, lang), true);
    }

    void LoadSrt(string path, bool select)
    {
        try
        {
            // A track already loaded from this file is reloaded so a new version shows.
            _mpv?.Command("sub-add", path, select ? "select" : "auto");
        }
        catch (Exception) { }
    }

    async void MakeAiSubtitles()
    {
        if (_current is not { IsOnline: false } item || _subJob != null) return;
        var video = item.FullPath;
        var name = Path.GetFileName(video);
        var ja = Srt.PathFor(video, "ja");
        if (!File.Exists(ja) && Whisper.Find() == null)
        {
            System.Windows.MessageBox.Show(this,
                "The speech recognition engine is not installed.\n\nPut Faster-Whisper-XXL (github.com/Purfview/whisper-standalone-win) in\n" +
                Path.Combine(OnlineTools.UserDir, "Faster-Whisper-XXL"), "AI subtitles");
            return;
        }
        var client = Ai.For("subtitles");
        var cts = _subJob = new CancellationTokenSource();
        var report = new List<string>();
        try
        {
            if (!File.Exists(ja))
            {
                _subJobState = "listening 0%";
                Osd("AI subtitles: listening to " + name + "…");
                var err = await Task.Run(() => Whisper.TranscribeAsync(video, ja,
                    new Progress<int>(p => _subJobState = $"listening {p}%"), cts.Token));
                if (err != null) { Osd(err); return; }
                if (IsPlaying(video)) LoadSrt(ja, Settings.Current.SubtitleShow == "ja");
            }
            var cues = Srt.Read(ja);
            if (cues.Count == 0) { Osd("AI subtitles: no speech found in " + name); return; }
            report.Add($"{cues.Count} lines");
            if (client == null) { Osd("AI subtitles: Japanese only. Turn AI on in Preferences › AI to translate."); return; }
            foreach (var lang in Settings.Current.SubtitleLanguages.Where(l => l != "ja"))
            {
                var label = SubtitleTranslator.Languages.GetValueOrDefault(lang, lang);
                _subJobState = $"{label} 0%";
                Osd($"AI subtitles: translating into {label}…");
                var result = await SubtitleTranslator.TranslateAsync(cues, lang, client,
                    new Progress<(int Done, int Total)>(p => _subJobState = $"{label} {p.Done * 100 / Math.Max(1, p.Total)}%"), cts.Token);
                if (result.Kept == cues.Count) { report.Add($"{label} failed ({result.Error})"); continue; }
                var path = Srt.PathFor(video, lang);
                Srt.Write(path, result.Cues);
                report.Add(result.Kept > 0 ? $"{label}: {result.Kept} lines kept in Japanese" : label);
                if (IsPlaying(video)) LoadSrt(path, Settings.Current.SubtitleShow == lang);
            }
            Osd("AI subtitles done: " + string.Join(" · ", report));
        }
        catch (OperationCanceledException) { Osd("AI subtitles stopped"); }
        catch (Exception ex) { Osd("AI subtitles failed: " + ex.Message); }
        finally { _subJob = null; _subJobState = ""; cts.Dispose(); }
    }

    bool IsPlaying(string path) => string.Equals(_current?.FullPath, path, StringComparison.OrdinalIgnoreCase);
}
