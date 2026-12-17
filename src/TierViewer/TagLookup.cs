using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>A tag offered by an online database, with the category it should land in.</summary>
public sealed record TagSuggestion(string Name, string Category, bool Checked = true)
{
    /// <summary>The name the database used, when TagCleanup changed it.</summary>
    public string? Original { get; init; }
}

/// <summary>One search hit. <see cref="Tags"/> is filled when the provider already has the details.</summary>
public sealed class LookupCandidate
{
    public required ITagProvider Provider { get; init; }
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    public string Kind { get; init; } = "";
    public List<TagSuggestion>? Tags { get; set; }
    /// <summary>Certainly this file (hash, product code, or same title and length): tags are added without asking.</summary>
    public bool Exact { get; init; }
    public override string ToString() => Subtitle == "" ? Title : $"{Title}  ·  {Subtitle}";
}

/// <summary>An online database that turns a search into candidates, and a candidate into tags.</summary>
public interface ITagProvider
{
    string Name { get; }
    /// <summary>Why it can't search right now (e.g. no API key), or null.</summary>
    string? Unavailable { get; }
    Task<List<LookupCandidate>> SearchAsync(string query, CancellationToken ct);
    Task<List<TagSuggestion>> TagsAsync(LookupCandidate candidate, CancellationToken ct);
}

/// <summary>What a file name says: a JAV product code, or a title with an optional year / TV hint.</summary>
public sealed record ParsedName(string? Code, string Title, int? Year, bool Tv)
{
    static readonly Regex CodeRx = new(@"(?<![A-Za-z0-9])([A-Za-z]{2,6})[-_]?0*(\d{2,5})(?![0-9])", RegexOptions.Compiled);
    static readonly HashSet<string> NotCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "hdr", "dts", "ac", "dd", "ddp", "aac", "mp", "mpeg", "part", "cd", "disc", "vol", "ep", "season", "episode",
        "track", "hevc", "avc", "web", "rip", "dvd", "bd", "fhd", "uhd", "hd", "sd", "fps", "hz", "khz", "kbps", "bit", "ch",
    };
    static readonly Regex YearRx = new(@"(?<!\d)(19[2-9]\d|20[0-4]\d)(?!\d)", RegexOptions.Compiled);
    static readonly Regex TvRx = new(@"\b[Ss]\d{1,2}[Ee]\d{1,3}\b|\b\d{1,2}x\d{2}\b", RegexOptions.Compiled);
    static readonly Regex JunkRx = new(
        @"\b(2160p|1080p|1080i|720p|480p|4k|uhd|blu-?ray|bdrip|brrip|web-?dl|webrip|web|hdtv|dvdrip|remux|x26[45]|h\.?26[45]|hevc|10bit|hdr|proper|repack|extended|unrated|dubbed|subbed)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>"ABP-108" style code from any text, or null.</summary>
    public static string? FindCode(string text)
    {
        foreach (Match m in CodeRx.Matches(text))
        {
            var prefix = m.Groups[1].Value;
            if (NotCodes.Contains(prefix)) continue;
            return $"{prefix.ToUpperInvariant()}-{int.Parse(m.Groups[2].Value):000}";
        }
        return null;
    }

    public static ParsedName From(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        var code = FindCode(name);
        var text = Regex.Replace(name, @"\[[^\]]*\]", " ");      // [group] tags
        text = Regex.Replace(text, @"[._]+", " ");
        int cut = text.Length;
        int? year = null;
        bool tv = false;
        if (TvRx.Match(text) is { Success: true } t) { tv = true; cut = Math.Min(cut, t.Index); }
        // The last year after some title text ("2012" alone, or "Blade Runner 2049 2017", keeps its title).
        if (YearRx.Matches(text).LastOrDefault(y => y.Index > 0) is { } y) { year = int.Parse(y.Value); cut = Math.Min(cut, y.Index); }
        if (JunkRx.Match(text) is { Success: true } j && j.Index > 0) cut = Math.Min(cut, j.Index);
        var title = Regex.Replace(text[..cut], @"[\(\)\-–]+\s*$", " ");
        title = Regex.Replace(title, @"\s+", " ").Trim();
        return new ParsedName(code, title == "" ? name : title, year, tv);
    }
}

/// <summary>Shared HTTP client with an honest user agent.</summary>
static class Http
{
    public static readonly HttpClient Client = Make();

