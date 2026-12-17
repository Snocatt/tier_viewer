using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>Preferences › AI: provider, server, model, API key, connection test, provider per feature.</summary>
public sealed partial class PreferencesWindow
{
    readonly ComboBox _aiProvider = new() { Width = 220 };
    readonly TextBlock _aiBadge = new() { Margin = new Thickness(170, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
    readonly TextBox _aiUrl = new() { Width = 300 };
    readonly ComboBox _aiModel = new() { Width = 300, IsEditable = true };
    readonly PasswordBox _aiKey = new() { Width = 300 };
    readonly TextBlock _aiStatus = new() { Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    readonly List<(string Feature, ComboBox Box, TextBox Model)> _aiFeatureBoxes = new();
    FrameworkElement? _aiUrlRow, _aiKeyRow;
    // Edits per provider, kept while switching providers; saved on Save.
    readonly Dictionary<string, (string Url, string Model, string? Key)> _aiEdits = new();
    string _aiShown = Ai.None;

    StackPanel BuildAi()
    {
        var body = new StackPanel();
        body.Children.Add(Section(L.T("preferences.ai.Provider", "Provider")));
        body.Children.Add(Ui.Note(L.T("preferences.ai.Optional. AI sorts tags into categories and tran", "Optional. AI sorts tags into categories and translates subtitles. Ollama runs models on this PC, free and with no content limits: install it from ollama.com, then run  ollama pull gemma4:12b  (needs about 8 GB of graphics memory).")));
        foreach (var p in Ai.Providers) _aiProvider.Items.Add(p.Name);
        _aiProvider.SelectedIndex = Math.Max(0, Array.FindIndex(Ai.Providers, p => p.Id == Settings.Current.AiProvider));
        body.Children.Add(Ui.Row(L.T("preferences.ai.Provider", "Provider"), _aiProvider));
        body.Children.Add(new Border { Child = _aiBadge }); // wrapped: the search shows and hides the wrapper, the provider choice the row
        _aiUrlRow = Ui.Row(L.T("preferences.ai.Server address", "Server address"), _aiUrl);
        body.Children.Add(new Border { Child = _aiUrlRow });
        var refresh = new Button { Content = "↻", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 0, 8, 0), ToolTip = L.T("preferences.ai.Load the server's model list", "Load the server's model list") };
        refresh.Click += async (_, _) => await LoadModels(true);
        var modelRow = Ui.Row(L.T("preferences.ai.Model", "Model"), _aiModel);
        modelRow.Children.Add(refresh);
        body.Children.Add(modelRow);
        var keyRow = new StackPanel();
        keyRow.Children.Add(Ui.Row(L.T("preferences.ai.API key", "API key"), _aiKey));
        keyRow.Children.Add(new TextBlock
        {
            Text = L.T("preferences.ai.Kept in the Windows Credential Manager, not in t", "Kept in the Windows Credential Manager, not in the settings file."), Margin = new Thickness(170, 0, 0, 0),
            Foreground = Ui.MutedBrush,
        });
        _aiKeyRow = keyRow;
        body.Children.Add(new Border { Child = keyRow });
        var test = new Button { Content = L.T("preferences.ai.Test connection", "Test connection"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        test.Click += async (_, _) => await TestAi();
        body.Children.Add(test);
        body.Children.Add(_aiStatus);

        body.Children.Add(Section(L.T("preferences.ai.Provider per feature", "Provider per feature")));
        foreach (var (key, label) in Ai.Features)
        {
            var box = new ComboBox { Width = 220 };
            box.Items.Add(L.T("preferences.ai.Same as above", "Same as above"));
            foreach (var p in Ai.Providers) box.Items.Add(p.Name);
            var own = Settings.Current.AiFeatures.GetValueOrDefault(key);
            box.SelectedIndex = string.IsNullOrEmpty(own) ? 0 : 1 + Math.Max(0, Array.FindIndex(Ai.Providers, p => p.Id == own));
            var model = new TextBox { Width = 160, Margin = new Thickness(8, 0, 0, 0), Text = Settings.Current.AiFeatureModels.GetValueOrDefault(key) ?? "", ToolTip = L.T("preferences.ai.Model for this feature only (empty = the provide", "Model for this feature only (empty = the provider's model), e.g. gemma4:26b") };
            _aiFeatureBoxes.Add((key, box, model));
            body.Children.Add(Ui.Row(label, new StackPanel { Orientation = Orientation.Horizontal, Children = { box, model } }));
        }

        _aiProvider.SelectionChanged += async (_, _) => { KeepAiEdits(); ShowAiProvider(); await LoadModels(false); };
        ShowAiProvider();
        Loaded += async (_, _) => await LoadModels(false);
        body.Children.Add(Related(Cmd(L.T("preferences.ai.Sort tags into categories with AI…", "Sort tags into categories with AI…"), "tagai"), (L.T("preferences.ai.AI subtitle settings ›", "AI subtitle settings ›"), () => ShowPage("Subtitles"))));
        return body;
    }

    string AiSelected => Ai.Providers[Math.Max(0, _aiProvider.SelectedIndex)].Id;

    void KeepAiEdits()
    {
        if (_aiShown == Ai.None) return;
        var old = _aiEdits.GetValueOrDefault(_aiShown);
        _aiEdits[_aiShown] = (_aiUrl.Text.Trim(), _aiModel.Text.Trim(), _aiKey.Password.Length > 0 ? _aiKey.Password : old.Key);
    }

    void ShowAiProvider()
    {
        var id = AiSelected;
        var info = Ai.Info(id);
        _aiShown = id;
        bool on = id != Ai.None;
        _aiBadge.Text = info.Badge;
        _aiBadge.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _aiBadge.Foreground = id == "ollama" ? Brushes.LightGreen : id == "grok" ? Brushes.Khaki : Brushes.Orange;
        _aiUrlRow!.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _aiModel.IsEnabled = on;
        _aiKeyRow!.Visibility = info.NeedsKey ? Visibility.Visible : Visibility.Collapsed;
        _aiStatus.Text = "";
        if (_aiEdits.TryGetValue(id, out var e))
        {
            _aiUrl.Text = e.Url;
            _aiModel.Text = e.Model;
        }
        else
        {
            _aiUrl.Text = on ? Ai.Url(id) : "";
            _aiModel.Text = on ? Ai.Model(id) : "";
        }
        _aiKey.Password = "";
        if (info.NeedsKey)
            _aiKey.ToolTip = (e.Key ?? Secrets.Get(id)) is { Length: > 0 } ? L.T("preferences.ai.A key is saved. Type a new one to replace it.", "A key is saved. Type a new one to replace it.") : L.T("preferences.ai.No key saved yet.", "No key saved yet.");
    }

    AiClient? EditedClient()
    {
        var id = AiSelected;
        if (id == Ai.None) return null;
        var key = _aiKey.Password.Length > 0 ? _aiKey.Password : _aiEdits.GetValueOrDefault(id).Key ?? Secrets.Get(id);
        var url = string.IsNullOrWhiteSpace(_aiUrl.Text) ? Ai.Info(id).DefaultUrl : _aiUrl.Text.Trim().TrimEnd('/');
        var model = string.IsNullOrWhiteSpace(_aiModel.Text) ? Ai.Info(id).DefaultModel : _aiModel.Text.Trim();
        return id == "ollama" ? new OllamaClient(url, model) : new OpenAiClient(id, url, model, key);
    }

    /// <summary>Fill the model list from the server. Quiet = only say something when it works (automatic check on opening).</summary>
    async Task LoadModels(bool loud)
    {
        var client = EditedClient();
        if (client == null) { _aiModel.Items.Clear(); return; }
        if (!loud && Ai.Info(AiSelected).NeedsKey && client is OpenAiClient && _aiKey.Password.Length == 0 && Secrets.Get(AiSelected) == null) return;
        var shown = AiSelected;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(loud ? 20 : 4));
            var models = await client.ModelsAsync(cts.Token);
            if (shown != AiSelected) return;
            var keep = _aiModel.Text;
            _aiModel.Items.Clear();
            foreach (var m in models) _aiModel.Items.Add(m);
            _aiModel.Text = keep;
            _aiStatus.Foreground = Ui.MutedBrush;
            _aiStatus.Text = models.Count == 0 ? L.T("preferences.ai.Connected, but the server lists no models.", "Connected, but the server lists no models.")
                : L.F("preferences.ai.Connected: {} model{} available.", "Connected: {0} model{1} available.", models.Count, (models.Count == 1 ? "" : "s")) +
                  (models.Contains(keep) || keep.Length == 0 ? "" : L.F("preferences.ai.'{}' is not one of them.", " \"{0}\" is not one of them.", keep));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (shown != AiSelected) return;
            if (!loud && AiSelected == "ollama") { _aiStatus.Foreground = Brushes.Orange; _aiStatus.Text = L.T("preferences.ai.Ollama is not running on this PC (or not install", "Ollama is not running on this PC (or not installed)."); }
            else if (loud) { _aiStatus.Foreground = Brushes.Orange; _aiStatus.Text = L.T("preferences.ai.Could not reach the server:", "Could not reach the server: ") + ex.Message; }
        }
    }

    async Task TestAi()
    {
        var client = EditedClient();
        if (client == null) { _aiStatus.Text = L.T("preferences.ai.AI is off.", "AI is off."); return; }
        _aiStatus.Foreground = Ui.MutedBrush;
        _aiStatus.Text = L.F("preferences.ai.Asking {}… (a local model can take a minute to l", "Asking {0}… (a local model can take a minute to load the first time)", client.Model);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var r = await client.ChatAsync("Answer with one word.", "Say OK.", null, cts.Token);
            if (r.Ok) { _aiStatus.Foreground = Brushes.LightGreen; _aiStatus.Text = L.F("preferences.ai.Works: {} answered in {} s.", "Works: {0} answered in {1:0.0} s.", client.Model, sw.Elapsed.TotalSeconds); }
            else { _aiStatus.Foreground = Brushes.Orange; _aiStatus.Text = r.Blocked ? L.T("preferences.ai.The service blocked the test message.", "The service blocked the test message.") : L.T("preferences.ai.Failed:", "Failed: ") + r.Error; }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _aiStatus.Foreground = Brushes.Orange;
            _aiStatus.Text = L.T("preferences.ai.Failed:", "Failed: ") + (ex is TaskCanceledException ? L.T("preferences.ai.no answer in time.", "no answer in time.") : ex.Message);
        }
    }

    bool SaveAi(Settings s)
    {
        KeepAiEdits();
        try
        {
            foreach (var (id, e) in _aiEdits)
            {
                var info = Ai.Info(id);
                if (e.Url == info.DefaultUrl || e.Url.Length == 0) s.AiUrls.Remove(id); else s.AiUrls[id] = e.Url;
                if (e.Model == info.DefaultModel || e.Model.Length == 0) s.AiModels.Remove(id); else s.AiModels[id] = e.Model;
                if (e.Key != null) Secrets.Set(id, e.Key);
            }
        }
        catch (Exception ex) { _error.Text = ex.Message; return false; }
        s.AiProvider = AiSelected;
        foreach (var (feature, box, model) in _aiFeatureBoxes)
        {
            if (model.Text.Trim() == "") s.AiFeatureModels.Remove(feature); else s.AiFeatureModels[feature] = model.Text.Trim();
            if (box.SelectedIndex <= 0) s.AiFeatures.Remove(feature);
            else s.AiFeatures[feature] = Ai.Providers[box.SelectedIndex - 1].Id;
        }
        return true;
    }
}
