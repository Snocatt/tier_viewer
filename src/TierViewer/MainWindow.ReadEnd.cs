using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace TierViewer;

/// <summary>
/// Image viewer slice 8: favourite pages (the moment keys c / Num* / C mark the page while reading; gold marks on the
/// page slider, click one to go there, right-click removes it), and the rating card that shows when turning past the
/// last page (a digit rates, Tab switches volume ↔ series, turning on goes to the next volume of the series).
/// </summary>
public partial class MainWindow
{
    static readonly Brush FavouritePageBrush = new SolidColorBrush(Color.FromRgb(0xF2, 0xC1, 0x4E));

    /// <summary>The page the moment keys act on: the first page shown (vertical scroll: the page at the top).</summary>
    int FavouriteAnchor => Strip && _reader != null ? _reader.StripPage() : _page;

    /// <summary>Favourite pages of a volume (1-based page numbers, kept in library.json as its moments).</summary>
    static List<int> FavouritePages(MediaItem item) =>
        CentralDb.Current.MomentsOf(item).Select(m => (int)Math.Round(m)).Where(p => p >= 1).Distinct().OrderBy(p => p).ToList();

    void ToggleFavouritePage()
    {
        if (_readItem is not { } item || _pages.Count == 0) return;
        int page = FavouriteAnchor + 1;
        var list = FavouritePages(item);
        bool had = list.Remove(page);
        if (!had) list.Add(page);
        CentralDb.Current.SetMoments(item, list.Select(p => (double)p).ToList());
        CentralDb.Current.SaveIfChanged();
        Osd(had ? L.F("viewer.favOff", "Favourite page {0} removed ({1} left)", page, list.Count)
                : L.F("viewer.favOn", "♥ Favourite page {0}  ({1} in this volume)", page, list.Count));
        DrawMoments();
    }

    /// <summary>C while reading: remove the favourite mark nearest to the page shown.</summary>
    void RemoveNearestFavourite()
    {
        if (_readItem is not { } item) return;
        var list = FavouritePages(item);
        if (list.Count == 0) { Osd(L.T("viewer.favNone", "No favourite pages in this volume")); return; }
        int here = FavouriteAnchor + 1;
        list.Remove(list.MinBy(p => Math.Abs(p - here)));
        CentralDb.Current.SetMoments(item, list.Select(p => (double)p).ToList());
        CentralDb.Current.SaveIfChanged();
        Osd(L.F("viewer.favRemoved", "Favourite page removed ({0} left)", list.Count));
        DrawMoments();
    }

    /// <summary>The slider marks while reading (called by DrawMoments).</summary>
    void DrawFavouritePages(double width, double mid)
    {
        if (_readItem is not { } item || _pages.Count == 0) return;
        int last = Math.Max(_pages.Count - 1, 1);
        // Chapter marks: where the pages of a merged volume move to the next sub-folder.
        if (item.IsFolder && _book == null)
            for (int i = 1; i < _pages.Count; i++)
            {
                var dir = System.IO.Path.GetDirectoryName(_pages[i]);
                if (string.Equals(dir, System.IO.Path.GetDirectoryName(_pages[i - 1]), StringComparison.OrdinalIgnoreCase)) continue;
                var tick = new Border
                {
                    Width = 8, Height = 18, Background = Brushes.Transparent, Cursor = Cursors.Hand,
                    ToolTip = L.F("viewer.chapterTip", "{0} (page {1})", System.IO.Path.GetFileName(dir), i + 1),
                    Child = new Rectangle { Width = 2, Height = 12, Fill = Brushes.Gray },
                };
                Canvas.SetLeft(tick, ThumbInset + width * (i / (double)last) - 4);
                Canvas.SetTop(tick, mid - 9);
                int page = i;
                tick.MouseLeftButtonDown += (_, e) => { e.Handled = true; PageTo(page); };
                MomentLayer.Children.Add(tick);
            }
        foreach (var p in FavouritePages(item).Where(p => p <= _pages.Count))
        {
            var mark = new Border
            {
                Width = 12, Height = 18, Background = Brushes.Transparent, Cursor = Cursors.Hand,
                ToolTip = L.F("viewer.favTip", "Favourite page {0}. Click: go there. Right-click: remove", p),
                Child = new Ellipse { Width = 8, Height = 8, Fill = FavouritePageBrush },
            };
            Canvas.SetLeft(mark, ThumbInset + width * Math.Clamp((p - 1) / (double)last, 0, 1) - 6);
            Canvas.SetTop(mark, mid - 9);
            int page = p;
            mark.MouseLeftButtonDown += (_, e) => { e.Handled = true; PageTo(page - 1); };
            mark.MouseRightButtonDown += (_, e) =>
            {
                e.Handled = true;
                var list = FavouritePages(item);
                list.Remove(page);
                CentralDb.Current.SetMoments(item, list.Select(x => (double)x).ToList());
                CentralDb.Current.SaveIfChanged();
                DrawMoments();
            };
            MomentLayer.Children.Add(mark);
        }
    }

