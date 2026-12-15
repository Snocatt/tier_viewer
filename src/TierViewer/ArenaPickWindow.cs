using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TierViewer;

/// <summary>
/// Choosing the arena's entrants among streaming videos by what the site says about them: channel, words or #hashtag,
/// views, likes, upload day and length; then how many, and whether they are seeded (best first, so the strongest meet
/// late) or drawn at random. Likes, upload day and hashtags need each video's own page: "Read details" fetches the missing ones.
/// </summary>
public sealed class ArenaPickWindow : Window
{
    public sealed record Result(List<MediaItem> Entries, bool Seeded, Dictionary<MediaItem, string>? Labels, string Title);

    readonly Library _lib;
    readonly List<MediaItem> _all;
    readonly string _title;
    readonly ComboBox _channel = new() { Width = 300 };
    readonly TextBox _words = new() { Width = 300, ToolTip = "Words in the title, channel or tags; #word = that hashtag or site tag. All words must match." };
    readonly TextBox _views = new() { Width = 90, ToolTip = "e.g. 10000, 10k, 1.5m" };
    readonly TextBox _likes = new() { Width = 90, ToolTip = "e.g. 500, 2k" };
    readonly ComboBox _uploaded = new() { Width = 200 };
    readonly TextBox _minLen = new() { Width = 50 };
    readonly TextBox _maxLen = new() { Width = 50 };
    readonly ComboBox _count = new() { Width = 90 };
    readonly ComboBox _seed = new() { Width = 200 };
    readonly TextBlock _status = Ui.Note("", 10, 0);
    readonly Button _details;
    readonly Button _start;
    CancellationTokenSource? _reading;
    public Result? Chosen { get; private set; }

    static readonly (string Name, int Days)[] UploadChoices =
        { ("Any time", 0), ("Last 30 days", 30), ("Last year", 365), ("Last 3 years", 1095), ("Older than a year", -365), ("Older than 3 years", -1095) };
    static readonly string[] SeedChoices =
        { "Random draw", "Most viewed first", "Most liked first", "Newest first", "Oldest first", "Longest first", "Shortest first", "Highest tier first" };

