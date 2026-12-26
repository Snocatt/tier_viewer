using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>
/// The comic reader in the main window (docs/image-viewer, slices 2 and 4): a volume opens in place of the video.
/// Pages show one at a time, two side by side (spreads: the cover and wide pages stand alone, Shift+D moves the
/// pairs by one), or joined top to bottom (vertical scroll, chosen by itself when most pages are tall strips).
/// Reading direction (right to left flips spreads and clicks), fit mode and layout are kept per volume, then per
/// series (parent folder), then as the global default. Pages are decoded in the background to the size they are
/// shown at. The seek bar becomes the page slider. Viewer keys (group Viewer) win while the reader is open.
/// </summary>
public partial class MainWindow
{
    ReaderView? _reader;
    MediaItem? _readItem;
    List<string> _pages = new();             // file paths (folder) or entry names (archive)
    ArchiveBook? _book;                       // the open archive, while reading one
    int _page, _readDir = +1;                 // _page: the first page shown (spreads: the spread's first page)
    bool _openAtEnd;                          // the previous volume opens on its last page (going back from page 1)
    readonly Dictionary<int, Task<BitmapSource?>> _pageCache = new();
    // Pages decoded for the previous reader size: shown at once after a resize or fullscreen switch (scaled by WPF)
    // while the page is decoded again for the new size.
    readonly Dictionary<int, BitmapSource> _stalePages = new();
    System.Windows.Threading.DispatcherTimer? _tidyTimer;
    volatile int _decodeMs;                     // how long a page of this volume takes to decode (recent pages, smoothed)
    (int W, int H, int B, int C) _decodeKey;    // what the cached pages were decoded for (size, brightness, contrast)
    int _brightness, _contrast;               // picture settings for pages (-100 to 100), this run only
    DispatcherTimer? _zoomTimer, _lensTimer;
    System.Windows.Input.Key _lastKey;        // the key of the command being run (the magnifier shows while it is held)
    (int W, int H)[] _sizes = Array.Empty<(int, int)>(); // page sizes in pixels, (0, 0) until known
    int _readGeneration;                      // which volume a background job belongs to
    ReaderPrefs _view = new(), _volumeView = new();
    string? _series;                          // the series folder of the open volume (null: none)
    (int First, int Count) _shownSpread = (-1, 0);
    readonly HashSet<int> _stripLoaded = new();
    // Reading time: counted per page, at most 2 minutes on one page (left open, walked away).
    DateTime _pageSince;
    double _readSeconds;
    bool _readPlayCounted, _readReachedEnd;
    DispatcherTimer? _resizeTimer;
    (int W, int H) _laidOut;                  // the reader area (device pixels) the pages were last laid out for
    (int Page, double Y)? _beforeClick;

    bool ReaderOpen => _readItem != null;
    bool _viewReady;                          // the open volume's view settings are known (its first pages measured)
    bool ReaderReady => ReaderOpen && _viewReady;
    ReaderLayout Layout => _view.Layout ?? ReaderLayout.Single;
    ReaderFit Fit => _view.Fit ?? ReaderFit.Whole;
    bool Rtl => _view.RightToLeft == true;
    bool Strip => Layout == ReaderLayout.Strip;
    /// <summary>The fit mode as the page area sees it: turned a quarter, fit width and fit height trade places.</summary>
    ReaderFit TurnedFit => _reader?.Rotation % 180 != 0 && Fit is ReaderFit.Width or ReaderFit.Height
        ? (Fit == ReaderFit.Width ? ReaderFit.Height : ReaderFit.Width) : Fit;
    const int Big = 1 << 16;

