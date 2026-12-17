using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>
/// A video on a website: "yt" (YouTube) or "dm" (Dailymotion) plus the site's own id, or any other site
/// yt-dlp reads ("web" + a short hash of the page address, with <see cref="Page"/> kept).
/// Two refs are the same video when their keys match.
/// </summary>
public sealed record VideoRef(string Site, string Id, string? Page = null)
{
    /// <summary>Database key shared by the online item and any saved copy of it.</summary>
    public string Key => Site + ":" + Id;
    public string Url => Site switch
    {
        "dm" => "https://www.dailymotion.com/video/" + Id,
        "yt" => "https://www.youtube.com/watch?v=" + Id,
        _ => Page ?? "",
    };
    public string SiteName => Site switch
    {
        "dm" => "Dailymotion",
        "yt" => "YouTube",
        _ => Uri.TryCreate(Page, UriKind.Absolute, out var u) ? Regex.Replace(u.Host, @"^www\.", "") : "Web",
    };
    public bool IsWeb => Site == "web";

    public bool Equals(VideoRef? other) => other != null && Key == other.Key;
    public override int GetHashCode() => Key.GetHashCode();

    /// <summary>Any other site: keyed by the page address (without its #fragment).</summary>
    public static VideoRef ForPage(string url)
    {
        var page = url.Split('#')[0];
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(page)))[..12].ToLowerInvariant();
        return new VideoRef("web", hash, page);
    }

    static readonly Regex UrlRx = new(
        @"(?:youtube\.com/(?:watch\?(?:[^ ]*&)?v=|shorts/|embed/|live/|v/)|youtu\.be/|youtube-nocookie\.com/embed/)(?<yt>[A-Za-z0-9_-]{11})" +
        @"|(?:dailymotion\.com/(?:embed/)?video/|dai\.ly/)(?<dm>x[0-9a-z]{4,9})", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // yt-dlp's default file name: "Title [id].ext".
    static readonly Regex NameRx = new(@"\[(?:(?<yt>[A-Za-z0-9_-]{11})|(?<dm>x[0-9a-z]{4,9}))\](?!.*\[)", RegexOptions.Compiled);

    public static VideoRef? FromKey(string key, string? page = null) =>
        key.Length > 3 && key[2] == ':' && key[..2] is "yt" or "dm" ? new(key[..2], key[3..])
        : key.StartsWith("web:") && !string.IsNullOrEmpty(page) ? new("web", key[4..], page) : null;

    public static VideoRef? FromUrl(string text)
    {
        var m = UrlRx.Match(text);
        return !m.Success ? null : m.Groups["yt"].Success ? new("yt", m.Groups["yt"].Value) : new("dm", m.Groups["dm"].Value);
    }

    public static VideoRef? FromName(string fileName)
    {
        var m = NameRx.Match(Path.GetFileNameWithoutExtension(fileName));
        if (!m.Success) return null;
        // An 11-letter id must mix in a digit, _ or - or a capital, so "[1080p60fps]"-like words are not taken.
        if (m.Groups["yt"].Success)
        {
            var id = m.Groups["yt"].Value;
            return Regex.IsMatch(id, @"[0-9_\-]") || Regex.IsMatch(id, "[A-Z].*[a-z]|[a-z].*[A-Z]") ? new("yt", id) : null;
        }
        return Regex.IsMatch(m.Groups["dm"].Value, "[0-9]") ? new("dm", m.Groups["dm"].Value) : null;
    }

    /// <summary>The .info.json yt-dlp writes next to a saved video (--write-info-json), if there is one.</summary>
    public static string? InfoJsonFor(string path)
    {
        try
        {
            var p = Path.ChangeExtension(path, ".info.json");
            return File.Exists(p) ? p : null;
        }
        catch (ArgumentException) { return null; }
    }

    static readonly Dictionary<string, VideoRef?> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> DeepDone = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The online video a saved file came from: the .info.json beside it, the "[id]" in its name, or the
    /// source address yt-dlp's --embed-metadata wrote into the file (searched near its start and end).
    /// </summary>
    public static VideoRef? FromFile(string path, bool deep = true)
    {
        lock (Cache) if (Cache.TryGetValue(path, out var known) && (known != null || !deep || DeepDone.Contains(path))) return known;
        VideoRef? found = null;
        if (InfoJsonFor(path) is { } info)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(info));
                var r = doc.RootElement;
                found = FromUrl(r.Str("webpage_url")) ?? (r.Str("extractor_key") switch
                {
                    "Youtube" => new VideoRef("yt", r.Str("id")),
                    "Dailymotion" => new VideoRef("dm", r.Str("id")),
                    _ => r.Str("webpage_url") is { Length: > 0 } page ? ForPage(page) : null,
                });
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
        found ??= FromName(path) ?? (deep ? FromEmbedded(path) : null);
        lock (Cache) { Cache[path] = found; if (deep) DeepDone.Add(path); }
        return found;
    }

    static VideoRef? FromEmbedded(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            const int span = 4 << 20;
            var buf = new byte[(int)Math.Min(span, f.Length)];
            foreach (var at in f.Length > span ? new[] { 0L, f.Length - span } : new[] { 0L })
            {
                f.Position = at;
                f.ReadExactly(buf);
                if (FromUrl(Encoding.Latin1.GetString(buf)) is { } v) return v;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }
}