    static HttpClient Make()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(AppInfo.Id, "1.0"));
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return c;
    }

    /// <summary>GET JSON; null on 404. Other failures throw with a short message.</summary>
    public static async Task<JsonDocument?> GetJson(HttpRequestMessage req, CancellationToken ct)
    {
        using var res = await Client.SendAsync(req, ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;
        if (res.StatusCode == HttpStatusCode.Unauthorized) throw new InvalidOperationException("the API key was refused");
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"the site answered {(int)res.StatusCode} {res.ReasonPhrase}");
        var body = await res.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(body)) return null; // some sites answer "nothing found" with an empty body
        try { return JsonDocument.Parse(body); }
        catch (JsonException) { throw new InvalidOperationException("the site sent a page instead of data (maybe blocked)"); }
    }

    public static string Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    public static IEnumerable<JsonElement> Arr(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();

    public static JsonElement Obj(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;
}

static class TagText
{
    /// <summary>The form Library.AddTags stores: no commas, spaces as underscores.</summary>
    public static string Clean(string s, bool lower) =>
        string.Join("_", System.Text.RegularExpressions.Regex.Replace(lower ? s.ToLowerInvariant() : s, @"\s*/\s*", "/").Replace(",", " ").Replace("#", " ")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static void Add(List<TagSuggestion> list, string name, string category, bool lower = false, bool on = true)
    {
        var t = Clean(name, lower);
        if (t == "" || list.Any(x => string.Equals(x.Name, t, StringComparison.OrdinalIgnoreCase))) return;
        list.Add(new TagSuggestion(t, category, on));
    }
}

/// <summary>The Movie Database (themoviedb.org): movies and TV. Needs a free API key (v3 key or v4 read token).</summary>
public sealed class TmdbProvider : ITagProvider
{
    const string Base = "https://api.themoviedb.org/3/";
    public string Name => L.T("taglookup.Movies & TV (TMDB)", "Movies & TV (TMDB)");
    static string Key => Settings.Current.TmdbKey?.Trim() ?? "";
    public string? Unavailable => Key == "" ? L.T("taglookup.Add a free TMDB API key in Preferences → Tag sea", "Add a free TMDB API key in Preferences → Tag search (themoviedb.org/settings/api).") : null;
    public int? Year { get; set; }
    public bool TvHint { get; set; }

    static HttpRequestMessage Req(string path, string query)
    {
        var key = Key;
        bool bearer = key.StartsWith("eyJ", StringComparison.Ordinal); // v4 read access token (JWT)
        var url = Base + path + "?" + query + (bearer ? "" : "&api_key=" + Uri.EscapeDataString(key));
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (bearer) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return req;
    }

    public async Task<List<LookupCandidate>> SearchAsync(string query, CancellationToken ct)
    {
        using var doc = await Http.GetJson(Req("search/multi", "include_adult=false&language=en-US&page=1&query=" + Uri.EscapeDataString(query)), ct);
        var list = new List<(LookupCandidate C, int Score)>();
        if (doc == null) return new();
        int rank = 0;
        foreach (var r in doc.RootElement.Arr("results"))
        {
            var kind = r.Str("media_type");
            if (kind is not ("movie" or "tv")) continue;
            var title = kind == "movie" ? r.Str("title") : r.Str("name");
            var date = kind == "movie" ? r.Str("release_date") : r.Str("first_air_date");
            var year = date.Length >= 4 ? date[..4] : "";
            int score = rank++;
            if (Year is { } y && year == y.ToString()) score -= 100;      // the file name's year first
            if (TvHint && kind == "tv") score -= 50;
            list.Add((new LookupCandidate
            {
                Provider = this, Id = r.GetProperty("id").GetInt32().ToString(), Kind = kind, Title = title,
                Subtitle = string.Join(" · ", new[] { year, kind == "tv" ? "TV" : "Movie" }.Where(s => s != "")),
            }, score));
        }
        return list.OrderBy(x => x.Score).Select(x => x.C).ToList();
    }

    public async Task<List<TagSuggestion>> TagsAsync(LookupCandidate c, CancellationToken ct)
    {
        if (c.Tags != null) return c.Tags;
        using var doc = await Http.GetJson(Req($"{c.Kind}/{c.Id}", "language=en-US&append_to_response=credits,keywords"), ct);
        var tags = new List<TagSuggestion>();
        if (doc == null) return tags;
        var d = doc.RootElement;
        foreach (var g in d.Arr("genres")) TagText.Add(tags, g.Str("name"), "Genre", lower: true);
        if (d.Obj("belongs_to_collection").Str("name") is { Length: > 0 } coll) TagText.Add(tags, coll, "Series");
        foreach (var p in d.Obj("credits").Arr("cast").Take(6)) TagText.Add(tags, p.Str("name"), "Actor");
        foreach (var p in d.Arr("created_by")) TagText.Add(tags, p.Str("name"), "Director");
        foreach (var p in d.Obj("credits").Arr("crew").Where(p => p.Str("job") == "Director").Take(2)) TagText.Add(tags, p.Str("name"), "Director");
        foreach (var s in d.Arr("networks").Take(2)) TagText.Add(tags, s.Str("name"), "Studio");
        foreach (var s in d.Arr("production_companies").Take(2)) TagText.Add(tags, s.Str("name"), "Studio", on: false);
        // Movies list keywords under "keywords", TV under "results".
        var kw = d.Obj("keywords");
        foreach (var k in kw.Arr("keywords").Concat(kw.Arr("results")).Take(15)) TagText.Add(tags, k.Str("name"), "Keyword", lower: true, on: false);
        c.Tags = tags;
        return tags;
    }
}

/// <summary>R18.dev: JAV by product code (English names). Unofficial JSON, so kept behind this provider.</summary>
public sealed class R18DevProvider : ITagProvider
{
    public string Name => "JAV by code (R18.dev)";
    public string? Unavailable => null;

    public async Task<List<LookupCandidate>> SearchAsync(string query, CancellationToken ct)
    {
        if (ParsedName.FindCode(query) is not { } code) return new();
        var url = "https://r18.dev/videos/vod/movies/detail/-/dvd_id=" + Uri.EscapeDataString(code) + "/json";
        using var doc = await Http.GetJson(new HttpRequestMessage(HttpMethod.Get, url), ct);
        if (doc == null) return new();
        var d = doc.RootElement;
        var tags = new List<TagSuggestion>();
        foreach (var a in d.Arr("actresses")) TagText.Add(tags, a.Str("name"), "Actor");
        foreach (var g in d.Arr("categories"))
        {
            var n = g.Str("name");
            if (n is "Hi-Def" or "Exclusive Distribution" or "4K" or "Digital Mosaic") continue; // shop labels, not content
            TagText.Add(tags, n, "Genre", lower: true);
        }
        if (d.Obj("series").Str("name") is { Length: > 0 } series) TagText.Add(tags, series, "Series");
        var maker = d.Obj("maker").Str("name");
        if (maker != "") TagText.Add(tags, maker, "Studio");
        var label = d.Obj("label").Str("name");
        if (label != "" && !string.Equals(label, maker, StringComparison.OrdinalIgnoreCase)) TagText.Add(tags, label, "Label", on: false);
        if (d.Str("director") is { Length: > 0 } dir) TagText.Add(tags, dir, "Director", on: false);
        var title = d.Str("title");
        var date = d.Str("release_date");
        return new()
        {
            new LookupCandidate
            {
                Provider = this, Id = code, Kind = "jav", Tags = tags, Exact = true,
                Title = title == "" ? code : $"{code}  {title}",
                Subtitle = string.Join(" · ", new[] { date.Length >= 4 ? date[..4] : "", maker }.Where(s => s != "")),
            },
        };
    }

    public Task<List<TagSuggestion>> TagsAsync(LookupCandidate c, CancellationToken ct) => Task.FromResult(c.Tags ?? new());
}

/// <summary>
/// rule34.xxx (Gelbooru-style API, needs a free account's user id + API key). Boorus search by tags only,
/// so the query is tags: an md5 file name finds the exact post; otherwise artist / folder hints plus "video",
/// and hits with the playing video's resolution come first.
/// </summary>
public sealed class Rule34Provider : ITagProvider
{
    const string Base = "https://api.rule34.xxx/index.php?page=dapi&q=index&json=1";
    public string Name => L.T("taglookup.Rule34 videos (rule34.xxx)", "Rule34 videos (rule34.xxx)");
    // The site shows the credentials as "&api_key=…&user_id=…"; that whole line may be pasted into either box.
    static string Both => (Settings.Current.Rule34UserId ?? "") + "&" + (Settings.Current.Rule34ApiKey ?? "");
    static string Pick(string name, string? plain) =>
        Regex.Match(Both, name + @"=([^&\s]+)") is { Success: true } m ? m.Groups[1].Value : plain?.Trim() ?? "";
    static string User => Pick("user_id", Settings.Current.Rule34UserId);
    static string Key => Pick("api_key", Settings.Current.Rule34ApiKey);
    public string? Unavailable =>
        User == "" || Key == "" ? L.T("taglookup.Rule34 needs a free rule34.xxx account: add its", "Rule34 needs a free rule34.xxx account: add its user id and API key in Preferences → Tag search.")
        : !User.All(char.IsAsciiDigit) ? L.F("taglookup.The Rule34 user id is a number (shown as user_id", "The Rule34 user id is a number (shown as user_id= next to the API key), not the login name \"{0}\".", User)
        : null;
    /// <summary>The playing video's size, to rank exact matches first.</summary>
    public int Width { get; set; }
    public int Height { get; set; }
    static readonly Regex Md5Rx = new(@"(?<![0-9a-f])[0-9a-f]{32}(?![0-9a-f])", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static string Auth => "&user_id=" + Uri.EscapeDataString(User) + "&api_key=" + Uri.EscapeDataString(Key);

    static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "for", "of", "and", "in", "on", "to", "with", "by", "at", "from", "is", "my", "your", "video", "animation",
        "2160p", "1440p", "1080p", "720p", "480p", "4k", "60fps", "30fps", "hd", "uhd", "fhd", "sound", "mp4", "webm", "final", "full",
    };

    /// <summary>
    /// Default query for a file: md5:hash when the name is a hash, else words: Artist tags and folder first,
    /// then the file name's words (each word is matched to a real tag when searching).
    /// </summary>
    public static string QueryFor(string fileName, IEnumerable<string> hints)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        if (Md5Rx.Match(stem) is { Success: true } m) return "md5:" + m.Value.ToLowerInvariant();
        var words = hints.Select(h => TagText.Clean(h, lower: true))
            .Concat(Regex.Split(stem.ToLowerInvariant(), @"[\s\-_.\[\]\(\)]+"));
        return string.Join(" ", words.Where(Useful).Distinct().Take(8));
    }

    static bool Useful(string w) => w.Length > 1 && !StopWords.Contains(w) && !w.All(char.IsAsciiDigit);

    /// <summary>
    /// Boorus AND their tags, and file names rarely match tags exactly. So: an md5 or a query with booru syntax
    /// runs as typed; plain words are matched to real tags (autocomplete), then searched rarest first, dropping
    /// the commonest tag until something is found. Hits sharing more of the words rank higher.
    /// </summary>
    public async Task<List<LookupCandidate>> SearchAsync(string query, CancellationToken ct)
    {
        query = query.Trim();
        var words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(Useful).Distinct().ToList();
        bool raw = query.Contains(':') || query.Contains('*') || words.Any(w => w.StartsWith('-') || w.StartsWith('~'));
        if (raw || words.Count == 0) return await Posts(query, words, ct);

        var known = (await Task.WhenAll(words.Select(w => Resolve(w, words, ct)))).Where(t => t != null).Select(t => t!.Value)
            .DistinctBy(t => t.Tag).OrderBy(t => t.Count).ToList();
        // "suit" adds nothing once "zero_suit_samus" is in: drop tags whose words a longer tag already covers.
        known = known.Where(t => !known.Any(o => o.Tag != t.Tag && Parts(o.Tag).Length > Parts(t.Tag).Length && Parts(t.Tag).All(Parts(o.Tag).Contains))).ToList();
        if (known.Count == 0) throw new InvalidOperationException("none of these words is a rule34 tag; try the artist or character name");
        for (int k = known.Count; k >= 1; k--)
        {
            var found = await Posts(string.Join(" ", known.Take(k).Select(t => t.Tag)), words, ct);
            if (found.Count > 0) return found;
        }
        return new();
    }

    /// <summary>
    /// The tag a word stands for, with its post count (autocomplete needs no key). Autocomplete matches tag
    /// beginnings, so "samus" offers samus_aran, samus, samus_aran_(metroid)…: a tag counts when every part of it
    /// is one of the query's words, so file names split into words ("samus aran") still find "samus_aran".
    /// The tag covering the most words wins, then the most used.
    /// </summary>
    static string[] Parts(string tag) => tag.ToLowerInvariant().Split(new[] { '_', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);

    static async Task<(string Tag, int Count)?> Resolve(string word, List<string> words, CancellationToken ct)
    {
        try
        {
            using var doc = await Http.GetJson(new HttpRequestMessage(HttpMethod.Get, "https://api.rule34.xxx/autocomplete.php?q=" + Uri.EscapeDataString(word)), ct);
            if (doc?.RootElement.ValueKind != JsonValueKind.Array) return null;
            (string Tag, int Count, int Parts)? best = null;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                var tag = e.Str("value");
                var parts = Parts(tag);
                if (!parts.Contains(word) || !parts.All(p => words.Contains(p) || (p.Length <= 3 && StopWords.Contains(p)))) continue;
                int count = Regex.Match(e.Str("label"), @"\((\d+)\)\s*$") is { Success: true } c ? int.Parse(c.Groups[1].Value) : int.MaxValue;
                if (best is not { } b || parts.Length > b.Parts || (parts.Length == b.Parts && count > b.Count)) best = (tag, count, parts.Length);
            }
            return best is { } r ? (r.Tag, r.Count) : null;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { }
        return null;
    }

    async Task<List<LookupCandidate>> Posts(string tagQuery, List<string> words, CancellationToken ct)
    {
        var url = Base + "&s=post&limit=100&fields=tag_info&tags=" + Uri.EscapeDataString(tagQuery) + Auth;
        using var doc = await Http.GetJson(new HttpRequestMessage(HttpMethod.Get, url), ct);
        var list = new List<(LookupCandidate C, int Rank)>();
        if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            // Errors come back as a JSON string ("Missing authentication…").
            if (doc?.RootElement.ValueKind == JsonValueKind.String) throw new InvalidOperationException(doc.RootElement.GetString());
            return new();
        }
        int i = 0;
        foreach (var p in doc.RootElement.EnumerateArray())
        {
            int w = Int(p, "width"), h = Int(p, "height");
            var file = p.Str("image");
            var ext = Path.GetExtension(file).ToLowerInvariant();
            bool video = ext is ".mp4" or ".webm" or ".mkv" or ".mov";
            bool sameSize = Width > 0 && w == Width && h == Height;
            var postTags = p.Str("tags") + " " + p.Str("source"); // the source is often the original title or link
            int shared = words.Count(x => postTags.Contains(x, StringComparison.OrdinalIgnoreCase));
            // More shared words first, then same size, then videos before pictures.
            int rank = i++ - shared * 10000 + (sameSize ? -1000 : 0) + (video ? 0 : 500);
            var tags = PostTags(p);
            list.Add((new LookupCandidate
            {
                Provider = this, Id = Int(p, "id").ToString(), Kind = "r34", Exact = tagQuery.StartsWith("md5:", StringComparison.OrdinalIgnoreCase),
                Title = $"#{Int(p, "id")}  " + string.Join(" ", tags.Where(t => t.Checked).Select(t => t.Name).DefaultIfEmpty(p.Str("tags")).Take(5)),
                Subtitle = string.Join(" · ", new[] { w > 0 ? $"{w}×{h}" : "", sameSize ? L.T("taglookup.same size", "same size") : "",
                    $"score {Int(p, "score")}", ext.TrimStart('.') }.Where(s => s != "")),
                Tags = tags,
            }, rank));
        }
        return list.OrderBy(x => x.Rank).Select(x => x.C).ToList();
    }

    static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.Number ? v.GetInt32() : int.TryParse(v.GetString(), out var n) ? n : 0 : 0;

    /// <summary>
    /// Tags by type from "fields=tag_info": artist, copyright (→ Series) and character are ticked; general tags
    /// are offered unticked; metadata (video, sound, highres…) is left out.
    /// </summary>
    static List<TagSuggestion> PostTags(JsonElement p)
    {
        var info = p.Arr("tag_info").Select(t => (Tag: t.Str("tag"), Type: t.Str("type"))).Where(t => t.Tag != "").ToList();
        if (info.Count == 0) info = p.Str("tags").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => (t, "tag")).ToList();
        var tags = new List<TagSuggestion>();
        foreach (var (type, cat, on) in new[] { ("artist", "Artist", true), ("copyright", "Series", true), ("character", "Character", true), ("tag", "Genre", false) })
            foreach (var t in info.Where(t => t.Type == type || (type == "tag" && t.Type is not ("artist" or "copyright" or "character" or "metadata"))))
                if (t.Tag != "tagme") tags.Add(new TagSuggestion(t.Tag, cat, on));
        return tags;
    }

    public Task<List<TagSuggestion>> TagsAsync(LookupCandidate c, CancellationToken ct) => Task.FromResult(c.Tags ?? new());
}

