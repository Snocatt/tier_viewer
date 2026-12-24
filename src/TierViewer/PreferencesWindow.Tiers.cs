using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TierViewer;

/// <summary>Preferences › Tiers: names, colours, added tiers after D (and deleting them).</summary>
public sealed partial class PreferencesWindow
{
    /// <summary>A tier as edited here. Old is the tier before this window (null for one added here).</summary>
    sealed class TierRow
    {
        public Config.Tier? Old;
        public string Folder = "";
        public bool Extra;
        public string? Color;
        public bool Hooked;
        public TextBox Name = new() { Width = 130, Margin = new Thickness(6, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
    }
    readonly List<TierRow> _tierRows = new();
    /// <summary>Added tiers deleted here, and the tier (old stars) their files move to (null = unrated).</summary>
    readonly List<(Config.Tier Tier, int? To)> _deletedTiers = new();
    readonly StackPanel _tierList = new() { Margin = new Thickness(0, 4, 0, 0) };
    readonly Button _addTier = new() { HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 4, 0, 0) };

    StackPanel BuildTiers()
    {
        var page = new StackPanel();
        page.Children.Add(Ui.Note(L.F("preferences.tiers.Tier names are what the list shows; folder names", "Tier names are what the list shows; folder names on disk (1_S, 2_A, …) stay the same. S to D are fixed. Up to {0} more tiers can follow D (number keys 6–9). Click a colour to change it.", Config.MaxExtraTiers), top: 8));
        foreach (var t in Config.Tiers)
        {
            var row = new TierRow { Old = t, Folder = t.Folder, Extra = t.Extra };
            if (Settings.Current.TierColors.TryGetValue(t.Folder, out var hex)) row.Color = hex;
            row.Name.Text = t.Label;
            _tierRows.Add(row);
        }
        _addTier.Click += (_, _) => AddTier();
        FillTiers();
        page.Children.Add(_tierList);
        page.Children.Add(_addTier);
        page.Children.Add(Related(Cmd(L.T("preferences.tiers.Reorganize folders by tags…", "Reorganize folders by tags…"), "reorganize"), Cmd(L.T("preferences.tiers.Tier in file names…", "Tier in file names…"), "tiernames"),
            Cmd(L.Cmd("exportimage", "Export tier list image…"), "exportimage")));
        return page;
    }

    // ---------------- tiers ----------------