    void InitReader()
    {
        _reader = new ReaderView { Visibility = Visibility.Collapsed };
        System.Windows.Controls.Grid.SetRow(_reader, 0);
        System.Windows.Controls.Grid.SetColumn(_reader, 0);
        System.Windows.Controls.Panel.SetZIndex(_reader, 0);
        if (_home != null) System.Windows.Controls.Panel.SetZIndex(_home, 1); // the home screen (i) shows over the page
        MainGrid.Children.Add(_reader);
        _reader.MouseRightButtonUp += (_, e) => { e.Handled = true; ShowReaderMenu(); };
        _reader.Turn += side =>
        {
            _beforeClick = null;
            if (!Settings.Current.ReaderClickTurn) return; // an option, off by default
            _beforeClick = (_page, _reader.VerticalOffset);
            ScreenStep(Rtl ? -side : side); // right to left: the left half goes on
        };
        _reader.Wheel += d => ScreenStep(d, Strip || _reader.CanScroll(d) ? 0.25 : 1);
        _reader.DoubleClicked += () =>
        {
            // The first click of a double-click turned the page: take it back.
            if (_beforeClick is { } back)
            {
                if (Strip) _reader.ScrollToY(back.Y);
                else if (back.Page != _page) ShowPage(back.Page);
            }
            RunCommand("fullscreen");
        };
        _reader.VolumeButton += d => Step(d);
        _reader.Scrolled += StripScrolled;
        _reader.ZoomWheel += (d, at) => ZoomStep(d, at);
        _reader.MiddleClicked += () => CycleFit(+1);
        InitSelection();
        _reader.SetBackground(Settings.Current.ReaderBackground);
        _reader.SizeChanged += (_, _) =>
        {
            if (!ReaderOpen) return;
            // Lay out and decode again for the new size once resizing stops (fullscreen, window drag).
            _resizeTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) =>
            {
                _resizeTimer!.Stop();
                // Only a real change of the area: the first layout of a just-opened reader must not decode every page again.
                if (ReaderReady && _reader!.DeviceSize() != _laidOut) Relayout();
            }, Dispatcher);
            _resizeTimer.Stop();
            _resizeTimer.Start();
        };
    }

    /// <summary>A picture opened from Explorer: its folder opens as a volume at that page (OpenArgs sets it).</summary>
    string? _openAtFile;

    /// <summary>The folder volume of the picture being opened, when it is in the list.</summary>
    MediaItem? OpenedPicture(Library? library)
    {
        if (_openAtFile == null || library == null) return null;
        var dir = Path.GetDirectoryName(_openAtFile)!;
        var merged = FolderUnits.MergedAt(dir); // a chapter folder of a volume read as one
        var item = library.Items.FirstOrDefault(i => i.IsFolder && string.Equals(i.FullPath, merged ?? dir, StringComparison.OrdinalIgnoreCase))
            ?? library.Items.FirstOrDefault(i => i.IsPicture && string.Equals(i.FullPath, _openAtFile, StringComparison.OrdinalIgnoreCase));
        if (item == null) _openAtFile = null;
        return item;
    }

    /// <summary>Open a volume in the reader (from Play: a list double-click, n/p, Insight).</summary>
    async void ShowVolume(MediaItem item)
    {
        PageDecoder.Log("open\t" + item.FullPath);
        bool atEnd = _openAtEnd; // read now: the caller clears it as soon as the first wait below begins
        _openAtEnd = false;
        if (_reader == null) InitReader();
        if (!ReaderOpen) Stop(); // a playing video stops (saves its position and watch time)
        else EndReading();
        _current = item;
        _stopped = true;
        _readItem = item;
        if (_library != null) _library.Playing = item; // moves of an open volume wait until it closes
        TourSaw("read");
        UpdateMenuBar();
        int generation = ++_readGeneration;
        CloseRateCard();
        _cardItem = null;
        _viewReady = false;
        CloseGrid();
        _reader!.ResetZoom();
        _reader.SetTurn(0, false);
        string? note = null, comicInfo = null;
        if (item.IsFolder)
        {
            var files = Volumes.FolderPages(item.FullPath);
            if (_watch?.Unfinished() is { Count: > 0 } writing) files.RemoveAll(f => writing.Contains(f.FullName)); // they join when done
            _pages = files.Select(f => f.FullName).ToList();
            if (_pages.Count > 0)
            {
                item.SetFolderPages(files);
                _library?.NoteVolumePages(item, files.Count);
                if (Playlist.PagesChanged(item, files)) Playlist.Rebuild();
            }
            if (_pages.Count == 0) note = L.T("viewer.noPages", "No pages found in this folder.");
            else comicInfo = ReaderLayouts.FolderComicInfo(item.FullPath);
        }
        else if (item.IsPicture) _pages = File.Exists(item.FullPath) ? [item.FullPath] : new();
        else
        {
            _book = OpenArchive(item, out note);
            _pages = _book?.Pages.ToList() ?? new();
            if (_book != null && _pages.Count == 0) note = L.T("viewer.noArchivePages", "No pictures found in this archive.");
            comicInfo = _book?.ComicInfo;
        }
        _pageCache.Clear();
        _stalePages.Clear();
        _decodeMs = 0;
        _stripLoaded.Clear();
        _shownSpread = (-1, 0);
        _sizes = new (int, int)[_pages.Count];
        _readSeconds = 0;
        _readPlayCounted = _readReachedEnd = false;
        _pageSince = DateTime.Now;
        DrawMoments();

        if (_homeVisible) ShowHome(false);
        VideoHost.Visibility = Visibility.Hidden;
        _reader!.Visibility = Visibility.Visible;
        _reader.Clear();
        Playlist.ShowCurrent(item);
        Title = PlayingTitle(item);
        UpdateInfo();
        StatusText.Text = "";

        if (_pages.Count == 0)
        {
            _openAtFile = null;
            _reader.ShowText("", note);
            UpdateTime();
            return;
        }

        // The first pages' sizes tell a webtoon (tall strips) from a book; the rest are measured in the background.
        var sample = await MeasurePages(Enumerable.Range(0, Math.Min(6, _pages.Count)).ToList(), generation);
        if (generation != _readGeneration) return;
        _series = SeriesOf(item);
        _volumeView = ReaderPrefs.Parse(CentralDb.Current.ReaderViewOf(item));
        var detected = new ReaderPrefs
        {
            Layout = ReaderLayouts.LooksLikeStrip(sample) ? ReaderLayout.Strip : null,
            RightToLeft = ReaderLayouts.ComicInfoRightToLeft(comicInfo) || ReaderLayouts.JapaneseTags(item.Tags) ? true : null,
        };
        var global = ReaderPrefs.Parse(Settings.Current.ReaderView);
        global.Layout = global.Layout == ReaderLayout.Strip ? null : global.Layout; // only a webtoon opens in vertical scroll by itself
        _view = _volumeView
            .Or(_series != null ? ReaderPrefs.Parse(CentralDb.Current.SeriesViewOf(_series)) : null)
            .Or(detected).Or(global)
            .Or(new ReaderPrefs { Layout = ReaderLayout.Single, Fit = ReaderFit.Whole, RightToLeft = false, Shift = false });
        _viewReady = true;
        _ = MeasureRest(generation);

        int start = 0;
        int picked = _openAtFile != null && item.IsFolder ? _pages.FindIndex(p => string.Equals(p, _openAtFile, StringComparison.OrdinalIgnoreCase)) : -1;
        _openAtFile = null;
        if (atEnd) start = _pages.Count - 1;
        else if (picked >= 0) start = picked;
        else if (Modes.Resume && CentralDb.Current.UsageOf(item)?.LastPage is { } last && last > 0 && last < _pages.Count - 1)
        {
            start = last;
            Osd(L.F("viewer.resumed", "Resumed at page {0}", last + 1));
        }
        _readDir = atEnd ? -1 : +1;
        _page = start;
        // The reader may have just become visible: settle its size first, so the first pages are decoded once, for the
        // size they are shown at (not at full size and then again).
        _reader.UpdateLayout();
        _laidOut = _reader.DeviceSize();
        if (Strip) { BuildStrip(); ShowPage(start, from: atEnd ? +1 : -1); }
        else ShowPage(start, from: atEnd ? +1 : -1);
        _reader.ShowMode(ModeText());
    }

    /// <summary>The series folder of a volume: its parent folder, unless that is the library root.</summary>
    string? SeriesOf(MediaItem item)
    {
        var parent = Path.GetDirectoryName(item.FullPath.TrimEnd('\\', '/'));
        if (parent == null || _library == null) return null;
        return string.Equals(Path.GetFullPath(parent).TrimEnd('\\'), Path.GetFullPath(_library.Root).TrimEnd('\\'),
            StringComparison.OrdinalIgnoreCase) ? null : parent;
    }

    // ---------------- page sizes ----------------

    (int W, int H) MeasurePage(int index, ArchiveBook? book, string path)
    {
        const int head = 256 * 1024; // enough for the header of nearly every picture (JPEG with a big preview inside too)
        try
        {
            byte[]? bytes;
            if (book != null) bytes = book.ReadHead(index, head);
            else
            {
                using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var buffer = new byte[Math.Min(head, f.Length)];
                int n = 0, got;
                while (n < buffer.Length && (got = f.Read(buffer, n, buffer.Length - n)) > 0) n += got;
                bytes = buffer;
            }
            return bytes == null ? (0, 0) : PageDecoder.Measure(bytes, Path.GetFileName(path));
        }
        catch (Exception) { return (0, 0); }
    }

    /// <summary>Measure some pages in the background (waits at most 3 s) and note their sizes.</summary>
    async Task<List<(int W, int H)>> MeasurePages(List<int> pages, int generation)
    {
        var book = _book;
        var paths = pages.Select(i => _pages[i]).ToList();
        var work = Task.Run(() => pages.Select((p, k) => MeasurePage(p, book, paths[k])).ToList());
        if (await Task.WhenAny(work, Task.Delay(3000)) != work || generation != _readGeneration) return new();
        var sizes = work.Result;
        for (int k = 0; k < pages.Count; k++) NoteSize(pages[k], sizes[k]);
        return sizes;
    }

    /// <summary>The other pages' sizes, a few at a time (spreads need to know wide pages; the vertical scroll
    /// needs heights to place pages before they are decoded).</summary>
    async Task MeasureRest(int generation)
    {
        for (int from = 0; from < _sizes.Length; from += 24)
        {
            var batch = Enumerable.Range(from, Math.Min(24, _sizes.Length - from)).Where(i => _sizes[i].W == 0).ToList();
            if (batch.Count == 0) continue;
            await MeasurePages(batch, generation);
            if (generation != _readGeneration) return;
            AfterSizes();
        }
    }

    void NoteSize(int index, (int W, int H) size)
    {
        if (index < _sizes.Length && size.W > 0 && size.H > 0 && _sizes[index].W == 0) _sizes[index] = size;
    }

    /// <summary>New sizes are known: the spread on screen may pair differently now; vertical scroll slots get their heights.</summary>
    void AfterSizes()
    {
        if (!ReaderOpen || _reader == null) return;
        if (Strip)
        {
            double width = StripWidth();
            for (int i = 0; i < _sizes.Length; i++)
                if (!_stripLoaded.Contains(i)) _reader.SetStripPage(i, null, SlotHeight(i, width));
        }
        else if (Layout == ReaderLayout.Spread && SpreadOf(_page) != _shownSpread) ShowPage(_page);
    }

    // ---------------- layout ----------------

    List<(int First, int Count)> Spreads() =>
        ReaderLayouts.Spreads(_pages.Count, i => _sizes[i].W > _sizes[i].H, _view.Shift == true);

    (int First, int Count) SpreadOf(int index)
    {
        if (Layout != ReaderLayout.Spread) return (index, 1);
        foreach (var s in Spreads())
            if (index < s.First + s.Count) return s;
        return (index, 1);
    }

    /// <summary>What pages are decoded to, in device pixels, for the layout and fit mode.</summary>
    (int W, int H) DecodeBox()
    {
        var (w, h) = _reader!.DeviceSize();
        if (w <= 0 || h <= 0) // not laid out yet: the screen is the most a page can need
            (w, h) = ((int)SystemParameters.PrimaryScreenWidth * 2, (int)SystemParameters.PrimaryScreenHeight * 2);
        // Zoomed in or magnifying: decode bigger so the enlarged picture stays sharp (never past the file's own size).
        double sharp = Math.Max(_reader.LensOn ? 2.5 : 1, Strip ? 1 : _reader.Zoom);
        if (Strip) return ((int)Math.Ceiling(StripWidth() * sharp * VisualTreeHelper.GetDpi(_reader).DpiScaleX), Big);
        if (_reader.Rotation % 180 != 0) (w, h) = (h, w);
        w = (int)Math.Min(Big, Math.Ceiling(w * sharp));
        h = (int)Math.Min(Big, Math.Ceiling(h * sharp));
        return TurnedFit switch
        {
            ReaderFit.Width => (w, Big),
            ReaderFit.Height => (Big, h),
            ReaderFit.Original => (Big, Big),
            _ => (w, h),
        };
    }

    /// <summary>Vertical scroll: the page width in DIPs (fit width: the window; else capped), times the zoom.</summary>
    double StripWidth()
    {
        double area = Math.Max(_reader!.ActualWidth, 1);
        return (Fit == ReaderFit.Width ? area : Math.Min(area, Math.Max(200, Settings.Current.ReaderStripWidth))) * _reader.Zoom;
    }

    double SlotHeight(int index, double width)
    {
        var (w, h) = _sizes[index];
        if (w > 0) return width * h / w;
        var known = _sizes.Where(s => s.W > 0).ToList(); // not measured yet: as tall as the average page
        return width * (known.Count > 0 ? known.Average(s => (double)s.H / s.W) : 1.5);
    }

    void BuildStrip()
    {
        double width = StripWidth();
        _stripLoaded.Clear();
        _reader!.ShowStrip(_pages.Count, width, i => SlotHeight(i, width));
    }

    /// <summary>Lay out again after a resize or a mode change, staying on the same page.</summary>
    void Relayout()
    {
        if (_pages.Count == 0) return;
        _laidOut = _reader!.DeviceSize();
        _shownSpread = (-1, 0); // the cache empties itself when the size pages are decoded for changes (PageTask)
        if (Strip) BuildStrip();
        ShowPage(_page);
    }

    // ---------------- showing pages ----------------

    /// <summary>Show page <paramref name="index"/> (0-based) and the page it pairs with: from the cache, or decoded
    /// now while the old picture stays up. Vertical scroll: scroll to the page. <paramref name="from"/> -1 starts at
    /// the top of a page taller than the window, +1 at its bottom.</summary>
    void ShowPage(int index, int from = -1)
    {
        if (!ReaderReady || _pages.Count == 0 || _reader == null) return;
        index = Math.Clamp(index, 0, _pages.Count - 1);
        if (Strip)
        {
            _reader.ScrollToPage(index, smooth: false);
            SetCurrentPage(index);
            StripLoad();
            return;
        }
        TidyLater();
        var spread = SpreadOf(index);
        if (spread.First != _page) _readDir = spread.First > _page ? +1 : -1;
        SetCurrentPage(spread.First);
        var indexes = Enumerable.Range(spread.First, spread.Count).ToList();
        var tasks = indexes.Select(PageTask).ToList();
        var item = _readItem;
        var pages = _pages; // another list: the folder changed and the pages have new numbers
        var all = Task.WhenAll(tasks);
        if (all.IsCompletedSuccessfully) ShowDecoded(spread, tasks.Select(t => t.Result).ToList(), from);
        else
        {
            if (indexes.All(_stalePages.ContainsKey)) ShowDecoded(spread, indexes.Select(i => (BitmapSource?)_stalePages[i]).ToList(), from);
            ShowUnpacking(all);
            all.ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                if (_readItem == item && _pages == pages && _page == spread.First && !Strip)
                    ShowDecoded(spread, tasks.Select(t => t.IsCompletedSuccessfully ? t.Result : null).ToList(), from);
            }));
        }
        Prefetch(spread);
    }

    /// <summary>Pages that were turned past leave their pictures behind until .NET next cleans up, which on a PC with
    /// a lot of memory can be hundreds of megabytes later. Two seconds after the last page turn, hand them back.</summary>
    void TidyLater()
    {
        if (_tidyTimer == null)
        {
            _tidyTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
            _tidyTimer.Tick += (_, _) =>
            {
                _tidyTimer.Stop();
                PageDecoder.Tidy(thorough: true);
            };
        }
        _tidyTimer.Stop();
        _tidyTimer.Start();
    }

    /// <summary>A page far into a solid archive (most 7z files) has to wait until everything before it is unpacked:
    /// say how far that is, so the wait does not look like a hang.</summary>
    void ShowUnpacking(Task waitingFor)
    {
        if (_book?.Unpacking == null) return;
        var book = _book;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        timer.Tick += (_, _) =>
        {
            if (waitingFor.IsCompleted || _book != book || _reader == null || book.Unpacking is not { } done) { timer.Stop(); return; }
            _reader.ShowText(PageLabel(), L.F("viewer.unpacking", "Unpacking the archive: {0:0}%", done * 100));
        };
        timer.Start();
    }

    /// <summary>The page now being read changed: note it, move the slider and the page number.</summary>
    void SetCurrentPage(int page)
    {
        CountPageTime();
        // Each page starts at its fit size unless the zoom is kept (vertical scroll: the zoom is the strip's width).
        if (page != _page && !Strip && !Settings.Current.ReaderKeepZoom) _reader!.ResetZoom();
        _page = page;
        RecordPage();
        UpdateTime();
        _reader!.ShowText(PageLabel());
        if (_readItem is { IsFolder: true } reading && _page < _pages.Count) Playlist.MarkPage(reading, _pages[_page]);
    }

    string PageLabel()
    {
        var s = SpreadOf(_page);
        return s.Count == 2
            ? L.F("viewer.pagesOf", "{0}-{1} / {2}", s.First + 1, s.First + 2, _pages.Count)
            : L.F("viewer.pageOf", "{0} / {1}", _page + 1, _pages.Count);
    }

    void ShowDecoded((int First, int Count) spread, List<BitmapSource?> pics, int from)
    {
        for (int k = 0; k < pics.Count; k++)
            if (pics[k] is { } p) NoteSize(spread.First + k, (p.PixelWidth, p.PixelHeight));
        // A page decoded just now may turn out wide: then it stands alone and the pairs change.
        if (Layout == ReaderLayout.Spread && SpreadOf(spread.First) != spread) { ShowPage(spread.First, from); return; }
        _shownSpread = spread;
        var order = Rtl ? Enumerable.Reverse(pics).ToList() : pics;
        _reader!.ShowPaged(order, TurnedFit, Settings.Current.ReaderEnlarge, Rtl, from);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { PageDecoder.Log($"shown\t{spread.First + 1}"); PageDecoder.Mark("page on screen"); }); // after the picture is drawn
        StartAnimation(spread, order);
        var failed = pics.Select((p, k) => (p, k)).Where(x => x.p == null).Select(x => Path.GetFileName(_pages[spread.First + x.k])).ToList();
        _reader.ShowText(PageLabel(), failed.Count > 0 ? L.F("viewer.cantRead", "Can't show this page: {0}", string.Join(", ", failed)) : null);
    }

    Task<BitmapSource?> PageTask(int index)
    {
        var (w, h) = DecodeBox();
        int brightness = _brightness, contrast = _contrast;
        if ((w, h, brightness, contrast) != _decodeKey)
        {
            // Only the size changed: the pages already decoded stand in until the new ones are ready.
            if ((brightness, contrast) != (_decodeKey.B, _decodeKey.C)) _stalePages.Clear();
            else
                foreach (var (i, old) in _pageCache)
                    if (old.IsCompletedSuccessfully && old.Result is { } pic) _stalePages[i] = pic;
            _pageCache.Clear();
            _decodeKey = (w, h, brightness, contrast);
        }
        if (_pageCache.TryGetValue(index, out var task) && !task.IsFaulted) return task;
        var path = _pages[index];
        var book = _book;
        task = Task.Run(() =>
        {
            byte[]? bytes;
            try { bytes = book != null ? book.Read(index) : File.ReadAllBytes(path); }
            catch (Exception) { return null; }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var page = bytes == null ? null : PageDecoder.Decode(bytes, Path.GetFileName(path), w, h);
            _decodeMs = (_decodeMs * 3 + (int)clock.ElapsedMilliseconds) / 4;
            try { return page == null ? null : PageDecoder.Adjust(page, brightness, contrast); }
            catch (Exception) { return page; }
        });
        _pageCache[index] = task;
        return task;
    }

    /// <summary>Decode ahead: the next spread and one more page in the reading direction, and the spread behind;
    /// forget pages further away.</summary>
    void Prefetch((int First, int Count) spread)
    {
        // Zoomed in on this page and the zoom ends with the page: bigger copies of the neighbours would only be thrown away.
        if (_reader!.Zoom > 1 && !Settings.Current.ReaderKeepZoom) return;
        int after = spread.First + spread.Count, before = spread.First - 1;
        // Slow formats (AVIF, JPEG XL, big pages) are decoded further ahead, several at a time, so holding the key
        // down does not outrun them.
        int depth = _decodeMs > 40 ? 8 : 3, back = 2;
        var ahead = _readDir > 0
            ? Enumerable.Range(after, depth).Concat(Enumerable.Range(0, back).Select(k => before - k))
            : Enumerable.Range(0, depth).Select(k => before - k).Concat(Enumerable.Range(after, back));
        foreach (var i in ahead)
            if (i >= 0 && i < _pages.Count) PageTask(i);
        int low = spread.First - (_readDir > 0 ? 3 : depth), high = after + (_readDir > 0 ? depth : 3);
        foreach (var far in _pageCache.Keys.Where(k => k < low || k > high).ToList())
            _pageCache.Remove(far);
        foreach (var done in _stalePages.Keys.Where(k => k < low || k > high || (_pageCache.TryGetValue(k, out var fresh) && fresh.IsCompleted)).ToList())
            _stalePages.Remove(done);
    }

    // ---------------- vertical scroll ----------------

    void StripScrolled()
    {
        if (!ReaderReady || !Strip || _reader == null || _pages.Count == 0) return;
        int page = _reader.StripPage();
        if (!_reader.CanScroll(+1)) page = _pages.Count - 1; // the bottom: the last page counts as read
        if (page != _page)
        {
            _readDir = page > _page ? +1 : -1;
            SetCurrentPage(page);
        }
        StripLoad();
    }

    /// <summary>Decode the pages on screen and a few around them; let go of pictures far away.</summary>
    void StripLoad()
    {
        TidyLater();
        var (first, last) = _reader!.StripVisible();
        int from = Math.Max(0, first - (_readDir < 0 ? 3 : 1)), to = Math.Min(_pages.Count - 1, last + (_readDir > 0 ? 3 : 1));
        double width = StripWidth();
        var item = _readItem;
        var pages = _pages;
        for (int i = from; i <= to; i++)
        {
            if (_stripLoaded.Contains(i)) continue;
            _stripLoaded.Add(i);
            int index = i;
            var task = PageTask(index);
            void Put(BitmapSource? b)
            {
                if (_readItem != item || _pages != pages || !Strip || !_stripLoaded.Contains(index)) return;
                if (b != null) NoteSize(index, (b.PixelWidth, b.PixelHeight));
                PageDecoder.Log($"strip\t{index + 1}");
                double w = StripWidth();
                _reader!.SetStripPage(index, b, b != null ? w * b.PixelHeight / Math.Max(b.PixelWidth, 1) : SlotHeight(index, w));
            }
            if (task.IsCompletedSuccessfully) Put(task.Result);
            else task.ContinueWith(t => Dispatcher.BeginInvoke(() => Put(t.IsCompletedSuccessfully ? t.Result : null)));
        }
        foreach (var far in _stripLoaded.Where(i => i < first - 6 || i > last + 8).ToList())
        {
            _stripLoaded.Remove(far);
            _pageCache.Remove(far);
            _reader.SetStripPage(far, null, SlotHeight(far, width));
        }
    }

    // ---------------- turning ----------------

    /// <summary>Next (+1) or previous (-1) page or spread. Past the last page: the next item; before the first: the
    /// previous item, opened on its last page. Vertical scroll: to the top of the next / this or the previous page.</summary>
    void TurnPage(int delta)
    {
        if (!ReaderOpen || (_pages.Count > 0 && !_viewReady)) return;
        PageDecoder.Log($"turn\t{delta}");
        TourSaw("page");
        if (_pages.Count == 0) { Step(delta); return; }
        int target;
        if (Strip)
        {
            int page = _reader!.StripPage();
            bool insidePage = _reader.VerticalOffset > _reader.StripTop(page) + 1;
            target = delta > 0 ? page + 1 : insidePage ? page : page - 1;
            if (delta > 0 && target >= _pages.Count && _reader.CanScroll(+1)) { _reader.ScrollToY(double.MaxValue); return; }
        }
        else
        {
            var s = SpreadOf(_page);
            target = delta > 0 ? s.First + s.Count : SpreadOf(Math.Max(s.First - 1, 0)).First;
            if (delta < 0 && s.First == 0) target = -1;
        }
        // Skim: only 8 spread pages (the strip's page, or the spread's last / first page, counts as where we are).
        var here = SpreadOf(_page);
        int current = Strip ? _reader!.StripPage() : delta > 0 ? here.First + here.Count - 1 : here.First;
        if (SkimTarget(delta, current) is { } skim) target = skim;
        if (target >= _pages.Count) { AfterLastPage(); return; }
        if (target < 0) { BeforeFirstPage(); return; }
        if (Strip) { _readDir = delta; _reader!.ScrollToPage(target, smooth: true); }
        else ShowPage(target);
    }

    /// <summary>One screen on (+1) or back (-1): scrolls through a page taller or wider than the window, then
    /// turns. <paramref name="share"/>: how much of the screen one step moves.</summary>
    void ScreenStep(int dir, double share = 0.9)
    {
        if (!ReaderOpen || _reader == null || (_pages.Count > 0 && !_viewReady)) return;
        TourSaw("page");
        if (_pages.Count > 0 && _reader.CanScroll(dir)) { _readDir = dir; _reader.ScrollBy(dir, share); return; }
        if (Strip) { if (dir > 0) AfterLastPage(); else if (_page == 0) BeforeFirstPage(); return; }
        // Turning back by screens shows the end of the previous page.
        if (dir < 0 && _pages.Count > 0)
        {
            var s = SpreadOf(_page);
            if (s.First > 0) { ShowPage(SpreadOf(s.First - 1).First, from: +1); return; }
        }
        TurnPage(dir);
    }

    void PageJump(int delta)
    {
        if (!ReaderOpen || _pages.Count == 0) return;
        ShowPage(Math.Clamp(_page + delta, 0, _pages.Count - 1));
    }

    void PageTo(int index)
    {
        if (ReaderOpen && _pages.Count > 0) ShowPage(index < 0 ? _pages.Count - 1 : index);
    }

    // ---------------- view modes ----------------

    /// <summary>d: one page → two pages → vertical scroll → one page.</summary>
    void CycleLayout()
    {
        if (!ReaderReady) return;
        _view.Layout = Layout switch { ReaderLayout.Single => ReaderLayout.Spread, ReaderLayout.Spread => ReaderLayout.Strip, _ => ReaderLayout.Single };
        ViewChanged(v => v.Layout = _view.Layout);
    }

    /// <summary>Shift+D: two pages: the cover pairs too (pairs move by one page).</summary>
    void ToggleShift()
    {
        if (!ReaderReady) return;
        if (Layout != ReaderLayout.Spread) { Osd(L.T("viewer.shiftOnlySpread", "Moving the pairs works in two-page view (d)")); return; }
        _view.Shift = _view.Shift != true;
        ViewChanged(v => v.Shift = _view.Shift);
    }

    /// <summary>y: left to right ↔ right to left.</summary>
    void ToggleDirection()
    {
        if (!ReaderReady) return;
        _view.RightToLeft = !Rtl;
        ViewChanged(v => v.RightToLeft = _view.RightToLeft);
    }

    /// <summary>a / A: the next / previous fit mode. Vertical scroll has two: limited width and the window's width.</summary>
    void CycleFit(int dir)
    {
        if (!ReaderReady) return;
        if (Strip) _view.Fit = Fit == ReaderFit.Width ? ReaderFit.Whole : ReaderFit.Width;
        else _view.Fit = (ReaderFit)(((int)Fit + dir + 4) % 4);
        ViewChanged(v => v.Fit = _view.Fit);
    }

    void ToggleEnlarge()
    {
        Settings.Current.ReaderEnlarge = !Settings.Current.ReaderEnlarge;
        Settings.Current.Save();
        if (ReaderReady) { Relayout(); ShowModeNow(); }
    }

    /// <summary>A view setting changed: remember it for the volume, its series and as the default, and lay out again.</summary>
    void ViewChanged(Action<ReaderPrefs> set)
    {
        TourSaw("view");
        set(_volumeView);
        if (_readItem != null)
        {
            var seriesView = _series != null ? ReaderPrefs.Parse(CentralDb.Current.SeriesViewOf(_series)) : new ReaderPrefs();
            seriesView.Layout = _view.Layout;
            seriesView.Fit = _view.Fit;
            seriesView.RightToLeft = _view.RightToLeft;
            CentralDb.Current.SetReaderView(_readItem, _series, _volumeView, seriesView);
            // The default follows books only: a webtoon's width setting or direction says nothing about the next book.
            if (!Strip)
            {
                Settings.Current.ReaderView = new ReaderPrefs { Layout = _view.Layout, Fit = _view.Fit, RightToLeft = _view.RightToLeft }.ToString();
                Settings.Current.Save();
            }
        }
        _reader!.ResetZoom(); // a new layout or fit starts unzoomed
        int page = _page;
        _pageCache.Clear();
        _shownSpread = (-1, 0);
        if (Strip) BuildStrip();
        _page = page;
        ShowPage(page);
        ShowModeNow();
    }

    // ---------------- thumbnails, page grid, go to page (slice 6) ----------------

    PageGrid? _grid;
    int _thumbGeneration;
    const int ThumbBox = 300; // device pixels; grid cells and the slider preview

    /// <summary>A small picture of a page of the open volume (cached; on disk only in personal mode).</summary>
    Task<BitmapSource?> ThumbTask(int index)
    {
        if (_readItem is not { } item || index < 0 || index >= _pages.Count) return Task.FromResult<BitmapSource?>(null);
        var book = _book;
        var path = _pages[index];
        // Pictures of a folder go by file, not by number: files may come, go or be written again while it is open.
        var key = item.IsFolder ? $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}|{ThumbBox}" : VolumeThumbs.Key(item, index, ThumbBox);
        if (VolumeThumbs.TryCached(key, out var hit)) return Task.FromResult(hit);
        return Task.Run(() => VolumeThumbs.Get(key, ThumbBox, () =>
        {
            try { return (book != null ? book.Read(index) : File.ReadAllBytes(path), Path.GetFileName(path)); }
            catch (Exception) { return (null, ""); }
        }));
    }

    /// <summary>g: every page as a small picture; pick one to go there.</summary>
    void TogglePageGrid()
    {
        if (_grid != null) { CloseGrid(); return; }
        if (!ReaderReady || _reader == null || _pages.Count == 0) return;
        _reader.ShowLens(false);
        var grid = new PageGrid(_pages.Count, _page,
            L.F("viewer.gridTitle", "{0} pages · arrows choose, Enter opens, Esc closes", _pages.Count));
        grid.Picked += i => { CloseGrid(); ShowPage(i); };
        grid.Closed += CloseGrid;
        _grid = grid;
        _reader.ShowGrid(grid);
        int generation = ++_thumbGeneration;
        int count = _pages.Count, from = _page;
        var order = Enumerable.Range(0, count).OrderBy(i => Math.Abs(i - from)).ToList();
        _ = Task.Run(async () =>
        {
            foreach (var i in order)
            {
                if (generation != _thumbGeneration) return;
                var pic = await Dispatcher.InvokeAsync(() => generation == _thumbGeneration ? ThumbTask(i) : Task.FromResult<BitmapSource?>(null)).Task.Unwrap();
                if (pic != null) _ = Dispatcher.BeginInvoke(() => { if (generation == _thumbGeneration) grid.SetPicture(i, pic); });
            }
        });
    }

    void CloseGrid()
    {
        if (_grid == null) return;
        _thumbGeneration++;
        _grid = null;
        _reader?.ShowGrid(null);
    }

    /// <summary>While the page grid is open it takes every key.</summary>
    bool GridKey(System.Windows.Input.KeyEventArgs e)
    {
        if (_grid == null || !ReaderOpen || _homeVisible) return false;
        _grid.Key(e);
        return true;
    }

    /// <summary>Ctrl+G: type a page number.</summary>
    void GoToPage()
    {
        if (!ReaderReady || _pages.Count == 0) return;
        var text = Dialogs.AskText(this, L.T("viewer.gotoTitle", "Go to page"),
            L.F("viewer.gotoPrompt", "Page number (1-{0}):", _pages.Count), (_page + 1).ToString());
        if (int.TryParse(text?.Trim(), out var n)) { CloseGrid(); ShowPage(Math.Clamp(n, 1, _pages.Count) - 1); }
    }

    // ---------------- zoom and picture (slice 5) ----------------

    /// <summary>+ / - / Ctrl+wheel: zoom in or out by a step, at the mouse (wheel) or the middle of the screen.</summary>
    void ZoomStep(int dir, Point? at = null)
    {
        if (!ReaderReady || _reader == null) return;
        ZoomTo(dir > 0 ? _reader.Zoom * 1.25 : _reader.Zoom / 1.25, at);
    }

    void ZoomTo(double zoom, Point? at = null)
    {
        if (!ReaderReady || _reader == null || _pages.Count == 0) return;
        zoom = Math.Clamp(zoom, Strip ? 0.4 : 0.25, 8);
        if (Math.Abs(zoom - 1) < 0.03) zoom = 1;
        _reader.SetZoom(zoom, at);
        PictureNote(zoom == 1 ? L.T("viewer.zoomFit", "Zoom: fit") : L.F("viewer.zoom", "Zoom {0}%", Math.Round(zoom * 100)));
        // Decode again at the new size once the zooming stops (the enlarged picture is blurry until then).
        _zoomTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) =>
        {
            _zoomTimer!.Stop();
            Redecode();
        }, Dispatcher);
        _zoomTimer.Stop();
        _zoomTimer.Start();
    }

    /// <summary>Decode the pages on screen again (new size or picture settings), keeping the part shown.</summary>
    void Redecode()
    {
        if (!ReaderReady || _reader == null || _pages.Count == 0) return;
        if (!Strip) { ShowPage(_page, from: 0); return; }
        var had = _stripLoaded.ToList();
        _stripLoaded.Clear();
        StripLoad();
        double width = StripWidth();
        foreach (var i in had.Where(i => !_stripLoaded.Contains(i)))
        {
            _pageCache.Remove(i);
            _reader.SetStripPage(i, null, SlotHeight(i, width));
        }
    }

    void ToggleKeepZoom()
    {
        Settings.Current.ReaderKeepZoom = !Settings.Current.ReaderKeepZoom;
        Settings.Current.Save();
        PictureNote(Settings.Current.ReaderKeepZoom ? L.T("viewer.keepZoomOn", "Zoom stays when turning pages")
            : L.T("viewer.keepZoomOff", "Each page starts at its fit size"));
    }

    /// <summary>Ctrl+T: turn the pages a quarter (screen only).</summary>
    void RotateReader(int deg)
    {
        if (!ReaderReady || _reader == null) return;
        if (Strip) { Osd(L.T("viewer.rotateNoStrip", "Rotating works in page view, not in vertical scroll")); return; }
        _reader.SetTurn(_reader.Rotation + deg, _reader.Mirrored);
        _reader.ResetZoom();
        Relayout();
        PictureNote(L.F("viewer.rotation", "Rotate: {0}°", _reader.Rotation));
    }

    void MirrorReader()
    {
        if (!ReaderReady || _reader == null) return;
        _reader.SetTurn(_reader.Rotation, !_reader.Mirrored);
        PictureNote(_reader.Mirrored ? L.T("viewer.mirrorOn", "Mirrored (left ↔ right)") : L.T("viewer.mirrorOff", "Mirror: off"));
    }

    /// <summary>Ctrl+1-4 while reading: brightness and contrast of the pages, like the video's (screen only).</summary>
    void StepReaderPicture(bool brightness, int step)
    {
        if (!ReaderReady) return;
        int next;
        if (brightness) next = _brightness = Math.Clamp(_brightness + step, -100, 100);
        else next = _contrast = Math.Clamp(_contrast + step, -100, 100);
        Redecode();
        string value = (next > 0 ? "+" : "") + next;
        PictureNote(brightness ? L.F("viewer.brightness", "Brightness: {0}", value) : L.F("viewer.contrast", "Contrast: {0}", value));
    }

    /// <summary>Ctrl+5: brightness and contrast back. Ctrl+R: zoom, rotation and mirroring too.</summary>
    void ResetReaderPicture(bool all)
    {
        if (!ReaderReady || _reader == null) return;
        _brightness = _contrast = 0;
        if (all)
        {
            _reader.SetTurn(0, false);
            _reader.ResetZoom();
            Relayout();
        }
        else Redecode();
        PictureNote(all ? L.T("viewer.pictureResetAll", "Zoom, rotation, brightness and contrast: reset")
            : L.T("viewer.pictureReset", "Brightness and contrast: reset"));
    }

    /// <summary>The colour behind the pages: black → gray → white → page edge colour.</summary>
    void CycleBackground()
    {
        var next = Settings.Current.ReaderBackground switch { "black" => "gray", "gray" => "white", "white" => "edge", _ => "black" };
        Settings.Current.ReaderBackground = next;
        Settings.Current.Save();
        _reader?.SetBackground(next);
        PictureNote(next switch
        {
            "gray" => L.T("viewer.bg.gray", "Background: gray"),
            "white" => L.T("viewer.bg.white", "Background: white"),
            "edge" => L.T("viewer.bg.edge", "Background: page edge colour"),
            _ => L.T("viewer.bg.black", "Background: black"),
        });
    }

    /// <summary>z (held): the magnifier follows the mouse until the key is let go.</summary>
    void Magnify()
    {
        if (!ReaderReady || _reader == null || _pages.Count == 0 || _reader.LensOn) return;
        var key = _lastKey;
        _reader.ShowLens(true);
        Redecode(); // sharper pages for the lens
        _lensTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Input, (_, _) =>
        {
            if (_reader != null && _reader.LensOn && System.Windows.Input.Keyboard.IsKeyDown((System.Windows.Input.Key)_lensTimer!.Tag)) return;
            _lensTimer!.Stop();
            _reader?.ShowLens(false);
        }, Dispatcher);
        _lensTimer.Tag = key;
        _lensTimer.Start();
    }

    /// <summary>Picture commands of the video (Ctrl+= / Ctrl+- zoom, brightness, contrast, Ctrl+R) act on the pages
    /// while reading. True when the command was taken.</summary>
    bool ReaderPicture(string cmd)
    {
        switch (cmd)
        {
            case "zoom:in": ZoomStep(+1); return true;
            case "zoom:out": ZoomStep(-1); return true;
            case "zoom:reset": ZoomTo(1); return true;
            case "rotate": RotateReader(90); return true;
            case "brightness:up": StepReaderPicture(true, +5); return true;
            case "brightness:down": StepReaderPicture(true, -5); return true;
            case "contrast:up": StepReaderPicture(false, +5); return true;
            case "contrast:down": StepReaderPicture(false, -5); return true;
            case "picture:reset": ResetReaderPicture(false); return true;
            case "reset": ResetReaderPicture(true); return true;
            default: return false;
        }
    }

    void PictureNote(string text)
    {
        _reader?.ShowMode(text);
        StatusText.Text = text;
    }

    void ShowModeNow()
    {
        var text = ModeText();
        _reader?.ShowMode(text);
        StatusText.Text = text;
    }

    string ModeText()
    {
        string layout = Layout switch
        {
            ReaderLayout.Spread => L.T("viewer.mode.spread", "2 pages") + (_view.Shift == true ? " (" + L.T("viewer.mode.shifted", "moved by one") + ")" : ""),
            ReaderLayout.Strip => L.T("viewer.mode.strip", "Vertical scroll"),
            _ => L.T("viewer.mode.single", "1 page"),
        };
        string dir = Rtl ? L.T("viewer.mode.rtl", "Right to left") : L.T("viewer.mode.ltr", "Left to right");
        string fit = Strip
            ? Fit == ReaderFit.Width ? L.T("viewer.mode.fullWidth", "Window width") : L.T("viewer.mode.limitedWidth", "Limited width")
            : Fit switch
            {
                ReaderFit.Width => L.T("viewer.mode.fitWidth", "Fit width"),
                ReaderFit.Height => L.T("viewer.mode.fitHeight", "Fit height"),
                ReaderFit.Original => L.T("viewer.mode.original", "Original size"),
                _ => L.T("viewer.mode.fitPage", "Fit page"),
            };
        if (!Settings.Current.ReaderEnlarge && !Strip && Fit != ReaderFit.Original) fit += " (" + L.T("viewer.mode.noEnlarge", "small pages not enlarged") + ")";
        return Strip ? $"{layout} · {fit}" : $"{layout} · {dir} · {fit}";
    }

    // ---------------- slider and reading record ----------------

    /// <summary>The page slider: the seek bar while reading (value = page index).</summary>
    void UpdatePageSlider()
    {
        int last = Math.Max(_pages.Count - 1, 0);
        if (!_seeking)
        {
            SeekSlider.Maximum = Math.Max(last, 0.001);
            SeekSlider.Value = Math.Min(_page, last);
        }
        TimeText.Text = _pages.Count == 0 ? "" : _seeking
            ? L.F("viewer.pageOf", "{0} / {1}", (int)Math.Round(SeekSlider.Value) + 1, _pages.Count)
            : PageLabel();
    }

    void CountPageTime()
    {
        var now = DateTime.Now;
        _readSeconds += Math.Min((now - _pageSince).TotalSeconds, 120);
        _pageSince = now;
    }

    void RecordPage()
    {
        if (_readItem == null) return;
        var s = SpreadOf(_page);
        for (int p = s.First; p < s.First + s.Count; p++)
        {
            if (p == _pages.Count - 1) _readReachedEnd = true;
            CentralDb.Current.ReadPage(_readItem, p, Modes.Resume && p == s.First);
        }
        // Reading time is stored as it goes, so a crash loses little; a play counts once 30 s are read.
        if (_readSeconds >= 5)
        {
            bool play = !_readPlayCounted && _readSeconds >= 30;
            CentralDb.Current.AddWatch(_readItem, Math.Round(_readSeconds, 1), play);
            if (play) _readPlayCounted = true;
            _readSeconds = 0;
        }
    }

    /// <summary>Store the reading session of the open volume (time, opens, reached the end) and forget its pages.</summary>
    void EndReading()
    {
        if (_readItem == null) return;
        CountPageTime();
        if (_readSeconds >= 1) CentralDb.Current.AddWatch(_readItem, Math.Round(_readSeconds, 1), !_readPlayCounted && _readSeconds >= 30);
        CentralDb.Current.AddSession(_readItem, skipped: false, finished: _readReachedEnd);
        CentralDb.Current.SaveIfChanged();
        _readSeconds = 0;
        // The volume is free now: a move waiting for it (tier folders) can run.
        if (_library != null && _library.Playing == _readItem) { _library.Playing = null; _library.ProcessPending(); }
        _readItem = null;
        _readGeneration++;
        _pageCache.Clear();
        _stalePages.Clear();
        _stripLoaded.Clear();
        _book?.Dispose();
        _book = null;
    }

    /// <summary>Open an archive volume, asking for its password when it is locked (passwords typed this session are
    /// tried first). Null with a note for the reader when it can't be opened.</summary>
    ArchiveBook? OpenArchive(MediaItem item, out string? note)
    {
        note = null;
        var result = ArchiveBook.Open(item.FullPath, null, out var book);
        if (result == ArchiveBook.Result.NeedsPassword)
        {
            foreach (var known in ArchiveBook.KnownPasswords.ToList())
                if (ArchiveBook.Open(item.FullPath, known, out book) == ArchiveBook.Result.Ok) { result = ArchiveBook.Result.Ok; break; }
            bool wrong = false;
            while (result != ArchiveBook.Result.Ok)
            {
                var password = Dialogs.AskPassword(this, item.Name, wrong);
                if (password == null) { note = L.T("viewer.locked", "This archive is locked with a password. Rating and tags still work."); return null; }
                result = ArchiveBook.Open(item.FullPath, password, out book);
                if (result == ArchiveBook.Result.Ok && !ArchiveBook.KnownPasswords.Contains(password)) ArchiveBook.KnownPasswords.Insert(0, password);
                else if (result == ArchiveBook.Result.Failed) break;
                wrong = true;
            }
        }
        if (result != ArchiveBook.Result.Ok || book == null)
        {
            note = L.T("viewer.archiveError", "Can't open this archive. It may be damaged or in a format Tier Player doesn't read.");
            return null;
        }
        if (item.Pages != book.Pages.Count) _library?.NoteVolumePages(item, book.Pages.Count);
        return book;
    }

    /// <summary>Close the reader (q, a video starts, the window closes).</summary>
    void CloseReader()
    {
        StopSlideshow();
        CloseGrid();
        CloseRateCard();
        if (!ReaderOpen) return;
        EndReading();
        _pages = new();
        _duration = _timePos = 0;
        _reader?.Clear();
        if (_reader != null) _reader.Visibility = Visibility.Collapsed;
        if (!_homeVisible) VideoHost.Visibility = Visibility.Visible;
        UpdateTime();
        UpdateMenuBar();
    }

    /// <summary>Commands that mean nothing on a page and stay quiet while reading (their keys may be viewer keys).</summary>
    /// Picture commands (zoom, rotate, brightness) and favourite pages come with later slices.
    static bool VideoOnly(string cmd) =>
        cmd is "pause" or "group:first" or "group:last" or "abloop" ||
        cmd.StartsWith("seek:") || cmd.StartsWith("speed:") || cmd.StartsWith("frame:") || cmd.StartsWith("chapter:") ||
        CommandsById.GetValueOrDefault(cmd)?.Group is Groups.Audio or Groups.Subtitles or Groups.Video;
}
