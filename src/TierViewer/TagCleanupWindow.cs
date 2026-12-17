using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// Tag clean-up wizard: groups of tags that probably mean the same thing (<see cref="TagClusters"/>), each with
/// a name to keep and the tags to fold into it. Tick groups and tags, merge them all in one go, undo.
/// Merges become aliases (CentralDb.TagRenames) that tidy future online tags; unticked tags in a merged group
/// and "Not the same" groups are remembered (Settings.IgnoredMerges) and not suggested again.
/// </summary>
public sealed class TagCleanupWindow : Window
{
    sealed class Group
    {
        public required TagClusters.Cluster Cluster;
        public required Border Card;
        public required CheckBox On;
        public required TextBox Name;
        public required List<(string Tag, CheckBox Box)> Tags;
        public string KeepName => Name.Text.Trim().TrimStart('#');
        public List<string> Ticked => Tags.Where(t => t.Box.IsChecked == true).Select(t => t.Tag).ToList();
        /// <summary>Something to do: two tags or more, or one tag under a new name.</summary>
        public bool Valid => KeepName != "" && (Ticked.Count > 1 || (Ticked.Count == 1 && !string.Equals(Ticked[0], KeepName, StringComparison.OrdinalIgnoreCase)));
    }

    sealed record Step(int LibraryUndos, CentralDb.TagState Central, HashSet<string> Ignored,
        Dictionary<string, string> Colors, Dictionary<string, string> Categories, string What);

    readonly Library _library;
    readonly StackPanel _cards = new();
    readonly ScrollViewer _scroll;
    readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly Button _merge = new() { Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsDefault = false };
    readonly Button _undo = new() { Content = L.T("tagcleanup.Undo (Ctrl+Z)", "Undo (Ctrl+Z)"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) };
    readonly Button _ask = new() { Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
    /// <summary>Groups the AI found (kept until the window closes; refreshed after each merge).</summary>
    List<TagClusters.Cluster> _aiFound = new();
    List<TagClusters.Cluster> _aiClusters = new();
    CancellationTokenSource? _cts;
    readonly List<Group> _groups = new();
    readonly Stack<Step> _steps = new();
    readonly Brush _muted = (Brush)Application.Current.FindResource("MutedBrush");
    readonly Brush _border = (Brush)Application.Current.FindResource("BorderBrush");
    readonly Brush _accent = (Brush)Application.Current.FindResource("AccentBrush");
    int _current;

    public TagCleanupWindow(Library library)
    {
        _library = library;
        Title = L.T("tagcleanup.Clean up tags", "Clean up tags");
        Width = 680;
        Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "TagCleanup");
        ShowInTaskbar = false;
        Ui.Dress(this);
        _summary.Foreground = _status.Foreground = _muted;

        var top = new StackPanel { Margin = new Thickness(14, 12, 14, 8) };
        top.Children.Add(_summary);
        top.Children.Add(new TextBlock
        {
            Foreground = _muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
            Text = L.T("tagcleanup.↑↓ group · Space tick group · 1–9 tick a tag · F", "↑↓ group · Space tick group · 1–9 tick a tag · F2 or Shift+1–9 name to keep · N not the same · A tick all · Enter merge ticked · Ctrl+Z undo"),
        });
        _scroll = new ScrollViewer { Content = _cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(14, 0, 14, 0), Focusable = false };

        var close = new Button { Content = L.T("tagcleanup.Close", "Close"), IsCancel = true, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0) };
        var bottom = new DockPanel { Margin = new Thickness(14, 10, 14, 14) };
        foreach (var b in new[] { close, _merge, _undo }) { DockPanel.SetDock(b, Dock.Right); bottom.Children.Add(b); }
        DockPanel.SetDock(_ask, Dock.Left);
        bottom.Children.Add(_ask);
        bottom.Children.Add(_status);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(_scroll);
        Content = root;

