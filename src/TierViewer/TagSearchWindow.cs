using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// Tag search: look the playing file up in an online database (TMDB for movies and TV, R18.dev for
/// JAV codes), pick the right hit, tick the tags to keep. Enter searches, ↑/↓ pick a hit,
/// Tab reaches the tags (Space ticks, Ctrl+A all, Ctrl+D none), Ctrl+Enter adds them.
/// </summary>
public sealed class TagSearchWindow : Window
{
    readonly ParsedName _parsed;
    readonly IReadOnlyCollection<string> _have;
    readonly TmdbProvider _tmdb = new();
    readonly R18DevProvider _r18 = new();
    readonly Rule34Provider _r34 = new();
    readonly string _r34Query;
    readonly Rule34VideoProvider _r34v = new();
    readonly string _r34vQuery;
    readonly StashDbProvider _stash = new();
    readonly OnlineVideoProvider _online = new();
    readonly string _onlineQuery;
    readonly string _sceneQuery;
    readonly AniListProvider _anime = new(manga: false);
    readonly AniListProvider _manga = new(manga: true);
    readonly JikanProvider _mal = new();
    readonly EHentaiProvider _eh = new();
    readonly MangaDexProvider _mdex = new();
    readonly string _animeQuery;
    readonly string _ehQuery = "";
    readonly string _comicTitle = "";
    /// <summary>Comics: categories the volume already has from its name and info files; online tags there start unticked.</summary>
    readonly HashSet<string> _filled = new(StringComparer.OrdinalIgnoreCase);
    readonly bool _comic;

    /// <summary>One entry of the source list: which sites it asks, in order, and the query it starts with.</summary>
    sealed record Source(string Key, string Label, Func<string, ITagProvider[]> Order, Func<string> Query);
    readonly List<Source> _sources = new();
    Source Current => _sources[Math.Clamp(_source.SelectedIndex, 0, _sources.Count - 1)];

    string DefaultFor(ITagProvider p) =>
        p == _tmdb ? _parsed.Title : p == _r18 ? _parsed.Code ?? _parsed.Title : p == _r34 ? _r34Query : p == _r34v ? _r34vQuery
        : p == _stash ? _sceneQuery : p == _online ? _onlineQuery : p == _anime || p == _mal ? _animeQuery : p == _eh ? _ehQuery : _comicTitle;

    static readonly string[] GapCategories = { "Artist", "Circle", "Series", "Language" };

