using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>One playable item in the library (a video or audio file).</summary>
public sealed class MediaItem : INotifyPropertyChanged
{
    public MediaItem(int number, string path)
    {
        Number = number;
        var info = new FileInfo(path);
        Size = info.Length;
        Modified = info.LastWriteTime;
        Created = info.CreationTime;
        SetPath(path);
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
    public long Size { get; }
    public DateTime Modified { get; }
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
        Key = TagDb.AsciiLower(Name) + "|" + Size;
        NameSortKey = NaturalKey(Name);
        OnChanged(nameof(FullPath));
        OnChanged(nameof(Name));
    }

    /// <summary>Digits padded so "clip2" sorts before "clip10".</summary>
    public static string NaturalKey(string s) =>
        Regex.Replace(s.ToLowerInvariant(), @"\d+", m => m.Value.PadLeft(12, '0'));

    public string SizeText => IsOnline ? Video!.SiteName : Size >= 1L << 30 ? $"{Size / (double)(1L << 30):0.0} GB" : $"{Size / (double)(1L << 20):0.0} MB";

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

    // ---- play time ----

    TimeSpan? _duration;
    public TimeSpan? Duration
    {
        get => _duration;
        set { _duration = value; OnChanged(); OnChanged(nameof(DurationText)); }
    }

    public string DurationText => _duration is not { } d ? "" :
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
