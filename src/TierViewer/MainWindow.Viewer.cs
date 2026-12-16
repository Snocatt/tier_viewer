using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>
/// The comic reader in the main window (docs/image-viewer, slice 2): a volume opens in place of the video, one page
/// at a time. Pages are decoded in the background to the screen size, 2 ahead in the reading direction and 1 behind.
/// The seek bar becomes the page slider. Viewer keys (group Viewer) win while the reader is open; video-only keys
/// do nothing there. Reading time, pages read and the last page go to library.json like watch time.
/// </summary>
public partial class MainWindow
{
    ReaderView? _reader;
    MediaItem? _readItem;
    List<string> _pages = new();             // file paths (folder) or entry names (archive)
    ArchiveBook? _book;                       // the open archive, while reading one
    int _page, _readDir = +1;
    bool _openAtEnd;                          // the previous volume opens on its last page (going back from page 1)
    readonly Dictionary<int, Task<BitmapSource?>> _pageCache = new();
    (int W, int H) _decodeSize;
    // Reading time: counted per page, at most 2 minutes on one page (left open, walked away).
    DateTime _pageSince;
    double _readSeconds;
    bool _readPlayCounted, _readReachedEnd;
    DispatcherTimer? _resizeTimer;

    bool ReaderOpen => _readItem != null;