/// <summary>
/// rule34video.com: no API, so this reads its public pages (kept in this one class so a site change is a
/// one-place fix). The search matches video titles, which often carry the file name; hits whose length is
/// within a few seconds of the playing file, and that share more words with the query, come first.
/// Tags come from the video page's player settings (video_tags / video_models / video_categories).
/// </summary>
public sealed class Rule34VideoProvider : ITagProvider
{
    const string Site = "https://rule34video.com/";
    public string Name => L.T("taglookup.Rule34video (title + length)", "Rule34video (title + length)");
    public string? Unavailable => null;
    /// <summary>The playing file's length, to rank hits of the same length first.</summary>
    public TimeSpan? Length { get; set; }
    /// <summary>The file name as letters and digits (see <see cref="Norm"/>), to spot a video with the same title.</summary>
    public string FileKey { get; set; } = "";
    public static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}]+", "");

    static readonly Regex Card = new(
        @"data-video-card-id=""(?<id>\d+)"".*?href=""(?<url>https://rule34video\.com/video/[^""]+)"".*?<div class=""time"">(?<time>[\d:]+)</div>.*?<div class=""thumb_title"">(?<title>[^<]*)",
        RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>Default query: the file name's words, without resolution and similar noise.</summary>
    public static string QueryFor(string fileName) =>
        string.Join(" ", Regex.Split(Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant(), @"[\s\-_.\[\]\(\)]+")
            .Where(w => w.Length > 0 && !Regex.IsMatch(w, @"^(\d{3,4}p|4k|\d+fps|hd|uhd|fhd|sound|mp4|webm)$")).Take(10));

    // The site sits behind DDoS-Guard, which answers 403 "Access denied." to an address that sent too many
    // requests in a short time (batch lookups used to do this) and keeps refusing it for a while. So: pages are
    // cached for the run, requests are spaced out, and after a refusal we stop asking until a cool-down ends
    // instead of hammering the site (which only makes the block last longer).
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly Dictionary<string, string> Pages = new();
    static readonly TimeSpan Gap = TimeSpan.FromSeconds(2);
    static DateTime lastRequest, blockedUntil;
    static TimeSpan coolDown = TimeSpan.FromMinutes(10);

    /// <summary>True while the site is refusing lookups (the search window then falls back to rule34.xxx).</summary>
    public static bool Blocked => DateTime.UtcNow < blockedUntil;

    static string BlockedMessage() =>
        L.F("taglookup.the site is refusing lookups for a while (too ma", "the site is refusing lookups for a while (too many in a short time); try again after {0:HH:mm}", blockedUntil.ToLocalTime());

    static async Task<string> Get(string url, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            if (Pages.TryGetValue(url, out var cached)) return cached;
            if (DateTime.UtcNow < blockedUntil) throw new InvalidOperationException(BlockedMessage());
            var wait = lastRequest + Gap - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.ParseAdd("text/html"); // these are pages, not the shared client's JSON
            using var res = await Http.Client.SendAsync(req, ct);
            lastRequest = DateTime.UtcNow;
            if (res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                var retry = res.Headers.RetryAfter?.Delta;
                blockedUntil = DateTime.UtcNow + (retry is { } r && r > coolDown ? r : coolDown);
                coolDown = TimeSpan.FromMinutes(Math.Min(coolDown.TotalMinutes * 2, 60)); // longer each time it repeats
                throw new InvalidOperationException(BlockedMessage());
            }
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"the site answered {(int)res.StatusCode} {res.ReasonPhrase}");
            var html = await res.Content.ReadAsStringAsync(ct);
            coolDown = TimeSpan.FromMinutes(10);
            if (Pages.Count > 300) Pages.Clear();
            Pages[url] = html;
            return html;
        }
        finally { Gate.Release(); }
    }

    static TimeSpan? ParseTime(string s)
    {
        var parts = s.Split(':').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        int secs = parts.Aggregate(0, (acc, n) => acc * 60 + n);
        return parts.Length > 0 ? TimeSpan.FromSeconds(secs) : null;
    }

    public async Task<List<LookupCandidate>> SearchAsync(string query, CancellationToken ct)
    {
        var words = query.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => Regex.Replace(w, @"[^\p{L}\p{N}]+", "")).Where(w => w != "").ToList();
        if (words.Count == 0) return new();
        var slug = Uri.EscapeDataString(string.Join("-", words));
        var hits = new Dictionary<string, (LookupCandidate C, double Rank)>();
        for (int page = 1; page <= 2; page++)
        {
            var html = await Get(Site + "search/" + slug + "/" + (page > 1 ? "?from_videos=" + page : ""), ct);
            int before = hits.Count;
            foreach (Match m in Card.Matches(html))
            {
                var id = m.Groups["id"].Value;
                if (hits.ContainsKey(id)) continue;
                var title = WebUtility.HtmlDecode(m.Groups["title"].Value).Trim();
                var time = ParseTime(m.Groups["time"].Value);
                int shared = words.Count(w => title.Contains(w, StringComparison.OrdinalIgnoreCase));
                double diff = Length is { } len && time is { } t ? Math.Abs((len - t).TotalSeconds) : double.MaxValue;
                bool sameLength = diff <= 3;
                bool sameTitle = FileKey != "" && (Norm(title) == FileKey || Norm(Regex.Replace(title, @"\[[^\]]*\]", "")) == FileKey);
                bool exact = sameTitle && (Length == null || sameLength);
                // Same title and length first, then same length, then shared words, then the site's own order.
                double rank = hits.Count - shared * 100 - (sameLength ? 10000 : diff <= 15 ? 2000 : 0) - (sameTitle ? 20000 : 0) - (exact ? 50000 : 0);
                hits[id] = (new LookupCandidate
                {
                    Provider = this, Id = m.Groups["url"].Value, Kind = "r34v", Title = title, Exact = exact,
                    Subtitle = string.Join(" · ", new[] { m.Groups["time"].Value, sameTitle ? L.T("taglookup.same title", "same title") : "", sameLength ? L.T("taglookup.same length", "same length") : "" }.Where(s => s != "")),
                }, rank);
            }
            if (hits.Count - before < 24) break; // last page
            if (hits.Values.Any(h => h.C.Exact)) break; // found it: spare the site a second page
        }
        return hits.Values.OrderBy(h => h.Rank).Select(h => h.C).ToList();
    }

    public async Task<List<TagSuggestion>> TagsAsync(LookupCandidate c, CancellationToken ct)
    {
        if (c.Tags != null) return c.Tags;
        var html = await Get(c.Id, ct);
        string Field(string name) => Regex.Match(html, name + @":\s*'([^']*)'") is { Success: true } m ? WebUtility.HtmlDecode(m.Groups[1].Value) : "";
        IEnumerable<string> List(string name) => Field(name).Split(',').Select(s => s.Trim()).Where(s => s != "");
        var tags = new List<TagSuggestion>();
        foreach (var a in List("video_models")) TagText.Add(tags, a, "Artist");
        foreach (var t in List("video_tags"))
        {
            // "samus aran (metroid)" is a character from a series.
            if (Regex.Match(t, @"^(.+?)\s*\(([^)]+)\)$") is { Success: true } ch)
            {
                TagText.Add(tags, t, "Character", lower: true);
                TagText.Add(tags, ch.Groups[2].Value, "Series", lower: true);
            }
        }
        foreach (var cat in List("video_categories")) TagText.Add(tags, cat, "Category", lower: true);
        foreach (var t in List("video_tags"))
            if (!t.EndsWith(')') && t is not ("sound" or "music" or "no sound"))
                TagText.Add(tags, t, "Genre", lower: true, on: false);
        c.Tags = tags;
        return tags;
    }
}

