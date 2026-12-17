using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// Tag suggestions to check before they are added:
/// FileNames: existing tags written in the file name, plus names the AI reads from meaningful file names
/// (hash-like, number-only and camera names are skipped without asking the AI).
/// Spread: in a folder where some files carry one performer/creator name and others have none, offer it to the others (rules only).
/// Ticked rows are added as one undo step (u).
/// </summary>
public sealed class TagSuggestWindow : Window
{
    public enum Mode { FileNames, Spread }

    const int BatchSize = 25;
    static readonly string[] DefaultCategories = { "Actor", "Character", "Series", "Studio", "Genre", "Keyword" };
    /// <summary>Categories that hold one person or creator per file, for Spread.</summary>
    static readonly string[] NameCategories = { "actor", "artist", "creator", "model", "performer", "channel" };

    readonly Library _library;
    readonly Mode _mode;
    readonly CheckBox _untaggedOnly = new() { Content = L.T("tagsuggest.Only files without tags", "Only files without tags"), IsChecked = true };
    readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    readonly StackPanel _rows = new();
    readonly Button _start = new() { Content = L.T("tagsuggest.Find tags", "Find tags"), MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _apply = new() { Content = L.T("tagsuggest.Add ticked", "Add ticked"), MinWidth = 110, IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
    readonly List<Suggestion> _found = new();
    CancellationTokenSource? _cts;

    sealed record Suggestion(MediaItem Item, string Tag, string? Category, bool IsNew, CheckBox Tick);

    public TagSuggestWindow(Library library, Mode mode)
    {
        _library = library;
        _mode = mode;
        Title = mode == Mode.FileNames ? L.T("tagsuggest.Suggest tags from file names", "Suggest tags from file names") : L.T("tagsuggest.Spread names within folders", "Spread names within folders");
        Width = 640;
        Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "TagSuggest");
        ShowInTaskbar = false;
        Ui.Dress(this);
        var muted = (Brush)Application.Current.FindResource("MutedBrush");
        _status.Foreground = muted;
        _untaggedOnly.Foreground = Foreground;
        _untaggedOnly.Margin = new Thickness(0, 0, 0, 8);
        _untaggedOnly.Checked += (_, _) => ShowInfo();
        _untaggedOnly.Unchecked += (_, _) => ShowInfo();

        var top = new StackPanel { Margin = new Thickness(14, 12, 14, 0) };
        top.Children.Add(_info);
        if (mode == Mode.FileNames) top.Children.Add(_untaggedOnly);
        top.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _start } });
        top.Children.Add(_status);

        var close = new Button { Content = L.T("tagsuggest.Close", "Close"), IsCancel = true, MinWidth = 90 };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 10, 14, 14), Children = { _apply, close } };
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(14, 8, 14, 0) });
        Content = root;

        _start.Click += async (_, _) => { if (_cts != null) _cts.Cancel(); else if (_mode == Mode.Spread) FindSpread(); else await FindFromNames(); };
        _apply.Click += (_, _) => Apply();
        Closing += (_, _) => _cts?.Cancel();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && _apply.IsEnabled) { Apply(); e.Handled = true; } };
        ShowInfo();
        if (mode == Mode.Spread) Loaded += (_, _) => FindSpread();
    }

    IEnumerable<MediaItem> LocalItems() => _library.Items.Where(i => !i.IsOnline);

    List<MediaItem> NameCandidates() => LocalItems().Where(i => _untaggedOnly.IsChecked != true || i.Tags.Count == 0).ToList();

    void ShowInfo()
    {
        if (_mode == Mode.Spread)
        {
            _info.Text = L.T("tagsuggest.In a folder where some files have a performer or", "In a folder where some files have a performer or creator tag (category Actor, Artist, Creator, Model, Performer or Channel) and the others have none, the others are offered the same name. Folders with two or more names are left alone. No AI is used.");
            _start.Content = L.T("tagsuggest.Look again", "Look again");
            return;
        }
        var files = NameCandidates();
        int skipped = files.Count(i => Meaningless(i.Name));
        var provider = Ai.ProviderFor("tags");
        _info.Text = L.F("tagsuggest.{} file{}; {} skipped because the name looks ran", "{0} file{1}; {2} skipped because the name looks random (hash, numbers, camera names). Tags you already have that are written in a name are ticked. ", files.Count, (files.Count == 1 ? "" : "s"), skipped) +
            (provider == Ai.None ? L.T("tagsuggest.AI is off (Preferences › AI), so only those are", "AI is off (Preferences › AI), so only those are found.")
                : L.F("tagsuggest.The AI ({}) also reads names from the rest; new", "The AI ({0}) also reads names from the rest; new tags start unticked.", Ai.Model(provider)));
        _start.IsEnabled = files.Count > skipped;
    }

    // ---------------- meaningless names ----------------

    static readonly Regex CameraName = new(@"^(vid|img|pxl|mov|mvi|dsc|dji|gopr|screen ?recording|screenrecorder|recording|capture|desktop|video|clip|movie|untitled|new ?video|output|download)[\s_\-.]*[\d\s_\-.]*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A file name that says nothing about the content: random hashes, numbers or dates, camera and recorder names.</summary>
    public static bool Meaningless(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName).Trim();
        stem = Regex.Replace(stem, @"\s*\(\d+\)$", ""); // "name (2)" copies
        if (CameraName.IsMatch(stem)) return true;
        if (CameraPrefix.Match(stem) is { Success: true } m && stem[m.Length..].Count(char.IsLetter) <= 4) return true; // "Screen Recording 2024-01-03 at 10.11.12"
        if (Guid.TryParse(stem, out _)) return true;
        if (stem.Count(char.IsLetter) < 3) return true;
        var tokens = Regex.Split(stem, @"[\s_\-.\[\]()+,]+").Where(t => t.Length > 0).ToList();
        return tokens.All(t => t.All(char.IsDigit) || Hashy(t));
    }

    static readonly Regex CameraPrefix = new(@"^(screen ?recording|screenshot|recording|capture|record)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static bool Hashy(string t) =>
        (t.Length >= 8 && t.All(Uri.IsHexDigit) && t.Count(char.IsDigit) >= 2 && t.Any(char.IsLetter))
        || (t.Length >= 10 && t.All(char.IsAsciiLetterOrDigit) && t.Count(char.IsDigit) >= 2 && t.Count(char.IsUpper) >= 2 && t.Count(char.IsLower) >= 2)
        || (t.Length >= 14 && t.All(char.IsAsciiLetterOrDigit) && t.Count(char.IsDigit) >= 3 && t.Count(char.IsLetter) >= 3);

    // ---------------- file names ----------------

    static string Words(string s) => " " + string.Join(' ', Regex.Split(TagDb.AsciiLower(s), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0)) + " ";

    async Task FindFromNames()
    {
        Clear();
        var files = NameCandidates().Where(i => !Meaningless(i.Name)).ToList();
        int skipped = NameCandidates().Count - files.Count;

        // Existing tags written in a name, as whole words (three letters or more).
        var known = _library.TagCounts().Select(c => c.Tag).Where(t => TagCleanup.Key(t).Length >= 3)
            .Select(t => (Tag: t, Words: Words(t))).Where(t => t.Words.Trim().Length > 0).ToList();
        var perFile = new Dictionary<MediaItem, List<(string Tag, string? Category, bool New)>>();
        foreach (var item in files)
        {
            var name = Words(Path.GetFileNameWithoutExtension(item.Name));
            var have = item.Tags.Select(TagCleanup.Key).ToHashSet();
            foreach (var (tag, words) in known)
                if (name.Contains(words, StringComparison.Ordinal) && !have.Contains(TagCleanup.Key(tag)))
                    Add(perFile, item, tag, TagStyle.CategoryOf(tag), false);
        }

        var client = Ai.For("tags");
        int blocked = 0, failed = 0;
        string? lastError = null;
        if (client != null && files.Count > 0)
        {
            var cats = TagStyle.Categories();
            if (cats.Count == 0) cats = DefaultCategories.ToList();
            var system = SystemPrompt(cats);
            var schema = Schema(cats);
            _cts = new CancellationTokenSource();
            _start.Content = L.T("tagsuggest.Stop", "Stop");
            _untaggedOnly.IsEnabled = false;
            try
            {
                for (int i = 0; i < files.Count; i += BatchSize)
                {
                    var batch = files.Skip(i).Take(BatchSize).ToList();
                    _status.Text = L.F("tagsuggest.Asking {}… {} of {} names done", "Asking {0}… {1} of {2} names done", client.Model, i, files.Count) + (i == 0 ? L.T("tagsuggest.(a local model can take a minute to load)", " (a local model can take a minute to load)") : "");
                    AiReply reply;
                    try { reply = await client.ChatAsync(system, UserPrompt(batch), schema, _cts.Token); }
                    catch (OperationCanceledException) { break; }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { reply = new AiReply(null, Error: ex.Message); }
                    if (!reply.Ok || Ai.ParseJson(reply.Text)?["files"] is not JsonArray answers)
                    {
                        if (reply.Blocked || (reply.Ok && Ai.LooksBlocked(reply.Text))) blocked += batch.Count;
                        else { failed += batch.Count; lastError = reply.Error ?? L.T("tagsuggest.The answer was not in the expected form.", "The answer was not in the expected form."); }
                        continue;
                    }
                    foreach (var a in answers)
                    {
                        if (a?["n"]?.GetValue<int>() is not int n || n < 1 || n > batch.Count || a["tags"] is not JsonArray tags) continue;
                        var item = batch[n - 1];
                        var nameKey = TagCleanup.Key(item.Name);
                        var raw = tags.Select(t => (Name: t?["name"]?.ToString().Trim() ?? "", Cat: t?["category"]?.ToString().Trim() ?? ""))
                            // Only what is really written in the name (letters and digits, any spacing), never a guess.
                            .Where(t => TagCleanup.Key(t.Name).Length >= 2 && nameKey.Contains(TagCleanup.Key(t.Name), StringComparison.Ordinal))
                            .Select(t => new TagSuggestion(t.Name, cats.FirstOrDefault(c => c.Equals(t.Cat, StringComparison.OrdinalIgnoreCase)) ?? ""));
                        var have = item.Tags.Select(TagCleanup.Key).ToHashSet();
                        foreach (var s in TagCleanup.Clean(raw))
                        {
                            if (have.Contains(TagCleanup.Key(s.Name))) continue;
                            var existing = known.FirstOrDefault(k => TagCleanup.Key(k.Tag) == TagCleanup.Key(s.Name)).Tag
                                ?? _library.TagCounts().FirstOrDefault(c => TagCleanup.Key(c.Tag) == TagCleanup.Key(s.Name)).Tag;
                            if (existing != null) Add(perFile, item, existing, TagStyle.CategoryOf(existing), false);
                            else Add(perFile, item, s.Name, s.Category.Length > 0 ? s.Category : null, true);
                        }
                    }
                }
            }
            finally
            {
                _cts.Dispose();
                _cts = null;
                _start.Content = L.T("tagsuggest.Find tags", "Find tags");
                _untaggedOnly.IsEnabled = true;
            }
        }

        foreach (var (item, list) in perFile.OrderBy(kv => kv.Key.Name, StringComparer.OrdinalIgnoreCase)) AddFile(item, list);
        var parts = new List<string> { L.F("tagsuggest.{} tag{} for {} file{}", "{0} tag{1} for {2} file{3}", _found.Count, (_found.Count == 1 ? "" : "s"), perFile.Count, (perFile.Count == 1 ? "" : "s")) };
        if (skipped > 0) parts.Add(L.F("tagsuggest.{} random-looking names skipped", "{0} random-looking names skipped", skipped));
        if (blocked > 0) parts.Add(L.F("tagsuggest.{} names blocked by the service", "{0} names blocked by the service", blocked));
        if (failed > 0) parts.Add(L.F("tagsuggest.{} names failed: {}", "{0} names failed: {1}", failed, lastError));
        Done(string.Join(" · ", parts));
    }

    static void Add(Dictionary<MediaItem, List<(string, string?, bool)>> map, MediaItem item, string tag, string? category, bool isNew)
    {
        if (!map.TryGetValue(item, out var list)) map[item] = list = new();
        if (!list.Any(x => TagCleanup.Key(x.Item1) == TagCleanup.Key(tag))) list.Add((tag, category, isNew));
    }

    static string SystemPrompt(List<string> cats)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You read the file names of a personal adult video library and pick out names written in them: performers, characters, " +
            "series or game or film titles, studios and labels, and product codes such as SSIS-001.");
        sb.AppendLine("Only take what is actually written in the file name. Never guess or add names that are not there. " +
            "Leave out quality and format words (1080p, 4K, x264, HD), site names, dates, numbering and ordinary words.");
        sb.AppendLine("Categories: " + string.Join(", ", cats) + ". A product code is a Keyword unless another category fits.");
        sb.AppendLine("Each input line is \"<number>. <file name>\". Answer for every number; an empty tag list is fine.");
        return sb.ToString();
    }

    static string UserPrompt(List<MediaItem> batch)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < batch.Count; i++) sb.Append(i + 1).Append(". ").AppendLine(Path.GetFileNameWithoutExtension(batch[i].Name));
        return sb.ToString();
    }

    static JsonObject Schema(List<string> cats)
    {
        var allowed = new JsonArray();
        foreach (var c in cats) allowed.Add(c);
        var tag = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["name"] = new JsonObject { ["type"] = "string" },
                ["category"] = new JsonObject { ["type"] = "string", ["enum"] = allowed },
            },
            ["required"] = new JsonArray("name", "category"),
        };
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["files"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["n"] = new JsonObject { ["type"] = "integer" },
                            ["tags"] = new JsonObject { ["type"] = "array", ["items"] = tag },
                        },
                        ["required"] = new JsonArray("n", "tags"),
                    },
                },
            },
            ["required"] = new JsonArray("files"),
        };
    }

    // ---------------- spread ----------------

    void FindSpread()
    {
        Clear();
        var perFile = new Dictionary<MediaItem, List<(string, string?, bool)>>();
        int ambiguous = 0;
        var groups = LocalItems().Where(i => !IsMixedFolder(i)).GroupBy(i => Path.GetDirectoryName(i.FullPath) ?? "", StringComparer.OrdinalIgnoreCase);
        foreach (var folder in groups)
        {
            var files = folder.ToList();
            if (files.Count < 2) continue;
            foreach (var cat in NameCategories)
            {
                var names = files.SelectMany(i => i.Tags.Where(t => string.Equals(TagStyle.CategoryOf(t), cat, StringComparison.OrdinalIgnoreCase)))
                    .GroupBy(TagCleanup.Key).Select(g => g.First()).ToList();
                if (names.Count == 0) continue;
                var without = files.Where(i => !i.Tags.Any(t => string.Equals(TagStyle.CategoryOf(t), cat, StringComparison.OrdinalIgnoreCase))).ToList();
                if (without.Count == 0) continue;
                if (names.Count > 1) { ambiguous++; continue; }
                foreach (var item in without) Add(perFile, item, names[0], TagStyle.CategoryOf(names[0]), false);
            }
        }
        foreach (var (item, list) in perFile.OrderBy(kv => kv.Key.FullPath, StringComparer.OrdinalIgnoreCase)) AddFile(item, list);
        var msg = _found.Count == 0 ? L.T("tagsuggest.Nothing to spread.", "Nothing to spread.") : L.F("tagsuggest.{} file{} can take a name from their folder", "{0} file{1} can take a name from their folder", _found.Count, (_found.Count == 1 ? "" : "s"));
        if (ambiguous > 0) msg += L.F("tagsuggest.· {} folder{} several names and {} left alone", " · {0} folder{1} several names and {2} left alone", ambiguous, (ambiguous == 1 ? " has" : "s have"), (ambiguous == 1 ? "was" : "were"));
        Done(msg);
    }

    /// <summary>The library root, tier folders and the hold folder hold unrelated files.</summary>
    bool IsMixedFolder(MediaItem item)
    {
        var rel = _library.RelativeFolder(item);
        if (rel == "") return true;
        var leaf = Path.GetFileName(rel.TrimEnd(Path.DirectorySeparatorChar));
        return Config.StarsOf(leaf) != null || string.Equals(leaf, Settings.Current.HoldFolder, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------- rows ----------------

    void Clear()
    {
        _rows.Children.Clear();
        _found.Clear();
        _apply.IsEnabled = false;
    }

    void AddFile(MediaItem item, List<(string Tag, string? Category, bool New)> tags)
    {
        var muted = (Brush)Application.Current.FindResource("MutedBrush");
        var label = _mode == Mode.Spread ? _library.RelativeFolder(item) is { Length: > 0 } f ? $"{f}{Path.DirectorySeparatorChar}{item.Name}" : item.Name : item.Name;
        _rows.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = item.FullPath });
        var wrap = new WrapPanel { Margin = new Thickness(14, 0, 0, 0) };
        foreach (var (tag, cat, isNew) in tags)
        {
            var tick = new CheckBox
            {
                Content = tag + (cat != null ? $"  · {cat}" : "") + (isNew ? L.T("tagsuggest.(new)", "  (new)") : ""),
                IsChecked = !isNew, Foreground = isNew ? muted : Foreground, Margin = new Thickness(0, 2, 16, 2),
            };
            tick.Checked += (_, _) => _apply.IsEnabled = true;
            tick.Unchecked += (_, _) => _apply.IsEnabled = _found.Any(s => s.Tick.IsChecked == true);
            wrap.Children.Add(tick);
            _found.Add(new Suggestion(item, tag, cat, isNew, tick));
        }
        _rows.Children.Add(wrap);
    }

    void Done(string message)
    {
        _status.Text = message + (_found.Count > 0 ? L.T("tagsuggest.. Tick or untick, then Add (Enter). u undoes it", ". Tick or untick, then Add (Enter). u undoes it in the player.") : ".");
        _apply.IsEnabled = _found.Any(s => s.Tick.IsChecked == true);
    }

    void Apply()
    {
        var chosen = _found.Where(s => s.Tick.IsChecked == true).ToList();
        if (chosen.Count == 0) return;
        foreach (var s in chosen.Where(s => s.IsNew && s.Category != null && TagStyle.CategoryOf(s.Tag) == null))
            Settings.Current.TagCategories[TagDb.AsciiLower(s.Tag)] = s.Category!;
        Settings.Current.Save();
        _library.AddFolderTags(chosen.GroupBy(s => s.Tag, StringComparer.OrdinalIgnoreCase)
            .Select(g => new Library.FolderTag(g.Key, g.Select(s => s.Item).Distinct().ToList(), !g.First().IsNew)).ToList(),
            _mode == Mode.Spread ? L.T("tagsuggest.Spread names within folders", "Spread names within folders") : L.T("tagsuggest.Tags from file names", "Tags from file names"));
        foreach (var s in chosen) { s.Tick.IsChecked = false; s.Tick.IsEnabled = false; }
        _status.Text = L.F("tagsuggest.Added {} tag{}. u in the player undoes it.", "Added {0} tag{1}. u in the player undoes it.", chosen.Count, (chosen.Count == 1 ? "" : "s"));
        _apply.IsEnabled = false;
        if (_mode == Mode.FileNames) ShowInfo();
    }
}
