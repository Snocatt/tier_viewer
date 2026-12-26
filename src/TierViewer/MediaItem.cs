using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>What an item is: a video (or audio) file, or a comic volume (a folder of images or an archive).</summary>
public enum MediaKind { Video, Volume }

/// <summary>One playable item in the library (a video or audio file, or a comic volume).</summary>
public sealed class MediaItem : INotifyPropertyChanged
{
    public MediaItem(int number, string path)
    {
        Number = number;
        var info = new FileInfo(path);
        Size = KeySize = info.Length;
        Modified = info.LastWriteTime;
        Created = info.CreationTime;
        if (Volumes.IsArchive(path) || Volumes.IsImage(path)) Kind = MediaKind.Volume; // a picture: a folder rated picture by picture
        SetPath(path);
    }

    /// <summary>A folder of images read as one volume. Size is the total of its pages.</summary>
    MediaItem(int number, string dir, List<FileInfo> pages)
    {
        Number = number;
        Kind = MediaKind.Volume;
        IsFolder = true;
        var info = new DirectoryInfo(dir);
        Size = KeySize = pages.Sum(p => p.Length);
        Modified = info.LastWriteTime;
        Created = info.CreationTime;
        _pages = pages.Count;
        SetPath(dir);
    }

    public static MediaItem ForFolder(int number, string dir)
    {
        if (dir.Length > 3) dir = dir.TrimEnd('\\', '/');
        return new(number, dir, Volumes.FolderPages(dir));
    }

    /// <summary>A file or a folder volume, by what <paramref name="path"/> is.</summary>
    public static MediaItem For(int number, string path) => Directory.Exists(path) ? ForFolder(number, path) : new(number, path);

    public MediaKind Kind { get; }
    public bool IsVolume => Kind == MediaKind.Volume;
    /// <summary>A single picture rated on its own (folder unit "images"): a one-page volume keyed like a file.</summary>
    /// <summary>The page shown as the cover (0-based; .tags.json volumes cover), null = the first.</summary>
    public int? CoverPage { get; set; }
    /// <summary>The part of the cover page used as the cover ("x,y,w,h" shares; .tags.json volumes coverCrop), empty = all.</summary>
    public string CoverCrop { get; set; } = "";
    public bool IsPicture => IsVolume && !IsFolder && Volumes.IsImage(FullPath);
    /// <summary>A folder volume (FullPath is a folder, not a file).</summary>
    public bool IsFolder { get; }

    int? _pages;
    /// <summary>Volumes: number of pages, once known (RAR / 7z archives: not yet).</summary>
    public int? Pages
    {
        get => _pages;
        set { _pages = value; OnChanged(); OnChanged(nameof(DurationText)); }
    }

    /// <summary>An online video (YouTube / Dailymotion): FullPath is its address, Key is "yt:id".</summary>
    public MediaItem(int number, VideoRef video, OnlineRecord rec, double? seconds)
    {
        Number = number;
        Video = video;
        Online = rec;
        Modified = rec.Added;
        Created = rec.Added;
        FullPath = video.Url;
        Name = rec.Title == "" ? video.Url : rec.Title;
        Key = video.Key;
        NameSortKey = NaturalKey(Name);
        if (seconds is > 0) _duration = TimeSpan.FromSeconds(seconds.Value);
    }

    /// <summary>The online video this item is (online items) or came from (a saved copy with a known id).</summary>
    public VideoRef? Video { get; set; }
    /// <summary>Set for online items only.</summary>
    public OnlineRecord? Online { get; }
    public bool IsOnline => Online != null;
    public string Channel => Online?.Channel ?? "";

    /// <summary>The site's title changed (or arrived) after the item was made.</summary>
    public void SetTitle(string title)
    {
        if (Online == null || title == "") return;
        Online.Title = Name = title;
        NameSortKey = NaturalKey(Name);
        OnChanged(nameof(Name));
    }

    public int Number { get; }
    public long Size { get; private set; }
    /// <summary>The size in the database key. A folder that gets more pictures while it is open keeps the key it was
    /// opened with (its rating follows it to the new key the next time the library is opened).</summary>
    public long KeySize { get; }
    public DateTime Modified { get; private set; }
    /// <summary>File creation time (online items: when added).</summary>
    public DateTime Created { get; }

