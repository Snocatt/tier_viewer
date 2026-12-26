using System.IO;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>
/// An opened library: its root folder, database and items, plus everything that changes them
/// (rating, tags, moving files into tier folders, undo).
/// </summary>
public sealed partial class Library
{
    public string Root { get; }
    public TagDb Db { get; }
    public List<MediaItem> Items { get; }

    /// <summary>The item mpv has open. Its file is never moved until playback leaves it.</summary>
    public MediaItem? Playing { get; set; }

    /// <summary>Something that affects grouping changed (rating, tags, file location).</summary>
    public event Action? Changed;
    /// <summary>A short message for the on-screen display.</summary>
    public event Action<string>? Message;
    /// <summary>The user rated ("rate") or tagged ("tag") an item: the first-run guide listens.</summary>
    public event Action<string>? Did;

    readonly List<Move> _pending = new();
    readonly List<object> _undo = new();
    readonly DispatcherTimer _retry = new() { Interval = TimeSpan.FromMilliseconds(500) };
    bool _metaDirty;
    // Saves are gathered: a burst of ratings writes .tags.json and library.json once.
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    bool _saveDirty;

    Library(string root, List<MediaItem> items, TagDb? db = null)
    {
        Root = root;
        Db = db ?? TagDb.Load(root);
        Items = items;
        foreach (var (key, rec) in Db.Online)
            if (VideoRef.FromKey(key, rec.Url) is { } v) Items.Add(new MediaItem(Items.Count + 1, v, rec, Db.Meta.TryGetValue(key, out var s) ? s : null) { Fingerprint = key });
        foreach (var item in Items) if (!item.IsOnline && !item.IsVolume) item.Video = VideoRef.FromFile(item.FullPath, deep: false);
        NoteVolumes(Items);
        SyncTagRegistry();
        _retry.Tick += (_, _) => { _retry.Stop(); ProcessPending(); };
        _saveTimer.Tick += (_, _) => Flush();
        BuildSeries();
        foreach (var item in Items) Refresh(item);
        if (Items.Any(i => i.Video != null) && LinkVideos(Items) > 0) Save();
        // Online videos read from a playlist before lists were kept: rebuild their lists.
        var listed = Db.Lists.Values.SelectMany(l => l.Keys).ToHashSet();
        foreach (var g in Db.Online.Where(kv => kv.Value.Source != "" && !listed.Contains(kv.Key)).GroupBy(kv => (kv.Value.Account, kv.Value.Source)))
        {
            var l = new StreamList { Url = g.Key.Source, Account = g.Key.Account, Title = g.First().Value.Playlist, Synced = g.First().Value.Added };
            l.Keys.AddRange(g.Select(kv => kv.Key));
            Db.Lists[l.Id] = l;
        }
    }

    /// <summary>The library kept in the app's data folder for online videos added with no library open.</summary>
    public static Library OpenOnline()
    {
        Directory.CreateDirectory(StreamingRoot);
        return new Library(StreamingRoot, new List<MediaItem>());
    }

    public static readonly string StreamingRoot = Path.Combine(AppInfo.DataDir, "Online");
    /// <summary>The Streaming library (online videos), not a folder of files.</summary>
    public bool IsStreaming => Same(Root, StreamingRoot);

    // ---------------- online videos ----------------

    /// <summary>
    /// Add online videos (already-added ones are kept, with their title / length filled in if missing).
    /// Returns the items in the given order.
    /// </summary>
    public List<MediaItem> AddOnline(IEnumerable<VideoInfo> videos, string playlist = "", string source = "", bool explicitly = false, string account = "", bool listed = true)
    {
        var result = new List<MediaItem>();
        var added = new List<MediaItem>();
        foreach (var v in videos)
        {
            var key = v.Ref.Key;
            // Taken out before: only an address opened on purpose brings it back.
            if (Db.Removed.Contains(key))
            {
                if (!explicitly) continue;
                Db.Removed.Remove(key);
                Db.StoreRemoved();
            }
            var item = Items.FirstOrDefault(i => i.IsOnline && i.Key == key);
            if (item == null)
            {
                var rec = new OnlineRecord { Title = v.Title, Channel = v.Channel, Thumb = v.Thumbnail, Playlist = playlist, Source = source, Account = account, Url = v.Ref.IsWeb ? v.Ref.Url : "", Listed = listed };
                TakeNumbers(rec, v);
                Db.Online[key] = rec;
                if (v.Duration > 0) Db.Meta[key] = v.Duration;
                item = new MediaItem(Items.Count + 1, v.Ref, rec, v.Duration > 0 ? v.Duration : null) { Fingerprint = key };
                Items.Add(item);
                Refresh(item);
                added.Add(item);
            }
            else
            {
                UpdateOnline(item, v, save: false);
                if (listed && item.Online is { Listed: false } r) { r.Listed = true; added.Add(item); }
            }
            if (!result.Contains(item)) result.Add(item);
        }
        LinkVideos(added);
        Save();
        if (added.Count > 0) RaiseChanged();
        return result;
    }

    /// <summary>
    /// A list was read from the site: its videos are added (removed ones stay out) and the list keeps them
    /// in the site's order. Returns the number of videos new to the library.
    /// </summary>
    public int SyncList(StreamList list, IReadOnlyList<VideoInfo> videos, bool listed = false, bool restore = false)
    {
        int before = Items.Count;
        // Re-sync: videos taken out of the Center before come back.
        if (restore && videos.Count(v => Db.Removed.Remove(v.Ref.Key)) > 0) Db.StoreRemoved(); // Count, not Any: every one
        var items = AddOnline(videos, list.Title, list.Url, account: list.Account, listed: listed);
        list.Keys = items.Select(i => i.Key).ToList();
        list.Synced = DateTime.Now;
        Db.Lists[list.Id] = list;
        Save();
        RaiseChanged();
        return Items.Count - before;
    }

    /// <summary>Online items that are in no list (added by their own address).</summary>
    public IEnumerable<MediaItem> LooseOnline()
    {
        var listed = Db.Lists.Values.SelectMany(l => l.Keys).ToHashSet(StringComparer.Ordinal);
        return Items.Where(i => i.IsOnline && !listed.Contains(i.Key));
    }

    /// <summary>Fill in what the site says (title, channel, cover, length) where it is missing.</summary>
    public void UpdateOnline(MediaItem item, VideoInfo v, bool save = true)
    {
        if (item.Online is not { } rec) return;
        bool changed = false;
        if (v.Title != "" && v.Title != rec.Title) { item.SetTitle(v.Title); changed = true; }
        if (rec.Channel == "" && v.Channel != "") { rec.Channel = v.Channel; changed = true; }
        if (rec.Thumb == "" && v.Thumbnail != "") { rec.Thumb = v.Thumbnail; changed = true; }
        if (v.License != "" && rec.License != v.License) { rec.License = v.License; changed = true; }
        if (v.Duration > 0 && item.Duration == null) { item.Duration = TimeSpan.FromSeconds(v.Duration); Db.Meta[item.Key] = v.Duration; changed = true; }
        if (TakeNumbers(rec, v)) changed = true;
        if (!save) return;
        if (changed) Save();
    }

    /// <summary>Views, likes, upload day and hashtags for the arena filters; a full read also stamps <see cref="OnlineRecord.Checked"/>.</summary>
    static bool TakeNumbers(OnlineRecord rec, VideoInfo v)
    {
        bool changed = false;
        if (v.Views is { } views && rec.Views != views) { rec.Views = views; changed = true; }
        if (v.Likes is { } likes && rec.Likes != likes) { rec.Likes = likes; changed = true; }
        if (v.Uploaded != "" && rec.Uploaded != v.Uploaded) { rec.Uploaded = v.Uploaded; changed = true; }
        var tags = v.Hashtags();
        if (tags.Count > 0 && !tags.SequenceEqual(rec.Hashtags)) { rec.Hashtags = tags; changed = true; }
        if (v.Full) { rec.Checked = DateTime.Now; changed = true; }
        return changed;
    }