    // ---------------- the rating card at the end of a volume ----------------

    Border? _card;
    MediaItem? _cardItem;          // the volume the card was shown for (it shows once per opening)
    bool _cardSeries;              // Tab: the card rates the series instead of the volume

    /// <summary>Turning past the last page: the rating card first (once), then the next volume.</summary>
    void AfterLastPage()
    {
        // A single picture (folder rated picture by picture) is rated while shown: no card between pictures.
        if (_card == null && _cardItem != _readItem && Settings.Current.ReaderAskRating && _readItem is { IsPicture: false })
        {
            ShowRateCard(_readItem);
            return;
        }
        CloseRateCard();
        NextVolume();
    }

    /// <summary>The next volume of the series (in name order) when there is one in play, else the next item.</summary>
    void NextVolume()
    {
        if (_readItem is { } item && !_random && NextVolumeOf(item) is { } next) { Play(next); return; }
        if (!WrapPages(+1)) Step(+1);
    }

    /// <summary>Turning back before the first page: the previous item, opened on its last page.</summary>
    void BeforeFirstPage()
    {
        if (WrapPages(-1)) return;
        _openAtEnd = true;
        Step(-1);
        _openAtEnd = false;
    }

    /// <summary>Turning past the end of a folder of pictures with no other item to go on to: around to its other end,
    /// the same both ways. Archives do so only while the list repeats (they end like a book).</summary>
    bool WrapPages(int dir)
    {
        if (_readItem is not { } item || _pages.Count < 2) return false;
        var ok = Playable();
        if (_random && Playlist.PlayOrder().Any(i => i != item && ok(i))) return false; // random mode picks the next item
        var next = _random ? null : NextInOrder(dir);
        if (next == null ? !item.IsFolder : next != item) return false;
        if (dir > 0) ShowPage(0);
        else
        {
            ShowPage(_pages.Count - 1, from: +1);
            if (Strip) _reader!.JumpToY(double.MaxValue);
        }
        return true;
    }

    MediaItem? NextVolumeOf(MediaItem item)
    {
        if (item.Series is not { } s) return null;
        var all = Reading.InOrder(s.Top);
        int at = all.IndexOf(item);
        return at >= 0 ? all.Skip(at + 1).FirstOrDefault(Playable()) : null;
    }

