using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace TierViewer;

/// <summary>Opening a library, and the background fingerprint and play-time scans.</summary>
public partial class MainWindow
{
    // ---------------- opening ----------------

    void AskFolder()
    {
        var dialog = new OpenFolderDialog { Title = L.T("main.opening.Choose a video folder", "Choose a video folder"), AddToRecent = Modes.KeepRecent };
        if (dialog.ShowDialog(this) == true) OpenPaths([dialog.FolderName]);
    }

    void OpenFiles()
    {
        var dialog = new OpenFileDialog { Title = L.T("main.opening.Choose videos", "Choose videos"), Multiselect = true, AddToRecent = Modes.KeepRecent,
            Filter = "Videos|*.mp4;*.mkv;*.webm;*.avi;*.mov;*.wmv;*.flv;*.m4v;*.mpg;*.mpeg;*.ts;*.m2ts|All files|*.*" };
        if (dialog.ShowDialog(this) == true) OpenPaths(dialog.FileNames);
    }

    /// <summary>Open items shared by the empty-area menus of the video and the list.</summary>
    void AddOpenItems(ItemCollection items)
    {
        items.Add(Item(L.T("main.opening.Open files…", "Open files…"), OpenFiles));
        items.Add(Item(L.T("main.opening.Open folder…", "Open folder…"), AskFolder));
        items.Add(Item(L.T("main.opening.Open address…", "Open address…"), AskAddress, key: "openurl"));
        var recent = new MenuItem { Header = L.T("main.opening.Open recent", "Open recent") };
        foreach (var path in Modes.KeepRecent ? Settings.Current.Recent : [])
        {
            var p = path;
            recent.Items.Add(Item(p, () => OpenPaths([p]), enabled: Directory.Exists(p) || File.Exists(p)));
        }
        recent.IsEnabled = recent.Items.Count > 0;
        items.Add(recent);
    }

