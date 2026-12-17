using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace TierViewer;

/// <summary>Preferences › Subtitles: how AI subtitles show, and how they are made (languages, models, speed, GPU limit).</summary>
public sealed partial class PreferencesWindow
{
    static readonly int[] SubSizes = { 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150, 175, 200, 250, 300 };
    static readonly string[] WhisperModels = { "large-v2", "large-v3", "large-v3-turbo", "medium" };

    readonly ComboBox _subShow = Choice(160, MainWindow.SubLanguages.Select(l => l.Label),
        Array.FindIndex(MainWindow.SubLanguages, l => l.Lang == Settings.Current.SubtitleShow));
    readonly int _subSizeStart = NearestSize(Settings.Current.SubtitleScale);
    readonly ComboBox _subSize = Choice(100, SubSizes.Select(p => p + "%"), NearestSize(Settings.Current.SubtitleScale));
    readonly CheckBox _subAutoSize = new() { Content = L.T("preferences.subtitles.Grow and shrink with the window", "Grow and shrink with the window"), IsChecked = Settings.Current.SubtitleAutoSize };
    readonly List<(string Lang, CheckBox Box)> _subLangs = SubtitleTranslator.Languages
        .Select(l => (l.Key, new CheckBox { Content = l.Value, IsChecked = Settings.Current.SubtitleLanguages.Contains(l.Key), Margin = new Thickness(0, 0, 14, 0) }))
        .ToList();
    readonly ComboBox _subModel = new() { Width = 220, IsEditable = true, Text = Settings.Current.AiFeatureModels.GetValueOrDefault("subtitles") ?? "" };
    readonly ComboBox _whisperModel = new() { Width = 220, IsEditable = true, Text = Settings.Current.WhisperModel };
    readonly ComboBox _whisperSpeed = Choice(300, new[] { L.T("prefs.subs.fast", "Fast (8 lines at once)"), L.T("prefs.subs.careful", "Careful (more accurate, several times slower)") },
        Settings.Current.WhisperBatch > 1 ? 0 : 1);
    readonly TextBox _gpuLimit = Num(Settings.Current.GpuTempLimit);

    static int NearestSize(double scale) =>
        Array.IndexOf(SubSizes, SubSizes.MinBy(p => Math.Abs(p - scale * 100)));

    StackPanel BuildSubtitles()
    {
        var page = new StackPanel();
        page.Children.Add(Section(L.T("preferences.subtitles.Showing", "Showing")));
        page.Children.Add(Ui.Row(L.T("preferences.subtitles.Show AI subtitles in", "Show AI subtitles in"), _subShow));
        page.Children.Add(Ui.Row(L.T("preferences.subtitles.Size", "Size"), _subSize, L.T("preferences.subtitles.Z / z change it while watching", "Z / z change it while watching")));
        page.Children.Add(Ui.Spaced(_subAutoSize));

        page.Children.Add(Section(L.T("preferences.subtitles.Making AI subtitles", "Making AI subtitles")));
        var langs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (_, box) in _subLangs) { box.Foreground = Ui.Res("TextBrush"); langs.Children.Add(box); }
        page.Children.Add(Ui.Row(L.T("preferences.subtitles.Translate into", "Translate into"), langs));
        foreach (var m in WhisperModels) _whisperModel.Items.Add(m);
        page.Children.Add(Ui.Row(L.T("preferences.subtitles.Translation model", "Translation model"), _subModel, L.T("preferences.subtitles.(empty: as on the AI page)", "(empty: as on the AI page)")));
        page.Children.Add(Ui.Row(L.T("preferences.subtitles.Listening model", "Listening model"), _whisperModel));
        page.Children.Add(Ui.Note(L.T("preferences.subtitles.Whisper model for the Japanese transcript. large", "Whisper model for the Japanese transcript. large-v2 makes up fewer lines; large-v3-turbo is faster."), bottom: 2));
        page.Children.Add(Ui.Row(L.T("preferences.subtitles.Speed", "Speed"), _whisperSpeed));
        page.Children.Add(Ui.Row(L.T("preferences.subtitles.Pause above GPU temperature", "Pause above GPU temperature"), _gpuLimit, L.T("preferences.subtitles.°C (0 = never pause)", "°C   (0 = never pause)")));
        page.Children.Add(Related(Cmd(L.T("preferences.subtitles.Open the AI subtitle helper…", "Open the AI subtitle helper…"), "subhelper"), (L.T("preferences.subtitles.AI providers and keys ›", "AI providers and keys ›"), () => ShowPage("AI"))));
        return page;
    }

    /// <summary>The translation model here and the subtitle feature's model on the AI page are one value: keep them in step.</summary>
    void LinkSubtitleModel()
    {
        var other = _aiFeatureBoxes.FirstOrDefault(f => f.Feature == "subtitles").Model;
        if (other == null) return;
        bool busy = false;
        other.TextChanged += (_, _) => { if (busy) return; busy = true; _subModel.Text = other.Text; busy = false; };
        _subModel.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) =>
        {
            if (busy) return; busy = true; other.Text = _subModel.Text; busy = false;
        }));
        _subModel.DropDownOpened += (_, _) =>
        {
            if (_subModel.Items.Count > 0 || _aiModel.Items.Count == 0) return;
            var keep = _subModel.Text;
            foreach (var m in _aiModel.Items) _subModel.Items.Add(m);
            _subModel.Text = keep;
        };
    }

    bool CheckSubtitles()
    {
        if (!TryInt(_gpuLimit, 0, 110, out _)) return Fail("Subtitles", L.T("preferences.subtitles.The GPU temperature must be a whole number from", "The GPU temperature must be a whole number from 0 to 110."));
        if (_whisperModel.Text.Trim() == "") return Fail("Subtitles", L.T("preferences.subtitles.Pick a listening model.", "Pick a listening model."));
        return true;
    }

    void SaveSubtitles(Settings s)
    {
        s.SubtitleShow = MainWindow.SubLanguages[Math.Max(0, _subShow.SelectedIndex)].Lang;
        if (_subSize.SelectedIndex != _subSizeStart) s.SubtitleScale = SubSizes[_subSize.SelectedIndex] / 100.0;
        s.SubtitleAutoSize = _subAutoSize.IsChecked == true;
        s.SubtitleLanguages = _subLangs.Where(l => l.Box.IsChecked == true).Select(l => l.Lang).ToList();
        s.WhisperModel = _whisperModel.Text.Trim();
        bool fast = _whisperSpeed.SelectedIndex == 0;
        if (fast != s.WhisperBatch > 1) s.WhisperBatch = fast ? 8 : 0;
        TryInt(_gpuLimit, 0, 110, out var limit);
        s.GpuTempLimit = limit;
    }
}