/// <summary>OpenSubtitles-style hash (size + 64-bit sums of the first and last 64 KB): what StashDB calls OSHASH.</summary>
public static class OsHash
{
    static readonly Dictionary<string, string?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string? Of(string path)
    {
        lock (Cache) if (Cache.TryGetValue(path, out var known)) return known;
        string? hash = null;
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            const int chunk = 64 * 1024;
            if (f.Length >= chunk)
            {
                ulong sum = (ulong)f.Length;
                var buf = new byte[chunk];
                foreach (var at in new[] { 0L, f.Length - chunk })
                {
                    f.Position = at;
                    f.ReadExactly(buf);
                    for (int i = 0; i < chunk; i += 8) unchecked { sum += BitConverter.ToUInt64(buf, i); }
                }
                hash = sum.ToString("x16");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        lock (Cache) Cache[path] = hash;
        return hash;
    }
}

/// <summary>Shared tag mapping for scene databases: performers, studio (and its network), tags.</summary>
static class SceneTags
{
    public static List<TagSuggestion> Build(IEnumerable<string> performers, string studio, string network, IEnumerable<string> tags)
    {
        var list = new List<TagSuggestion>();
        foreach (var p in performers) TagText.Add(list, p, "Actor");
        if (studio != "") TagText.Add(list, studio, "Studio");
        if (network != "" && !string.Equals(network, studio, StringComparison.OrdinalIgnoreCase)) TagText.Add(list, network, "Studio", on: false);
        foreach (var t in tags) TagText.Add(list, t, "Genre", lower: true, on: false);
        return list;
    }