    void FillTiers()
    {
        _tierList.Children.Clear();
        int extra = 0;
        foreach (var row in _tierRows)
        {
            int key = row.Extra ? 6 + extra++ : row.Old!.Key;
            var r = new DockPanel { Margin = new Thickness(0, 2, 0, 2), LastChildFill = false };
            var color = row.Color ?? DefaultColor(row);
            var swatch = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(3), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Theme.Parse(color) ?? Colors.Gray),
                BorderBrush = (Brush)Application.Current.FindResource("BorderBrush"), BorderThickness = new Thickness(1),
                ToolTip = L.T("preferences.tiers.Click: pick a colour. Right-click: default colou", "Click: pick a colour. Right-click: default colour."),
            };
            var current = row;
            swatch.MouseLeftButtonUp += (_, _) => PickColor(current);
            swatch.MouseRightButtonUp += (_, e) => { current.Color = null; FillTiers(); e.Handled = true; };
            r.Children.Add(swatch);
            if (!current.Hooked) { current.Hooked = true; current.Name.TextChanged += (_, _) => UpdateAddTier(); }
            if (current.Name.Parent is Panel oldRow) oldRow.Children.Remove(current.Name); // kept across refills
            r.Children.Add(current.Name);
            r.Children.Add(new TextBlock
            {
                Text = L.F("preferences.tiers.folder {} · key {}", "folder {0}   ·   key {1}", row.Folder, key) + (row.Old == null ? L.T("preferences.tiers.· new", "   ·   new") : ""), Width = 230,
                VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)Application.Current.FindResource("MutedBrush"),
            });
            if (row.Extra)
            {
                var del = new Button { Content = L.T("preferences.tiers.Delete…", "Delete…"), Padding = new Thickness(8, 1, 8, 1) };
                del.Click += (_, _) => DeleteTier(current, del);
                r.Children.Add(del);
            }
            _tierList.Children.Add(r);
        }
        UpdateAddTier();
    }

    void UpdateAddTier()
    {
        int extras = _tierRows.Count(r => r.Extra);
        var last = _tierRows[^1].Name.Text.Trim();
        _addTier.Content = L.F("preferences.tiers.+ Add a tier after {}", "+ Add a tier after {0}", (last == "" ? "the last" : last));
        _addTier.IsEnabled = extras < Config.MaxExtraTiers;
        _addTier.ToolTip = _addTier.IsEnabled ? null : L.F("preferences.tiers.At most {} tiers after D", "At most {0} tiers after D", Config.MaxExtraTiers);
    }

    string DefaultColor(TierRow row)
    {
        if (!row.Extra) return Theme.DefaultTierColor(row.Old!);
        int i = _tierRows.Where(r => r.Extra).ToList().IndexOf(row);
        return Theme.ExtraTierColors[Math.Clamp(i, 0, Theme.ExtraTierColors.Length - 1)];
    }

    void AddTier()
    {
        if (_tierRows.Count(r => r.Extra) >= Config.MaxExtraTiers) return;
        var folder = Config.NewTierFolder(_tierRows.Select(r => new Config.Tier(0, r.Folder, r.Name.Text)).ToList());
        var row = new TierRow { Folder = folder, Extra = true };
        row.Name.Text = Config.BareTier(folder);
        _tierRows.Add(row);
        FillTiers();
        row.Name.Focus();
        row.Name.SelectAll();
    }

    void PickColor(TierRow row)
    {
        var c = Theme.Parse(row.Color ?? DefaultColor(row)) ?? Colors.Gray;
        using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B) };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        row.Color = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
        FillTiers();
    }

    /// <summary>Delete an added tier. Files of the open library rated with it move to a tier the user picks (on Save).</summary>
    void DeleteTier(TierRow row, Button anchor)
    {
        int count = row.Old is { } old && _library != null ? _library.Items.Count(i => i.Stars == old.Stars) : 0;
        if (row.Old == null || count == 0)
        {
            if (row.Old != null) Remove(null);
            else { _tierRows.Remove(row); FillTiers(); }
            return;
        }
        var menu = new ContextMenu { PlacementTarget = anchor };
        menu.Items.Add(new MenuItem { Header = L.F("preferences.tiers.Move its {} file{} to:", "Move its {0} file{1} to:", count, (count == 1 ? "" : "s")), IsEnabled = false });
        foreach (var other in _tierRows.Where(r => r != row && r.Old != null))
        {
            var target = other.Old!.Stars;
            var mi = new MenuItem { Header = other.Name.Text.Trim() is { Length: > 0 } n ? n : other.Folder };
            mi.Click += (_, _) => Remove(target);
            menu.Items.Add(mi);
        }
        var unrated = new MenuItem { Header = L.T("preferences.tiers.Unrated", "Unrated") };
        unrated.Click += (_, _) => Remove(null);
        menu.Items.Add(unrated);
        menu.IsOpen = true;

        void Remove(int? to)
        {
            var gone = row.Old!;
            // Earlier deletions that moved files into this tier now move them on.
            for (int i = 0; i < _deletedTiers.Count; i++)
                if (_deletedTiers[i].To == gone.Stars) _deletedTiers[i] = (_deletedTiers[i].Tier, to);
            _deletedTiers.Add((gone, to));
            _tierRows.Remove(row);
            FillTiers();
        }
    }

    /// <summary>Check the tier names, move files out of deleted tiers, and store names, added tiers and colours.</summary>
    bool SaveTiers(Settings s)
    {
        var names = _tierRows.Select(r => r.Name.Text.Trim()).ToList();
        if (names.Any(n => n == "")) return Fail("Tiers", L.T("preferences.tiers.Every tier needs a name.", "Every tier needs a name."));
        if (names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } dup)
            return Fail("Tiers", L.F("preferences.tiers.Two tiers are named '{}'.", "Two tiers are named \"{0}\".", dup.Key));

        // Files move while the old tiers still apply (stars change once added tiers are renumbered).
        if (_library != null && _deletedTiers.Count > 0)
        {
            var moves = _deletedTiers
                .SelectMany(d => _library.Items.Where(i => i.Stars == d.Tier.Stars).ToList().Select(i => (Item: i, d.To)))
                .ToList();
            if (moves.Count > 0)
                _library.Batch(L.T("preferences.tiers.Delete tier", "Delete tier ") + string.Join(", ", _deletedTiers.Select(d => d.Tier.Label)),
                    () => { using (_library.Source("tier deleted")) foreach (var (item, to) in moves) _library.Rate(item, to); });
        }

        s.TierNames.Clear();
        foreach (var row in _tierRows.Where(r => !r.Extra))
        {
            var name = row.Name.Text.Trim();
            if (name != Config.DefaultLabel(row.Old!.Stars)) s.TierNames[row.Old.Stars] = name;
        }
        s.ExtraTiers = _tierRows.Where(r => r.Extra).Select(r => new Settings.ExtraTier(r.Folder, r.Name.Text.Trim())).ToList();
        s.TierColors = _tierRows.Where(r => r.Color != null && !string.Equals(r.Color, DefaultColor(r), StringComparison.OrdinalIgnoreCase))
            .ToDictionary(r => r.Folder, r => r.Color!);
        return true;
    }
}