    void InitReader()
    {
        _reader = new ReaderView { Visibility = Visibility.Collapsed };
        System.Windows.Controls.Grid.SetRow(_reader, 0);
        System.Windows.Controls.Grid.SetColumn(_reader, 0);
        System.Windows.Controls.Panel.SetZIndex(_reader, 0);
        if (_home != null) System.Windows.Controls.Panel.SetZIndex(_home, 1); // the home screen (i) shows over the page
        MainGrid.Children.Add(_reader);
        _reader.Turn += d => TurnPage(d);
        _reader.Wheel += d => TurnPage(d);
        _reader.DoubleClicked += () => { TurnPage(-_lastClickTurn); RunCommand("fullscreen"); };
        _reader.VolumeButton += d => Step(d);
        _reader.SizeChanged += (_, _) =>
        {
            if (!ReaderOpen) return;
            // Decode again for the new size once resizing stops (fullscreen, window drag).
            _resizeTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) =>
            {
                _resizeTimer!.Stop();
                if (ReaderOpen && _reader!.DeviceSize() != _decodeSize) { _pageCache.Clear(); ShowPage(_page); }
            }, Dispatcher);
            _resizeTimer.Stop();
            _resizeTimer.Start();
        };
    }

    int _lastClickTurn;

    /// <summary>Open a volume in the reader (from Play: a list double-click, n/p, Insight).</summary>
    void ShowVolume(MediaItem item)
    {
        if (_reader == null) InitReader();
        if (!ReaderOpen) Stop(); // a playing video stops (saves its position and watch time)
        else EndReading();
        _current = item;
        _stopped = true;
        _readItem = item;
        string? note = null;
        if (item.IsFolder)
        {
            _pages = Volumes.FolderPages(item.FullPath).Select(f => f.FullName).ToList();
            if (_pages.Count == 0) note = L.T("viewer.noPages", "No pages found in this folder.");
        }
        else
        {
            _book = OpenArchive(item, out note);
            _pages = _book?.Pages.ToList() ?? new();
            if (_book != null && _pages.Count == 0) note = L.T("viewer.noArchivePages", "No pictures found in this archive.");
        }
        _pageCache.Clear();
        _readSeconds = 0;
        _readPlayCounted = _readReachedEnd = false;
        _pageSince = DateTime.Now;

        if (_homeVisible) ShowHome(false);
        VideoHost.Visibility = Visibility.Hidden;
        _reader!.Visibility = Visibility.Visible;
        Playlist.ShowCurrent(item);
        Title = PlayingTitle(item);
        UpdateInfo();
        StatusText.Text = "";

        if (_pages.Count == 0)
        {
            _reader.Show(null, "", note);
            UpdateTime();
            return;
        }
        int start = 0;
        if (_openAtEnd) start = _pages.Count - 1;
        else if (Modes.Resume && CentralDb.Current.UsageOf(item)?.LastPage is { } last && last > 0 && last < _pages.Count - 1)
        {
            start = last;
            Osd(L.F("viewer.resumed", "Resumed at page {0}", last + 1));
        }
        _readDir = _openAtEnd ? -1 : +1;
        _page = start;
        _openAtEnd = false;
        ShowPage(start);
    }

    /// <summary>Show page <paramref name="index"/> (0-based): from the cache, or decoded now while the old page stays up.</summary>
    void ShowPage(int index)
    {
        if (!ReaderOpen || _pages.Count == 0 || _reader == null) return;
        index = Math.Clamp(index, 0, _pages.Count - 1);
        if (index != _page) _readDir = index > _page ? +1 : -1;
        CountPageTime();
        _page = index;
        RecordPage();
        UpdateTime();
        string text = L.F("viewer.pageOf", "{0} / {1}", index + 1, _pages.Count);
        var task = PageTask(index);
        if (task.IsCompletedSuccessfully) ShowDecoded(index, task.Result, text);
        else
        {
            _reader.Show(_shownPage, text); // keep the old picture until the new one is ready
            var item = _readItem;
            task.ContinueWith(t => Dispatcher.BeginInvoke(() =>
            {
                if (_readItem == item && _page == index) ShowDecoded(index, t.IsCompletedSuccessfully ? t.Result : null, text);
            }));
        }
        Prefetch();
    }

    BitmapSource? _shownPage;

    void ShowDecoded(int index, BitmapSource? bitmap, string text)
    {
        _shownPage = bitmap;
        _reader!.Show(bitmap, text, bitmap == null
            ? L.F("viewer.cantRead", "Can't show this page: {0}", Path.GetFileName(_pages[index]))
            : null);
    }

    Task<BitmapSource?> PageTask(int index)
    {
        var size = _reader!.DeviceSize();
        if (size != _decodeSize) { _pageCache.Clear(); _decodeSize = size; }
        if (_pageCache.TryGetValue(index, out var task) && !task.IsFaulted) return task;
        var path = _pages[index];
        var book = _book;
        var (w, h) = size;
        task = Task.Run(() =>
        {
            byte[]? bytes;
            try { bytes = book != null ? book.Read(index) : File.ReadAllBytes(path); }
            catch (Exception) { return null; }
            return bytes == null ? null : PageDecoder.Decode(bytes, Path.GetFileName(path), w, h);
        });
        _pageCache[index] = task;
        return task;
    }

    /// <summary>Decode ahead: 2 pages in the reading direction, 1 the other way; forget pages further away.</summary>
    void Prefetch()
    {
        foreach (var i in new[] { _page + _readDir, _page + 2 * _readDir, _page - _readDir })
            if (i >= 0 && i < _pages.Count) PageTask(i);
        foreach (var far in _pageCache.Keys.Where(k => Math.Abs(k - _page) > 3).ToList())
            _pageCache.Remove(far);
    }

    /// <summary>Next (+1) or previous (-1) page. Past the last page: the next item; before the first: the previous
    /// item, opened on its last page.</summary>
    void TurnPage(int delta)
    {
        if (!ReaderOpen) return;
        _lastClickTurn = delta;
        if (_pages.Count == 0) { Step(delta); return; }
        int target = _page + delta;
        if (target >= _pages.Count) { Step(+1); return; }
        if (target < 0) { _openAtEnd = true; Step(-1); _openAtEnd = false; return; }
        ShowPage(target);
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

    /// <summary>The page slider: the seek bar while reading (value = page index).</summary>
    void UpdatePageSlider()
    {
        int last = Math.Max(_pages.Count - 1, 0);
        if (!_seeking)
        {
            SeekSlider.Maximum = Math.Max(last, 0.001);
            SeekSlider.Value = Math.Min(_page, last);
        }
        int shown = _seeking ? (int)Math.Round(SeekSlider.Value) : _page;
        TimeText.Text = _pages.Count == 0 ? "" : L.F("viewer.pageOf", "{0} / {1}", shown + 1, _pages.Count);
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
        if (_page == _pages.Count - 1) _readReachedEnd = true;
        CentralDb.Current.ReadPage(_readItem, _page, Modes.Resume);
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
        _readItem = null;
        _pageCache.Clear();
        _shownPage = null;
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
        if (!ReaderOpen) return;
        EndReading();
        _pages = new();
        _duration = _timePos = 0;
        _reader?.Clear();
        if (_reader != null) _reader.Visibility = Visibility.Collapsed;
        if (!_homeVisible) VideoHost.Visibility = Visibility.Visible;
        UpdateTime();
    }

    /// <summary>Commands that mean nothing on a page and stay quiet while reading (their keys may be viewer keys).</summary>
    /// Picture commands (zoom, rotate, brightness) and favourite pages come with later slices.
    static bool VideoOnly(string cmd) =>
        cmd is "pause" or "skim" or "moment" or "moment:remove" or "group:first" or "group:last" ||
        cmd.StartsWith("seek:") || cmd.StartsWith("speed:") || cmd.StartsWith("frame:") || cmd.StartsWith("chapter:") ||
        CommandsById.GetValueOrDefault(cmd)?.Group is Groups.Audio or Groups.Subtitles or Groups.Video;
}