/// <summary>What a streaming site says about one video.</summary>
public sealed class VideoInfo
{
    public required VideoRef Ref { get; init; }
    public string Title { get; init; } = "";
    public string Channel { get; init; } = "";
    public double Duration { get; init; }
    public string Thumbnail { get; init; } = "";
    public List<string> Tags { get; init; } = new();
    public List<string> Categories { get; init; } = new();
    public string Description { get; init; } = "";
    /// <summary>The license the site states, if any (e.g. "Creative Commons Attribution license (reuse allowed)").</summary>
    public string License { get; init; } = "";
    /// <summary>Views and likes (null = not given; a flat playlist read has views at most), upload day "yyyyMMdd".</summary>
    public long? Views { get; init; }
    public long? Likes { get; init; }
    public string Uploaded { get; init; } = "";
    /// <summary>Read from the video's own page (not a playlist entry): likes, upload day and tags are as complete as the site gives.</summary>
    public bool Full { get; set; }

    public static long? Num(JsonElement r, string name) =>
        r.ValueKind == JsonValueKind.Object && r.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt64(out var v) ? v : null;

    /// <summary>The #hashtags of the title and description, then the site's tags; lowercase, no duplicates.</summary>
    public List<string> Hashtags() =>
        HashRx.Matches(Title + " " + Description).Select(m => m.Groups[1].Value).Where(h => !h.All(char.IsDigit))
            .Concat(Tags).Select(t => t.Trim().ToLowerInvariant()).Where(t => t != "").Distinct().Take(40).ToList();

    public static VideoInfo FromYtDlp(JsonElement r, VideoRef? known = null)
    {
        var url = r.Str("webpage_url");
        if (url == "") url = r.Str("url");
        var vref = known ?? VideoRef.FromUrl(url) ?? new VideoRef(r.Str("ie_key") == "Dailymotion" || r.Str("extractor_key") == "Dailymotion" ? "dm" : "yt", r.Str("id"));
        var thumb = r.Str("thumbnail");
        if (thumb == "") thumb = r.Arr("thumbnails").Select(t => t.Str("url")).LastOrDefault(u => u != "") ?? "";
        return new VideoInfo
        {
            Ref = vref,
            Title = r.Str("title"),
            Channel = FirstOf(r.Str("channel"), r.Str("uploader"), r.Str("creator")),
            Duration = r.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0,
            Thumbnail = thumb,
            Tags = r.Arr("tags").Where(t => t.ValueKind == JsonValueKind.String).Select(t => t.GetString()!).ToList(),
            Categories = r.Arr("categories").Where(t => t.ValueKind == JsonValueKind.String).Select(t => t.GetString()!).ToList(),
            Description = r.Str("description"),
            License = r.Str("license"),
            Views = Num(r, "view_count"),
            Likes = Num(r, "like_count"),
            Uploaded = r.Str("upload_date"),
        };
    }

    static string FirstOf(params string[] s) => s.FirstOrDefault(x => x != "") ?? "";

    static readonly Regex HashRx = new(@"(?<![\p{L}\p{N}&/])#([\p{L}\p{N}_]{2,40})", RegexOptions.Compiled);

    /// <summary>Channel (ticked), category (ticked), #hashtags in the description (ticked), the site's own tags (not ticked).</summary>
    public List<TagSuggestion> TagSuggestions()
    {
        var list = new List<TagSuggestion>();
        if (Channel != "") TagText.Add(list, Channel, "Channel");
        foreach (var c in Categories) TagText.Add(list, c, "Genre", lower: true);
        foreach (Match m in HashRx.Matches(Description + " " + Title))
            if (!m.Groups[1].Value.All(char.IsDigit)) TagText.Add(list, m.Groups[1].Value, "Keyword", lower: true);
        foreach (var t in Tags.Take(40)) TagText.Add(list, t, "Keyword", lower: true, on: false);
        return list;
    }

