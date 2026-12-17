using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TierViewer;

/// <summary>
/// Folder names → tags, with a preview: one checkbox per folder name, and a choice between only the folder a
/// file sits in and every folder level. Opened by I, or offered once when a library has new folder names.
/// </summary>
public sealed class FolderTagsWindow : Window
{
    readonly Library _library;
    readonly bool _offer;
    readonly StackPanel _list = new();
    readonly TextBlock _summary = new() { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
    readonly RadioButton _deepest, _every;
    readonly CheckBox _dontAsk;
    readonly Dictionary<string, bool> _ticks = new(StringComparer.OrdinalIgnoreCase);
    List<(Library.FolderTag Tag, CheckBox Box)> _rows = new();
    readonly Brush _muted = (Brush)Application.Current.FindResource("MutedBrush");

    /// <param name="offer">Opened by itself after loading a library: show only names that are new and not ignored.</param>
    public FolderTagsWindow(Library library, bool offer)
    {
        _library = library;
        _offer = offer;
        Title = offer ? L.T("foldertags.New folder names found", "New folder names found") : L.T("foldertags.Folder names to tags", "Folder names to tags");
        Width = 520;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowPlacement.RememberSize(this, "FolderTags");
        ShowInTaskbar = false;
        Ui.Dress(this);

        _deepest = new RadioButton { Content = L.T("foldertags.Only the folder each file is in", "Only the folder each file is in"), IsChecked = true, Foreground = Foreground, Margin = new Thickness(0, 2, 0, 2) };
        _every = new RadioButton { Content = L.T("foldertags.Every folder level (Anime Naruto → #Anime and #N", "Every folder level (Anime \\ Naruto → #Anime and #Naruto)"), Foreground = Foreground, Margin = new Thickness(0, 2, 0, 2) };
        _deepest.Checked += (_, _) => Fill();
        _every.Checked += (_, _) => Fill();
        _dontAsk = new CheckBox
        {
            Content = L.T("foldertags.Don't ask again about the names I leave unticked", "Don't ask again about the names I leave unticked"), IsChecked = true, Foreground = Foreground,
            Margin = new Thickness(0, 10, 0, 0), Visibility = offer ? Visibility.Visible : Visibility.Collapsed,
        };

        var add = new Button { Content = L.T("foldertags.Add tags", "Add tags"), IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = offer ? L.T("foldertags.Not now", "Not now") : L.T("foldertags.Cancel", "Cancel"), IsCancel = true, MinWidth = 90 };
        add.Click += (_, _) => Finish(true);
        cancel.Click += (_, _) => Finish(false);
        var all = new Button { Content = L.T("foldertags.selectAll", "Select all"), MinWidth = 90, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
        var none = new Button { Content = L.T("foldertags.clearAll", "Clear all"), MinWidth = 90, Padding = new Thickness(10, 3, 10, 3) };
        all.Click += (_, _) => { foreach (var r in _rows) r.Box.IsChecked = true; };
        none.Click += (_, _) => { foreach (var r in _rows) r.Box.IsChecked = false; };

        var top = new StackPanel();
        top.Children.Add(new TextBlock
        {
            Text = offer ? L.T("foldertags.Some folders in this library have names that are", "Some folders in this library have names that aren't tags yet. Add them as tags?")
                         : L.T("foldertags.Each file gets its folder names as tags. Old tie", "Each file gets its folder names as tags. Old tier folders and the hold folder are left out."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        });
        top.Children.Add(_deepest);
        top.Children.Add(_every);
        var pick = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 4) };
        pick.Children.Add(all);
        pick.Children.Add(none);
        top.Children.Add(pick);

        var bottom = new StackPanel();
        bottom.Children.Add(_summary);
        bottom.Children.Add(_dontAsk);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(add);
        buttons.Children.Add(cancel);
        bottom.Children.Add(buttons);

        var dock = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(top);
        dock.Children.Add(bottom);
        dock.Children.Add(new ScrollViewer
        {
            Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderBrush = (Brush)FindResource("BorderBrush"), BorderThickness = new Thickness(1), Padding = new Thickness(6),
        });
        Content = dock;
        Fill();
    }

    /// <summary>The names the offer would show (new, not ignored). Empty: don't offer.</summary>
    public static bool HasNewNames(Library library) => Offered(library.FolderTagCandidates(deepestOnly: true)).Any();

    static IEnumerable<Library.FolderTag> Offered(IEnumerable<Library.FolderTag> all) =>
        all.Where(f => !f.Exists && !Settings.Current.IgnoredFolderTags.Contains(TagDb.AsciiLower(f.Tag)));

    void Fill()
    {
        foreach (var (t, b) in _rows) _ticks[t.Tag] = b.IsChecked == true;
        var candidates = _library.FolderTagCandidates(_deepest.IsChecked == true);
        if (_offer) candidates = Offered(candidates).ToList();
        _list.Children.Clear();
        _rows = new();
        foreach (var f in candidates)
        {
            bool ignored = Settings.Current.IgnoredFolderTags.Contains(TagDb.AsciiLower(f.Tag));
            var box = new CheckBox
            {
                IsChecked = _ticks.TryGetValue(f.Tag, out var t) ? t : !ignored, Foreground = Foreground, Margin = new Thickness(0, 2, 0, 2),
                Content = new TextBlock
                {
                    Text = L.F("foldertags.#{} {} file{}", "#{0}   {1} file{2}", f.Tag, f.Files.Count, (f.Files.Count == 1 ? "" : "s")) + (f.Category != null ? "   · " + f.Category : "") + (f.Exists ? L.T("foldertags.(tag exists)", "   (tag exists)") : ignored ? L.T("foldertags.(you said don't ask)", "   (you said don't ask)") : ""),
                },
                ToolTip = string.Join("\n", f.Files.Take(15).Select(i => i.Name)) + (f.Files.Count > 15 ? L.F("foldertags.… and {} more", "\n… and {0} more", f.Files.Count - 15) : ""),
            };
            box.Checked += (_, _) => Summarize();
            box.Unchecked += (_, _) => Summarize();
            _rows.Add((f, box));
            _list.Children.Add(box);
        }
        if (_rows.Count == 0) _list.Children.Add(new TextBlock { Text = L.T("foldertags.Nothing to add: every file already has its folde", "Nothing to add: every file already has its folder names as tags."), Foreground = _muted, TextWrapping = TextWrapping.Wrap });
        Summarize();
    }

    void Summarize()
    {
        var on = _rows.Where(r => r.Box.IsChecked == true).ToList();
        _summary.Text = L.F("foldertags.{} of {} names ticked · {} files get a tag. Undo", "{0} of {1} names ticked · {2} files get a tag. Undo with u.", on.Count, _rows.Count, on.SelectMany(r => r.Tag.Files).Distinct().Count());
    }

    void Finish(bool add)
    {
        if (_offer && _dontAsk.IsChecked == true)
        {
            foreach (var (t, b) in _rows)
                if (b.IsChecked != true) Settings.Current.IgnoredFolderTags.Add(TagDb.AsciiLower(t.Tag));
            Settings.Current.Save();
        }
        if (add)
        {
            var chosen = _rows.Where(r => r.Box.IsChecked == true).Select(r => r.Tag).ToList();
            foreach (var t in chosen) Settings.Current.IgnoredFolderTags.Remove(TagDb.AsciiLower(t.Tag));
            if (chosen.Count > 0) _library.AddFolderTags(chosen);
        }
        DialogResult = add;
    }
}
