using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// Preferences: a page list on the left (flow order), a settings search, and the pages, each in its own
/// partial file (General, Subtitles, Tiers, Tags, Streaming, AI). Changes apply on Save.
/// App-wide values go to <see cref="Settings"/>.
/// </summary>
public sealed partial class PreferencesWindow : Window
{
    readonly Library? _library;
    readonly Action<string>? _run;
    readonly TextBlock _error = new() { Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap };
    readonly TextBox _search = new() { Margin = new Thickness(10, 12, 10, 8), ToolTip = L.T("preferences.Search settings (Ctrl+F)", "Search settings (Ctrl+F)") };
    readonly TextBlock _searchHint = new() { Text = L.T("preferences.⌕ Search settings", "⌕ Search settings"), IsHitTestVisible = false, Margin = new Thickness(20, 17, 0, 0) };
    readonly StackPanel _nav = new();
    readonly StackPanel _pages = new() { Margin = new Thickness(22, 14, 22, 18) };
    readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBlock _noMatch = new() { Text = L.T("preferences.No setting matches.", "No setting matches."), Visibility = Visibility.Collapsed };
    readonly List<Page> _pageList = new();
    int _shown;

    /// <summary>A page: its name, extra search words (Korean too), its panel and its button in the list.</summary>
    sealed record Page(string Name, string Words, StackPanel Panel, Button Nav);

    /// <summary>The shortcuts window saved a change (the main window binds keys again).</summary>
    public bool ShortcutsChanged { get; private set; }

    /// <param name="run">Runs a command id for the "Related" links under each page.</param>
    /// <param name="page">Page to open (its name), else the first.</param>
    public PreferencesWindow(Library? library, Action<string>? run = null, string? page = null)
    {
        _library = library;
        _run = run;
        Title = L.T("preferences.Preferences", "Preferences");
        Width = 820;
        Height = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "PreferencesPages"); // new name: the old one-column size is too narrow
        ShowInTaskbar = false;
        Ui.Dress(this);
        _searchHint.Foreground = Ui.MutedBrush;

        AddPage("General", "언어 language 言語 한국어 日本語 일반 시작 기본 플레이어 프라이버시 개인 모드 신뢰 폴더 바로가기 최근 보스 startup default player open with privacy personal trusted shortcut recent boss", BuildGeneral());
        AddPage("Playback", "재생 탐색 건너뛰기 이어보기 훑어보기 seek arrow skim resume", BuildPlayback());
        AddPage("Subtitles", "자막 번역 위스퍼 그래픽 온도 크기 whisper translate gpu size", BuildSubtitles());
        AddPage("Tiers", "티어 등급 색 이름 tier colour color name", BuildTiers());
        AddPage("Tags and tag search", "태그 빠른 태그 검색 키 api key tmdb quick tag" + (Settings.Current.ShowAdultSources ? " rule34 stashdb" : ""), BuildTags());
        AddPage("Library and Insight", "라이브러리 인사이트 홈 보류 명예의 전당 열기 추가 재생목록 home hold hall of fame trophy cover open add playlist", BuildLibrary());
        AddPage("Streaming", "스트리밍 다운로드 화질 youtube download quality", BuildStreaming());
        AddPage("AI", "인공지능 모델 키 서버 ollama gemini grok openai model provider", BuildAi());
        AddPage("Data and backup", "백업 복원 데이터 데이터베이스 저장 폴더 tags.json backup restore database data folder", BuildData(),
            L.T("prefs.page.data", "Data and backup"));
        AddPage("Shortcuts", "단축키 키 바꾸기 hotkeys keys keyboard", BuildShortcuts());
        _pages.Children.Add(_noMatch);
        LinkSubtitleModel();

        _search.TextChanged += (_, _) => { _searchHint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Filter(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { _search.Focus(); _search.SelectAll(); e.Handled = true; }
            else if (e.Key == Key.Escape && _search.Text.Length > 0) { _search.Text = ""; e.Handled = true; }
        };

        var save = new Button { Content = L.T("preferences.Save", "Save"), IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = L.T("preferences.Cancel", "Cancel"), IsCancel = true, MinWidth = 90 };
        save.Click += (_, _) => Save();
        var footer = new DockPanel { Margin = new Thickness(18, 10, 18, 14), LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { save, cancel } };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(_error);

        var left = new DockPanel { Width = 210, Background = Ui.Res("BgBrush") };
        var searchBox = new Grid { Children = { _search, _searchHint } };
        DockPanel.SetDock(searchBox, Dock.Top);
        left.Children.Add(searchBox);
        left.Children.Add(_nav);
        _scroll.Content = _pages;

        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(left);
        root.Children.Add(_scroll);
        Content = root;

        Show(Math.Max(0, _pageList.FindIndex(p => p.Name == page)));
        Loaded += (_, _) => _search.Focus();
    }

    // ---------------- pages and search ----------------

    /// <param name="shown">The name shown (translated); <paramref name="name"/> stays the id for links.</param>
    void AddPage(string name, string words, StackPanel panel, string? shown = null)
    {
        shown ??= L.T("prefs.page." + name, name);
        panel.Children.Insert(0, Ui.Heading(shown ?? name, top: 0, bottom: 4, size: 20));
        int index = _pageList.Count;
        var nav = new Button
        {
            Content = new TextBlock { Text = shown ?? name, Width = 180 }, Style = (Style)FindResource("FlatButton"),
            Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(4, 0, 4, 1), FontSize = 13,
        };
        nav.Click += (_, _) => { _search.Text = ""; Show(index); };
        _nav.Children.Add(nav);
        _pages.Children.Add(panel);
        _pageList.Add(new Page(name, words, panel, nav));
    }

