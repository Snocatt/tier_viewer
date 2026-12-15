using System.IO;

namespace TierViewer;

/// <summary>
/// Which subtitles a local video has: sidecar files beside it ("clip.srt", "clip.ko.srt", AI subtitles too) and
/// subtitle tracks inside the file, which are only known once the video has played (<see cref="CentralDb.Usage.Subs"/>).
/// Online videos have none here. Folder listings are cached until the folder changes.
/// </summary>
public static class SubtitleInfo
{
    static readonly string[] Extensions = { ".srt", ".ass", ".ssa", ".vtt", ".sub", ".sup", ".idx" };
    static readonly Dictionary<string, (DateTime Stamp, string[] Names)> Folders = new(StringComparer.OrdinalIgnoreCase);

    static string[] NamesIn(string dir)
    {
        try
        {
            var stamp = Directory.GetLastWriteTimeUtc(dir);
            lock (Folders)
            {
                if (Folders.TryGetValue(dir, out var c) && c.Stamp == stamp) return c.Names;
                var names = Directory.EnumerateFiles(dir)
                    .Select(Path.GetFileName).OfType<string>()
                    .Where(n => Extensions.Contains(Path.GetExtension(n), StringComparer.OrdinalIgnoreCase)).ToArray();
                Folders[dir] = (stamp, names);
                return names;
            }
        }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>The languages of the sidecar files ("" = no language in the name), e.g. ["", "ja", "ko"].</summary>
    public static List<string> Sidecars(MediaItem item)
    {
        var result = new List<string>();
        if (item.IsOnline || Path.GetDirectoryName(item.FullPath) is not { } dir) return result;
        var stem = Path.GetFileNameWithoutExtension(item.FullPath);
        foreach (var n in NamesIn(dir))
        {
            var bare = Path.GetFileNameWithoutExtension(n);
            if (bare.Equals(stem, StringComparison.OrdinalIgnoreCase)) result.Add("");
            else if (bare.Length > stem.Length + 1 && bare.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase))
                result.Add(bare[(stem.Length + 1)..].ToLowerInvariant());
        }
        return result.Distinct().OrderBy(l => l).ToList();
    }

    /// <summary>Subtitle tracks inside the file: null = not known yet (never played since this was added).</summary>
    public static int? Embedded(MediaItem item) => item.IsOnline ? null : CentralDb.Current.UsageOf(item)?.Subs;

    /// <summary>Any subtitles at all (sidecar or inside the file); false for online videos.</summary>
    public static bool Has(MediaItem item) => !item.IsOnline && (Embedded(item) > 0 || Sidecars(item).Count > 0);

    /// <summary>A sidecar in this language ("ko" also matches "ko-KR" and "kor").</summary>
    public static bool HasLanguage(MediaItem item, string lang)
    {
        lang = lang.ToLowerInvariant();
        return Sidecars(item).Any(l => l == lang || l.StartsWith(lang + "-") || l.StartsWith(lang + "_") || (lang.Length == 2 && l.Length == 3 && (l.StartsWith(lang) || (lang, l) is ("ja", "jpn"))));
    }

    /// <summary>For the Subs column: "in file" and/or the sidecar languages ("srt" for one without a language).</summary>
    public static string Text(MediaItem item)
    {
        if (item.IsOnline) return "";
        var parts = new List<string>();
        if (Embedded(item) is > 0) parts.Add("in file");
        parts.AddRange(Sidecars(item).Select(l => l == "" ? "srt" : l));
        return string.Join(" ", parts);
    }
}