    /// <summary>
    /// An online item and a saved copy of the same video share their tier and tags: an item without any
    /// takes them from a copy in this library, else from the central database (another library).
    /// </summary>
    int LinkVideos(IEnumerable<MediaItem> items)
    {
        int n = 0;
        var central = CentralDb.Current;
        foreach (var item in items)
        {
            if (item.Video is not { } v || Db.Get(item.Key) is { IsEmpty: false }) continue;
            var sib = Items.FirstOrDefault(i => i != item && i.Video == v && Db.Get(i.Key) is { IsEmpty: false });
            var entry = sib != null ? Db.Get(sib.Key)!.Clone()
                : central.Get(v.Key) is { } rec && (rec.Tier != null || rec.Tags.Count > 0) ? CentralDb.ToEntry(rec) : null;
            if (entry == null) continue;
            Db.Set(item.Key, entry);
            Refresh(item);
            n++;
        }
        return n;
    }

    /// <summary>Changed entries of video items go to their copies here and to the central database.</summary>
    void SyncVideos()
    {
        if (Db.Touched.Count == 0) return;
        var central = CentralDb.Current;
        foreach (var key in Db.Touched.ToList())
        {
            if (Items.FirstOrDefault(i => i.Key == key && i.Video != null) is not { } item) continue;
            var entry = Db.Get(key);
            foreach (var sib in Items.Where(i => i != item && i.Video == item.Video))
            {
                Db.Set(sib.Key, entry?.Clone());
                Refresh(sib);
            }
            if (!item.IsOnline) central.Put(item.Video!.Key, entry, key, item.FullPath);
        }
        Db.Touched.Clear();
    }

    // ---------------- opening ----------------

    public static Library? Open(IReadOnlyList<string> paths)
    {
        var (root, db) = Prepare(paths);
        var items = Scan(paths, null, default);
        return items.Count == 0 ? null : new Library(root, items, db) { Opened = paths.ToList() };
    }

    /// <summary>Opening in steps, so the slow part can run off the UI thread: <see cref="Prepare"/> (UI thread),
    /// <see cref="Scan"/> (any thread), then <see cref="Open(IReadOnlyList{string}, string, TagDb, List{MediaItem})"/> (UI thread).</summary>
    public static (string Root, TagDb Db) Prepare(IReadOnlyList<string> paths)
    {
        var first = Path.GetFullPath(paths[0]);
        var start = Directory.Exists(first) ? first : Path.GetDirectoryName(first)!;
        var root = FindRoot(start);
        var db = TagDb.Load(root);
        FolderUnits.Load(root, db.Settings); // pictures one by one / merged folders change what the listing finds
        return (root, db);
    }

    /// <summary>The items in these folders and files, with their file info read. <paramref name="seen"/> is called for
    /// every file looked at (progress); <paramref name="cancel"/> stops it with OperationCanceledException.</summary>
    public static List<MediaItem> Scan(IReadOnlyList<string> paths, Action? seen, CancellationToken cancel)
    {
        var items = MediaFiles(paths, seen, cancel).Select((f, i) =>
        {
            cancel.ThrowIfCancellationRequested();
            var item = MediaItem.For(i + 1, Path.GetFullPath(f));
            if (!item.IsVolume) item.Video = VideoRef.FromFile(item.FullPath, deep: false);
            return item;
        }).ToList();
        return items;
    }

    public static Library? Open(IReadOnlyList<string> paths, string root, TagDb db, List<MediaItem> items) =>
        items.Count == 0 ? null : new Library(root, items, db) { Opened = paths.ToList() };

    /// <summary>The folders and files this library was opened with (to open it again after a unit change).</summary>
    public List<string> Opened { get; private set; } = new();

    /// <summary>Changes how a folder is rated (FolderUnits) and saves it. The caller opens the library again.</summary>
    public void SetUnit(string dir, string? unit)
    {
        FolderUnits.Set(Db, Root, dir, unit);
        Save();
        Flush();
    }