    void ShowRateCard(MediaItem item)
    {
        _cardItem = item;
        // The last volume of a series: the series is picked first.
        _cardSeries = item.Series != null && NextVolumeOf(item) == null;
        _card = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x16, 0x1B, 0x24)), BorderBrush = (Brush)FindResource("BorderBrush"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(26, 20, 26, 18),
            MinWidth = 380, MaxWidth = 560,
        };
        _card.MouseLeftButtonDown += (_, e) => e.Handled = true; // a click on the card is not a page turn
        FillRateCard();
        _reader?.ShowCard(_card);
    }

    void FillRateCard()
    {
        if (_card == null || _cardItem is not { } item || _library == null) return;
        var muted = (Brush)FindResource("MutedBrush");
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = L.T("viewer.cardDone", "Finished"), Foreground = muted, FontSize = 12 });
        panel.Children.Add(new TextBlock { Text = item.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 4) });
        var u = CentralDb.Current.UsageOf(item);
        var facts = new List<string> { L.F("viewer.pages", "{0} p", _pages.Count) };
        if (u?.Seconds is > 59 and var secs) facts.Add(L.F("viewer.cardTime", "read {0} min", Math.Round(secs / 60)));
        if (FavouritePages(item).Count is > 0 and var favs) facts.Add(favs == 1 ? L.T("viewer.cardFav1", "1 favourite page") : L.F("viewer.cardFavs", "{0} favourite pages", favs));
        panel.Children.Add(new TextBlock { Text = string.Join(" · ", facts), Foreground = muted, Margin = new Thickness(0, 0, 0, 14) });

        UIElement Choice(string label, int? stars, bool estimated, bool on)
        {
            var badge = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 10, 0),
                Background = stars != null && !estimated ? Theme.TierBrush(stars) : Brushes.Transparent,
                BorderBrush = Theme.TierBrush(stars), BorderThickness = new Thickness(estimated || stars == null ? 1 : 0),
                Child = new TextBlock
                {
                    Text = stars is { } s ? Config.ByStars(s)?.Label ?? "" : "?", FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, Foreground = stars != null && !estimated ? (Brush)FindResource("BgBrush") : Theme.TierBrush(stars),
                },
            };
            var row = new DockPanel();
            row.Children.Add(badge);
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            return new Border
            {
                Child = row, Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 0, 6),
                BorderThickness = new Thickness(1), BorderBrush = on ? (Brush)FindResource("AccentBrush") : Brushes.Transparent,
                Background = on ? new SolidColorBrush(Color.FromArgb(0x30, 0xF2, 0xC1, 0x4E)) : Brushes.Transparent,
            };
        }
        panel.Children.Add(Choice(L.T("viewer.cardVolume", "This volume"), item.Stars, false, !_cardSeries));
        if (item.Series?.Top is { } top)
        {
            var avg = top.Average();
            panel.Children.Add(Choice(L.F("viewer.cardSeries", "Series: {0}", top.Name), top.Stars ?? avg.Stars, top.Stars == null && avg.Stars != null, _cardSeries));
        }
        var next = NextVolumeOf(item);
        var hint = L.T("viewer.cardKeys", "1-5 rate · t tag") + (item.Series != null ? " · " + L.T("viewer.cardTab", "Tab volume / series") : "")
                   + "\n→ " + (next != null ? L.F("viewer.cardNext", "next volume: {0}", next.Name) : L.T("viewer.cardNextItem", "next item"))
                   + " · " + L.T("viewer.cardEsc", "Esc close");
        panel.Children.Add(new TextBlock { Text = hint, Foreground = muted, FontSize = 12, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap });
        _card.Child = panel;
    }

    void CloseRateCard()
    {
        if (_card == null) return;
        _card = null;
        _reader?.ShowCard(null);
    }

    /// <summary>While the rating card is open: digits rate, Tab switches, t tags, page turns go on, Esc closes.
    /// Any other key closes the card and does its usual work.</summary>
    bool CardKey(KeyEventArgs e)
    {
        if (_card == null || _cardItem is not { } item || _library == null) return false;
        if (!ReaderOpen || _homeVisible || _readItem != item) { CloseRateCard(); return false; }
        e.Handled = true;
        if (e.Key == Key.Escape) { CloseRateCard(); return true; }
        if (e.Key == Key.Tab && item.Series != null) { _cardSeries = !_cardSeries; FillRateCard(); return true; }
        var cmd = Lookup(e);
        var series = _cardSeries ? item.Series?.Top : null;
        switch (cmd)
        {
            case null: return true;
            case "view:next" or "view:screendown" or "view:down" or "next" or "view:nextvol":
                AfterLastPage();
                return true;
            case "view:prev" or "view:screenup" or "view:up":
                CloseRateCard();
                return true;
            case "addtag":
                if (series != null) Dispatcher.BeginInvoke(() => { Playlist.AskSeriesTag(series); FillRateCard(); }, System.Windows.Threading.DispatcherPriority.Background); else PromptTag(item);
                FillRateCard();
                return true;
        }
        if (cmd == "rate:clear" || cmd.StartsWith("rate:") && int.TryParse(cmd[5..], out _) || cmd.StartsWith("tag:"))
        {
            int? stars = cmd == "rate:clear" ? null : cmd.StartsWith("rate:") ? int.Parse(cmd[5..]) : null;
            if (cmd.StartsWith("tag:")) { if (series != null) _library.ToggleSeriesTag(series, cmd[4..]); else _library.ToggleTag(item, cmd[4..]); }
            else if (series != null) _library.RateSeries(series, stars);
            else _library.Rate(item, stars);
            FillRateCard();
            return true;
        }
        CloseRateCard();
        e.Handled = false;
        return false;
    }

    void ToggleAskRating()
    {
        Settings.Current.ReaderAskRating = !Settings.Current.ReaderAskRating;
        Settings.Current.Save();
        Osd(Settings.Current.ReaderAskRating ? L.T("viewer.askOn", "Rating card at the end of a volume: on")
                                             : L.T("viewer.askOff", "Rating card at the end of a volume: off"));
    }
}