    void Show(int index)
    {
        _shown = index;
        for (int i = 0; i < _pageList.Count; i++)
        {
            var p = _pageList[i];
            bool on = i == index;
            p.Panel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            p.Panel.Margin = new Thickness(0);
            foreach (UIElement c in p.Panel.Children) c.Visibility = Visibility.Visible;
            p.Nav.Background = on ? Ui.Res("AccentSoftBrush") : Brushes.Transparent;
            p.Nav.Foreground = on ? Ui.Res("AccentBrush") : Ui.MutedBrush;
        }
        _noMatch.Visibility = Visibility.Collapsed;
        _scroll.ScrollToTop();
    }

    void ShowPage(string name) { _search.Text = ""; Show(Math.Max(0, _pageList.FindIndex(p => p.Name == name))); }

    /// <summary>
    /// Search: every word must appear in the row, its section title, or the page's name and words.
    /// Matching rows of all pages are shown under their page titles; empty sections and pages hide.
    /// </summary>
    void Filter()
    {
        var words = _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) { Show(_shown); return; }
        bool any = false;
        foreach (var p in _pageList)
        {
            var pageText = p.Name + " " + p.Words;
            int shown = 0;
            TextBlock? section = null;
            string sectionText = "";
            bool sectionUsed = false;
            for (int i = 1; i < p.Panel.Children.Count; i++)
            {
                var child = (FrameworkElement)p.Panel.Children[i];
                if (child is TextBlock { Tag: "section" } s)
                {
                    if (section != null) section.Visibility = sectionUsed ? Visibility.Visible : Visibility.Collapsed;
                    section = s; sectionText = s.Text; sectionUsed = false;
                    continue;
                }
                var text = pageText + " " + sectionText + " " + TextOf(child);
                bool match = words.All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase));
                child.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match) { shown++; sectionUsed = true; }
            }
            if (section != null) section.Visibility = sectionUsed ? Visibility.Visible : Visibility.Collapsed;
            p.Panel.Visibility = shown > 0 ? Visibility.Visible : Visibility.Collapsed;
            p.Panel.Margin = new Thickness(0, 0, 0, 18);
            p.Nav.Background = Brushes.Transparent;
            p.Nav.Foreground = shown > 0 ? Ui.Res("TextBrush") : Ui.MutedBrush;
            any |= shown > 0;
        }
        _noMatch.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        _scroll.ScrollToTop();
    }

    /// <summary>A row that shows and hides by itself: paging and search set the visibility of a page's direct children,
    /// so it goes one level down, where they leave it alone.</summary>
    static StackPanel Own(UIElement row) => new() { Children = { row } };

    /// <summary>All the words a row shows (labels, check boxes, buttons, list entries, tool tips).</summary>
    static string TextOf(DependencyObject e)
    {
        var parts = new List<string>();
        void Walk(object o)
        {
            if (o != (object)e && o is UIElement { Visibility: Visibility.Collapsed }) return; // hidden by its own rule
            switch (o)
            {
                case TextBlock t: parts.Add(t.Text); break;
                case TextBox: break; // typed values are not labels
                case ComboBox c: foreach (var item in c.Items) parts.Add(item?.ToString() ?? ""); break;
                case ContentControl cc when cc.Content is string s: parts.Add(s); break;
            }
            if (o is FrameworkElement { ToolTip: string tip }) parts.Add(tip);
            if (o is DependencyObject d)
                foreach (var child in LogicalTreeHelper.GetChildren(d)) Walk(child);
        }
        Walk(e);
        return string.Join(" ", parts);
    }

    /// <summary>A page section title; the search hides it when nothing under it matches.</summary>
    static TextBlock Section(string text)
    {
        var s = Ui.Section(text);
        s.Tag = "section";
        return s;
    }

    /// <summary>"Related" links at the end of a page: other tools that belong with these settings.</summary>
    FrameworkElement Related(params (string Text, Action Click)[] links)
    {
        var box = new StackPanel();
        box.Children.Add(new TextBlock { Text = L.T("prefs.RELATED", "RELATED"), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ui.MutedBrush, Margin = new Thickness(0, 20, 0, 2) });
        var wrap = new WrapPanel();
        foreach (var (text, click) in links) wrap.Children.Add(Ui.Link(text, click));
        box.Children.Add(wrap);
        return box;
    }

    /// <summary>A link that runs a command of the main window.</summary>
    (string, Action) Cmd(string text, string id) => (text, () => _run?.Invoke(id));

    // ---------------- save ----------------

    void Save()
    {
        _error.Text = "";
        var s = Settings.Current;
        if (!CheckPlayback() || !CheckTags() || !CheckLibrary() || !CheckSubtitles() || !CheckData()) return;
        if (!SaveTiers(s) || !SaveAi(s) || !SaveTags(s)) return;
        SavePlayback(s);
        SaveLibrary(s);
        SaveSubtitles(s);
        SaveStreaming(s);
        SaveData(s);

        Config.Apply(s);
        s.Save();
        DialogResult = true;
    }

    /// <summary>Show a problem on Save, with its page.</summary>
    bool Fail(string page, string message)
    {
        ShowPage(page);
        _error.Text = message;
        return false;
    }

    // ---------------- input helpers ----------------

    static TextBox Num(double value) =>
        new() { Text = value.ToString(CultureInfo.InvariantCulture), Width = 70 };

    static bool TryNum(TextBox box, out double value) =>
        double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value > 0;

    static bool TryInt(TextBox box, int min, int max, out int value) =>
        int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;

    static ComboBox Choice(double width, IEnumerable<string> items, int selected)
    {
        var box = new ComboBox { Width = width };
        foreach (var i in items) box.Items.Add(i);
        box.SelectedIndex = Math.Clamp(selected, 0, box.Items.Count - 1);
        return box;
    }
}