    /// <summary>The media files and comic volumes (archives, folders of images) in these folders (recursive,
    /// natural order) and files.</summary>
    public static List<string> MediaFiles(IReadOnlyList<string> paths, Action? seen = null, CancellationToken cancel = default)
    {
        var files = new List<string>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
                files.AddRange(Directory.EnumerateFiles(path, "*", Recursive)
                    .Where(f =>
                    {
                        cancel.ThrowIfCancellationRequested();
                        seen?.Invoke();
                        return (IsMedia(f) || Volumes.IsArchive(f)) && !IsInHiddenFolder(f, path);
                    })
                    .Concat(Volumes.FindFolders(path, cancel, seen))
                    .OrderBy(f => MediaItem.NaturalKey(f), StringComparer.Ordinal));
            else if (File.Exists(path) && (IsMedia(path) || Volumes.IsArchive(path) || Volumes.IsImage(path))) // a lone picture: an item of its own
                files.Add(path);
        }
        return files;
    }

    /// <summary>
    /// Volumes: pages and place go to .tags.json ("volumes"). A folder volume rated under the mpv script's key
    /// ("dir:name") or under the key it had before pages were added (same place) takes that rating over.
    /// </summary>
    void NoteVolumes(IEnumerable<MediaItem> items)
    {
        var keys = Items.Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var item in items.Where(i => i.IsVolume).ToList())
        {
            if (!item.IsFolder && item.Pages == null)
                item.Pages = Db.Volumes.GetValueOrDefault(item.Key)?.Pages ?? Volumes.ArchivePages(item.FullPath);
            var rel = Path.GetRelativePath(Root, item.FullPath).Replace('\\', '/');
            if (item.IsFolder && Db.Get(item.Key) is not { IsEmpty: false })
            {
                var legacy = Volumes.LegacyKey(item.FullPath);
                string? from = Db.Get(legacy) is { IsEmpty: false } ? legacy
                    : Db.Volumes.FirstOrDefault(kv => kv.Key != item.Key && !keys.Contains(kv.Key) && kv.Value.Path == rel
                        && Db.Get(kv.Key) is { IsEmpty: false }).Key;
                if (from != null)
                {
                    Db.Set(item.Key, Db.Get(from)!.Clone());
                    Db.Files.Remove(from);
                    Db.Volumes.Remove(from);
                    _metaDirty = true;
                }
            }
            var rec = Db.Volumes.GetValueOrDefault(item.Key);
            if (rec == null) Db.Volumes[item.Key] = rec = new VolumeRecord();
            if (rec.Pages != item.Pages || rec.Path != rel) { rec.Pages = item.Pages; rec.Path = rel; _metaDirty = true; }
            item.CoverPage = rec.Cover;
            item.CoverCrop = rec.CoverCrop;
        }
    }

    /// <summary>An archive opened with its password: its page count, which its locked file list hid, is kept.</summary>
    public void NoteVolumePages(MediaItem item, int pages)
    {
        item.Pages = pages;
        if (Db.Volumes.GetValueOrDefault(item.Key) is { } rec && rec.Pages != pages) { rec.Pages = pages; _metaDirty = true; }
    }

    /// <summary>A folder volume's fingerprint was read: kept with its pages so it isn't read again.</summary>
    public void NoteVolumeFingerprint(MediaItem item, string fp)
    {
        if (Db.Volumes.GetValueOrDefault(item.Key) is { } rec && rec.Fp != fp) { rec.Fp = fp; _metaDirty = true; }
    }

    /// <summary>Add the media in these folders and files to this open list; files already in it are skipped.
    /// Their ratings and tags are kept in this library's .tags.json. Returns the items added.</summary>
    /// <param name="files">The listing of <paramref name="paths"/>, when it was already made (off the UI thread).</param>
    public List<MediaItem> AddFiles(IReadOnlyList<string> paths, List<string>? files = null)
    {
        var have = Items.Where(i => !i.IsOnline).Select(i => i.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = new List<MediaItem>();
        foreach (var f in (files ?? MediaFiles(paths)).Select(Path.GetFullPath))
        {
            if (!have.Add(f)) continue;
            TakenOut.Remove(f);
            var item = MediaItem.For(Items.Count + 1, f);
            if (!item.IsVolume) item.Video = VideoRef.FromFile(f, deep: false);
            Items.Add(item);
            NoteVolumes([item]);
            Refresh(item);
            added.Add(item);
        }
        if (added.Count == 0) return added;
        if (added.Any(i => i.IsVolume)) { BuildSeries(); foreach (var i in Items.Where(i => i.IsVolume)) Refresh(i); }
        if (LinkVideos(added) > 0) Save();
        RaiseChanged();
        return added;
    }

    public static bool IsMedia(string path) => Config.MediaExtensions.Contains(Path.GetExtension(path));

    /// <summary>All sub-folders; ones Windows won't let us read (and system folders such as the Recycle Bin) are skipped
    /// instead of stopping the whole listing.</summary>
    static readonly EnumerationOptions Recursive = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System,
    };

    // Folders starting with "." are skipped, like the original script.
    static bool IsInHiddenFolder(string file, string root) =>
        Path.GetRelativePath(root, Path.GetDirectoryName(file)!)
            .Split(Path.DirectorySeparatorChar).Any(p => p.StartsWith('.') && p != ".");

    /// <summary>The nearest folder (up to 8 levels) holding a .tags.json; else the opened folder,
    /// or its parent when the opened folder is itself a tier folder.</summary>
    static string FindRoot(string start)
    {
        var d = start;
        for (int i = 0; i < 8 && d != null; i++, d = Path.GetDirectoryName(d))
            if (TagDb.Exists(d)) return Trim(d);
        var parent = Path.GetDirectoryName(start);
        if (parent != null && Config.StarsOf(Path.GetFileName(start)) != null) return Trim(parent);
        return Trim(start);
    }

    static string Trim(string p) => p.Length > 3 ? p.TrimEnd('\\', '/') : p;
    static bool Web(string p) => p.Contains("://");
    public static bool Same(string a, string b) => !Web(a) && !Web(b) &&
        string.Equals(Trim(Path.GetFullPath(a)), Trim(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
    public static bool IsUnder(string path, string root) => !Web(path) &&
        Path.GetFullPath(path).StartsWith(Trim(Path.GetFullPath(root)) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    // ---------------- tiers ----------------

    /// <summary>Tier implied by the folder a file sits in: &lt;root&gt;/[topic folders/]&lt;tier folder&gt;/file.</summary>
    public int? FolderStars(MediaItem item)
    {
        if (item.IsOnline) return null;
        var dir = Path.GetDirectoryName(item.FullPath);
        return dir != null && IsUnder(item.FullPath, Root) && !Same(dir, Root) ? Config.StarsOf(Path.GetFileName(dir)) : null;
    }

    /// <summary>The saved tier; a file with none saved still takes the tier of an old tier folder it sits in
    /// (1_S, 2_A…), so ratings from before tiers lived only in the database stay. An explicitly cleared
    /// rating is saved as "" and shows unrated even there.</summary>
    int? EffectiveStars(MediaItem item) =>
        Db.Get(item.Key)?.Tier is { } saved ? Config.StarsOf(saved) : FolderStars(item);

    /// <summary>What a tier change shown by <see cref="Refresh"/> is recorded as (see <see cref="CentralDb.TierChange.Src"/>).</summary>
    public string TierSource { get; private set; } = "manual";

    /// <summary>Record tier changes made inside the using block under another source: using (lib.Source("arena")) …</summary>
    public IDisposable Source(string src)
    {
        var before = TierSource;
        TierSource = src;
        return new Restore(() => TierSource = before);
    }

    sealed class Restore(Action undo) : IDisposable { public void Dispose() => undo(); }

    public void Refresh(MediaItem item)
    {
        var old = item.Stars;
        bool first = !item.StarsKnown;
        item.Stars = EffectiveStars(item);
        item.StarsKnown = true;
        string? Folder(int? s) => s is { } v ? Config.ByStars(v)?.Folder : null;
        if (first) CentralDb.Current.CheckTier(item, Folder(item.Stars));
        else if (old != item.Stars) CentralDb.Current.RecordTier(item, Folder(old), Folder(item.Stars), TierSource);
        var own = Db.Get(item.Key)?.Tags ?? (IReadOnlyList<string>)Array.Empty<string>();
        var inherited = SeriesTags(item.Series).Where(t => !own.Any(o => string.Equals(o, t, StringComparison.OrdinalIgnoreCase))).ToArray();
        item.Inherited = inherited;
        item.Tags = own.Concat(inherited).ToArray();
    }

    /// <summary>Folder of the item relative to the root ("" for the root itself).</summary>
    public string RelativeFolder(MediaItem item)
    {
        if (item.Online is { } rec) return rec.Playlist != "" ? rec.Playlist : item.Video!.SiteName + L.T("library.(added by address)", " (added by address)");
        var dir = Path.GetDirectoryName(item.FullPath)!;
        if (!IsUnder(item.FullPath, Root)) return dir;
        var rel = Path.GetRelativePath(Root, dir);
        return rel == "." ? "" : rel;
    }

    // ---------------- rating and tags ----------------

    sealed record EntryUndo(MediaItem Item, string Key, Entry? Prev)
    {
        public Move? Move { get; set; }
        public Entry? After { get; set; }
        public DateTime When { get; } = DateTime.Now;
    }

    sealed record BatchUndo(List<Move> Moves, Dictionary<string, Entry?> Prevs, TagDb? DestDb, List<string> DestKeys)
    {
        public DateTime When { get; } = DateTime.Now;
        public string What { get; init; } = "Reorganize";
    }

    /// <summary>Online videos taken out of the library (their records and list places), put back by undo.</summary>
    sealed record OnlineUndo(List<(MediaItem Item, OnlineRecord Rec, List<(StreamList List, int At)> Places)> Parts, string What)
    {
        public DateTime When { get; } = DateTime.Now;
        /// <summary>A whole list that was taken away (put back with its videos).</summary>
        public StreamList? List { get; init; }
    }

    /// <summary>
    /// Take a list away. Its videos that no other list holds go too, but are not marked removed:
    /// adding the list again brings them back. Undoable.
    /// </summary>
    public void RemoveList(StreamList list)
    {
        Db.Lists.Remove(list.Id);
        var kept = Db.Lists.Values.SelectMany(l => l.Keys).ToHashSet(StringComparer.Ordinal);
        var parts = new List<(MediaItem, OnlineRecord, List<(StreamList, int)>)>();
        foreach (var key in list.Keys.Where(k => !kept.Contains(k)))
        {
            if (Items.FirstOrDefault(i => i.IsOnline && i.Key == key) is not { } item || !Db.Online.Remove(key, out var rec)) continue;
            Items.Remove(item);
            _pending.RemoveAll(m => m.Item == item);
            parts.Add((item, rec, new()));
        }
        _undo.Add(new OnlineUndo(parts, L.F("library.Removed the list {}", "Removed the list {0}", list.Title)) { List = list });
        Save();
        Say(L.F("library.Removed the list {} ({} videos; u undoes)", "Removed the list {0} ({1} videos; u undoes)", list.Title, parts.Count));
        RaiseChanged();
    }

    /// <summary>Several single-file changes made at once (multi-select), undone as one step.</summary>
    sealed record GroupUndo(List<EntryUndo> Parts, string What)
    {
        public DateTime When { get; } = DateTime.Now;
    }

    int _batch;
    bool _batchSave, _batchChanged;

    void RaiseChanged()
    {
        if (_batch > 0) _batchChanged = true;
        else Changed?.Invoke();
    }

    /// <summary>
    /// Run single-file changes on many files as one step: one save, one list refresh,
    /// one message, and one undo entry.
    /// </summary>
    public void Batch(string what, Action body)
    {
        int start = _undo.Count;
        _batch++;
        try { body(); }
        finally
        {
            _batch--;
            if (_batch == 0)
            {
                var gone = _undo.Skip(start).OfType<OnlineUndo>().ToList();
                if (gone.Count > 1)
                {
                    foreach (var g in gone) _undo.Remove(g);
                    _undo.Add(new OnlineUndo(gone.SelectMany(g => g.Parts).ToList(), what));
                }
                var parts = _undo.Skip(start).OfType<EntryUndo>().ToList();
                if (parts.Count > 1)
                {
                    _undo.RemoveRange(start, _undo.Count - start);
                    _undo.Add(new GroupUndo(parts, what));
                }
                if (_batchSave) { _batchSave = false; Save(); }
                if (parts.Count > 0) Say(L.F("library.{}: {} {} (u undoes)", "{0}: {1} {2} (u undoes)", what, parts.Count, (parts.Count == 1 ? "file" : "files")));
                if (_batchChanged) { _batchChanged = false; Changed?.Invoke(); }
            }
        }
    }

    /// <summary>One line of the change history.</summary>
    public sealed record Change(DateTime When, string Text);

    public bool CanRedo => _redo.Count > 0;

    readonly List<EntryUndo> _redo = new();
    bool _redoing;

    /// <summary>The undo stack, newest first.</summary>
    public List<Change> History() => _undo.AsEnumerable().Reverse().Select(r => r switch
    {
        EntryUndo e => new Change(e.When, $"{e.Item.Name}:  {Describe(e.Prev, e.After)}"),
        BatchUndo b => new Change(b.When, L.F("library.{}: {} files", "{0}: {1} files", b.What, Math.Max(b.Moves.Count, b.Prevs.Count))),
        GroupUndo g => new Change(g.When, L.F("library.{}: {} files", "{0}: {1} files", g.What, g.Parts.Count)),
        OnlineUndo o => new Change(o.When, L.F("library.{}: {} online videos", "{0}: {1} online videos", o.What, o.Parts.Count)),
        SeriesUndo s => new Change(s.When, s.What),
        _ => new Change(DateTime.MinValue, "?"),
    }).ToList();

    static string Describe(Entry? before, Entry? after)
    {
        static string Tier(Entry? e) =>
            e?.Tier is { } t ? Config.Tiers.FirstOrDefault(x => x.Folder == t)?.Label ?? t : L.T("list.unrated", "unrated");
        var parts = new List<string>();
        if (Tier(before) != Tier(after)) parts.Add($"{Tier(before)} → {Tier(after)}");
        var b = before?.Tags ?? new List<string>();
        var a = after?.Tags ?? new List<string>();
        foreach (var t in a.Except(b, StringComparer.OrdinalIgnoreCase)) parts.Add("+#" + t);
        foreach (var t in b.Except(a, StringComparer.OrdinalIgnoreCase)) parts.Add("−#" + t);
        return parts.Count > 0 ? string.Join("  ", parts) : L.T("library.no change", "no change");
    }

    sealed class Move
    {
        public required MediaItem Item;
        public required string From;
        public required string ToDir;
        public required TagDb Db;
        public string? To;
        public bool Done;
        public string? NewKey;
        public int Tries;
        /// <summary>Rename while moving (null keeps the name).</summary>
        public string? NewName;
        /// <summary>Subtitle files moved along with the video: [from, to] full paths.</summary>
        public List<string[]> Sidecars = new();
    }

    // ---------------- tier in file names ----------------

    static readonly System.Text.RegularExpressions.Regex TierPrefix = new(@"^\[[^\]\[]{1,16}\]\s*");

    /// <summary>"[S] name.mp4" for a rated file, "name.mp4" without a tier. Replaces a tier prefix already there.</summary>
    public static string NameWithTier(MediaItem item, bool withTier)
    {
        var name = Path.GetFileName(item.FullPath);
        var m = TierPrefix.Match(name);
        if (m.Success)
        {
            var inside = m.Value.Trim().Trim('[', ']');
            if (Config.Tiers.Any(t => string.Equals(t.Label, inside, StringComparison.OrdinalIgnoreCase)
                                   || string.Equals(Config.DefaultLabel(t.Stars), inside, StringComparison.OrdinalIgnoreCase)))
                name = name[m.Length..];
        }
        var tier = item.Stars is { } s ? Config.ByStars(s) : null;
        return withTier && tier != null ? $"[{tier.Label}] {name}" : name;
    }

    /// <summary>Rename files (same folder). Undo with u; files that are playing are renamed once playback leaves them.</summary>
    public void RunRename(List<(MediaItem Item, string NewName)> renames, bool withTier)
    {
        var moves = renames.Select(r => new Move
        {
            Item = r.Item, From = r.Item.FullPath, ToDir = Path.GetDirectoryName(r.Item.FullPath)!, Db = Db, NewName = r.NewName,
        }).ToList();
        int waiting = 0, failed = 0;
        foreach (var m in moves)
        {
            if (m.Item == Playing) { _pending.Add(m); waiting++; continue; }
            if (!DoMove(m, out _)) failed++;
        }
        PushUndo(new BatchUndo(moves, new Dictionary<string, Entry?>(), null, new List<string>())
        {
            What = withTier ? L.T("library.Tier in file names", "Tier in file names") : L.T("library.Tier removed from file names", "Tier removed from file names"),
        });
        foreach (var i in Items) Refresh(i);
        MirrorToCentral();
        Save();
        Say(L.F("library.Renamed {} files", "Renamed {0} files", moves.Count - waiting - failed) +
            (waiting > 0 ? L.F("library., {} once you leave what's playing", ", {0} once you leave what's playing", waiting) : "") +
            (failed > 0 ? L.F("library., {} failed (locked)", ", {0} failed (locked)", failed) : ""));
        RaiseChanged();
    }

    /// <summary>Move files into another folder (e.g. the hold folder) as one undo step. Playing files move once you leave them.</summary>
    public void MoveToFolder(List<MediaItem> items, string dir, string what)
    {
        Directory.CreateDirectory(dir);
        var moves = items.Where(i => !Same(Path.GetDirectoryName(i.FullPath)!, dir))
            .Select(i => new Move { Item = i, From = i.FullPath, ToDir = dir, Db = Db }).ToList();
        int waiting = 0, failed = 0;
        foreach (var m in moves)
        {
            if (m.Item == Playing) { _pending.Add(m); waiting++; continue; }
            if (!DoMove(m, out _)) failed++;
        }
        if (moves.Count > 0) PushUndo(new BatchUndo(moves, new Dictionary<string, Entry?>(), null, new List<string>()) { What = what });
        foreach (var i in Items) Refresh(i);
        MirrorToCentral();
        Save();
        Say(L.F("library.{}: {} files", "{0}: {1} files", what, moves.Count - waiting - failed) +
            (waiting > 0 ? L.F("library., {} once you leave what's playing", ", {0} once you leave what's playing", waiting) : "") +
            (failed > 0 ? L.F("library., {} failed (locked)", ", {0} failed (locked)", failed) : ""));
        RaiseChanged();
    }

    /// <summary>Remember where files sat before they go to the hold folder.</summary>
    public void RememberHeldFrom(IEnumerable<MediaItem> items)
    {
        foreach (var item in items.Where(i => !i.IsOnline))
            Db.HeldFrom[item.Key] = RelativeFolder(item);
        Save();
    }

    /// <summary>Where a held file goes back to: the folder it came from, else the library folder.</summary>
    public string HomeFolder(MediaItem item)
    {
        var rel = Db.HeldFrom[item.Key]?.GetValue<string>() ?? "";
        var dir = rel == "" ? Root : Path.IsPathRooted(rel) ? rel : Path.Combine(Root, rel);
        return dir;
    }

    void PushUndo(object rec)
    {
        if (rec is EntryUndo e) e.After = Db.Get(e.Key)?.Clone();
        if (!_redoing) _redo.Clear();
        _undo.Add(rec);
        if (_undo.Count > 200) _undo.RemoveAt(0);
    }

    /// <summary>Set (1..5) or clear (null) the rating.</summary>
    public void Rate(MediaItem item, int? stars)
    {
        var tier = stars is { } s ? Config.ByStars(s) : null;
        if (stars != null && tier == null) { Say(L.F("library.{} stars has no tier in the config", "{0} stars has no tier in the config", stars)); return; }

        var rec = new EntryUndo(item, item.Key, Db.Get(item.Key)?.Clone());
        var entry = Db.GetOrCreate(item.Key);
        entry.Tier = tier?.Folder ?? (FolderStars(item) != null ? "" : null);
        Db.Set(item.Key, entry);
        var note = tier != null ? $"{Config.StarsText(tier.Stars)}  {tier.Label}" : L.T("library.Rating cleared", "Rating cleared");
        Save();
        PushUndo(rec);
        Refresh(item);
        Say(note);
        ProcessPending();
        RaiseChanged();
        if (tier != null) Did?.Invoke("rate");
    }

    public void ToggleTag(MediaItem item, string tag)
    {
        tag = CleanTag(tag);
        if (tag == "") return;
        if (item.IsInherited(tag) && (Db.Get(item.Key)?.TagIndex(tag) ?? -1) < 0)
        {
            Say(L.F("series.inheritedTag", "#{0} comes from the series {1}: change it on the series row", tag,
                item.Series?.Chain.FirstOrDefault(n => OwnSeriesTags(n).Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)))?.Path ?? ""));
            return;
        }
        var rec = new EntryUndo(item, item.Key, Db.Get(item.Key)?.Clone());
        var e = Db.GetOrCreate(item.Key);
        int i = e.TagIndex(tag);
        if (i >= 0) e.Tags.RemoveAt(i);
        else { e.Tags.Add(tag); e.Tags.Sort(StringComparer.Ordinal); }
        Db.Set(item.Key, e);
        PushUndo(rec);
        Save();
        Refresh(item);
        Say((i >= 0 ? L.T("library.Tag removed:", "Tag removed: ") : L.T("library.Tag added:", "Tag added: ")) + tag);
        RaiseChanged();
        if (i < 0) Did?.Invoke("tag");
    }

    /// <summary>Add free tags (comma separated).</summary>
    public void AddTags(MediaItem item, string text)
    {
        var tags = new List<string>();
        List<string>? known = null;
        foreach (var part in text.Split(','))
        {
            var raw = part.Trim().TrimStart('#');
            if (raw.Contains(':'))
            {
                // "category:tag" gives the tag that category (made if missing) unless the whole text is a known tag.
                known ??= TagCounts().Select(c => c.Tag).ToList();
                var (cat, name) = TagStyle.SplitTyped(raw, known);
                if (cat != null)
                {
                    var clean = CleanTag(name);
                    if (clean == "") continue;
                    if (!string.Equals(TagStyle.CategoryOf(clean), cat, StringComparison.Ordinal)) TagStyle.SetCategory(clean, cat);
                    tags.Add(clean);
                    continue;
                }
            }
            if (CleanTag(raw) is { Length: > 0 } t) tags.Add(t);
        }
        if (tags.Count == 0) return;
        var rec = new EntryUndo(item, item.Key, Db.Get(item.Key)?.Clone());
        var e = Db.GetOrCreate(item.Key);
        var added = tags.Where(t => e.TagIndex(t) < 0).Distinct().ToList();
        e.Tags.AddRange(added);
        e.Tags.Sort(StringComparer.Ordinal);
        Db.Set(item.Key, e);
        PushUndo(rec);
        Save();
        Refresh(item);
        Say(added.Count > 0 ? L.T("library.Tag added:", "Tag added: ") + string.Join(", ", added) : L.T("library.Already tagged", "Already tagged"));
        RaiseChanged();
        if (added.Count > 0) Did?.Invoke("tag");
    }

    static string CleanTag(string tag) => string.Join("_", tag.Trim().TrimStart('#').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Paths the user took out of the list: live folder changes don't bring them back.</summary>
    public HashSet<string> TakenOut { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files that were deleted or renamed outside the app leave the list (their ratings stay in the database).</summary>
    public void DropMissing(IReadOnlyCollection<MediaItem> items)
    {
        Items.RemoveAll(items.Contains);
        _pending.RemoveAll(m => items.Contains(m.Item));
        if (items.Any(i => i.IsVolume)) { BuildSeries(); foreach (var i in Items.Where(i => i.IsVolume)) Refresh(i); }
        RaiseChanged();
    }

    /// <summary>Take an item out of this session's list (the file and its rating stay).</summary>
    public void Remove(MediaItem item)
    {
        Items.Remove(item);
        if (!item.IsOnline) TakenOut.Add(item.FullPath);
        // An online item lives only in this list, so taking it out forgets it (its rating stays in the central database).
        if (item.IsOnline && Db.Online.Remove(item.Key, out var rec))
        {
#if DEBUG
            try { File.AppendAllText(Path.Combine(AppInfo.DataDir, "remove-trace.log"), $"{DateTime.Now:s} {item.Key}\n{Environment.StackTrace}\n\n"); } catch { }
#endif
            var places = new List<(StreamList, int)>();
            foreach (var l in Db.Lists.Values)
                if (l.Keys.IndexOf(item.Key) is var at and >= 0) { places.Add((l, at)); l.Keys.RemoveAt(at); }
            _undo.Add(new OnlineUndo(new() { (item, rec, places) }, L.T("library.Removed from the library", "Removed from the library")));
            Db.Removed.Add(item.Key);
            Db.StoreRemoved();
            Save();
        }
        _pending.RemoveAll(m => m.Item == item);
        RaiseChanged();
    }

    /// <summary>Re-read every item's rating and tags (after tier names change).</summary>
    public void RefreshAll()
    {
        foreach (var item in Items) Refresh(item);
    }

    /// <summary>A folder name that could become a tag, with the files that would get it.</summary>
    public sealed record FolderTag(string Tag, List<MediaItem> Files, bool Exists, string? Category = null);

    /// <summary>
    /// The tags one folder name gives. A plain name is one tag. A name in the comic form
    /// "(Event) [Circle (Artist)] Title (Original) [Language]" gives its circle, artist, event, series and language
    /// as separate tags (no brackets). Any other name with brackets gives nothing: the whole name is never a tag.
    /// </summary>
    static IEnumerable<(string Tag, string? Category)> FolderNameTags(string name)
    {
        if (name.IndexOfAny(new[] { '[', ']', '(', ')', '{', '}' }) < 0)
        {
            if (CleanTag(name) is { Length: > 0 } t) yield return (t, null);
            yield break;
        }
        foreach (var f in ComicTags.FromName(name + ".x")) // .x: FromName drops an extension, and a folder name may contain dots
            if (CleanTag(f.Tag) is { Length: > 0 } t) yield return (t, f.Category);
    }

    /// <summary>
    /// Folder names below the root (tier folders and the hold folder left out) as tags, with the files that
    /// don't have them yet. deepestOnly: only the folder each file sits in; otherwise every level.
    /// </summary>
    public List<FolderTag> FolderTagCandidates(bool deepestOnly)
    {
        var known = TagCounts().Select(c => TagDb.AsciiLower(c.Tag)).ToHashSet();
        var map = new Dictionary<string, (string Tag, string? Category, List<MediaItem> Files)>(StringComparer.Ordinal);
        foreach (var item in Items.Where(i => IsUnder(i.FullPath, Root)))
        {
            var rel = RelativeFolder(item);
            if (rel == "") continue;
            var parts = rel.Split(Path.DirectorySeparatorChar)
                .Where(p => Config.StarsOf(p) == null && !string.Equals(p, Settings.Current.HoldFolder, StringComparison.OrdinalIgnoreCase))
                .Where(p => p.Trim() != "").ToList();
            if (deepestOnly && parts.Count > 1) parts = parts.TakeLast(1).ToList();
            foreach (var (tag, cat) in parts.SelectMany(FolderNameTags))
            {
                var k = TagDb.AsciiLower(tag);
                if (!map.TryGetValue(k, out var e)) map[k] = e = (tag, cat, new List<MediaItem>());
                if (!item.Tags.Any(t => TagDb.AsciiLower(t) == k) && !e.Files.Contains(item)) e.Files.Add(item);
            }
        }
        return map.Where(kv => kv.Value.Files.Count > 0)
            .Select(kv => new FolderTag(kv.Value.Tag, kv.Value.Files, known.Contains(kv.Key), kv.Value.Category))
            .OrderBy(f => f.Exists).ThenBy(f => f.Tag, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Add the chosen folder-name tags (one undo step).</summary>
    public void AddFolderTags(IEnumerable<FolderTag> chosen, string? what = null)
    {
        what ??= L.T("library.Folder names to tags", "Folder names to tags");
        var prevs = new Dictionary<string, Entry?>();
        int added = 0;
        foreach (var f in chosen)
            foreach (var item in f.Files)
            {
                Db.Files.TryGetValue(item.Key, out var old);
                if (!prevs.ContainsKey(item.Key)) prevs[item.Key] = old?.Clone();
                var e = Db.GetOrCreate(item.Key);
                if (e.TagIndex(f.Tag) >= 0) continue;
                e.Tags.Add(f.Tag);
                if (f.Category != null && TagStyle.CategoryOf(f.Tag) == null) TagStyle.SetCategory(f.Tag, f.Category);
                e.Tags.Sort(StringComparer.Ordinal);
                Db.Set(item.Key, e);
                added++;
            }
        if (added == 0) { Say(L.T("library.No tags to add", "No tags to add")); return; }
        PushUndo(new BatchUndo(new List<Move>(), prevs, null, new List<string>()) { What = what });
        Save();
        foreach (var item in Items) Refresh(item);
        Say(L.F("library.{}: added {} tags (u undoes)", "{0}: added {1} tags (u undoes)", what, added));
        RaiseChanged();
    }

    // ---------------- undo ----------------

    // ---------------- tags across the library ----------------

    /// <summary>
    /// Every known tag (this library's, the global registry's and the quick tags) with the number of files
    /// in this library that carry it. Most used here first, then most used in all libraries.
    /// </summary>
    public List<(string Tag, int Count)> TagCounts()
    {
        var counts = new Dictionary<string, (string Tag, int Count)>(StringComparer.Ordinal);
        foreach (var item in Items)
            foreach (var t in item.Tags.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var k = TagDb.AsciiLower(t);
                counts[k] = counts.TryGetValue(k, out var c) ? (c.Tag, c.Count + 1) : (t, 1);
            }
        foreach (var tag in CentralDb.Current.RegisteredTags) counts.TryAdd(TagDb.AsciiLower(tag), (tag, 0));
        foreach (var (_, tag) in Config.TagKeys) counts.TryAdd(TagDb.AsciiLower(tag), (tag, 0));
        var global = GlobalTagCounts();
        return counts.Values.OrderByDescending(c => c.Count)
            .ThenByDescending(c => global.GetValueOrDefault(TagDb.AsciiLower(c.Tag)))
            .ThenBy(c => c.Tag, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Files carrying each tag in every library (lowercased tag → count).</summary>
    public Dictionary<string, int> GlobalTagCounts() => CentralDb.Current.GlobalTagCounts(Items);

    /// <summary>Apply tag renames/deletes made in other libraries, then add this library's tags to the registry.</summary>
    void SyncTagRegistry()
    {
        var central = CentralDb.Current;
        bool changed = false;
        foreach (var (key, entry) in Db.Files.ToList())
        {
            var tags = central.ApplyRenames(entry.Tags, out bool c);
            if (!c) continue;
            entry.Tags = tags;
            Db.Set(key, entry);
            changed = true;
        }
        if (changed && !Db.Save()) Say(L.T("library.Failed to save tag DB:", "Failed to save tag DB: ") + Db.SavePath);
        central.RegisterTags(Db.Files.Values.Concat(Db.Series.Values).SelectMany(e => e.Tags));
        central.SaveIfChanged();
    }

    public int TagCount(string tag)
    {
        var k = TagDb.AsciiLower(tag);
        return Items.Count(i => i.Tags.Any(t => TagDb.AsciiLower(t) == k));
    }

    /// <summary>Rename a tag on every file (to an existing tag: merge them). Null removes it. One undo step.</summary>
    public int ReplaceTag(string tag, string? newTag) => ReplaceTags(new[] { tag }, newTag);

    /// <summary>Merge several tags into one (or delete them all: null) on every file. One undo step.</summary>
    public int ReplaceTags(IReadOnlyList<string> tags, string? newTag)
    {
        if (tags.Count == 0) return 0;
        if (newTag != null) { newTag = CleanTag(newTag); if (newTag == "") return 0; }
        var keys = tags.Select(TagDb.AsciiLower).ToHashSet();
        var prevs = new Dictionary<string, Entry?>();
        foreach (var (key, entry) in Db.Files.ToList())
        {
            if (!entry.Tags.Any(t => keys.Contains(TagDb.AsciiLower(t)) && !string.Equals(t, newTag, StringComparison.Ordinal))) continue;
            prevs[key] = entry.Clone();
            entry.Tags.RemoveAll(t => keys.Contains(TagDb.AsciiLower(t)));
            if (newTag != null && entry.TagIndex(newTag) < 0) entry.Tags.Add(newTag);
            entry.Tags.Sort(StringComparer.Ordinal);
            Db.Set(key, entry);
        }
        // Series tags follow too (not part of the undo step).
        bool seriesChanged = false;
        foreach (var entry in Db.Series.Values)
        {
            if (!entry.Tags.Any(t => keys.Contains(TagDb.AsciiLower(t)) && !string.Equals(t, newTag, StringComparison.Ordinal))) continue;
            entry.Tags.RemoveAll(t => keys.Contains(TagDb.AsciiLower(t)));
            if (newTag != null && entry.TagIndex(newTag) < 0) entry.Tags.Add(newTag);
            entry.Tags.Sort(StringComparer.Ordinal);
            seriesChanged = true;
        }
        if (seriesChanged)
        {
            Save();
            foreach (var item in Items) Refresh(item);
        }
        // The registry and other libraries follow (a tag on no file here is still renamed or deleted there).
        foreach (var t in tags)
            if (!string.Equals(t, newTag, StringComparison.Ordinal)) CentralDb.Current.RenameTag(t, newTag);
        var tag = string.Join(", #", tags);
        if (prevs.Count == 0)
        {
            CentralDb.Current.SaveIfChanged();
            Say(newTag == null ? L.F("library.Tag #{} deleted", "Tag #{0} deleted", tag) : $"#{tag} → #{newTag}");
            RaiseChanged();
            return 0;
        }
        PushUndo(new BatchUndo(new List<Move>(), prevs, null, new List<string>())
        {
            What = newTag == null ? L.F("library.Tag #{} deleted", "Tag #{0} deleted", tag) : L.F("library.Tag #{} renamed to #{}", "Tag #{0} renamed to #{1}", tag, newTag),
        });
        Save();
        foreach (var item in Items) Refresh(item);
        Say((newTag == null ? L.F("library.Tag #{} removed from", "Tag #{0} removed from ", tag) : L.F("library.#{} → #{} on", "#{0} → #{1} on ", tag, newTag)) + L.F("library.{} files", "{0} files", prevs.Count));
        RaiseChanged();
        return prevs.Count;
    }

    /// <summary>Undo the last change. Returns the item it touched (to show it), if any.</summary>
    public MediaItem? Undo()
    {
        using var _ = Source("undo");
        return UndoCore();
    }

    MediaItem? UndoCore()
    {
        if (_undo.Count == 0) { Say(L.T("library.Nothing to undo", "Nothing to undo")); return null; }
        var rec = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        if (rec is BatchUndo batch) { _redo.Clear(); UndoBatch(batch); return null; }
        if (rec is ActionUndo action) { _redo.Clear(); action.Run(); return null; }
        if (rec is SeriesUndo series) { _redo.Clear(); UndoSeries(series); return null; }
        if (rec is GroupUndo group) { UndoGroup(group); return null; }
        if (rec is OnlineUndo online) return UndoOnline(online);

        var r = (EntryUndo)rec;
        if (UndoEntry(r) is { } error)
        {
            _undo.Add(rec);
            Say(error);
            return null;
        }
        _redo.Add(r);
        Save();
        Say(L.F("library.Undone: {} ({})", "Undone: {0}  ({1})", r.Item.Name, Describe(r.Prev, r.After)));
        RaiseChanged();
        return r.Item;
    }

    /// <summary>Put one file's entry (and file) back. Returns an error message, or null when done.</summary>
    string? UndoEntry(EntryUndo r)
    {
        if (r.Move is { Done: true } m)
        {
            if (m.Item == Playing) return L.T("library.Cannot undo a move of what's playing. Switch to", "Cannot undo a move of what's playing. Switch to another item and try again");
            if (!MoveBack(m)) return L.T("library.Undo failed: the file could not be moved back", "Undo failed: the file could not be moved back");
        }
        else if (r.Move != null) _pending.Remove(r.Move);
        Db.Set(r.Key, r.Prev?.Clone());
        Refresh(r.Item);
        return null;
    }

    /// <summary>Undo a multi-select change. Files that can't go back yet stay on the undo stack.</summary>
    void UndoGroup(GroupUndo group)
    {
        _redo.Clear(); // redo works on single files only
        var left = new List<EntryUndo>();
        for (int i = group.Parts.Count - 1; i >= 0; i--)
            if (UndoEntry(group.Parts[i]) != null) left.Insert(0, group.Parts[i]);
        if (left.Count > 0) _undo.Add(new GroupUndo(left, group.What));
        Save();
        int done = group.Parts.Count - left.Count;
        Say(L.F("library.Undone: {}, {} files", "Undone: {0}, {1} files", group.What, done) +
            (left.Count > 0 ? L.F("library.({} could not be undone yet: playing or locked)", "  ({0} could not be undone yet: playing or locked)", left.Count) : ""));
        RaiseChanged();
    }

    /// <summary>Undo every change down to and including the n-th newest (0 = the last one).</summary>
    public void UndoTo(int index)
    {
        using var _ = Source("undo");
        UndoToCore(index);
    }

    void UndoToCore(int index)
    {
        for (int i = 0; i <= index && _undo.Count > 0; i++)
        {
            int before = _undo.Count;
            Undo();
            if (_undo.Count >= before) break; // could not undo (e.g. a move of what's playing)
        }
    }

    /// <summary>Redo the last undone rating or tag change. Files are not moved again.</summary>
    public MediaItem? Redo()
    {
        using var _ = Source("undo");
        return RedoCore();
    }

    MediaItem? RedoCore()
    {
        if (_redo.Count == 0) { Say(L.T("library.Nothing to redo", "Nothing to redo")); return null; }
        var r = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        var key = r.Item.Key;
        if (r.Prev?.Tier != r.After?.Tier)
        {
            // A rating: rate again, so auto-move and its undo work as usual.
            _redoing = true;
            try { Rate(r.Item, Config.StarsOf(r.After?.Tier)); } finally { _redoing = false; }
            return r.Item;
        }
        var rec = new EntryUndo(r.Item, key, Db.Get(key)?.Clone());
        Db.Set(key, r.After?.Clone());
        _redoing = true;
        try { PushUndo(rec); } finally { _redoing = false; }
        Save();
        Refresh(r.Item);
        Say(L.F("library.Redone: {} ({})", "Redone: {0}  ({1})", r.Item.Name, Describe(rec.Prev, rec.After)));
        RaiseChanged();
        return r.Item;
    }

    /// <summary>Put removed online videos back (record, list places, list item).</summary>
    MediaItem? UndoOnline(OnlineUndo rec)
    {
        for (int i = rec.Parts.Count - 1; i >= 0; i--)
        {
            var (item, r, places) = rec.Parts[i];
            Db.Online[item.Key] = r;
            Db.Removed.Remove(item.Key);
            foreach (var (l, at) in places.AsEnumerable().Reverse())
                if (!l.Keys.Contains(item.Key)) l.Keys.Insert(Math.Min(at, l.Keys.Count), item.Key);
            if (!Items.Contains(item)) Items.Add(item);
        }
        if (rec.List != null) Db.Lists[rec.List.Id] = rec.List;
        Db.StoreRemoved();
        Save();
        if (rec.List != null) Say(L.F("library.Undone: the list {} is back", "Undone: the list {0} is back", rec.List.Title));
        else Say(rec.Parts.Count == 1 ? L.F("library.Undone: {} is back", "Undone: {0} is back", rec.Parts[0].Item.Name) : L.F("library.Undone: {} videos are back", "Undone: {0} videos are back", rec.Parts.Count));
        RaiseChanged();
        return rec.Parts.Count == 1 ? rec.Parts[0].Item : null;
    }

    void UndoBatch(BatchUndo rec)
    {
        int restored = 0, waiting = 0, failed = 0;
        for (int i = rec.Moves.Count - 1; i >= 0; i--)
        {
            var m = rec.Moves[i];
            if (!m.Done) { _pending.Remove(m); continue; }
            if (m.Item == Playing)
            {
                // Move it back once playback leaves it.
                _pending.Add(new Move { Item = m.Item, From = m.To!, ToDir = Path.GetDirectoryName(m.From)!, Db = m.Db });
                waiting++;
            }
            else if (MoveBack(m)) restored++;
            else failed++;
        }
        // Tier folders the reorganize created and that are empty again.
        foreach (var dir in rec.Moves.Select(m => m.ToDir).Distinct(StringComparer.OrdinalIgnoreCase))
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch (Exception) { }
        foreach (var (key, prev) in rec.Prevs) Db.Set(key, prev?.Clone());
        Save();
        if (rec.DestDb != null)
        {
            foreach (var k in rec.DestKeys) rec.DestDb.Files.Remove(k);
            rec.DestDb.Save();
        }
        foreach (var item in Items) Refresh(item);
        Say(rec.Moves.Count == 0 ? L.F("library.{}: undone", "{0}: undone", rec.What) : L.F("library.{} undone: {} files restored", "{0} undone: {1} files restored", rec.What, restored) +
            (waiting > 0 ? L.F("library., {} once you leave what's playing", ", {0} once you leave what's playing", waiting) : "") +
            (failed > 0 ? L.F("library., {} could not be moved (locked)", ", {0} could not be moved (locked)", failed) : ""));
        RaiseChanged();
    }

    bool MoveBack(Move m)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(m.From)!);
            if (m.Item.IsFolder) Directory.Move(m.To!, m.From); else File.Move(m.To!, m.From);
        }
        catch (Exception ex) { Crash.Log($"moving back {m.To} -> {m.From}", ex); return false; }
        if (!m.Item.IsFolder)
        {
            SidecarsBack(m.Sidecars);
            m.Sidecars = new();
            SubtitleQueue.Moved(m.To!, m.From);
        }
        if (m.NewKey != null && m.Db.Files.Remove(m.NewKey, out var e))
            m.Db.Files[m.Item.IsFolder ? Volumes.FolderKey(m.From, m.Item.KeySize) : TagDb.FileKey(m.From)] = e;
        m.Item.SetPath(m.From);
        UnitFollows(m.Item, m.To!, m.From);
        m.Done = false;
        return true;
    }

    // ---------------- moving files ----------------

    /// <summary>Run moves that were waiting for their file to stop playing.</summary>
    public void ProcessPending()
    {
        bool retry = false, changed = false;
        foreach (var m in _pending.ToList())
        {
            if (m.Item == Playing) continue;
            if (DoMove(m, out var error)) { _pending.Remove(m); changed = true; continue; }
            if (++m.Tries < 6) retry = true;
            else { _pending.Remove(m); Say(L.F("library.Move failed: {} {}", "Move failed: {0}\n{1}", m.Item.Name, error)); }
        }
        if (retry) _retry.Start();
        if (changed) { foreach (var i in Items) Refresh(i); MirrorToCentral(); RaiseChanged(); }
    }

    bool DoMove(Move m, out string? error)
    {
        error = null;
        try
        {
            Directory.CreateDirectory(m.ToDir);
            var dest = UniqueDest(m.ToDir, m.NewName ?? Path.GetFileName(m.From));
            var oldKey = m.Item.Key;
            // A tier that only came from an old tier folder is saved before the file leaves it.
            if (FolderStars(m.Item) is { } fs && m.Db.Get(oldKey)?.Tier == null && Config.ByStars(fs) is { } ft)
            {
                var e0 = m.Db.GetOrCreate(oldKey);
                e0.Tier = ft.Folder;
                m.Db.Set(oldKey, e0);
            }
            if (m.Item.IsFolder) Directory.Move(m.From, dest); // a folder volume moves whole, never page by page
            else
            {
                var subs = SubtitleInfo.SidecarFiles(m.From);
                File.Move(m.From, dest);
                m.Sidecars = MoveSidecars(subs, m.From, dest);
                SubtitleQueue.Moved(m.From, dest);
            }
            m.To = dest;
            m.Done = true;
            m.Item.SetPath(dest);
            UnitFollows(m.Item, m.From, dest);
            if (m.Item.Key != oldKey)
            {
                if (m.Db.Files.Remove(oldKey, out var e)) m.Db.Files[m.Item.Key] = e;
                if (m.Db.Meta.Remove(oldKey, out var secs)) m.Db.Meta[m.Item.Key] = secs;
                m.NewKey = m.Item.Key;
                m.Db.Save();
            }
            return true;
        }
        catch (Exception ex)
        {
            Crash.Log($"moving {m.From} -> {m.ToDir}", ex);
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Move a video's subtitle files after it, renamed to its new base name ("old.ja.srt" → "new.ja.srt").
    /// One whose new name is taken stays where it is. Returns the [from, to] pairs moved.</summary>
    static List<string[]> MoveSidecars(List<string> subs, string from, string to)
    {
        var moved = new List<string[]>();
        var (oldStem, newStem) = (Path.GetFileNameWithoutExtension(from), Path.GetFileNameWithoutExtension(to));
        var dir = Path.GetDirectoryName(to)!;
        foreach (var s in subs)
        {
            var dest = Path.Combine(dir, newStem + Path.GetFileName(s)[oldStem.Length..]);
            if (string.Equals(s, dest, StringComparison.OrdinalIgnoreCase) || File.Exists(dest)) continue;
            try { File.Move(s, dest); moved.Add(new[] { s, dest }); } catch (Exception ex) { Crash.Log($"moving subtitle {s} -> {dest}", ex); }
        }
        return moved;
    }

    static void SidecarsBack(IEnumerable<string[]> pairs)
    {
        foreach (var p in pairs.Reverse())
            try { if (File.Exists(p[1]) && !File.Exists(p[0])) File.Move(p[1], p[0]); } catch (Exception ex) { Crash.Log($"moving subtitle back {p[1]} -> {p[0]}", ex); }
    }

    static string UniqueDest(string dir, string name)
    {
        var dest = Path.Combine(dir, name);
        if (!File.Exists(dest) && !Directory.Exists(dest)) return dest;
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (int i = 1; i < 1000; i++)
        {
            dest = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(dest) && !Directory.Exists(dest)) return dest;
        }
        throw new IOException("Too many files with the same name");
    }

    // ---------------- play times ----------------

    /// <summary>Remember first-seen times of files new to the central database. Call before play times are cached:
    /// a cached play time, an entry or watch stats mean the app knew the file before dates were kept.</summary>
    public void NoteAdded()
    {
        foreach (var item in Items)
            CentralDb.Current.NoteAdded(item, known: Db.Meta.ContainsKey(item.Key) || Db.Get(item.Key) != null || CentralDb.Current.UsageOf(item) != null);
    }

    public double? CachedSeconds(MediaItem item) => Db.Meta.TryGetValue(item.Key, out var s) ? s : null;

    public void CacheSeconds(MediaItem item, double seconds)
    {
        Db.Meta[item.Key] = seconds;
        _metaDirty = true;
    }

    public void SaveMetaIfChanged()
    {
        if (_metaDirty) { _metaDirty = false; _saveDirty = true; }
        Flush();
    }

    // ---------------- helpers ----------------

    /// <summary>Mark the database changed; it is written a moment later (see <see cref="Flush"/>).</summary>
    /// <summary>Online videos in or out of the player's list (they stay in the Streaming Center either way).</summary>
    public void SetListed(IEnumerable<MediaItem> items, bool listed)
    {
        int n = 0;
        foreach (var i in items)
            if (i.Online is { } r && r.Listed != listed) { r.Listed = listed; n++; }
        if (n == 0) return;
        Save();
        Say(listed ? L.F("library.Added {} {} to the list", "Added {0} {1} to the list", n, (n == 1 ? "video" : "videos")) : L.F("library.Took {} {} out of the list (still in the Streami", "Took {0} {1} out of the list (still in the Streaming Center)", n, (n == 1 ? "video" : "videos")));
        RaiseChanged();
    }

    /// <summary>An account was renamed: its lists and videos follow.</summary>
    public void RenameAccount(string from, string to)
    {
        foreach (var l in Db.Lists.Values.Where(l => l.Account == from).ToList())
        {
            Db.Lists.Remove(l.Id);
            l.Account = to;
            l.Title = l.Title.Replace(" · " + from, " · " + to);
            Db.Lists[l.Id] = l;
        }
        foreach (var r in Db.Online.Values.Where(r => r.Account == from)) r.Account = to;
        Save();
        RaiseChanged();
    }

    public void Save()
    {
        if (_batch > 0) { _batchSave = true; return; }
        _saveDirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Write any waiting change now. Called by the timer, on close and when another library opens.</summary>
    public void Flush()
    {
        _saveTimer.Stop();
        if (!_saveDirty) return;
        _saveDirty = false;
        SyncVideos();
        if (!Db.Save()) Say(L.T("library.Failed to save tag DB:", "Failed to save tag DB: ") + Db.SavePath);
        MirrorToCentral();
    }

    // ---------------- central database (fingerprints) ----------------

    /// <summary>Copy every fingerprinted item's entry into the central database.</summary>
    void MirrorToCentral()
    {
        var central = CentralDb.Current;
        // Identical copies share a fingerprint: keep the one that has a rating or tags.
        foreach (var group in Items.Where(i => i.Fingerprint != null).GroupBy(i => i.Fingerprint!))
        {
            var rated = group.FirstOrDefault(i => Db.Get(i.Key) is { IsEmpty: false });
            if (rated != null) central.Put(group.Key, Db.Get(rated.Key), rated.Key, rated.FullPath);
            else if (central.Get(group.Key) is { } rec && rec.Path != null && group.Any(i => Same(i.FullPath, rec.Path)))
                central.Put(group.Key, null, "", ""); // cleared on the file it belonged to
        }
        central.RegisterTags(Db.Files.Values.SelectMany(e => e.Tags));
        central.SaveIfChanged();
    }

    /// <summary>
    /// Fingerprints arrived for these items. An item with an entry here is copied into the central
    /// database; an item without one gets its rating back from there (it was renamed or moved).
    /// </summary>
    public void ApplyFingerprints(IEnumerable<(MediaItem Item, string Fp)> found)
    {
        var central = CentralDb.Current;
        int restored = 0;
        var list = found.Where(f => Items.Contains(f.Item)).ToList();
        foreach (var (item, fp) in list) item.Fingerprint = fp;
        foreach (var (item, fp) in list)
        {
            if (Db.Get(item.Key) is { IsEmpty: false } entry)
            {
                central.Put(fp, entry, item.Key, item.FullPath);
                continue;
            }
            if (central.Get(fp) is not { } rec || (rec.Tier == null && rec.Tags.Count == 0)) continue;
            // The rated file still exists where it was: this is an identical copy, not the same file.
            if (rec.Path != null && !Same(rec.Path, item.FullPath) && (File.Exists(rec.Path) || item.IsFolder && Directory.Exists(rec.Path))) continue;
            // Several unrated identical copies here: no way to tell which one was renamed, so don't guess.
            if (Items.Count(i => i.Fingerprint == fp && Db.Get(i.Key) is not { IsEmpty: false }) > 1) continue;

            Db.Set(item.Key, CentralDb.ToEntry(rec));
            // Renamed inside this library: drop the entry left under the old name.
            if (rec.Key is { } oldKey && oldKey != item.Key && !Items.Any(i => i.Key == oldKey))
            {
                Db.Files.Remove(oldKey);
                Db.Volumes.Remove(oldKey);
                if (Db.Meta.Remove(oldKey, out var secs)) Db.Meta.TryAdd(item.Key, secs);
            }
            central.Put(fp, Db.Get(item.Key), item.Key, item.FullPath);
            Refresh(item);
            restored++;
        }
        if (restored > 0)
        {
            if (!Db.Save()) Say(L.T("library.Failed to save tag DB:", "Failed to save tag DB: ") + Db.SavePath);
            Say(restored == 1 ? L.T("library.Found 1 rating for a renamed or moved file", "Found 1 rating for a renamed or moved file")
                              : L.F("library.Found {} ratings for renamed or moved files", "Found {0} ratings for renamed or moved files", restored));
            RaiseChanged();
        }
        central.SaveIfChanged();
    }

    void Say(string text) { if (_batch == 0) { LastMessage = text; Message?.Invoke(text); } }

    /// <summary>The last message this library gave (for a window that shows its own status line).</summary>
    public string? LastMessage { get; private set; }
}