    public static string Year(string date) => date.Length >= 4 ? date[..4] : "";

    public static string Length(int seconds) => seconds > 0 ? TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss") : "";

    /// <summary>The query a scene database gets by default: the file name with separators as spaces.</summary>
    public static string QueryFor(string fileName) =>
        Regex.Replace(Path.GetFileNameWithoutExtension(fileName), @"[._\-\[\]\(\)]+", " ").Trim();
}

/// <summary>
/// StashDB (stashdb.org, GraphQL, free account API key): Western scenes. The file's OSHASH finds the exact
/// scene; otherwise a text search on the title words.
/// </summary>
public sealed class StashDbProvider : ITagProvider
{
    const string Url = "https://stashdb.org/graphql";
    public string Name => L.T("taglookup.Western scenes (StashDB)", "Western scenes (StashDB)");
    static string Key => Settings.Current.StashDbKey?.Trim() ?? "";
    public string? Unavailable => Key == "" ? L.T("taglookup.StashDB needs a free account: stashdb.org → your", "StashDB needs a free account: stashdb.org → your profile → API key, then Preferences → Tag search.") : null;
    public string FilePath { get; set; } = "";
    public TimeSpan? Length { get; set; }

    const string SceneFields = "id title release_date duration studio { name parent { name } } performers { performer { name } } tags { name }";

