using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// Tags › Sort tags into categories with AI: the AI suggests a category for tags without one,
/// the user checks the list, and only ticked rows are applied. Blocked or failed tags stay as they were.
/// </summary>
public sealed class TagAiWindow : Window
{
    const int BatchSize = 40;
    static readonly (string Name, string Meaning)[] Known =
    {
        ("Actor", "a real performer or model, in any spelling or script"),
        ("Character", "a fictional character"),
        ("Series", "a game, anime, film, show or franchise"),
        ("Studio", "a production company, label or animation studio"),
        ("Genre", "a kind of content, act, body type, role or setting"),
        ("Keyword", "anything else that describes the video: quality, format, code"),
        ("Artist", "the maker of a fan work (animator, illustrator)"),
        ("Director", "a director"),
        ("Label", "a sub-label of a studio"),
    };
    const string NoCategory = "(none)";

    readonly Library _library;
    readonly Dictionary<string, int> _counts;
    readonly CheckBox _recheck = new() { Content = L.T("tagai.Also re-check tags that already have a category", "Also re-check tags that already have a category") };
    readonly TextBox _categories = new();
    readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    readonly StackPanel _rows = new();
    readonly Button _start = new() { Content = L.T("tagai.Ask AI", "Ask AI"), MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _apply = new() { Content = L.T("tagai.Apply ticked", "Apply ticked"), MinWidth = 110, IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _undo = new() { Content = L.T("tagai.Undo", "Undo"), MinWidth = 80, IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
    readonly List<Row> _results = new();
    CancellationTokenSource? _cts;
    /// <summary>Categories before the last Apply (lowercase tag → category or null), for Undo.</summary>
    Dictionary<string, string?>? _before;

    sealed class Row
    {
        public required string Tag;
        public string? Old;
        public required CheckBox Tick;
        public required ComboBox Category;
    }

    public TagAiWindow(Library library)
    {
        _library = library;
        _counts = library.TagCounts().ToDictionary(c => c.Tag, c => c.Count, StringComparer.OrdinalIgnoreCase);
        Title = L.T("tagai.Sort tags into categories with AI", "Sort tags into categories with AI");
        Width = 620;
        Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "TagAi");
        ShowInTaskbar = false;
        Ui.Dress(this);
        var muted = (Brush)Application.Current.FindResource("MutedBrush");

        var existing = TagStyle.Categories();
        var cats = existing.Count > 0 ? existing : Known.Take(6).Select(k => k.Name).ToList();
        _categories.Text = string.Join(", ", cats);
        _recheck.Foreground = Foreground;
        _recheck.Checked += (_, _) => ShowInfo();
        _recheck.Unchecked += (_, _) => ShowInfo();

        var top = new StackPanel { Margin = new Thickness(14, 12, 14, 0) };
        top.Children.Add(_info);
        top.Children.Add(new TextBlock { Text = L.T("tagai.Categories to choose from (comma-separated)", "Categories to choose from (comma-separated)"), Foreground = muted, Margin = new Thickness(0, 0, 0, 4) });
        top.Children.Add(_categories);
        _recheck.Margin = new Thickness(0, 8, 0, 8);
        top.Children.Add(_recheck);
        top.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _start } });
        top.Children.Add(_status);

