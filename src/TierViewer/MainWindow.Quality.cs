using System.Text.Json;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>Streaming quality: a highest video height for online videos (yt-dlp format), switchable while playing.</summary>
public partial class MainWindow
{
    /// <summary>Heights offered when the video's own list isn't known.</summary>
    static readonly int[] StandardHeights = { 2160, 1440, 1080, 720, 480, 360 };

    /// <summary>Quality picked from the video menu for this run (null = the Preferences default).</summary>
    int? _streamHeight;
    /// <summary>Heights each online video offers, read from yt-dlp's answer once it played.</summary>
    readonly Dictionary<string, List<int>> _streamHeights = new();

    int StreamHeight => _streamHeight ?? Settings.Current.StreamQuality;

    /// <summary>yt-dlp format for a highest height (0 = best available).</summary>
    public static string StreamFormat(int height) => height <= 0 ? "bestvideo+bestaudio/best"
        : $"bestvideo[height<=?{height}]+bestaudio/best[height<=?{height}]/best";

    public static string QualityLabel(int height) => height <= 0 ? L.T("main.quality.Best available", "Best available") : height == 2160 ? "2160p (4K)" : $"{height}p";

    /// <summary>Before an online video loads: tell mpv's yt-dlp hook which quality to pick.</summary>
    void ApplyStreamFormat()
    {
        try { _mpv?.SetString("ytdl-format", StreamFormat(StreamHeight)); } catch { }
    }

    /// <summary>The heights this video offers (from the yt-dlp answer mpv keeps), or the standard list.</summary>
    List<int> HeightsFor(MediaItem item)
    {
        if (_streamHeights.TryGetValue(item.Key, out var known)) return known;
        try
        {
            var raw = _mpv?.GetString("user-data/mpv/ytdl/json-subprocess-result");
            if (raw != null)
            {
                using var result = JsonDocument.Parse(raw);
                if (result.RootElement.TryGetProperty("stdout", out var stdout) && stdout.GetString() is { } json)
                {
                    using var info = JsonDocument.Parse(json);
                    // mpv keeps the last answer only: make sure it is this video's.
                    if (info.RootElement.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } vid && !item.FullPath.Contains(vid)) return StandardHeights.ToList();
                    var list = new SortedSet<int>(Comparer<int>.Create((a, b) => b.CompareTo(a)));
                    if (info.RootElement.TryGetProperty("formats", out var formats))
                        foreach (var f in formats.EnumerateArray())
                            if (f.TryGetProperty("height", out var h) && h.ValueKind == JsonValueKind.Number && h.GetInt32() >= 144
                                && !(f.TryGetProperty("vcodec", out var vc) && vc.GetString() == "none"))
                                list.Add(h.GetInt32());
                    if (list.Count > 0) return _streamHeights[item.Key] = list.ToList();
                }
            }
        }
        catch { }
        return StandardHeights.ToList();
    }

    /// <summary>Video right-click › Quality, only for online videos.</summary>
    void AddQualityItems(ItemCollection items)
    {
        if (_current is not { IsOnline: true } item) return;
        var now = StreamHeight;
        var playing = _videoH is { } vh && vh > 0 ? L.F("main.quality.(now {}p)", "  (now {0:0}p)", vh) : "";
        var menu = new MenuItem { Header = L.T("main.quality.Quality", "Quality") + playing };
        menu.Items.Add(Item(QualityLabel(0), () => SwitchQuality(0), now <= 0));
        foreach (var h in HeightsFor(item))
            menu.Items.Add(Item(QualityLabel(h), () => SwitchQuality(h), now == h));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(L.T("main.quality.Default:", "Default: ") + QualityLabel(Settings.Current.StreamQuality) + L.T("main.quality.(Preferences)", " (Preferences)"), () => OpenPreferences("Streaming")));
        items.Add(menu);
        items.Add(new Separator());
    }

    /// <summary>Reload the playing online video at the same spot with another quality (kept for this run).</summary>
    void SwitchQuality(int height)
    {
        _streamHeight = height;
        if (_mpv == null || _current is not { IsOnline: true } item) return;
        ApplyStreamFormat();
        var at = _timePos;
        _mpv.Play(item.FullPath, at > 1 ? at : null);
        Osd(L.T("main.quality.Quality:", "Quality: ") + QualityLabel(height) + L.T("main.quality.— loading…", " — loading…"));
    }
}
