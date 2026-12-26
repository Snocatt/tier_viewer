using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>
/// The open folders are followed live (<see cref="FolderWatch"/>): new videos, archives and picture folders join the
/// list, new pictures join their folder's volume (also while it is being read: the page shown stays), deleted and
/// renamed files leave it. Made for watching a folder while a program is still filling it with pictures.
/// </summary>
public partial class MainWindow
{
    FolderWatch? _watch;
    Library? _watched;
    readonly Dictionary<string, (long, DateTime)> _stamps = new(StringComparer.OrdinalIgnoreCase); // pictures as last seen by a live change
    bool _quietChange;                 // a live change: the list keeps its place instead of going to the current item
    DispatcherTimer? _liveScanTimer;

    /// <summary>Half-made files of yt-dlp ("name.f137.mp4", "name.temp.mp4"): the finished file comes later.</summary>
    static readonly Regex PartFile = new(@"\.(f\d+(-\w+)?|temp)\.\w+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Follow the folders of this local library (called again when folders were added to it).</summary>
    void WatchFolders(Library library)
    {
        if (library.IsStreaming) return; // the local list stays followed behind the Streaming Center
        _watch?.Dispose();
        _watched = library;
        var roots = new List<FolderWatch.Root>();
        void Add(string dir, bool deep)
        {
            if (!Directory.Exists(dir) || roots.Any(r => r.Deep && (Library.Same(dir, r.Dir) || Library.IsUnder(dir, r.Dir)))) return;
            roots.RemoveAll(r => Library.Same(r.Dir, dir) || deep && Library.IsUnder(r.Dir, dir));
            roots.Add(new(dir, deep));
        }
        foreach (var path in library.Opened) if (Directory.Exists(path)) Add(Path.GetFullPath(path), true);
        foreach (var v in library.Items.Where(i => i.IsFolder)) Add(v.FullPath, true); // e.g. the joined volume around an opened chapter
        foreach (var path in library.Opened) // a lone picture: its folder may get more
            if (Volumes.IsImage(path) && File.Exists(path)) Add(Path.GetDirectoryName(Path.GetFullPath(path))!, false);
        FolderWatch? watch = null;
        watch = new FolderWatch(roots, Dispatcher, paths => _watch == watch ? FilesSettled(library, watch!, paths) : Task.CompletedTask);
        _watch = watch;
    }

    sealed record LiveChange(List<string> Files, Dictionary<string, List<FileInfo>> Pages, List<string> Grown, List<string> Gone);

    /// <summary>Works out (off the UI thread) what the settled paths mean for the list.</summary>
    static LiveChange ReadChange(List<string> paths, HashSet<string> have, FolderWatch watch)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);     // new items: files and volume folders
        var pictures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);  // folders whose pictures changed
        var gone = new List<string>();
        void Look(string file)
        {
            if (Volumes.IsImage(file)) pictures.Add(Path.GetDirectoryName(file)!);
            else if (!have.Contains(file) && !PartFile.IsMatch(file)) files.Add(file);
        }
        foreach (var path in paths)
        {
            if (File.Exists(path)) Look(path);
            else if (Directory.Exists(path)) // a folder that came with its files, or a look at everything again
                foreach (var f in Library.MediaFiles([path]))
                    if (Directory.Exists(f)) pictures.Add(f); else Look(f);
            else
            {
                gone.Add(path);
                if (Volumes.IsImage(path)) pictures.Add(Path.GetDirectoryName(path)!);
            }
        }
        var pages = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);
        var grown = new List<string>();
        foreach (var dir in pictures)
        {
            var volume = FolderUnits.MergedAt(dir) ?? dir;
            if (pages.ContainsKey(volume)) continue;
            if (FolderUnits.Of(volume) == FolderUnits.Images)
            {
                foreach (var f in paths.Where(p => Volumes.IsImage(p) && File.Exists(p) && Library.Same(Path.GetDirectoryName(p)!, volume)))
                    if (!have.Contains(f)) files.Add(f);
                continue;
            }
            bool known = have.Contains(volume);
            if (!known && !Volumes.IsVolumeFolder(volume)) continue;
            var list = Volumes.FolderPages(volume);
            var unfinished = watch.Unfinished();
            list.RemoveAll(f => f.Length == 0 || unfinished.Contains(f.FullName));
            if (known) { if (list.Count > 0) pages[volume] = list; }
            else if (list.Count >= 2) { pages[volume] = list; grown.Add(volume); }
        }
        return new(files.OrderBy(MediaItem.NaturalKey, StringComparer.Ordinal).ToList(), pages, grown, gone);
    }

    async Task FilesSettled(Library lib, FolderWatch watch, List<string> paths)
    {
        var have = lib.Items.Where(i => !i.IsOnline).Select(i => i.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var change = await Task.Run(() => ReadChange(paths, have, watch));
        if (_watch != watch || _watched != lib) return;
        // Taken out of the list by hand: stays out, until the file itself is replaced.
        foreach (var path in change.Gone) lib.TakenOut.Remove(path);

        var wide = lib.Opened.Where(Directory.Exists).Select(Path.GetFullPath).ToList();
        var add = change.Files.Where(f => !lib.TakenOut.Contains(f) && File.Exists(f)).ToList();
        MediaItem? alone = null;
        foreach (var dir in change.Grown.Where(d => !lib.TakenOut.Contains(d)))
        {
            // The only picture of its folder was opened by itself and the folder got more: from now on the folder is the item.
            var single = lib.Items.Where(i => i.IsPicture && Library.Same(Path.GetDirectoryName(i.FullPath)!, dir)).ToList();
            bool wasAlone = single.Count == 1 && change.Pages[dir].All(p => paths.Contains(p.FullName, StringComparer.OrdinalIgnoreCase)
                || Library.Same(p.FullName, single[0].FullPath));
            if (wasAlone) alone = single[0];
            else if (!wide.Any(w => Library.Same(w, dir) || Library.IsUnder(dir, w))) continue;
            add.Add(dir);
        }

        var touched = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _quietChange = true;
        try
        {
            var gone = lib.Items.Where(i => !i.IsOnline && i != _readItem && i != lib.Playing && i != _current
                && change.Gone.Any(g => string.Equals(i.FullPath, g, StringComparison.OrdinalIgnoreCase) || Library.IsUnder(i.FullPath, g))
                && !File.Exists(i.FullPath) && !Directory.Exists(i.FullPath)).ToList();
            if (gone.Count > 0) lib.DropMissing(gone);
            if (add.Count > 0)
            {
                var added = lib.AddFiles([], add);
                if (added.Count > 0) ScanLater(lib);
            }
            foreach (var (dir, files) in change.Pages)
            {
                if (lib.Items.FirstOrDefault(i => i.IsFolder && string.Equals(i.FullPath, dir, StringComparison.OrdinalIgnoreCase)) is not { } item) continue;
                item.SetFolderPages(files);
                // One new file often reports twice: only a file that really differs from last time was written again.
                var written = new List<string>();
                foreach (var f in files.Where(f => touched.Contains(f.FullName)))
                {
                    var stamp = (f.Length, f.LastWriteTimeUtc);
                    if (_stamps.TryGetValue(f.FullName, out var before) && before == stamp) continue;
                    _stamps[f.FullName] = stamp;
                    written.Add(f.FullName);
                }
                lib.NoteVolumePages(item, files.Count);
                if (Playlist.Library == lib) Playlist.PagesChanged(item, files);
                if (item == _readItem) RefreshPages(files.Select(f => f.FullName).ToList(), written);
            }
            if (alone != null && add.Select(d => lib.Items.FirstOrDefault(i => i.IsFolder && Library.Same(i.FullPath, d)))
                    .FirstOrDefault(v => v != null && Library.Same(v.FullPath, Path.GetDirectoryName(alone.FullPath)!)) is { } volume)
            {
                bool reading = _readItem == alone;
                lib.Opened.RemoveAll(p => string.Equals(Path.GetFullPath(p), alone.FullPath, StringComparison.OrdinalIgnoreCase));
                lib.Opened.Add(volume.FullPath);
                if (reading) OpenPage(volume, alone.FullPath);
                if (!reading && _current == alone) _current = volume;
                lib.DropMissing([alone]);
                Playlist.OpenPages(volume);
                WatchFolders(lib);
                _watch!.Look(volume.FullPath); // files that came while the watch was being changed
            }
            if (Playlist.Library == lib && change.Pages.Count > 0) Playlist.Rebuild();
        }
        finally { _quietChange = false; }
    }

    /// <summary>Play times and fingerprints of files that joined the list, once no more have come for a while (each
    /// call starts the scan over).</summary>
    void ScanLater(Library lib)
    {
        _liveScanTimer?.Stop();
        _liveScanTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _liveScanTimer.Tick += (s, _) =>
        {
            ((DispatcherTimer)s!).Stop();
            if (_library != lib) return;
            LoadDurations(lib);
            LoadFingerprints(lib);
        };
        _liveScanTimer.Start();
    }

    /// <summary>Open a folder volume at one of its pictures (a picture row in the list), or go there when it is open.</summary>
    void OpenPage(MediaItem volume, string file)
    {
        int at = _readItem == volume && ReaderReady ? _pages.FindIndex(p => string.Equals(p, file, StringComparison.OrdinalIgnoreCase)) : -1;
        if (at >= 0)
        {
            if (_homeVisible) ShowHome(false);
            CloseRateCard();
            CloseGrid();
            ShowPage(at);
            return;
        }
        _openAtFile = file;
        Play(volume);
    }

    /// <summary>The folder being read has other pictures now: take the new list over and stay on the same picture
    /// (the next one when it was deleted). <paramref name="touched"/>: files that are new or were written again.</summary>
    void RefreshPages(List<string> fresh, List<string> touched)
    {
        if (_readItem == null || _book != null || fresh.Count == 0) return;
        if (!_viewReady) // still opening: it goes on with the list it has, then takes this one over
        {
            var item = _readItem;
            var later = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
            later.Tick += (_, _) => { later.Stop(); if (_readItem == item && _watch != null) RefreshPages(fresh, touched); };
            if (_pages.Count > 0) later.Start(); else { _openAtFile = null; ShowVolume(item); }
            return;
        }
        var redo = touched.ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool grownAtEnd = fresh.Count >= _pages.Count && _pages.SequenceEqual(fresh.Take(_pages.Count), StringComparer.OrdinalIgnoreCase);
        bool rewritten = Enumerable.Range(0, _pages.Count).Any(i => redo.Contains(_pages[i]));
        if (grownAtEnd && fresh.Count == _pages.Count && !rewritten) return;

        if (grownAtEnd && !rewritten)
        {
            // The usual case: later names at the end. Every page keeps its number, so nothing on screen changes.
            _pages.AddRange(fresh.Skip(_pages.Count));
            Array.Resize(ref _sizes, _pages.Count);
            if (Strip)
            {
                double y = _reader!.VerticalOffset;
                BuildStrip();
                _reader.JumpToY(y);
                StripLoad();
            }
            else Prefetch(SpreadOf(_page));
            AfterPagesChanged();
            return;
        }

        var at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < fresh.Count; i++) at[fresh[i]] = i;
        int page = -1; // the picture shown, else the first one after it that is still there
        for (int i = _page; i < _pages.Count && page < 0; i++) page = at.GetValueOrDefault(_pages[i], -1);
        if (page < 0) page = fresh.Count - 1;
        bool wasShown = _shownSpread == (_page, 1);
        bool sameShown = _page < _pages.Count && at.ContainsKey(_pages[_page]) && !redo.Contains(_pages[_page]);

        var sizes = new (int W, int H)[fresh.Count];
        var cache = new Dictionary<int, Task<BitmapSource?>>();
        for (int i = 0; i < _pages.Count; i++)
        {
            if (!at.TryGetValue(_pages[i], out int now) || redo.Contains(_pages[i])) continue;
            if (i < _sizes.Length) sizes[now] = _sizes[i];
            if (_pageCache.TryGetValue(i, out var task)) cache[now] = task;
        }
        _readGeneration++; // measuring and animation jobs of the old numbering stop
        _pages = fresh;
        _sizes = sizes;
        _pageCache.Clear();
        foreach (var (i, task) in cache) _pageCache[i] = task;
        _stalePages.Clear();
        _stripLoaded.Clear();
        _shownSpread = (-1, 0);
        bool grid = _grid != null;
        CloseGrid();
        if (Strip) { BuildStrip(); ShowPage(page); }
        else if (sameShown && wasShown && Layout == ReaderLayout.Single)
        {
            // Same picture under another number: leave it as it is (zoom, scroll and a moving picture go on).
            _page = page;
            _shownSpread = (page, 1);
            Prefetch((page, 1));
        }
        else ShowPage(page, from: sameShown ? 0 : -1);
        if (grid) TogglePageGrid();
        AfterPagesChanged();
    }

    void AfterPagesChanged()
    {
        _ = MeasureRest(_readGeneration);
        AfterSizes();
        UpdateTime();
        _reader!.ShowText(PageLabel());
        DrawMoments();
        if (_readItem is { } item && _page < _pages.Count) Playlist.MarkPage(item, _pages[_page]);
    }
}