    async Task<JsonDocument?> Query(string query, object variables, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, Url)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { query, variables }), System.Text.Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("ApiKey", Key);
        var doc = await Http.GetJson(req, ct);
        if (doc != null && doc.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
        {
            var msg = errors[0].Str("message");
            doc.Dispose();
            throw new InvalidOperationException(msg == "not authorized" ? L.T("taglookup.the API key was refused", "the API key was refused") : msg);
        }
        return doc;
    }

    LookupCandidate Candidate(JsonElement s, bool exact)
    {
        var studio = s.Obj("studio");
        int secs = s.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : 0;
        bool sameLength = Length is { } len && secs > 0 && Math.Abs(len.TotalSeconds - secs) <= 3;
        return new LookupCandidate
        {
            Provider = this, Id = s.Str("id"), Kind = "stash", Exact = exact, Title = s.Str("title"),
            Subtitle = string.Join(" · ", new[] { studio.Str("name"), SceneTags.Year(s.Str("release_date")), SceneTags.Length(secs),
                exact ? L.T("taglookup.same file", "same file") : sameLength ? L.T("taglookup.same length", "same length") : "" }.Where(x => x != "")),
            Tags = SceneTags.Build(s.Arr("performers").Select(p => p.Obj("performer").Str("name")), studio.Str("name"),
                studio.Obj("parent").Str("name"), s.Arr("tags").Select(t => t.Str("name"))),
        };
    }