    /// <summary>Right-click on the video area when nothing is playing.</summary>
    void ShowEmptyVideoMenu()
    {
        var cm = new ContextMenu { PlacementTarget = VideoHost, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        AddOpenItems(cm.Items);
        cm.Items.Add(new Separator());
        cm.Items.Add(Item(L.T("main.opening.Streaming Center…", "Streaming Center…"), () => RunCommand("streaming"), key: "streaming"));
        cm.Items.Add(Item(L.T("main.opening.Start a tournament…", "Start a tournament…"), () => RunCommand("tournament"), enabled: _library != null, key: "tournament"));
        cm.Items.Add(new Separator());
        cm.Items.Add(Item(_fullscreen ? L.T("main.opening.Exit fullscreen", "Exit fullscreen") : L.T("main.opening.Fullscreen", "Fullscreen"), () => RunCommand("fullscreen"), key: "fullscreen"));
        cm.Items.Add(Item(L.T("main.opening.Preferences…", "Preferences…"), () => RunCommand("prefs"), key: "prefs"));
        cm.IsOpen = true;
    }

    void AddRecentItems(ItemCollection recentItems)
    {
        recentItems.Clear();
        foreach (var path in Modes.KeepRecent ? Settings.Current.Recent : [])
        {
            var exists = Directory.Exists(path) || File.Exists(path);
            var mi = new MenuItem { Header = path.Replace("_", "__"), IsEnabled = exists, ToolTip = exists ? null : L.T("main.opening.Not found", "Not found") };
            mi.Click += (_, _) => OpenPaths([path]);
            recentItems.Add(mi);
        }
        if (recentItems.Count > 0)
        {
            recentItems.Add(new Separator());
            var clear = new MenuItem { Header = L.T("main.opening.Clear the list", "Clear the list") };
            clear.Click += (_, _) => { Settings.Current.Recent.Clear(); Settings.Current.Save(); };
            recentItems.Add(clear);
        }
    }

    void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) OpenPaths(paths);
        else if (AddressIn(e.Data.GetData(DataFormats.UnicodeText) as string) is { } url) OpenAddress(url); // a link dragged from a browser
    }

    /// <summary>Open any mix of folders (scanned recursively) and media files, and start playing.</summary>
    /// <param name="choice">From the Explorer menu: New (Play) opens a new list and plays it, Add adds to the open list.</param>
    /// <param name="quiet">A quick look (one picture from Explorer): no tag offers popping up over it.</param>
    async void OpenPaths(IReadOnlyList<string> paths, bool ask = true, OpenChoice? choice = null) =>
        await OpenPathsAsync(paths, ask, choice); // async void: an error reaches the crash handler instead of vanishing

    async Task OpenPathsAsync(IReadOnlyList<string> paths, bool ask = true, OpenChoice? choice = null, bool quiet = false)
    {
        if (!_loaded) return;
        // A list is already open: add to it or open as a new list (Preferences can remember the answer).
        if (ask && _library is { IsStreaming: false } open && open.Items.Count > 0)
        {
            choice ??= Settings.Current.OpenWhileLoaded switch
            {
                "add" => OpenChoice.Add,
                "new" => OpenChoice.New,
                _ => OpenChoiceDialog.Ask(this, paths),
            };
            if (choice == OpenChoice.Cancel) return;
            if (choice == OpenChoice.Add) { await AddPaths(open, paths); return; }
        }
        var (root, db) = Library.Prepare(paths);
        // The slow part (listing every file under the folders) runs in the background.
        var items = await ScanAsync(paths, (seen, cancel) => Library.Scan(paths, seen, cancel));
        var library = items == null ? null : Library.Open(paths, root, db, items);
        if (library == null && _scan == null && _library is { IsStreaming: false } cur)
            FolderUnits.Load(cur.Root, cur.Db.Settings); // Prepare loaded the other folder's units: back to the open list's
        if (items == null) return; // cancelled or failed (logged)
        if (library == null)
        {
            StatusText.Text = L.F("main.opening.No videos found in {}", "No videos or comics found in {0}", (paths.Count == 1 ? paths[0] : $"{paths.Count} items"));
            return;
        }

        if (!Modes.Private) Settings.Current.LastOpened = paths.ToList(); // a private session never becomes "the last folder"
        Settings.Current.AddRecent(paths);
        // A file opened directly plays at once; a folder shows Insight first unless Preferences say otherwise.
        var play = choice == OpenChoice.New || Settings.Current.PlayOnOpen || !paths.Any(Directory.Exists) || _openAtFile != null;
        if (!play) Stop(); // the old video must not keep playing behind the new list
        _quietReopen = quiet;
        try { UseLibrary(library, library.Root, play); } finally { _quietReopen = false; }
    }

    /// <summary>Add folders and files to the open list; what is playing keeps playing.</summary>
    async Task AddPaths(Library library, IReadOnlyList<string> paths)
    {
        var files = await ScanAsync(paths, (seen, cancel) => Library.MediaFiles(paths, seen, cancel));
        if (files == null || _library != library) return; // cancelled, failed, or another list was opened meanwhile
        var added = library.AddFiles(paths, files);
        library.Opened.AddRange(paths);
        WatchFolders(library);
        if (added.Count == 0) { if (OpenedPicture(library) is { } known) { Playlist.OpenPages(known); Play(known); } else Osd(L.T("main.opening.Nothing new to add: those videos are already in", "Nothing new to add: those videos are already in the list")); return; }
        if (!Modes.Private) Settings.Current.LastOpened = Settings.Current.LastOpened.Concat(paths).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Settings.Current.AddRecent(paths);
        Osd(L.F("main.opening.Added {} video{} to the list", "Added {0} video{1} to the list", added.Count, (added.Count == 1 ? "" : "s")));
        LoadDurations(library);
        LoadFingerprints(library);
        if (OpenedPicture(library) is { } volume) { Playlist.OpenPages(volume); Play(volume); }
    }

    /// <summary>Make this the open library and start playing its first item (if asked and it has one).</summary>
    void UseLibrary(Library library, string status, bool play = true)
    {
        if (_library != null)
        {
            _library.Playing = null;
            _library.ProcessPending();
            _library.SaveMetaIfChanged();
            _library.Flush();
            _library.Message -= Osd;
            _library.Changed -= OnLibraryChanged;
            _library.Did -= TourSaw;
        }
        if (library.IsStreaming) _streaming = library;
        else _local = library;
        _library = library;
        HideStart();
        _library.Message += Osd;
        _library.Changed += OnLibraryChanged;
        _library.Did += TourSaw;
        PlaylistView.HoldDir = HoldDir;
        _current = null;
        UpdateInfo();
        _seen.Clear();
        _history.Clear();

        Playlist.Library = _library;
        Playlist.ShowStreaming(_library.IsStreaming);
        StatusText.Text = status;
        UpdateBadges();
        Activate();

        var order = Playlist.PlayOrder();
        if (_watched != library) WatchFolders(library);
        // A picture opened from Explorer: its folder shows the pictures in it.
        if (play && OpenedPicture(_library) is { } picked) { Playlist.OpenPages(picked); Play(picked); }
        else if (play && order.Count > 0) Play(order.FirstOrDefault(Playlist.InScope) ?? order[0]);
        else if (order.Count == 0) Osd(L.T("main.opening.No videos yet: paste a YouTube or Dailymotion ad", "No videos yet: paste a YouTube or Dailymotion address (Ctrl+V or Ctrl+L)"));
        AfterOpenInsight();
        LoadDurations(_library);
        LoadFingerprints(_library);
        OfferFolderTags(_library);
        TourSaw("open");
    }

    void OnLibraryChanged()
    {
        InsightChanged();
        Playlist.Rebuild();
        if (_current != null && !_quietChange) Playlist.ShowCurrent(_current);
        UpdateInfo();
    }

    /// <summary>Content fingerprints: cached by path, size and time, else read in the background.</summary>
    void LoadFingerprints(Library library)
    {
        _fingerprintScan?.Cancel();
        var cts = _fingerprintScan = new CancellationTokenSource();
        var central = CentralDb.Current;
        var known = new List<(MediaItem Item, string Fp)>();
        var missing = new List<(MediaItem Item, string Path, long Size, DateTime Modified)>();
        foreach (var item in library.Items)
        {
            if (item.Fingerprint != null || item.IsOnline) continue;
            if (item.IsFolder) // folder volumes: kept in .tags.json "volumes", else read like a file (Size 0 marks them)
            {
                if (library.Db.Volumes.GetValueOrDefault(item.Key) is { Fp.Length: > 0 } vol) known.Add((item, vol.Fp));
                else missing.Add((item, item.FullPath, 0, default));
                continue;
            }
            var info = new FileInfo(item.FullPath);
            if (!info.Exists) continue;
            if (central.CachedFingerprint(item.FullPath, info.Length, info.LastWriteTimeUtc) is { } fp) known.Add((item, fp));
            else missing.Add((item, item.FullPath, info.Length, info.LastWriteTimeUtc));
        }
        if (missing.Count == 0) { library.ApplyFingerprints(known); return; }

        // Applied all together at the end, so identical copies are compared with each other.
        Task.Run(() =>
        {
            var computed = new List<(MediaItem Item, string Path, long Size, DateTime Modified, string Fp)>();
            foreach (var (item, path, size, modified) in missing)
            {
                if (cts.IsCancellationRequested) return;
                if ((item.IsFolder ? Volumes.FolderFingerprint(path) : Fingerprint.Compute(path)) is { } fp) computed.Add((item, path, size, modified, fp));
            }
            Dispatcher.BeginInvoke(() =>
            {
                if (cts.IsCancellationRequested) return;
                foreach (var c in computed)
                    if (c.Item.IsFolder) library.NoteVolumeFingerprint(c.Item, c.Fp);
                    else central.RememberFingerprint(c.Path, c.Size, c.Modified, c.Fp);
                library.ApplyFingerprints(known.Concat(computed.Select(c => (c.Item, c.Fp))));
            });
        });
    }

    /// <summary>Play times (cached in .tags.json) and picture sizes (cached in the central database): what is
    /// missing is read from Windows in one background pass. Also notes first-seen dates of new files.</summary>
    void LoadDurations(Library library)
    {
        _durationScan?.Cancel();
        var cts = _durationScan = new CancellationTokenSource();
        library.NoteAdded();
        var missing = new List<(MediaItem Item, bool Time, bool Picture)>();
        foreach (var item in library.Items)
        {
            if (item.IsVolume) continue; // pages, not a play time (counted when the library opens)
            bool time = false;
            if (library.CachedSeconds(item) is { } secs) item.Duration = TimeSpan.FromSeconds(secs);
            else time = true;
            // Online videos get their time from the site or from mpv, and have no file to read.
            if (!item.IsOnline && (time || CentralDb.Current.PictureOf(item) == null))
                missing.Add((item, time, CentralDb.Current.PictureOf(item) == null));
        }
        CentralDb.Current.SaveIfChanged();
        if (missing.Count == 0) return;

        Task.Run(() =>
        {
            var found = new List<(MediaItem Item, bool Time, bool Picture, (bool Ok, TimeSpan? Duration, int W, int H, double Fps) R)>();
            foreach (var m in missing)
            {
                if (cts.IsCancellationRequested) return;
                found.Add((m.Item, m.Time, m.Picture, ShellDuration.Read(m.Item.FullPath, m.Picture)));
            }
            Dispatcher.BeginInvoke(() =>
            {
                if (cts.IsCancellationRequested) return;
                bool pictures = false;
                foreach (var (item, time, picture, r) in found)
                {
                    if (time && r.Duration is { } d)
                    {
                        item.Duration = d;
                        library.CacheSeconds(item, d.TotalSeconds);
                    }
                    if (picture && r.Ok)
                    {
                        CentralDb.Current.SetPicture(item, new CentralDb.Picture(r.W, r.H, Math.Round(r.Fps, 3)));
                        pictures = true;
                    }
                }
                library.SaveMetaIfChanged();
                CentralDb.Current.SaveIfChanged();
                if (pictures) Playlist.Rebuild();
            });
        });
    }

}