    public string FullPath { get; private set; } = "";
    public string Name { get; private set; } = "";
    /// <summary>Database key: "lowercased filename|size".</summary>
    public string Key { get; private set; } = "";
    /// <summary>Content fingerprint (see <see cref="TierViewer.Fingerprint"/>), once computed.</summary>
    public string? Fingerprint { get; set; }
    public string NameSortKey { get; private set; } = "";

    /// <summary>After the file is moved on disk.</summary>
    public void SetPath(string path)
    {
        if (IsOnline) return;
        FullPath = path;
        Name = Path.GetFileName(path);
        Key = IsFolder ? Volumes.FolderKey(path, KeySize) : TagDb.AsciiLower(Name) + "|" + KeySize;
        NameSortKey = NaturalKey(Name);
        OnChanged(nameof(FullPath));
        OnChanged(nameof(Name));
    }

    /// <summary>A folder volume has other pictures now (live changes of an open folder).</summary>
    public void SetFolderPages(IReadOnlyCollection<FileInfo> pages)
    {
        Size = pages.Sum(p => p.Length);
        if (pages.Count > 0) Modified = pages.Max(p => p.LastWriteTime);
        Pages = pages.Count;
        OnChanged(nameof(SizeText));
    }

    /// <summary>Digits padded so "clip2" sorts before "clip10".</summary>
    public static string NaturalKey(string s) =>
        Regex.Replace(s.ToLowerInvariant(), @"\d+", m => m.Value.PadLeft(12, '0'));

    public string SizeText => IsOnline ? Video!.SiteName : SizeOf(Size);
    public static string SizeOf(long bytes) => bytes >= 1L << 30 ? L.F("mediaitem.{} GB", "{0:0.0} GB", bytes / (double)(1L << 30)) : L.F("mediaitem.{} MB", "{0:0.0} MB", bytes / (double)(1L << 20));

    // ---- rating and tags (copied from the database by Library.Refresh) ----

    int? _stars;
    /// <summary>Set after the library first works out the tier, so later changes can be told from loading.</summary>
    public bool StarsKnown { get; set; }
    public int? Stars
    {
        get => _stars;
        set { _stars = value; OnChanged(); OnChanged(nameof(RatingText)); OnChanged(nameof(TierLabel)); }
    }

    /// <summary>"✓" when an online video is in the player's list (Streaming Center column).</summary>
    /// <summary>Cover picture address for an online video: YouTube's small fixed thumbnail, else the saved one.</summary>
    public string CoverUrl => Online == null ? "" : Key.StartsWith("yt:") ? $"https://i.ytimg.com/vi/{Key[3..]}/mqdefault.jpg" : Online.Thumb;

    public string ListedMark => Online is { Listed: true } ? "✓" : "";
    public string TierLabel => _stars is { } s ? Config.ByStars(s)?.Label ?? "" : "";
    public string RatingText => _stars is { } s ? $"{TierLabel}  {Config.StarsText(s)}" : "";

    IReadOnlyList<string> _tags = Array.Empty<string>();
    public IReadOnlyList<string> Tags
    {
        get => _tags;
        set { _tags = value; OnChanged(); OnChanged(nameof(TagsText)); }
    }

    public string TagsText => string.Join(" ", _tags.Select(t => "#" + t));

    /// <summary>Comic volumes: the series (or part) folder the volume sits in, if any (see <see cref="SeriesNode"/>).</summary>
    public SeriesNode? Series { get; set; }
    /// <summary>The tags in <see cref="Tags"/> that come from the series above (not the item's own); they can only be
    /// removed on the series.</summary>
    public IReadOnlyList<string> Inherited { get; set; } = Array.Empty<string>();
    public bool IsInherited(string tag) => Inherited.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));

    // ---- play time ----

    TimeSpan? _duration;
    public TimeSpan? Duration
    {
        get => _duration;
        set { _duration = value; OnChanged(); OnChanged(nameof(DurationText)); }
    }

    public string DurationText => IsVolume ? (_pages is { } p ? L.F("viewer.pages", "{0} p", p) : "") : _duration is not { } d ? "" :
        d.TotalHours >= 1 ? d.ToString(@"h\:mm\:ss") : d.ToString(@"m\:ss");

    bool _isPlaying;
    public bool IsPlaying
    {
        get => _isPlaying;
        set { if (_isPlaying != value) { _isPlaying = value; OnChanged(); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