    /// <summary>Comics: online results only fill gaps, so a name category the volume already has starts unticked.</summary>
    List<TagSuggestion> Adjust(List<TagSuggestion> tags) => !_comic ? tags : tags.Select(t =>
        t.Checked && _filled.Contains(t.Category) && GapCategories.Contains(t.Category, StringComparer.OrdinalIgnoreCase)
            ? t with { Checked = false } : t).ToList();
    readonly TextBox _query = new() { MinWidth = 300, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 3, 4, 3) };
    readonly ComboBox _source = new() { Width = 190, Margin = new Thickness(8, 0, 8, 0) };
    readonly ListBox _hits = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly StackPanel _tagPanel = new();
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock _hitTitle = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
    readonly Button _add = new() { Content = L.T("tagsearch.Add tags (Ctrl+Enter)", "Add tags  (Ctrl+Enter)"), MinWidth = 150, Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
    readonly List<(CheckBox Box, TagSuggestion Tag)> _boxes = new();
    CancellationTokenSource? _cts;

    /// <summary>The tags to add, with their categories (set when the window closes with Add).</summary>
    public List<TagSuggestion> Chosen { get; } = new();
    /// <summary>Closed by itself after an exact match.</summary>
    public bool AddedWithoutAsking { get; private set; }
    bool _firstSearch = true;
    readonly StackPanel _tickButtons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4), Visibility = Visibility.Collapsed };

    void TickAll(bool on)
    {
        foreach (var (box, _) in _boxes) box.IsChecked = on;
    }

    /// <summary>In a batch ("3 / 12"): Close skips to the next file, Stop ends the batch.</summary>
    public bool StopBatch { get; private set; }
    readonly bool _batch;

    public TagSearchWindow(MediaItem item, IReadOnlyCollection<string> currentTags, IEnumerable<string> artistHints, int width, int height, string? batch = null, string? seriesName = null)
    {
        _parsed = ParsedName.From(item.Name);
        _have = currentTags;
        _comic = item.IsVolume;
        if (_comic)
            foreach (var t in currentTags) if (TagStyle.CategoryOf(t) is { } cat) _filled.Add(cat);
        _batch = batch != null;
        Title = (batch != null ? L.F("tagsearch.Tag search {} ·", "Tag search {0} · ", batch) : L.T("tagsearch.Tag search ·", "Tag search · ")) + item.Name;
        Width = 820;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "TagSearch");
        ShowInTaskbar = false;
        Ui.Dress(this);
        var muted = (Brush)Application.Current.FindResource("MutedBrush");
        _hits.Foreground = Foreground;
        ScrollViewer.SetHorizontalScrollBarVisibility(_hits, ScrollBarVisibility.Disabled);
        _status.Foreground = muted;
        SourceInitialized += (_, _) => Theme.UseDarkTitleBar(this);

        bool adult = Settings.Current.ShowAdultSources;
        _anime.Adult = _manga.Adult = _mdex.Adult = _mal.Adult = adult;
        _r34.Width = width;
        _r34.Height = height;
        _r34Query = Rule34Provider.QueryFor(item.Name, artistHints);
        _r34v.Length = item.Duration;
        _r34vQuery = Rule34VideoProvider.QueryFor(item.Name);
        _r34v.FileKey = Rule34VideoProvider.Norm(_r34vQuery);
        _stash.FilePath = item.FullPath;
        _stash.Length = item.Duration;
        _sceneQuery = SceneTags.QueryFor(item.Name);
        _online.FilePath = item.IsOnline ? "" : item.FullPath;
        _online.Known = item.Video ?? VideoRef.FromFile(item.FullPath);
        _online.Length = item.Duration;
        _onlineQuery = _online.QueryFor(item.Name);
        _animeQuery = AniListProvider.AnimeTitle(item.Name);
        _tmdb.Year = _parsed.Year;
        _tmdb.TvHint = _parsed.Tv;
        string auto = L.T("lookup.auto", "Auto");
        if (_comic)
        {
            // Comics: a gallery number or address goes to E-Hentai; a doujin-style name tries it first; else AniList, MangaDex.
            var galleryRef = ComicRefs.Find(item, out var guessed);
            _eh.Pages = item.Pages;
            _eh.Guessed = guessed;
            _ehQuery = galleryRef ?? ComicRefs.Title(item.Name);
            // A volume named "Series v03" or "03" is looked up by its series folder.
            _comicTitle = seriesName != null && ComicRefs.IsVolumeName(item.Name) ? ComicRefs.Title(seriesName) : ComicRefs.Title(item.Name);
            bool doujin = System.Text.RegularExpressions.Regex.IsMatch(System.IO.Path.GetFileNameWithoutExtension(item.Name), @"^\s*(\([^)]*\)\s*)?\[[^\]]+\]");
            _sources.Add(new("auto", auto,
                q => !adult ? new ITagProvider[] { _manga, _mdex }
                    : galleryRef != null && q == _ehQuery || q.Contains("hentai.org/g/") || q.StartsWith("nhentai:") || q.StartsWith("hitomi:") ? new ITagProvider[] { _eh }
                    : doujin ? new ITagProvider[] { _eh, _manga, _mdex } : new ITagProvider[] { _manga, _mdex, _eh },
                () => adult && (galleryRef != null || doujin) ? _ehQuery : _comicTitle));
            if (adult) _sources.Add(new("eh", _eh.Name, _ => new ITagProvider[] { _eh }, () => _ehQuery));
            _sources.Add(new("anilist", _manga.Name, _ => new ITagProvider[] { _manga }, () => _comicTitle));
            _sources.Add(new("mangadex", _mdex.Name, _ => new ITagProvider[] { _mdex }, () => _comicTitle));
        }
        else
        {
            bool anime = AniListProvider.LooksLikeAnime(item.Name);
            // Auto: an address → its site; md5 name → rule34.xxx; product code → R18.dev, then TMDB; "[Group] Title - 05" → AniList, then TMDB.
            _sources.Add(new("auto", auto,
                q => VideoRef.FromUrl(q) != null ? new ITagProvider[] { _online }
                    : adult && q.StartsWith("md5:", StringComparison.OrdinalIgnoreCase) ? new ITagProvider[] { _r34 }
                    : anime ? new ITagProvider[] { _anime, _mal, _tmdb }
                    : adult && ParsedName.FindCode(q) != null ? new ITagProvider[] { _r18, _tmdb }
                    : new ITagProvider[] { _tmdb },
                () => _online.Known != null ? _onlineQuery : adult && _r34Query.StartsWith("md5:") ? _r34Query
                    : anime ? _animeQuery : adult && _parsed.Code != null ? _parsed.Code : _parsed.Title));
            _sources.Add(new("tmdb", _tmdb.Name, _ => new ITagProvider[] { _tmdb }, () => _parsed.Title));
            _sources.Add(new("anilist", _anime.Name, _ => new ITagProvider[] { _anime }, () => _animeQuery));
            _sources.Add(new("mal", _mal.Name, _ => new ITagProvider[] { _mal }, () => _animeQuery));
            if (adult)
            {
                _sources.Add(new("r18", _r18.Name, _ => new ITagProvider[] { _r18 }, () => _parsed.Code ?? _parsed.Title));
                _sources.Add(new("r34", _r34.Name, _ => new ITagProvider[] { _r34 }, () => _r34Query));
                // rule34.xxx only while rule34video is refusing lookups
                _sources.Add(new("r34v", _r34v.Name, _ => new ITagProvider[] { _r34v, _r34 }, () => _r34vQuery));
                _sources.Add(new("stash", _stash.Name, _ => new ITagProvider[] { _stash }, () => _sceneQuery));
            }
            _sources.Add(new("online", _online.Name, _ => new ITagProvider[] { _online }, () => _onlineQuery));
        }
        foreach (var s in _sources) _source.Items.Add(s.Label);
        // A file that came from YouTube / Dailymotion starts on Auto: its id is an exact match.
        var saved = _comic ? Settings.Current.ComicSearchKey
            : Settings.Current.TagSearchKey is { Length: > 0 } k ? k
            : new[] { "auto", "tmdb", "r18", "r34", "r34v", "stash", "online" }[Math.Clamp(Settings.Current.TagSearchPick, 0, 6)];
        // An anime release name also starts on Auto (AniList), whatever was picked for other files.
        if (!_comic && AniListProvider.LooksLikeAnime(item.Name) && saved is not ("anilist" or "mal")) saved = "auto";
        _source.SelectedIndex = _online.Known != null && !_comic ? 0 : Math.Max(0, _sources.FindIndex(s => s.Key == saved));
        _query.Text = Current.Query();

        var search = new Button { Content = L.T("tagsearch.Search", "Search"), MinWidth = 80 };
        search.Click += (_, _) => Search();
        _query.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Search(); }
            else if (e.Key == Key.Down && _hits.Items.Count > 0) { e.Handled = true; FocusHits(); }
        };
        _source.SelectionChanged += (_, _) =>
        {
            if (!IsLoaded) return;
            if (_comic) Settings.Current.ComicSearchKey = Current.Key; else Settings.Current.TagSearchKey = Current.Key;
            Settings.Current.Save();
            // Switching source swaps the query to what that source wants, unless the user typed their own.
            var defaults = _sources.Select(s => s.Query()).Append(_parsed.Code ?? "").Append(_parsed.Title);
            if (defaults.Contains(_query.Text.Trim())) _query.Text = Current.Query();
            Search();
        };
        _hits.SelectionChanged += (_, _) => ShowHit();
        _hits.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && _add.IsEnabled) { e.Handled = true; Apply(); }
        };
        _add.Click += (_, _) => Apply();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && _add.IsEnabled) { e.Handled = true; Apply(); }
            // Ctrl+A / Ctrl+D tick all / none (Ctrl+A in the search box still selects its text).
            else if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control && !_query.IsKeyboardFocused) { e.Handled = true; TickAll(true); }
            else if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; TickAll(false); }
        };

        var top = new DockPanel { Margin = new Thickness(14, 12, 14, 0), LastChildFill = true };
        DockPanel.SetDock(search, Dock.Right);
        DockPanel.SetDock(_source, Dock.Right);
        top.Children.Add(search);
        top.Children.Add(_source);
        top.Children.Add(_query);
        var header = new StackPanel();
        header.Children.Add(top);
        _status.Margin = new Thickness(14, 6, 14, 6);
        header.Children.Add(_status);

        var left = new Border
        {
            Child = _hits, BorderBrush = (Brush)Application.Current.FindResource("BorderBrush"), BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(0, 0, 8, 0),
        };
        var right = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12, 0, 0, 0),
            Content = new StackPanel { Children = { _hitTitle, _tickButtons, _tagPanel } },
        };
        var all = new Button { Content = L.T("tagsearch.All (Ctrl+A)", "All  (Ctrl+A)"), Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 2, 8, 2) };
        var none = new Button { Content = L.T("tagsearch.None (Ctrl+D)", "None  (Ctrl+D)"), Padding = new Thickness(8, 2, 8, 2) };
        all.Click += (_, _) => TickAll(true);
        none.Click += (_, _) => TickAll(false);
        _tickButtons.Children.Add(all);
        _tickButtons.Children.Add(none);
        var middle = new Grid { Margin = new Thickness(14, 0, 14, 0) };
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        Grid.SetColumn(right, 1);
        middle.Children.Add(left);
        middle.Children.Add(right);

        var cancel = new Button { Content = _batch ? L.T("tagsearch.Skip (Esc)", "Skip  (Esc)") : L.T("tagsearch.Close", "Close"), IsCancel = true, MinWidth = 90 };
        var stop = new Button { Content = L.T("tagsearch.Stop", "Stop"), MinWidth = 70, Margin = new Thickness(8, 0, 0, 0), Visibility = _batch ? Visibility.Visible : Visibility.Collapsed };
        stop.Click += (_, _) => { StopBatch = true; DialogResult = false; };
        var note = new TextBlock
        {
            Text = L.T("tagsearch.Tags go into categories (genre, actor, studio, s", "Tags go into categories (genre, actor, studio, series…). Nothing is written into the file."),
            Foreground = muted, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
        };
        var footer = new DockPanel { Margin = new Thickness(14, 8, 14, 14) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { _add, cancel, stop } };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(note);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(footer);
        root.Children.Add(middle);
        Content = root;

        Loaded += (_, _) => { _query.Focus(); _query.SelectAll(); Search(); };
        Closed += (_, _) => _cts?.Cancel();
    }

    async void Search()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        bool first = _firstSearch;
        _firstSearch = false;
        var query = _query.Text.Trim();
        _hits.Items.Clear();
        ShowHit();
        if (query == "") { Status(L.T("tagsearch.Type a title or a product code.", "Type a title or a product code.")); return; }

        // Auto: a product code goes to R18.dev first; nothing found (or no code) falls back to TMDB.
        var src = Current;
        var order = src.Order(query);
        var notes = new List<string>();
        List<LookupCandidate>? held = null;
        for (int i = 0; i < order.Length; i++)
        {
            var p = order[i];
            // The source's own query is turned into what each site wants; typed text goes as it is (minus a code for TMDB).
            var q = query == src.Query() ? (i == 0 && src.Key != "auto" ? query : DefaultFor(p))
                : p == _tmdb && i > 0 ? System.Text.RegularExpressions.Regex.Replace(query, @"[A-Za-z]{2,6}[-_]?\d{2,5}", " ").Trim()
                : query;
            if (p == _r34 && order[0] == _r34v && !Rule34VideoProvider.Blocked) continue;
            if (q == "") { notes.Add(L.F("tagsearch.{}: no title to search.", "{0}: no title to search.", p.Name)); continue; }
            if (p.Unavailable is { } why) { notes.Add(why); continue; }
            if (held == null || p == _mal) Status(L.F("tagsearch.Searching {} for '{}'…", "Searching {0} for \"{1}\"…", p.Name, q));
            try
            {
                // MyAnimeList failed after AniList: show AniList's list instead of asking the next site.
                var found = held != null && p != _mal ? new List<LookupCandidate>() : await p.SearchAsync(q, cts.Token);
                if (cts.IsCancellationRequested) return;
                if (held != null)
                {
                    // MyAnimeList after AniList found no exact match: an exact MAL hit leads, else AniList's list stays first.
                    found = p != _mal ? held
                        : found.Count > 0 && found[0].Exact ? found.Concat(held).ToList() : held.Concat(found).ToList();
                    held = null;
                }
                if (found.Count == 0) { notes.Add(L.F("tagsearch.{}: nothing found for '{}'.", "{0}: nothing found for \"{1}\".", p.Name, q)); continue; }
                // AniList lacks many adult OVAs: a non-exact AniList answer also asks MyAnimeList before showing.
                if (p == _anime && !found[0].Exact && i + 1 < order.Length && order[i + 1] == _mal) { held = found; continue; }
                foreach (var c in found) _hits.Items.Add(c);
                Status(L.F("tagsearch.{}: {} found. ↑/↓ pick, Tab to the tags, Ctrl+En", "{0}: {1} found. ↑/↓ pick, Tab to the tags, Ctrl+Enter adds them.", p.Name, found.Count) +
                       (notes.Count > 0 ? "  (" + string.Join(" ", notes) + ")" : ""));
                _hits.SelectedIndex = 0;
                if (_query.IsKeyboardFocused) FocusHits();
                if (first && found[0].Exact) await AddExact(found[0], cts.Token);
                return;
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { return; }
            catch (Exception ex) { notes.Add($"{p.Name}: {Short(ex)}."); }
        }
        if (!cts.IsCancellationRequested) Status(string.Join(" ", notes));
    }

    static string Short(Exception ex) => ex switch
    {
        TaskCanceledException => L.T("tagsearch.no answer (timed out)", "no answer (timed out)"),
        System.Net.Http.HttpRequestException h => L.T("tagsearch.could not connect", "could not connect") + (h.Message != "" ? $" ({h.Message})" : ""),
        _ => ex.Message,
    };

    void FocusHits()
    {
        _hits.UpdateLayout();
        if (_hits.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, _hits.SelectedIndex)) is ListBoxItem li) li.Focus();
        else _hits.Focus();
    }

    async void ShowHit()
    {
        _tagPanel.Children.Clear();
        _boxes.Clear();
        _tickButtons.Visibility = Visibility.Collapsed;
        _add.IsEnabled = false;
        if (_hits.SelectedItem is not LookupCandidate c) { _hitTitle.Text = ""; return; }
        _hitTitle.Text = c.ToString();
        List<TagSuggestion> tags;
        try
        {
            if (c.Tags == null) _tagPanel.Children.Add(new TextBlock { Text = L.T("tagsearch.Loading tags…", "Loading tags…"), Foreground = _status.Foreground });
            tags = Adjust(TagCleanup.Clean(await c.Provider.TagsAsync(c, _cts?.Token ?? default)));
        }
        catch (Exception ex)
        {
            if (_hits.SelectedItem != c) return;
            _tagPanel.Children.Clear();
            _tagPanel.Children.Add(new TextBlock { Text = L.T("tagsearch.Could not load tags:", "Could not load tags: ") + Short(ex), Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap });
            return;
        }
        if (_hits.SelectedItem != c) return; // another hit was picked meanwhile
        _tagPanel.Children.Clear();
        if (tags.Count == 0) { _tagPanel.Children.Add(new TextBlock { Text = L.T("tagsearch.No tags listed for this one.", "No tags listed for this one."), Foreground = _status.Foreground }); return; }

        var muted = (Brush)Application.Current.FindResource("MutedBrush");
        foreach (var group in tags.GroupBy(t => t.Category))
        {
            _tagPanel.Children.Add(new TextBlock { Text = group.Key, Foreground = muted, Margin = new Thickness(0, 6, 0, 2) });
            var wrap = new WrapPanel();
            foreach (var t in group)
            {
                bool has = _have.Any(h => TagCleanup.Key(h) == TagCleanup.Key(t.Name));
                var box = new CheckBox
                {
                    Content = t.Name.Replace('_', ' ') + (has ? L.T("tagsearch.(has it)", "  (has it)") : ""), IsChecked = has || t.Checked, IsEnabled = !has,
                    Foreground = Foreground, Margin = new Thickness(0, 2, 14, 2), ToolTip = t.Original != null ? L.T("tagsearch.The site calls it:", "The site calls it: ") + t.Original : null,
                };
                box.Checked += (_, _) => CountChosen();
                box.Unchecked += (_, _) => CountChosen();
                if (!has) _boxes.Add((box, t));
                wrap.Children.Add(box);
            }
            _tagPanel.Children.Add(wrap);
        }
        _tickButtons.Visibility = _boxes.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        CountChosen();
    }

    void CountChosen()
    {
        int n = _boxes.Count(b => b.Box.IsChecked == true);
        _add.Content = n == 0 ? L.T("tagsearch.Add tags (Ctrl+Enter)", "Add tags  (Ctrl+Enter)") : L.F("tagsearch.Add {} tag{} (Ctrl+Enter)", "Add {0} tag{1}  (Ctrl+Enter)", n, (n == 1 ? "" : "s"));
        _add.IsEnabled = n > 0;
    }

    /// <summary>The search on opening found this very file: add its default-ticked tags and close, no questions.</summary>
    async Task AddExact(LookupCandidate c, CancellationToken ct)
    {
        try
        {
            var tags = Adjust(TagCleanup.Clean(await c.Provider.TagsAsync(c, ct)));
            if (ct.IsCancellationRequested || !IsVisible) return;
            Chosen.Clear();
            Chosen.AddRange(tags.Where(t => t.Checked && !_have.Any(h => TagCleanup.Key(h) == TagCleanup.Key(t.Name))));
            if (Chosen.Count == 0)
            {
                if (_batch) { DialogResult = false; return; } // nothing to add: on to the next file
                Status(L.T("tagsearch.Exact match, but it has no new tags for this fil", "Exact match, but it has no new tags for this file.")); return;
            }
            AddedWithoutAsking = true;
            DialogResult = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* the list stays open to pick by hand */ }
        catch (OperationCanceledException) { }
    }

    void Apply()
    {
        Chosen.Clear();
        Chosen.AddRange(_boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Tag));
        if (Chosen.Count == 0) return;
        DialogResult = true;
    }

    void Status(string text) => _status.Text = text;
}