    public string LengthText => SceneTags.Length((int)Math.Round(Duration));
}

/// <summary>Runs yt-dlp (beside tierp.exe, else on PATH) with Deno for YouTube's script checks.</summary>
public static class YtDlp
{
    static string? Beside(string exe)
    {
        foreach (var dir in new[] { AppContext.BaseDirectory, OnlineTools.UserDir, Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "lib") })
        {
            var p = Path.GetFullPath(Path.Combine(dir, exe));
            if (File.Exists(p)) return p;
        }
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try { var p = Path.Combine(dir.Trim('"'), exe); if (File.Exists(p)) return p; }
            catch (ArgumentException) { }
        }
        return null;
    }

    public static string? Path_ => _path ??= Beside("yt-dlp.exe");
    public static string? Deno => _deno ??= Beside("deno.exe");
    static string? _path, _deno;

    /// <summary>Look again (after the tools were downloaded).</summary>
    public static void Reset() { _path = _deno = null; _prepared = false; }

    /// <summary>Put yt-dlp's folder (and Deno's) first on this process's PATH, so mpv's yt-dlp finds Deno. Returns yt-dlp's path.</summary>
    public static string? Prepare()
    {
        if (_prepared) return Path_;
        _prepared = true;
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var exe in new[] { Deno, Path_ })
            if (exe != null && Path.GetDirectoryName(exe) is { } dir && !path.Split(';').Contains(dir, StringComparer.OrdinalIgnoreCase))
                path = dir + ";" + path;
        Environment.SetEnvironmentVariable("PATH", path);
        return Path_;
    }
    static bool _prepared;

    public static string? Missing => Path_ == null ? L.T("onlinevideo.Online video support is not installed (yt-dlp is", "Online video support is not installed (yt-dlp is missing).") : null;

    /// <summary>Run yt-dlp and return its standard output (JSON lines for -J / -j).</summary>
    public static async Task<string> Run(IEnumerable<string> args, CancellationToken ct)
    {
        var exe = Path_ ?? throw new InvalidOperationException(Missing);
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";
        foreach (var a in new[] { "--no-warnings", "--encoding", "utf-8", "--ignore-config" }) psi.ArgumentList.Add(a);
        if (Deno is { } deno) { psi.ArgumentList.Add("--js-runtimes"); psi.ArgumentList.Add("deno:" + deno); }
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("yt-dlp did not start");
        using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
        var outTask = p.StandardOutput.ReadToEndAsync(ct);
        var errTask = p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        var output = await outTask;
        var err = await errTask;
        if (p.ExitCode != 0 && output.Trim() is "" or "null")
        {
            var line = err.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("ERROR")) ?? err.Trim();
            line = Regex.Replace(line, @"^ERROR:\s*(\[[^\]]+\]\s*)?", "");
            throw new InvalidOperationException(line.Length > 200 ? line[..200] : line == "" ? L.T("onlinevideo.yt-dlp failed", "yt-dlp failed") : line);
        }
        return output;
    }

    static readonly Dictionary<string, VideoInfo> InfoCache = new();

    /// <summary>Full details of one video (title, channel, length, tags, cover).</summary>
    public static async Task<VideoInfo> Info(VideoRef v, CancellationToken ct)
    {
        lock (InfoCache) if (InfoCache.TryGetValue(v.Key, out var known)) return known;
        VideoInfo info;
        if (v.Site == "dm" && await Dailymotion.Info(v, ct) is { } dm) info = dm;
        else
        {
            var json = await Run(new[] { "-J", "--skip-download", "--no-playlist", v.Url }, ct);
            using var doc = JsonDocument.Parse(json);
            info = VideoInfo.FromYtDlp(doc.RootElement, v);
        }
        info.Full = true;
        lock (InfoCache) InfoCache[v.Key] = info;
        return info;
    }

    /// <summary>The videos of a playlist or channel address, without opening each one (fast).</summary>
    public static async Task<(string Title, List<VideoInfo> Videos)> Playlist(string url, CancellationToken ct, StreamingAccount? account = null)
    {
        var json = await Run((account?.Args() ?? Array.Empty<string>()).Concat(new[] { "-J", "--flat-playlist", url }), ct);
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var list = new List<VideoInfo>();
        Collect(r, list);
        if (list.Count == 0 && r.Str("id") != "" && !r.TryGetProperty("entries", out _)) list.Add(VideoInfo.FromYtDlp(r));
        return (r.Str("title"), list);
    }

    /// <summary>An account's own playlists (title, address).</summary>
    public static async Task<List<(string Title, string Url)>> Playlists(StreamingAccount account, CancellationToken ct)
    {
        var json = await Run(account.Args().Concat(new[] { "-J", "--flat-playlist", StreamingAccount.PlaylistsFeed }), ct);
        using var doc = JsonDocument.Parse(json);
        var list = new List<(string, string)>();
        foreach (var e in doc.RootElement.Arr("entries"))
            if (e.Str("url") is { Length: > 0 } u && u.Contains("list=")) list.Add((e.Str("title"), u));
        return list;
    }

    static void Collect(JsonElement r, List<VideoInfo> list)
    {
        foreach (var e in r.Arr("entries"))
        {
            if (e.TryGetProperty("entries", out _)) { Collect(e, list); continue; } // a channel's tabs (videos, shorts…)
            var url = e.Str("url");
            var v = VideoRef.FromUrl(url) ?? (e.Str("ie_key") switch
            {
                "Youtube" => new VideoRef("yt", e.Str("id")),
                "Dailymotion" => new VideoRef("dm", e.Str("id")),
                // Any other site: the entry's own address (a page or the video file itself).
                _ => url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? VideoRef.ForPage(url)
                    : e.Str("webpage_url") is { Length: > 0 } page ? VideoRef.ForPage(page) : null,
            });
            if (v == null || v.Id == "" || list.Any(x => x.Ref == v)) continue;
            list.Add(VideoInfo.FromYtDlp(e, v));
        }
    }

    /// <summary>
    /// Any web page: the video(s) yt-dlp finds there (its site support, or the generic finder for pages it
    /// doesn't know). One video comes back with its details; a page with several gives a list to pick from.
    /// </summary>
    public static async Task<(string Title, List<VideoInfo> Videos)> Page(string url, CancellationToken ct)
    {
        var json = await Run(new[] { "-J", "--flat-playlist", url }, ct);
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (!r.TryGetProperty("entries", out _))
        {
            var page = r.Str("webpage_url") is { Length: > 0 } w ? w : url;
            var v = VideoRef.FromUrl(page) ?? VideoRef.ForPage(page);
            return (r.Str("title"), new List<VideoInfo> { VideoInfo.FromYtDlp(r, v) });
        }
        var list = new List<VideoInfo>();
        Collect(r, list);
        return (r.Str("title"), list);
    }

    /// <summary>YouTube search (title words), without opening each hit.</summary>
    public static async Task<List<VideoInfo>> SearchYouTube(string words, int count, CancellationToken ct)
    {
        var json = await Run(new[] { "-J", "--flat-playlist", $"ytsearch{count}:{words}" }, ct);
        using var doc = JsonDocument.Parse(json);
        var list = new List<VideoInfo>();
        Collect(doc.RootElement, list);
        return list;
    }
}