    public ArenaPickWindow(Library lib, IReadOnlyList<MediaItem> items, string title)
    {
        _lib = lib;
        _all = items.Where(i => i.IsOnline).ToList();
        _title = title;
        Title = "Arena · choose the entrants";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Ui.Dress(this);

        _channel.Items.Add("Any channel");
        foreach (var g in _all.GroupBy(i => i.Online!.Channel).Where(g => g.Key != "").OrderByDescending(g => g.Count()).ThenBy(g => g.Key))
            _channel.Items.Add(new ComboBoxItem { Content = $"{g.Key} ({g.Count()})", Tag = g.Key });
        _channel.SelectedIndex = 0;
        foreach (var (name, _) in UploadChoices) _uploaded.Items.Add(name);
        _uploaded.SelectedIndex = 0;
        foreach (var n in new[] { 4, 8, 16, 32, 64 }) _count.Items.Add(n);
        _count.SelectedItem = new[] { 64, 32, 16, 8, 4 }.FirstOrDefault(n => n <= _all.Count, 4);
        foreach (var s in SeedChoices) _seed.Items.Add(s);
        _seed.SelectedIndex = 0;

        _details = Ui.Btn("Read details", ReadDetails, "Read likes, upload day and hashtags from each video's page (a few seconds per video)");
        _start = Ui.Btn("Start", Start);
        _start.IsDefault = true;
        var cancel = Ui.Btn("Cancel", Close);
        cancel.IsCancel = true;

        var len = new StackPanel { Orientation = Orientation.Horizontal };
        len.Children.Add(_minLen);
        len.Children.Add(new TextBlock { Text = "  to  ", VerticalAlignment = VerticalAlignment.Center });
        len.Children.Add(_maxLen);

        var root = new StackPanel { Margin = new Thickness(18, 4, 18, 14), MinWidth = 520 };
        root.Children.Add(Ui.Heading($"Arena · {title}"));
        root.Children.Add(Ui.Note($"{_all.Count} streaming videos. Empty boxes don't filter."));
        root.Children.Add(Ui.Section("Who can enter"));
        root.Children.Add(Ui.Row("Channel", _channel));
        root.Children.Add(Ui.Row("Words or #hashtag", _words));
        root.Children.Add(Ui.Row("Views at least", _views));
        root.Children.Add(Ui.Row("Likes at least", _likes));
        root.Children.Add(Ui.Row("Uploaded", _uploaded));
        root.Children.Add(Ui.Row("Length", len, "minutes"));
        root.Children.Add(Ui.Section("Bracket"));
        root.Children.Add(Ui.Row("Entrants", _count));
        root.Children.Add(Ui.Row("Seeding", _seed));
        root.Children.Add(Ui.Note("Random draw picks at random among the matches. Any other order takes the top ones and seeds them, so #1 and #2 can only meet in the final.", 4));
        var bottom = new DockPanel { LastChildFill = true };
        var buttons = Ui.Buttons(_start, cancel);
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        left.Children.Add(_details);
        bottom.Children.Add(left);
        root.Children.Add(_status);
        root.Children.Add(bottom);
        Content = root;

        foreach (var t in new[] { _words, _views, _likes, _minLen, _maxLen }) t.TextChanged += (_, _) => Update();
        foreach (var c in new[] { _channel, _uploaded, _count, _seed }) c.SelectionChanged += (_, _) => Update();
        Loaded += (_, _) => { _words.Focus(); Update(); };
        Closed += (_, _) => _reading?.Cancel();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && _reading != null) { _reading.Cancel(); e.Handled = true; } };
    }

    /// <summary>"10k" → 10000, "1.5m" → 1500000; null for an empty or unreadable box.</summary>
    public static long? ParseCount(string text)
    {
        text = text.Trim().Replace(",", "").ToLowerInvariant();
        if (text == "") return null;
        double mult = text.EndsWith("k") ? 1e3 : text.EndsWith("m") ? 1e6 : text.EndsWith("b") ? 1e9 : 1;
        if (mult > 1) text = text[..^1];
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (long)(v * mult) : null;
    }

    public static string Short(long n) => n >= 1_000_000_000 ? $"{n / 1e9:0.#}B" : n >= 1_000_000 ? $"{n / 1e6:0.#}M" : n >= 1000 ? $"{n / 1e3:0.#}K" : n.ToString();

    static DateTime? Day(OnlineRecord r) =>
        DateTime.TryParseExact(r.Uploaded, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    static double? Minutes(string s) => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>The videos every filter lets through.</summary>
    List<MediaItem> Matches()
    {
        string? channel = (_channel.SelectedItem as ComboBoxItem)?.Tag as string;
        var words = _words.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        long? views = ParseCount(_views.Text), likes = ParseCount(_likes.Text);
        int days = UploadChoices[Math.Max(0, _uploaded.SelectedIndex)].Days;
        double? min = Minutes(_minLen.Text), max = Minutes(_maxLen.Text);
        return _all.Where(i =>
        {
            var r = i.Online!;
            if (channel != null && r.Channel != channel) return false;
            foreach (var w in words)
            {
                if (w.Length > 1 && w[0] == '#') { if (!r.Hashtags.Contains(w[1..].ToLowerInvariant())) return false; }
                else if (!(i.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || r.Channel.Contains(w, StringComparison.OrdinalIgnoreCase)
                           || r.Hashtags.Any(h => h.Contains(w, StringComparison.OrdinalIgnoreCase)))) return false;
            }
            if (views != null && !(r.Views >= views)) return false;
            if (likes != null && !(r.Likes >= likes)) return false;
            if (days != 0)
            {
                if (Day(r) is not { } d) return false;
                if (days > 0 && d < DateTime.Today.AddDays(-days)) return false;
                if (days < 0 && d > DateTime.Today.AddDays(days)) return false;
            }
            double? len = i.Duration?.TotalMinutes;
            if (min != null && !(len >= min)) return false;
            if (max != null && !(len <= max)) return false;
            return true;
        }).ToList();
    }

    /// <summary>The filters that need a video's own page (likes, upload day, hashtags) are in use.</summary>
    bool NeedsDetails => ParseCount(_likes.Text) != null || _uploaded.SelectedIndex > 0 || _words.Text.Contains('#')
        || _seed.SelectedIndex is 2 or 3 or 4;

    void Update()
    {
        if (!IsLoaded) return;
        int n = Matches().Count, missing = _all.Count(i => i.Online!.Checked == null);
        int count = (int)(_count.SelectedItem ?? 8);
        _status.Text = $"{n} of {_all.Count} videos match" + (n > 0 ? $"; {Math.Min(n, count)} will enter." : ".")
            + (missing > 0 && NeedsDetails ? $"\n{missing} videos have no details yet (likes, upload day, hashtags), so these filters skip them. Read details first." : "");
        _start.IsEnabled = n >= 2 && _reading == null;
        _details.IsEnabled = _reading == null && missing > 0;
        _details.Content = missing > 0 ? $"Read details ({missing})" : "Details read";
    }

    async void ReadDetails()
    {
        var todo = _all.Where(i => i.Online!.Checked == null && i.Video != null).ToList();
        if (todo.Count == 0) return;
        _reading = new CancellationTokenSource();
        var ct = _reading.Token;
        int done = 0, failed = 0;
        _details.IsEnabled = _start.IsEnabled = false;
        YtDlp.Prepare();
        using var gate = new SemaphoreSlim(3);
        var tasks = todo.Select(async item =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(true);
            try
            {
                var info = await YtDlp.Info(item.Video!, ct).ConfigureAwait(true);
                _lib.UpdateOnline(item, info, save: false);
            }
            catch (OperationCanceledException) { }
            catch { failed++; }
            finally
            {
                gate.Release();
                done++;
                if (!ct.IsCancellationRequested) _status.Text = $"Reading details {done} / {todo.Count}…  (Esc stops)";
            }
        }).ToList();
        try { await Task.WhenAll(tasks); } catch (OperationCanceledException) { }
        _lib.Save();
        _reading = null;
        Update();
        if (failed > 0) _status.Text += $"\n{failed} could not be read (private, removed, or the site refused).";
    }

    void Start()
    {
        var matches = Matches();
        if (matches.Count < 2) return;
        int count = (int)(_count.SelectedItem ?? 8);
        int seed = _seed.SelectedIndex;
        Func<MediaItem, string>? label = null;
        IEnumerable<MediaItem> ordered;
        switch (seed)
        {
            case 1: ordered = matches.OrderByDescending(i => i.Online!.Views ?? -1); label = i => i.Online!.Views is { } v ? Short(v) + " views" : "views ?"; break;
            case 2: ordered = matches.OrderByDescending(i => i.Online!.Likes ?? -1); label = i => i.Online!.Likes is { } v ? Short(v) + " likes" : "likes ?"; break;
            case 3: ordered = matches.OrderByDescending(i => Day(i.Online!) ?? DateTime.MinValue); label = i => Day(i.Online!)?.ToString("yyyy-MM-dd") ?? "date ?"; break;
            case 4: ordered = matches.OrderBy(i => Day(i.Online!) ?? DateTime.MaxValue); label = i => Day(i.Online!)?.ToString("yyyy-MM-dd") ?? "date ?"; break;
            case 5: ordered = matches.OrderByDescending(i => i.Duration ?? TimeSpan.Zero); label = i => i.DurationText; break;
            case 6: ordered = matches.OrderBy(i => i.Duration ?? TimeSpan.MaxValue); label = i => i.DurationText; break;
            case 7: ordered = matches.OrderByDescending(i => i.Stars ?? 0); label = i => i.Stars is { } s ? Config.ByStars(s)?.Label ?? "" : "unrated"; break;
            default: ordered = matches.OrderBy(_ => Random.Shared.Next()); break;
        }
        var entries = ordered.Take(count).ToList();
        bool seeded = seed > 0;
        Dictionary<MediaItem, string>? labels = label == null ? null
            : entries.Select((e, n) => (e, n)).ToDictionary(x => x.e, x => $"#{x.n + 1} · {label(x.e)}");
        Chosen = new Result(entries, seeded, labels, _title);
        DialogResult = true;
    }
}
