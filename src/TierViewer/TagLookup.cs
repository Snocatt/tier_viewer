using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>A tag offered by an online database, with the category it should land in.</summary>
public sealed record TagSuggestion(string Name, string Category, bool Checked = true);

/// <summary>One search hit. <see cref="Tags"/> is filled when the provider already has the details.</summary>
public sealed class LookupCandidate
{
    public required ITagProvider Provider { get; init; }
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    public string Kind { get; init; } = "";
    public List<TagSuggestion>? Tags { get; set; }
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
    public string Name => "Movies & TV (TMDB)";
    static string Key => Settings.Current.TmdbKey?.Trim() ?? "";
    public string? Unavailable => Key == "" ? "Add a free TMDB API key in Preferences → Tag search (themoviedb.org/settings/api)." : null;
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
                Provider = this, Id = code, Kind = "jav", Tags = tags,
                Title = title == "" ? code : $"{code}  {title}",
                Subtitle = string.Join(" · ", new[] { date.Length >= 4 ? date[..4] : "", maker }.Where(s => s != "")),
            },
        };
    }

    public Task<List<TagSuggestion>> TagsAsync(LookupCandidate c, CancellationToken ct) => Task.FromResult(c.Tags ?? new());
}
