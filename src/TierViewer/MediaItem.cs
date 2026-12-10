using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace TierViewer;

/// <summary>One playable item in the library (for now: a video file).</summary>
public sealed class MediaItem : INotifyPropertyChanged
{
    public MediaItem(int number, string path)
    {
        Number = number;
        FullPath = path;
        Name = Path.GetFileName(path);
        var info = new FileInfo(path);
        Size = info.Length;
        Modified = info.LastWriteTime;
    }

    public int Number { get; }
    public string FullPath { get; }
    public string Name { get; }
    public long Size { get; }
    public DateTime Modified { get; }

    public string SizeText => Size >= 1L << 30 ? $"{Size / (double)(1L << 30):0.0} GB" : $"{Size / (double)(1L << 20):0.0} MB";

    TimeSpan? _duration;
    /// <summary>Play time, filled in later from Windows' file properties.</summary>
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