    public async Task<List<LookupCandidate>> SearchAsync(string query, CancellationToken ct)
    {
        var list = new List<LookupCandidate>();
        if (FilePath != "" && await Task.Run(() => OsHash.Of(FilePath), ct) is { } hash)
        {
            using var doc = await Query($"query($f: [[FingerprintQueryInput!]!]!) {{ findScenesBySceneFingerprints(fingerprints: $f) {{ {SceneFields} }} }}",
                new { f = new[] { new[] { new { hash, algorithm = "OSHASH" } } } }, ct);
            foreach (var group in doc?.RootElement.Obj("data").Arr("findScenesBySceneFingerprints") ?? Enumerable.Empty<JsonElement>())
                if (group.ValueKind == JsonValueKind.Array)
                    foreach (var s in group.EnumerateArray()) list.Add(Candidate(s, exact: true));
        }
        if (query.Trim() != "")
        {
            using var doc = await Query($"query($t: String!) {{ searchScenes(term: $t, limit: 30) {{ scenes {{ {SceneFields} }} }} }}", new { t = query.Trim() }, ct);
            var found = (doc?.RootElement.Obj("data").Obj("searchScenes").Arr("scenes") ?? Enumerable.Empty<JsonElement>())
                .Select(s => Candidate(s, exact: false)).Where(c => list.All(x => x.Id != c.Id)).ToList();
            // Same length first, then the site's order.
            list.AddRange(found.OrderBy(c => c.Subtitle.EndsWith(L.T("taglookup.same length", "same length")) ? 0 : 1));
        }
        return list;
    }

    public Task<List<TagSuggestion>> TagsAsync(LookupCandidate c, CancellationToken ct) => Task.FromResult(c.Tags ?? new());
}
