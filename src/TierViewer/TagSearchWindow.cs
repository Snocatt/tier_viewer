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
    readonly TextBox _query = new() { MinWidth = 300, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 3, 4, 3) };
    readonly ComboBox _source = new() { Width = 190, Margin = new Thickness(8, 0, 8, 0) };
    readonly ListBox _hits = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly StackPanel _tagPanel = new();
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock _hitTitle = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
    readonly Button _add = new() { Content = "Add tags  (Ctrl+Enter)", MinWidth = 150, Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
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

    public TagSearchWindow(MediaItem item, IReadOnlyCollection<string> currentTags, IEnumerable<string> artistHints, int width, int height, string? batch = null)
    {
        _parsed = ParsedName.From(item.Name);
        _have = currentTags;
        _batch = batch != null;
        Title = (batch != null ? $"Tag search {batch} · " : "Tag search · ") + item.Name;
        Width = 820;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "TagSearch");
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("PanelBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        var muted = (Brush)Application.Current.FindResource("MutedBrush");
        _hits.Foreground = Foreground;
        ScrollViewer.SetHorizontalScrollBarVisibility(_hits, ScrollBarVisibility.Disabled);
        _status.Foreground = muted;
        SourceInitialized += (_, _) => Theme.UseDarkTitleBar(this);

        _source.Items.Add("Auto");
        _source.Items.Add(_tmdb.Name);
        _source.Items.Add(_r18.Name);
        _source.Items.Add(_r34.Name);
        _r34.Width = width;
        _r34.Height = height;
        _r34Query = Rule34Provider.QueryFor(item.Name, artistHints);
        _source.Items.Add(_r34v.Name);
        _r34v.Length = item.Duration;
        _r34vQuery = Rule34VideoProvider.QueryFor(item.Name);
        _r34v.FileKey = Rule34VideoProvider.Norm(_r34vQuery);
        _source.Items.Add(_stash.Name);
        _stash.FilePath = item.FullPath;
        _stash.Length = item.Duration;
        _sceneQuery = SceneTags.QueryFor(item.Name);
        _source.Items.Add(_online.Name);
        _online.FilePath = item.IsOnline ? "" : item.FullPath;
        _online.Known = item.Video ?? VideoRef.FromFile(item.FullPath);
        _online.Length = item.Duration;
        _onlineQuery = _online.QueryFor(item.Name);
        // A file that came from YouTube / Dailymotion starts there: its id is an exact match.
        _source.SelectedIndex = _online.Known != null ? 0 : Math.Clamp(Settings.Current.TagSearchPick, 0, 6);
        _query.Text = _online.Known != null || _source.SelectedIndex == 6 ? _onlineQuery : _source.SelectedIndex >= 5 ? _sceneQuery : _source.SelectedIndex == 4 ? _r34vQuery
            : _source.SelectedIndex == 3 || _r34Query.StartsWith("md5:") ? _r34Query : _parsed.Code ?? _parsed.Title;
        _tmdb.Year = _parsed.Year;
        _tmdb.TvHint = _parsed.Tv;

        var search = new Button { Content = "Search", MinWidth = 80 };
        search.Click += (_, _) => Search();
        _query.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Search(); }
            else if (e.Key == Key.Down && _hits.Items.Count > 0) { e.Handled = true; FocusHits(); }
        };
        _source.SelectionChanged += (_, _) =>
        {
            if (!IsLoaded) return;
            // Switching source swaps the query to what that source wants.
            Settings.Current.TagSearchPick = _source.SelectedIndex;
            Settings.Current.Save();
            if (_source.SelectedIndex == 3) _query.Text = _r34Query;
            else if (_source.SelectedIndex == 4) _query.Text = _r34vQuery;
            else if (_source.SelectedIndex == 6) _query.Text = _onlineQuery;
            else if (_source.SelectedIndex >= 5) _query.Text = _sceneQuery;
            else if (_source.SelectedIndex == 2 && _parsed.Code != null) _query.Text = _parsed.Code;
            else if (_query.Text == _r34Query || _query.Text == _r34vQuery || _query.Text == _sceneQuery || _query.Text == _onlineQuery || (_source.SelectedIndex == 1 && _query.Text == _parsed.Code)) _query.Text = _parsed.Code != null && _source.SelectedIndex == 0 ? _parsed.Code : _parsed.Title;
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
        var all = new Button { Content = "All  (Ctrl+A)", Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 2, 8, 2) };
        var none = new Button { Content = "None  (Ctrl+D)", Padding = new Thickness(8, 2, 8, 2) };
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

        var cancel = new Button { Content = _batch ? "Skip  (Esc)" : "Close", IsCancel = true, MinWidth = 90 };
        var stop = new Button { Content = "Stop", MinWidth = 70, Margin = new Thickness(8, 0, 0, 0), Visibility = _batch ? Visibility.Visible : Visibility.Collapsed };
        stop.Click += (_, _) => { StopBatch = true; DialogResult = false; };
        var note = new TextBlock
        {
            Text = "Tags go into categories (genre, actor, studio, series…). Nothing is written into the file.",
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
        if (query == "") { Status("Type a title or a product code."); return; }

        // Auto: a product code goes to R18.dev first; nothing found (or no code) falls back to TMDB.
        var order = _source.SelectedIndex switch
        {
            1 => new ITagProvider[] { _tmdb },
            2 => new ITagProvider[] { _r18 },
            3 => new ITagProvider[] { _r34 },
            4 => new ITagProvider[] { _r34v, _r34 }, // rule34.xxx only while rule34video is refusing lookups
            5 => new ITagProvider[] { _stash },
            6 => new ITagProvider[] { _online },
            _ when VideoRef.FromUrl(query) != null => new ITagProvider[] { _online },
            _ when query.StartsWith("md5:", StringComparison.OrdinalIgnoreCase) => new ITagProvider[] { _r34 },
            _ => ParsedName.FindCode(query) != null ? new ITagProvider[] { _r18, _tmdb } : new ITagProvider[] { _tmdb },
        };
        var notes = new List<string>();
        foreach (var p in order)
        {
            // A code typed alone falls back to the file's title; typed text keeps its words minus the code.
            var q = p == _tmdb && order.Length > 1
                ? (query == _parsed.Code ? _parsed.Title : System.Text.RegularExpressions.Regex.Replace(query, @"[A-Za-z]{2,6}[-_]?\d{2,5}", " ").Trim())
                : query;
            if (p == _r34 && order[0] == _r34v)
            {
                if (!Rule34VideoProvider.Blocked) continue;
                // The typed text is a rule34video title search; rule34.xxx gets its own default unless the user edited it.
                q = query == _r34vQuery ? _r34Query : query;
            }
            if (q == "") { notes.Add($"{p.Name}: no title to search."); continue; }
            if (p.Unavailable is { } why) { notes.Add(why); continue; }
            Status($"Searching {p.Name} for \"{q}\"…");
            try
            {
                var found = await p.SearchAsync(q, cts.Token);
                if (cts.IsCancellationRequested) return;
                if (found.Count == 0) { notes.Add($"{p.Name}: nothing found for \"{q}\"."); continue; }
                foreach (var c in found) _hits.Items.Add(c);
                Status($"{p.Name}: {found.Count} found. ↑/↓ pick, Tab to the tags, Ctrl+Enter adds them." +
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
        TaskCanceledException => "no answer (timed out)",
        System.Net.Http.HttpRequestException h => "could not connect" + (h.Message != "" ? $" ({h.Message})" : ""),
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
            if (c.Tags == null) _tagPanel.Children.Add(new TextBlock { Text = "Loading tags…", Foreground = _status.Foreground });
            tags = TagCleanup.Clean(await c.Provider.TagsAsync(c, _cts?.Token ?? default));
        }
        catch (Exception ex)
        {
            if (_hits.SelectedItem != c) return;
            _tagPanel.Children.Clear();
            _tagPanel.Children.Add(new TextBlock { Text = "Could not load tags: " + Short(ex), Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap });
            return;
        }
        if (_hits.SelectedItem != c) return; // another hit was picked meanwhile
        _tagPanel.Children.Clear();
        if (tags.Count == 0) { _tagPanel.Children.Add(new TextBlock { Text = "No tags listed for this one.", Foreground = _status.Foreground }); return; }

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
                    Content = t.Name.Replace('_', ' ') + (has ? "  (has it)" : ""), IsChecked = has || t.Checked, IsEnabled = !has,
                    Foreground = Foreground, Margin = new Thickness(0, 2, 14, 2), ToolTip = t.Original != null ? "The site calls it: " + t.Original : null,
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
        _add.Content = n == 0 ? "Add tags  (Ctrl+Enter)" : $"Add {n} tag{(n == 1 ? "" : "s")}  (Ctrl+Enter)";
        _add.IsEnabled = n > 0;
    }

    /// <summary>The search on opening found this very file: add its default-ticked tags and close, no questions.</summary>
    async Task AddExact(LookupCandidate c, CancellationToken ct)
    {
        try
        {
            var tags = TagCleanup.Clean(await c.Provider.TagsAsync(c, ct));
            if (ct.IsCancellationRequested || !IsVisible) return;
            Chosen.Clear();
            Chosen.AddRange(tags.Where(t => t.Checked && !_have.Any(h => TagCleanup.Key(h) == TagCleanup.Key(t.Name))));
            if (Chosen.Count == 0)
            {
                if (_batch) { DialogResult = false; return; } // nothing to add: on to the next file
                Status("Exact match, but it has no new tags for this file."); return;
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