        _merge.Click += (_, _) => Merge();
        _undo.Click += (_, _) => Undo();
        _ask.Click += async (_, _) => await AskAi();
        Closed += (_, _) => _cts?.Cancel();
        SetAskButton();
        PreviewKeyDown += OnKey;
        Loaded += (_, _) => Focus();
        Fill();
    }

    void Fill()
    {
        _cards.Children.Clear();
        _groups.Clear();
        var clusters = TagClusters.Find(_library);
        foreach (var c in clusters) _groups.Add(MakeGroup(c));
        var known = _library.TagCounts().Select(c => TagDb.AsciiLower(c.Tag)).ToHashSet();
        _aiClusters = _aiFound.Select(c => Refresh(c, known)).OfType<TagClusters.Cluster>().ToList();
        foreach (var c in _aiClusters) _groups.Add(MakeGroup(c));
        foreach (var g in _groups) _cards.Children.Add(g.Card);
        if (_groups.Count == 0)
            _cards.Children.Add(new TextBlock { Text = L.T("tagcleanup.No similar tags left. Nice and tidy.", "No similar tags left. Nice and tidy."), Foreground = _muted, Margin = new Thickness(0, 20, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
        int tags = clusters.Concat(_aiClusters).Sum(c => c.Others.Count + 1);
        _summary.Text = _groups.Count == 0 ? L.T("tagcleanup.Tags that look like the same thing are grouped h", "Tags that look like the same thing are grouped here.") :
            L.F("tagcleanup.{} groups of similar tags ({} tags). Sure matche", "{0} groups of similar tags ({1} tags). Sure matches are ticked; looser ones (name inside a name, always together) are not.", _groups.Count, tags);
        if (_aiClusters.Count > 0) _summary.Text += " " + L.F("tagcleanup.ai.summary", "{0} of the groups come from AI (same meaning, other spelling or language): check them before merging.", _aiClusters.Count);
        _current = Math.Clamp(_current, 0, Math.Max(0, _groups.Count - 1));
        Highlight();
        Update();
    }

    void SetAskButton()
    {
        var provider = Ai.ProviderFor("tags");
        _ask.Content = _cts != null ? L.T("tagcleanup.ai.stop", "Stop AI") : L.T("tagcleanup.ai.ask", "Find same meaning with AI…");
        _ask.IsEnabled = _cts != null || provider != Ai.None;
        _ask.ToolTip = provider == Ai.None
            ? L.T("tagcleanup.ai.off", "AI is off. Pick a provider in Preferences › AI to also find translations, abbreviations and synonyms.")
            : L.F("tagcleanup.ai.tip", "Ask {0} ({1}) for tags that mean the same but are written differently: Korean / Japanese / English, abbreviations, romanizations, synonyms. Nothing is merged until you tick and merge it.",
                Ai.Info(provider).Name, Ai.Model(provider));
    }

    async Task AskAi()
    {
        if (_cts != null) { _cts.Cancel(); return; }
        var client = Ai.For("tags");
        if (client == null) { Say(L.T("tagcleanup.ai.off", "AI is off. Pick a provider in Preferences › AI to also find translations, abbreviations and synonyms.")); return; }
        _cts = new CancellationTokenSource();
        SetAskButton();
        try
        {
            var rules = TagClusters.Find(_library);
            var r = await TagCleanupAi.FindAsync(_library, client, rules,
                (done, all) => Say(L.F("tagcleanup.ai.asking", "Asking {0}… {1} of {2} tags", client.Model, done, all) +
                    (done == 0 ? L.T("tagcleanup.ai.loading", " (a local model can take a minute to load)") : "")), _cts.Token);
            _aiFound = r.Clusters;
            Fill();
            var parts = new List<string> { L.F("tagcleanup.ai.found", "AI found {0} more groups", _aiClusters.Count) };
            if (r.Blocked > 0) parts.Add(L.F("tagcleanup.ai.blocked", "{0} questions blocked by the service", r.Blocked));
            if (r.Failed > 0) parts.Add(L.F("tagcleanup.ai.failed", "{0} failed: {1}", r.Failed, r.Error));
            Say(string.Join(" · ", parts) + (_aiClusters.Count > 0 ? L.T("tagcleanup.ai.check", ". They are not ticked: tick the ones that really are the same.") : "."));
        }
        catch (OperationCanceledException) { if (IsLoaded) Say(L.T("tagcleanup.ai.stopped", "AI stopped.")); }
        finally
        {
            _cts.Dispose();
            _cts = null;
            if (IsLoaded) SetAskButton();
        }
    }

    /// <summary>An AI group after a merge: only tags still in the library and not marked "Not the same"; null when under two are left.</summary>
    TagClusters.Cluster? Refresh(TagClusters.Cluster c, HashSet<string> known)
    {
        var keep = new List<TagClusters.Member>();
        foreach (var m in new[] { new TagClusters.Member(c.Target, c.TargetCount, 0, TagClusters.Why.Ai) }.Concat(c.Others))
            if (known.Contains(TagDb.AsciiLower(m.Tag)) && keep.All(k => !TagClusters.IsIgnored(k.Tag, m.Tag)))
                keep.Add(m with { Here = _library.TagCount(m.Tag) });
        if (keep.Count < 2) return null;
        return new TagClusters.Cluster(keep[0].Tag, keep[0].Count, keep.Skip(1).ToList());
    }    Group MakeGroup(TagClusters.Cluster c)
    {
        var all = new List<(string Tag, int Count, int Here, TagClusters.Why? Why)> { (c.Target, c.TargetCount, _library.TagCount(c.Target), null) };
        all.AddRange(c.Others.Select(o => (o.Tag, o.Count, o.Here, (TagClusters.Why?)o.Why)));
        bool sure = c.Others.Any(o => TagClusters.Strong(o.Why));

        var on = new CheckBox { IsChecked = sure, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), ToolTip = L.T("tagcleanup.Merge this group (Space)", "Merge this group (Space)") };
        var name = new TextBox { MinWidth = 220, Text = c.Target, Padding = new Thickness(4, 1, 4, 1), ToolTip = L.T("tagcleanup.Name to keep (F2 to type; Shift+1–9 or double-cl", "Name to keep (F2 to type; Shift+1–9 or double-click a tag below to keep its name)") };
        var notSame = new Button { Content = L.T("tagcleanup.Not the same", "Not the same"), Padding = new Thickness(10, 1, 10, 1), ToolTip = L.T("tagcleanup.Don't suggest these together again (N)", "Don't suggest these together again (N)") };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(notSame, Dock.Right);
        head.Children.Add(notSame);
        head.Children.Add(on);
        head.Children.Add(new TextBlock { Text = L.T("tagcleanup.Keep as #", "Keep as  #"), Foreground = _muted, VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(new Border { Child = name, HorizontalAlignment = HorizontalAlignment.Left });

        var body = new StackPanel { Margin = new Thickness(24, 0, 0, 0) };
        var boxes = new List<(string, CheckBox)>();
        int i = 0;
        foreach (var (tag, count, here, why) in all)
        {
            i++;
            var files = (here == 1 ? L.T("tagcleanup.1 file", "1 file") : L.F("tagcleanup.{} files", "{0} files", here)) + (count > here ? L.F("tagcleanup.· {} in all", " · {0} in all", count) : "");
            var reason = why is { } w ? TagClusters.Describe(w) : L.T("tagcleanup.most used", "most used");
            var box = new CheckBox
            {
                IsChecked = why is not { } ww || TagClusters.Strong(ww), Margin = new Thickness(0, 1, 0, 1), Foreground = Foreground,
                Content = new TextBlock
                {
                    Inlines =
                    {
                        new System.Windows.Documents.Run(i <= 9 ? $"{i}  " : "    ") { Foreground = _muted },
                        new System.Windows.Documents.Run("#" + tag),
                        new System.Windows.Documents.Run($"   {files}  ·  {reason}") { Foreground = _muted },
                    },
                },
            };
            var keepTag = tag;
            box.MouseDoubleClick += (_, e) => { name.Text = keepTag; box.IsChecked = true; e.Handled = true; };
            boxes.Add((tag, box));
            body.Children.Add(box);
        }

        var card = new Border
        {
            Background = (Brush)Application.Current.FindResource("CardBrush"), BorderBrush = _border, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 8),
            Child = new StackPanel { Children = { head, body } },
        };
        var g = new Group { Cluster = c, Card = card, On = on, Name = name, Tags = boxes };
        card.MouseLeftButtonDown += (_, _) => { _current = _groups.IndexOf(g); Highlight(); };
        notSame.Click += (_, _) => NotSame(g);
        on.Click += (_, _) => Update();
        foreach (var (_, b) in boxes) b.Click += (_, _) => { if (g.Ticked.Count > 0) g.On.IsChecked = true; Update(); };
        name.TextChanged += (_, _) => Update();
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter || e.Key == Key.Escape) { Focus(); e.Handled = true; } };
        return g;
    }

    void Highlight()
    {
        for (int i = 0; i < _groups.Count; i++)
        {
            _groups[i].Card.BorderBrush = i == _current ? _accent : _border;
            _groups[i].Card.BorderThickness = new Thickness(i == _current ? 2 : 1);
        }
        if (_current < _groups.Count) _groups[_current].Card.BringIntoView();
    }

    List<Group> Chosen => _groups.Where(g => g.On.IsChecked == true && g.Valid).ToList();

    void Update()
    {
        var chosen = Chosen;
        int tags = chosen.Sum(g => g.Ticked.Count(t => !string.Equals(t, g.KeepName, StringComparison.OrdinalIgnoreCase)));
        _merge.Content = chosen.Count == 0 ? L.T("tagcleanup.Merge ticked (Enter)", "Merge ticked (Enter)") : L.F("tagcleanup.Merge {} {} (Enter)", "Merge {0} {1} (Enter)", chosen.Count, (chosen.Count == 1 ? "group" : "groups"));
        _merge.IsEnabled = chosen.Count > 0;
        _undo.IsEnabled = _steps.Count > 0;
        if (_status.Tag is not string) _status.Text = chosen.Count == 0 ? "" : L.F("tagcleanup.{} {} will be folded into {} {}, in every librar", "{0} {1} will be folded into {2} {3}, in every library.", tags, (tags == 1 ? "tag" : "tags"), chosen.Count, (chosen.Count == 1 ? "name" : "names"));
        _status.Tag = null;
    }

    void Say(string text) { _status.Text = text; _status.Tag = text; Update(); }

    void OnKey(object sender, KeyEventArgs e)
    {
        // Typing in the name box is left alone.
        if (Keyboard.FocusedElement is TextBox) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control), shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var g = _current < _groups.Count ? _groups[_current] : null;
        switch (key)
        {
            case Key.Down or Key.J when !ctrl:
                if (_current < _groups.Count - 1) { _current++; Highlight(); }
                break;
            case Key.Up or Key.K when !ctrl:
                if (_current > 0) { _current--; Highlight(); }
                break;
            case Key.PageDown: _current = Math.Min(_groups.Count - 1, _current + 5); Highlight(); break;
            case Key.PageUp: _current = Math.Max(0, _current - 5); Highlight(); break;
            case Key.Home: _current = 0; Highlight(); break;
            case Key.End: _current = Math.Max(0, _groups.Count - 1); Highlight(); break;
            case Key.Space when g != null:
                g.On.IsChecked = g.On.IsChecked != true;
                Update();
                break;
            case >= Key.D1 and <= Key.D9 or >= Key.NumPad1 and <= Key.NumPad9 when g != null:
            {
                int n = key >= Key.NumPad1 ? key - Key.NumPad1 : key - Key.D1;
                if (n < g.Tags.Count)
                {
                    var b = g.Tags[n].Box;
                    if (shift) { g.Name.Text = g.Tags[n].Tag; b.IsChecked = true; }
                    else b.IsChecked = b.IsChecked != true;
                    if (g.Ticked.Count > 0) g.On.IsChecked = true;
                    Update();
                }
                break;
            }
            case Key.F2 when g != null:
                g.Name.Focus();
                g.Name.SelectAll();
                break;
            case Key.N or Key.Delete when g != null:
                NotSame(g);
                break;
            case Key.A when !ctrl:
            {
                bool tick = shift ? false : !_groups.All(x => x.On.IsChecked == true);
                foreach (var x in _groups) x.On.IsChecked = tick;
                Update();
                break;
            }
            case Key.Enter:
                Merge();
                break;
            case Key.Z when ctrl:
            case Key.U when !ctrl:
                Undo();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    Step Snapshot(string what) => new(0, CentralDb.Current.SaveTagState(), new HashSet<string>(Settings.Current.IgnoredMerges),
        new Dictionary<string, string>(Settings.Current.TagColors), new Dictionary<string, string>(Settings.Current.TagCategories), what);

    void NotSame(Group g)
    {
        _steps.Push(Snapshot(L.T("tagcleanup.Not the same: #", "Not the same: #") + g.Cluster.Target));
        var tags = g.Tags.Select(t => t.Tag).ToList();
        for (int i = 0; i < tags.Count; i++)
            for (int j = i + 1; j < tags.Count; j++)
                Settings.Current.IgnoredMerges.Add(TagClusters.PairKey(tags[i], tags[j]));
        Settings.Current.Save();
        Fill();
        Say(L.F("tagcleanup.#{} won't be suggested together again (Ctrl+Z un", "#{0} won't be suggested together again (Ctrl+Z undoes).", string.Join(", #", tags)));
    }

    void Merge()
    {
        var chosen = Chosen;
        if (chosen.Count == 0) return;
        var step = Snapshot("");
        int undos = 0, folded = 0;
        var s = Settings.Current;
        foreach (var g in chosen)
        {
            var to = g.KeepName;
            var from = g.Ticked;
            folded += from.Count(t => !string.Equals(t, to, StringComparison.OrdinalIgnoreCase));
            if (_library.ReplaceTags(from, to) > 0) undos++;
            // Colour and category: the kept name's own first, then the first ticked tag that has one.
            foreach (var f in from.OrderByDescending(f => string.Equals(f, to, StringComparison.OrdinalIgnoreCase)))
                TagStyle.Rename(f, to);
            // Left out on purpose: remember it as a different tag.
            foreach (var (tag, box) in g.Tags)
                if (box.IsChecked != true) s.IgnoredMerges.Add(TagClusters.PairKey(tag, to));
        }
        s.Save();
        CentralDb.Current.SaveIfChanged();
        var what = L.F("tagcleanup.Merged {} {} into {} {}", "Merged {0} {1} into {2} {3}", folded, (folded == 1 ? "tag" : "tags"), chosen.Count, (chosen.Count == 1 ? "name" : "names"));
        _steps.Push(step with { LibraryUndos = undos, What = what });
        Fill();
        Say(what + L.T("tagcleanup.. Ctrl+Z undoes.", ". Ctrl+Z undoes."));
    }

    void Undo()
    {
        if (_steps.Count == 0) { Say(L.T("tagcleanup.Nothing to undo here.", "Nothing to undo here.")); return; }
        var step = _steps.Pop();
        for (int i = 0; i < step.LibraryUndos; i++) _library.Undo();
        CentralDb.Current.RestoreTagState(step.Central);
        CentralDb.Current.SaveIfChanged();
        var s = Settings.Current;
        s.IgnoredMerges = step.Ignored;
        s.TagColors.Clear();
        foreach (var (k, v) in step.Colors) s.TagColors[k] = v;
        s.TagCategories.Clear();
        foreach (var (k, v) in step.Categories) s.TagCategories[k] = v;
        s.Save();
        Fill();
        Say(L.T("tagcleanup.Undone:", "Undone: ") + (step.What == "" ? L.T("tagcleanup.last change", "last change") : step.What) + ".");
    }
}