/// <summary>Dailymotion's public API: no key, JSON.</summary>
static class Dailymotion
{
    const string Fields = "id,title,duration,tags,channel,owner.screenname,description,thumbnail_480_url,views_total,created_time";

    static VideoInfo From(JsonElement r) => new()
    {
        Ref = new VideoRef("dm", r.Str("id")),
        Title = r.Str("title"),
        Channel = r.Str("owner.screenname"),
        Duration = r.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0,
        Thumbnail = r.Str("thumbnail_480_url"),
        Tags = r.Arr("tags").Where(t => t.ValueKind == JsonValueKind.String).Select(t => t.GetString()!).ToList(),
        Categories = r.Str("channel") is { Length: > 0 } c ? new List<string> { c } : new(),
        Description = r.Str("description"),
        Views = VideoInfo.Num(r, "views_total"),
        Uploaded = VideoInfo.Num(r, "created_time") is { } ct && ct > 0 ? DateTimeOffset.FromUnixTimeSeconds(ct).UtcDateTime.ToString("yyyyMMdd") : "",
    };

    public static async Task<VideoInfo?> Info(VideoRef v, CancellationToken ct)
    {
        using var doc = await Http.GetJson(new HttpRequestMessage(HttpMethod.Get, $"https://api.dailymotion.com/video/{v.Id}?fields={Fields}"), ct);
        return doc == null || doc.RootElement.Str("id") == "" ? null : From(doc.RootElement);
    }

    public static async Task<List<VideoInfo>> Search(string words, CancellationToken ct)
    {
        using var doc = await Http.GetJson(new HttpRequestMessage(HttpMethod.Get,
            $"https://api.dailymotion.com/videos?search={Uri.EscapeDataString(words)}&fields={Fields}&limit=15"), ct);
        return doc?.RootElement.Arr("list").Select(From).ToList() ?? new();
    }
}