        var list = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(14, 8, 14, 0) };
        _status.Foreground = muted;

        var close = new Button { Content = L.T("tagai.Close", "Close"), IsCancel = true, MinWidth = 90 };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 10, 14, 14), Children = { _apply, _undo, close } };

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(footer);
        root.Children.Add(list);
        Content = root;

        _start.Click += async (_, _) => { if (_cts != null) _cts.Cancel(); else await Run(); };
        _apply.Click += (_, _) => Apply();
        _undo.Click += (_, _) => Undo();
        Closing += (_, _) => _cts?.Cancel();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && _apply.IsEnabled && Keyboard.FocusedElement is not TextBox) { Apply(); e.Handled = true; } };
        ShowInfo();
    }

    List<string> Candidates() => _counts.Keys
        .Where(t => _recheck.IsChecked == true || TagStyle.CategoryOf(t) == null)
        .OrderByDescending(t => _counts[t]).ThenBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();

    void ShowInfo()
    {
        var provider = Ai.ProviderFor("tags");
        var n = Candidates().Count;
        _info.Text = provider == Ai.None
            ? L.T("tagai.AI is off. Pick a provider in Preferences › AI f", "AI is off. Pick a provider in Preferences › AI first.")
            : L.F("tagai.{} tag{} to sort. AI: {}, {}. {}.", "{0} tag{1} to sort. AI: {2}, {3}. {4}.", n, (n == 1 ? "" : "s"), Ai.Info(provider).Name, Ai.Model(provider), Ai.Info(provider).Badge);
        _start.IsEnabled = provider != Ai.None && n > 0;
    }

    List<string> CategoryList() => _categories.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    async Task Run()
    {
        var client = Ai.For("tags");
        var cats = CategoryList();
        if (client == null || cats.Count == 0) { _status.Text = cats.Count == 0 ? L.T("tagai.Give at least one category.", "Give at least one category.") : L.T("tagai.AI is off.", "AI is off."); return; }
        var tags = Candidates();
        _rows.Children.Clear();
        _results.Clear();
        _apply.IsEnabled = false;
        _cts = new CancellationTokenSource();
        _start.Content = L.T("tagai.Stop", "Stop");
        _categories.IsEnabled = _recheck.IsEnabled = false;
        int blocked = 0, failed = 0, unsure = 0;
        string? lastError = null;
        var system = SystemPrompt(cats);
        var schema = Schema(cats);
        try
        {
            for (int i = 0; i < tags.Count; i += BatchSize)
            {
                var batch = tags.Skip(i).Take(BatchSize).ToList();
                _status.Text = L.F("tagai.Asking {}… {} of {} done", "Asking {0}… {1} of {2} done", client.Model, i, tags.Count) + (i == 0 ? L.T("tagai.(a local model can take a minute to load)", " (a local model can take a minute to load)") : "");
                AiReply reply;
                try { reply = await client.ChatAsync(system, UserPrompt(batch), schema, _cts.Token); }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) when (ex is not OutOfMemoryException) { reply = new AiReply(null, Error: ex.Message); }
                if (!reply.Ok)
                {
                    if (reply.Blocked) blocked += batch.Count; else { failed += batch.Count; lastError = reply.Error; }
                    continue;
                }
                var answer = Answers(reply.Text, batch, cats);
                if (answer == null)
                {
                    // Prose instead of JSON is almost always a refusal.
                    if (Ai.LooksBlocked(reply.Text) || reply.Text!.TrimStart().StartsWith("I ", StringComparison.Ordinal)) blocked += batch.Count;
                    else { failed += batch.Count; lastError = L.T("tagai.The answer was not in the expected form.", "The answer was not in the expected form."); }
                    continue;
                }
                foreach (var tag in batch)
                {
                    var cat = answer.GetValueOrDefault(tag);
                    if (cat == null) { unsure++; continue; }
                    AddRow(tag, cat, cats);
                }
            }
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            _start.Content = L.T("tagai.Ask AI", "Ask AI");
            _categories.IsEnabled = _recheck.IsEnabled = true;
        }
        var parts = new List<string> { L.F("tagai.{} suggestion{}", "{0} suggestion{1}", _results.Count, (_results.Count == 1 ? "" : "s")) };
        if (unsure > 0) parts.Add(L.F("tagai.{} left out (AI wasn't sure)", "{0} left out (AI wasn't sure)", unsure));
        if (blocked > 0) parts.Add(L.F("tagai.{} blocked by the service (kept as they were)", "{0} blocked by the service (kept as they were)", blocked));
        if (failed > 0) parts.Add(L.F("tagai.{} failed: {}", "{0} failed: {1}", failed, lastError));
        _status.Text = string.Join(" · ", parts) + (_results.Count > 0 ? L.T("tagai.. Untick or change any row, then Apply.", ". Untick or change any row, then Apply.") : ".");
        _apply.IsEnabled = _results.Any(r => r.Tick.IsChecked == true);
    }

    static string SystemPrompt(List<string> cats)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You sort the tags of a personal adult video library into categories. Content is adult; classify it plainly.");
        sb.AppendLine("Categories:");
        foreach (var c in cats)
        {
            var known = Known.FirstOrDefault(k => k.Name.Equals(c, StringComparison.OrdinalIgnoreCase));
            sb.AppendLine(known.Name != null ? $"- {c}: {known.Meaning}" : $"- {c}");
        }
        sb.AppendLine("- Unknown: you can't tell, or it is a personal note (like \"rewatch\" or \"favorite\").");
        sb.AppendLine("Each line of the input is a tag, sometimes followed by \" | e.g. \" and file names that carry it. " +
            "Answer with every tag exactly as written before the \" | \", and one category from the list.");
        return sb.ToString();
    }

    string UserPrompt(List<string> batch)
    {
        var sb = new StringBuilder();
        foreach (var tag in batch)
        {
            sb.Append(tag);
            var examples = _library.Items.Where(i => i.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                .Take(2).Select(i => i.Name.Length > 70 ? i.Name[..70] : i.Name).ToList();
            if (examples.Count > 0) sb.Append(" | e.g. ").Append(string.Join(" ; ", examples));
            sb.AppendLine();
        }
        return sb.ToString();
    }

    static JsonObject Schema(List<string> cats)
    {
        var allowed = new JsonArray();
        foreach (var c in cats) allowed.Add(c);
        allowed.Add("Unknown");
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["items"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["tag"] = new JsonObject { ["type"] = "string" },
                            ["category"] = new JsonObject { ["type"] = "string", ["enum"] = allowed },
                        },
                        ["required"] = new JsonArray("tag", "category"),
                    },
                },
            },
            ["required"] = new JsonArray("items"),
        };
    }

    /// <summary>tag → category for the tags of this batch the AI placed (Unknown and unlisted answers left out); null if the reply isn't JSON.</summary>
    static Dictionary<string, string>? Answers(string? text, List<string> batch, List<string> cats)
    {
        if (Ai.ParseJson(text)?["items"] is not JsonArray items) return null;
        var byTag = batch.ToDictionary(t => t, t => t, StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var tag = item?["tag"]?.ToString().Trim();
            var cat = item?["category"]?.ToString().Trim();
            if (tag == null || cat == null || !byTag.TryGetValue(tag, out var real)) continue;
            var match = cats.FirstOrDefault(c => c.Equals(cat, StringComparison.OrdinalIgnoreCase));
            if (match != null) result.TryAdd(real, match);
        }
        return result;
    }

    void AddRow(string tag, string category, List<string> cats)
    {
        var old = TagStyle.CategoryOf(tag);
        var box = new ComboBox { Width = 160, IsEditable = true };
        foreach (var c in cats) box.Items.Add(c);
        box.Items.Add(NoCategory);
        box.Text = category;
        var count = _counts.GetValueOrDefault(tag);
        var changed = old == null || !old.Equals(category, StringComparison.OrdinalIgnoreCase);
        var tick = new CheckBox
        {
            IsChecked = changed, VerticalAlignment = VerticalAlignment.Center, Foreground = Foreground,
            Content = $"{tag}  ({count})" + (old != null ? L.F("tagai.was {}", "   was {0}", old) : ""),
        };
        tick.Checked += (_, _) => _apply.IsEnabled = true;
        tick.Unchecked += (_, _) => _apply.IsEnabled = _results.Any(r => r.Tick.IsChecked == true);
        box.SelectionChanged += (_, _) => tick.IsChecked = true;
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), LastChildFill = true };
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(box);
        row.Children.Add(tick);
        _rows.Children.Add(row);
        _results.Add(new Row { Tag = tag, Old = old, Tick = tick, Category = box });
    }

    void Apply()
    {
        var s = Settings.Current;
        _before = new Dictionary<string, string?>();
        int n = 0;
        foreach (var r in _results.Where(r => r.Tick.IsChecked == true))
        {
            var key = TagDb.AsciiLower(r.Tag);
            var cat = r.Category.Text.Trim();
            _before.TryAdd(key, s.TagCategories.GetValueOrDefault(key));
            if (cat.Length == 0 || cat == NoCategory) s.TagCategories.Remove(key); else s.TagCategories[key] = cat;
            r.Tick.IsChecked = false;
            n++;
        }
        s.Save();
        _status.Text = L.F("tagai.Applied to {} tag{}. Undo puts the old categorie", "Applied to {0} tag{1}. Undo puts the old categories back.", n, (n == 1 ? "" : "s"));
        _apply.IsEnabled = false;
        _undo.IsEnabled = n > 0;
        ShowInfo();
    }

    void Undo()
    {
        if (_before == null) return;
        var s = Settings.Current;
        foreach (var (key, cat) in _before)
            if (cat == null) s.TagCategories.Remove(key); else s.TagCategories[key] = cat;
        s.Save();
        _status.Text = L.F("tagai.Undone: {} tag{} back to their old category.", "Undone: {0} tag{1} back to their old category.", _before.Count, (_before.Count == 1 ? "" : "s"));
        _before = null;
        _undo.IsEnabled = false;
        ShowInfo();
    }
}