/// <summary>
/// Tag search for saved YouTube / Dailymotion videos and online items. A known video id (from the file's
/// .info.json, its "[id]" name or embedded source address) is an exact match; otherwise the file-name words
/// are searched on both sites and hits of the same length come first.
/// </summary>
public sealed class OnlineVideoProvider : ITagProvider
{
    public string Name => "YouTube / Dailymotion";
    public string? Unavailable => null;
    public string FilePath { get; set; } = "";
    public VideoRef? Known { get; set; }
    public TimeSpan? Length { get; set; }

    /// <summary>The box's default: the video's address when the file has one, else its name words without "[...]".</summary>
    public string QueryFor(string fileName) =>
        Known?.Url ?? SceneTags.QueryFor(Regex.Replace(Path.GetFileNameWithoutExtension(fileName), @"\s*\[[^\]]*\]", "") + ".x");

    LookupCandidate Candidate(VideoInfo v, bool exact)
    {
        bool sameLength = Length is { } len && v.Duration > 0 && Math.Abs(len.TotalSeconds - v.Duration) <= 2;
        return new LookupCandidate
        {
            Provider = this, Id = v.Ref.Key, Kind = v.Ref.Site, Title = v.Title == "" ? v.Ref.Url : v.Title, Exact = exact,
            Subtitle = string.Join(" · ", new[] { v.Ref.SiteName, v.Channel, v.LengthText, exact ? L.T("onlinevideo.same video", "same video") : sameLength ? L.T("onlinevideo.same length", "same length") : "" }.Where(x => x != "")),
            Tags = v.Tags.Count > 0 || v.Categories.Count > 0 || v.Description != "" ? v.TagSuggestions() : null,
        };
    }

    /// <summary>Offline details from a saved video's .info.json.</summary>
    static VideoInfo? FromInfoJson(string path, VideoRef v)
    {
        if (VideoRef.InfoJsonFor(path) is not { } info) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(info));
            return VideoInfo.FromYtDlp(doc.RootElement, v);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public async Task<List<LookupCandidate>> SearchAsync(string query, CancellationToken ct)
    {
        var list = new List<LookupCandidate>();
        var words = query.Trim();
        // An address (the box starts with the file's own when it has one) or a bare id is one exact video.
        if ((VideoRef.FromUrl(words) ?? (Known is { IsWeb: true } && words == Known.Url ? Known : null) ?? (Regex.IsMatch(words, @"^[A-Za-z0-9_-]{11}$|^x[0-9a-z]{4,9}$") ? VideoRef.FromName($"[{words}]") : null)) is { } v)
        {
            var info = (FilePath != "" && v == Known ? FromInfoJson(FilePath, v) : null) ?? await YtDlp.Info(v, ct);
            list.Add(Candidate(info, exact: true));
            return list;
        }
        if (words == "") return list;
        var errors = new List<string>();
        var found = new List<VideoInfo>();
        async Task Try(Func<Task<List<VideoInfo>>> f, string site)
        {
            try { found.AddRange(await f()); }
            catch (Exception ex) when (ex is not OperationCanceledException) { errors.Add($"{site}: {ex.Message}"); }
        }
        await Task.WhenAll(
            YtDlp.Missing == null ? Try(() => YtDlp.SearchYouTube(words, 12, ct), "YouTube") : Task.CompletedTask,
            Try(() => Dailymotion.Search(words, ct), "Dailymotion"));
        if (found.Count == 0 && errors.Count > 0) throw new InvalidOperationException(string.Join("; ", errors));
        var key = Rule34VideoProvider.Norm(words);
        list.AddRange(found.Where(f => list.All(x => x.Id != f.Ref.Key))
            .Select(f => (f, c: Candidate(f, exact: false)))
            .OrderBy(x => x.c.Subtitle.EndsWith(L.T("onlinevideo.same length", "same length")) ? 0 : 1)
            .ThenBy(x => Rule34VideoProvider.Norm(x.f.Title) == key ? 0 : 1)
            .Select(x => x.c));
        return list;
    }

    public async Task<List<TagSuggestion>> TagsAsync(LookupCandidate c, CancellationToken ct)
    {
        if (c.Tags != null) return c.Tags;
        var parts = c.Id.Split(':', 2);
        var info = await YtDlp.Info(Known?.Key == c.Id ? Known : new VideoRef(parts[0], parts[1]), ct);
        return c.Tags = info.TagSuggestions();
    }
}
