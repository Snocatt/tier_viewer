using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>
/// Online tag lookup for comics (image viewer slice 12) and anime: E-Hentai (gallery API, with hitomi.la and nhentai
/// numbers resolved to a title first), AniList (anime and manga) and MangaDex (metadata only). Only titles and tags
/// are read; no page images are ever fetched.
/// </summary>
public static class ComicRefs
{
    static readonly Regex EhUrl = new(@"e[x-]hentai\.org/g/(\d+)/([0-9a-f]{10})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex NhUrl = new(@"nhentai\.net/g/(\d{1,7})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex HiUrl = new(@"hitomi\.la/\S*?(\d{3,9})\.html", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex NhMark = new(@"(?<![a-z])(?:nhentai|nh)[\s#:_\-]*(\d{1,7})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex HiMark = new(@"(?<![a-z])hitomi(?:\.la)?[\s#:_\-]*(\d{3,9})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A gallery number in a volume's name or info files, as the query the E-Hentai source understands:
    /// "https://e-hentai.org/g/gid/token/", "nhentai:123" or "hitomi:123". <paramref name="guessed"/>: only a bare number
    /// as the whole name (≤ 6 digits nhentai, longer hitomi), trusted only when the page count agrees.</summary>
    public static string? Find(MediaItem item, out bool guessed)
    {
        guessed = false;
        var name = Path.GetFileNameWithoutExtension(item.Name);
        foreach (var text in new[] { name }.Concat(ComicTags.InfoTexts(item)))
        {
            if (EhUrl.Match(text) is { Success: true } e) return $"https://e-hentai.org/g/{e.Groups[1].Value}/{e.Groups[2].Value}/";
            if (FromJson(text) is { } j) return j;
            if (NhUrl.Match(text) is { Success: true } n) return "nhentai:" + n.Groups[1].Value;
            if (HiUrl.Match(text) is { Success: true } h) return "hitomi:" + h.Groups[1].Value;
            if (NhMark.Match(text) is { Success: true } nm) return "nhentai:" + nm.Groups[1].Value;
            if (HiMark.Match(text) is { Success: true } hm) return "hitomi:" + hm.Groups[1].Value;
        }
        if (Regex.IsMatch(name, @"^\d{3,9}$"))
        {
            guessed = true;
            return (name.Length <= 6 ? "nhentai:" : "hitomi:") + name.TrimStart('0');
        }
        return null;
    }

    /// <summary>gallery-dl info.json: {"category": "exhentai", "gid": 1, "token": "…"} or {"category": "nhentai", "gallery_id": 1}.</summary>
    static string? FromJson(string text)
    {
        if (!text.TrimStart().StartsWith('{')) return null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var r = doc.RootElement;
            string Num(string n) => r.TryGetProperty(n, out var v) ? v.ValueKind == JsonValueKind.Number ? v.GetRawText() : v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "" : "";
            var cat = r.Str("category").ToLowerInvariant();
            if (Num("gid") is { Length: > 0 } gid && r.Str("token") is { Length: 10 } token) return $"https://e-hentai.org/g/{gid}/{token}/";
            if (Num("gallery_id") is { Length: > 0 } id && Regex.IsMatch(id, @"^\d+$"))
                return cat == "nhentai" ? "nhentai:" + id : cat == "hitomi" ? "hitomi:" + id : null;
        }
        catch (JsonException) { }
        return null;
    }

    static readonly Regex VolumeWords = new(@"(?:\b(?:v|vol|volume|ch|chapter|c|#)\.?\s*\d+(?:\.\d+)?\b|第\s*\d+\s*[巻卷話话]|\d+\s*권|\s-\s*\d+\s*$|\s\d{1,3}\s*$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The title words of a comic name: "(Event) [Circle (Artist)] Title (Original) [Lang]" → "Title";
    /// "Series v03" → "Series".</summary>
    public static string Title(string name)
    {
        name = Path.GetFileNameWithoutExtension(name);
        var t = Regex.Replace(name, @"\[[^\]]*\]|\([^)]*\)|\{[^}]*\}|【[^】]*】", " ");
        t = Regex.Replace(t, @"[_]+", " ");
        t = VolumeWords.Replace(t, " ");
        t = Regex.Replace(t, @"\s+", " ").Trim(' ', '-', '–', '~');
        return t == "" ? name : t;
    }

    /// <summary>A name that is a volume or chapter of something ("Title v03", "第3巻", "03").</summary>
    public static bool IsVolumeName(string name)
    {
        name = Path.GetFileNameWithoutExtension(name);
        return VolumeWords.IsMatch(name) || Regex.IsMatch(name, @"^[\s\d._\-#]*$");
    }

    /// <summary>Letters and digits only, lowercased: for comparing titles.</summary>
    public static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}]+", "");

    /// <summary>A gallery title without the trailing [language] [translator] {…} groups.</summary>
    public static string Core(string title)
    {
        var t = title.Trim();
        while (Regex.Match(t, @"\s*(\[[^\]]*\]|\{[^}]*\})\s*$") is { Success: true } m && m.Index > 0) t = t[..m.Index].TrimEnd();
        return t;
    }

    /// <summary>A gallery's namespaced tag in a Tier Player category; null drops it. Plain content tags are offered unticked.</summary>
    public static void AddTag(List<TagSuggestion> list, string ns, string value)
    {
        value = value.Trim();
        if (value == "") return;
        switch (ns.ToLowerInvariant())
        {
            case "artist": TagText.Add(list, value, "Artist"); break;
            case "group": TagText.Add(list, value, "Circle"); break;
            case "parody" or "series": if (value != "original") TagText.Add(list, value, "Series"); break;
            case "character": TagText.Add(list, value, "Character"); break;
            case "language": if (value is not ("translated" or "rewrite" or "speechless" or "text cleaned")) TagText.Add(list, value, "Language"); break;
            case "category" or "type": TagText.Add(list, value, "Format", lower: true, on: false); break;
            case "reclass" or "cosplayer" or "uploader" or "temp": break;
            default: TagText.Add(list, value, "Content", on: false); break; // female, male, mixed, other, tag
        }
    }
}

/// <summary>A gallery read from hitomi.la or nhentai: only used to find the same gallery on E-Hentai.</summary>
sealed record GallerySource(string Site, string Id, string Title, string JapaneseTitle, string Language, int Pages, List<TagSuggestion> Tags);

/// <summary>E-Hentai galleries: the gallery API (gdata) for exact ids, the public search page for titles (only gallery
/// ids are taken from it). hitomi.la and nhentai numbers are turned into a title there first.</summary>
public sealed class EHentaiProvider : ITagProvider
{
    public string Name => L.T("lookup.eh", "Doujinshi (E-Hentai)");
    public string? Unavailable => null;
    /// <summary>The volume's page count, when known: same title and page count is an exact match.</summary>
    public int? Pages { get; set; }
    /// <summary>The query's number came from a bare-number name: trusted only if that gallery's page count agrees.</summary>
    public bool Guessed { get; set; }

    static readonly Regex GalleryUrl = new(@"e[x-]hentai\.org/g/(\d+)/([0-9a-f]{10})", RegexOptions.IgnoreCase);
    static readonly Regex Ref = new(@"^\s*(nhentai|hitomi)\s*:\s*(\d+)\s*$", RegexOptions.IgnoreCase);
    const double Spacing = 2.0; // E-Hentai asks for a pause after a few quick requests

    public async Task<List<LookupCandidate>> SearchAsync(string query, CancellationToken ct)
    {
        if (GalleryUrl.Match(query) is { Success: true } g)
        {
            var one = await Gdata(new[] { (g.Groups[1].Value, g.Groups[2].Value) }, ct);
            return one.Select(c => Make(c, exact: true)).ToList();
        }
        if (Ref.Match(query) is { Success: true } r)
        {
            var id = r.Groups[2].Value;
            var src = r.Groups[1].Value.Equals("nhentai", StringComparison.OrdinalIgnoreCase) ? await Nhentai(id, ct) : await Hitomi(id, ct);
            if (src == null) return new();
            var own = new LookupCandidate
            {
                Provider = this, Id = src.Site + ":" + id, Title = src.Title, Kind = "comic", Tags = src.Tags,
                Subtitle = $"{src.Site} · " + L.F("lookup.pages", "{0} p", src.Pages),
            };
            // A bare-number name whose page count disagrees is someone else's gallery: show it, but match nothing.
            if (Guessed && Pages is { } p && p != src.Pages) return new() { own };
            var hits = await Search(Core(src.Title), ct);
            if (hits.Count == 0 && src.JapaneseTitle != "") hits = await Search(Core(src.JapaneseTitle), ct);
            var key = ComicRefs.Norm(Core(src.Title));
            var jkey = ComicRefs.Norm(Core(src.JapaneseTitle));
            bool Same(Gallery x) => (ComicRefs.Norm(Core(x.Title)) == key || jkey != "" && ComicRefs.Norm(Core(x.Jpn)) == jkey)
                                    && (src.Language == "" || x.Language == src.Language);
            var same = hits.Where(Same).ToList();
            // Several copies with the same title and language: the one with the same page count, if only one has it.
            if (same.Count > 1 && same.Count(x => x.Pages == src.Pages) == 1) same = same.Where(x => x.Pages == src.Pages).ToList();
            var list = hits.OrderByDescending(Same).ThenBy(x => Math.Abs(x.Pages - src.Pages))
                .Select(x => Make(x, exact: same.Count == 1 && same[0] == x)).ToList();
            list.Add(own); // its own tags, in case E-Hentai has no copy
            return list;
        }
        var found = await Search(query, ct);
        var qkey = ComicRefs.Norm(Core(query));
        bool Close(Gallery x) => ComicRefs.Norm(ComicRefs.Title(x.Title)) == qkey || ComicRefs.Norm(Core(x.Title)) == qkey
                                 || ComicRefs.Norm(ComicRefs.Title(x.Jpn)) == qkey;
        bool SamePages(Gallery x) => Pages is { } n && x.Pages == n;
        var exact = found.Where(x => Close(x) && SamePages(x)).ToList();
        return found.OrderByDescending(x => Close(x) && SamePages(x)).ThenByDescending(Close).ThenByDescending(SamePages)
            .Select(x => Make(x, exact: exact.Count == 1 && exact[0] == x)).ToList();
    }

    public Task<List<TagSuggestion>> TagsAsync(LookupCandidate c, CancellationToken ct) => Task.FromResult(c.Tags ?? new());

    static string Core(string t) => ComicRefs.Core(t);

    sealed record Gallery(string Gid, string Token, string Title, string Jpn, string Category, int Pages, string Language, List<TagSuggestion> Tags);

    LookupCandidate Make(Gallery g, bool exact) => new()
    {
        Provider = this, Id = g.Gid + "/" + g.Token, Title = g.Title, Kind = "comic", Tags = g.Tags, Exact = exact,
        Subtitle = string.Join(" · ", new[] { g.Category, L.F("lookup.pages", "{0} p", g.Pages), g.Jpn != g.Title ? g.Jpn : "" }.Where(s => s != "")),
    };

    /// <summary>Title search: the first ten galleries of the public search page, details from the API.</summary>
    async Task<List<Gallery>> Search(string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return new();
        // E-Hentai sends its listing with 451 where a country requires age checks; the gallery ids in it are all we read.
        var page = await PoliteHttp.Text("https://e-hentai.org/?f_search=" + Uri.EscapeDataString(text.Trim()), ct, Spacing, null,
            (HttpStatusCode)451);
        if (page == null) return new();
        var ids = GalleryUrl.Matches(page).Select(m => (m.Groups[1].Value, m.Groups[2].Value)).Distinct().Take(10).ToArray();
        return ids.Length == 0 ? new() : await Gdata(ids, ct);
    }

    async Task<List<Gallery>> Gdata((string Gid, string Token)[] ids, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new { method = "gdata", gidlist = ids.Select(i => new object[] { long.Parse(i.Gid), i.Token }), @namespace = 1 });
        var text = await PoliteHttp.Text("https://api.e-hentai.org/api.php", ct, Spacing, body);
        var list = new List<Gallery>();
        if (text == null) return list;
        using var doc = JsonDocument.Parse(text);
        foreach (var g in doc.RootElement.Arr("gmetadata"))
        {
            if (g.TryGetProperty("error", out _)) continue;
            var tags = new List<TagSuggestion>();
            string lang = "";
            foreach (var t in g.Arr("tags"))
            {
                var s = t.GetString() ?? "";
                int c = s.IndexOf(':');
                var (ns, v) = c > 0 ? (s[..c], s[(c + 1)..]) : ("tag", s);
                if (ns == "language" && v is not ("translated" or "rewrite")) lang = v;
                ComicRefs.AddTag(tags, ns, v);
            }
            var cat = g.Str("category");
            ComicRefs.AddTag(tags, "category", cat);
            int.TryParse(g.Str("filecount"), out var pages);
            var gid = g.TryGetProperty("gid", out var gv) ? gv.GetRawText() : "";
            list.Add(new Gallery(gid, g.Str("token"), WebUtility.HtmlDecode(g.Str("title")), WebUtility.HtmlDecode(g.Str("title_jpn")), cat, pages,
                lang == "" ? "japanese" : lang, tags));
        }
        return list;
    }

    /// <summary>nhentai's public API (v2): title, page count and tags of one gallery.</summary>
    static async Task<GallerySource?> Nhentai(string id, CancellationToken ct)
    {
        var text = await PoliteHttp.Text($"https://nhentai.net/api/v2/galleries/{id}", ct, 1.5);
        if (text == null) return null;
        using var doc = JsonDocument.Parse(text);
        var r = doc.RootElement;
        if (r.TryGetProperty("error", out _)) return null;
        var title = r.Obj("title");
        var tags = new List<TagSuggestion>();
        string lang = "";
        foreach (var t in r.Arr("tags"))
        {
            var type = t.Str("type");
            var name = t.Str("name");
            if (type == "language" && name != "translated") lang = name;
            ComicRefs.AddTag(tags, type, name);
        }
        int pages = r.TryGetProperty("num_pages", out var np) && np.ValueKind == JsonValueKind.Number ? np.GetInt32() : 0;
        var en = title.Str("english");
        return new GallerySource("nhentai", id, en != "" ? en : title.Str("pretty"), title.Str("japanese"), lang, pages, tags);
    }

    /// <summary>hitomi.la's gallery file ("var galleryinfo = {…}"); its data host has moved before, so two are tried.</summary>
    static async Task<GallerySource?> Hitomi(string id, CancellationToken ct)
    {
        string? text = null;
        Exception? last = null;
        foreach (var host in new[] { "ltn.gold-usergeneratedcontent.net", "ltn.hitomi.la" })
        {
            try { text = await PoliteHttp.Text($"https://{host}/galleries/{id}.js", ct, 1.5); if (text != null) break; }
            catch (Exception ex) when (ex is not OperationCanceledException) { last = ex; }
        }
        if (text == null) { if (last != null) throw last; return null; }
        int brace = text.IndexOf('{');
        if (brace < 0) return null;
        using var doc = JsonDocument.Parse(text[brace..].TrimEnd().TrimEnd(';'));
        var r = doc.RootElement;
        var tags = new List<TagSuggestion>();
        foreach (var (arr, field, ns) in new[] { ("artists", "artist", "artist"), ("groups", "group", "group"), ("parodys", "parody", "parody"), ("characters", "character", "character") })
            foreach (var t in r.Arr(arr)) ComicRefs.AddTag(tags, ns, t.Str(field));
        var lang = r.Str("language");
        if (lang != "") ComicRefs.AddTag(tags, "language", lang);
        foreach (var t in r.Arr("tags")) ComicRefs.AddTag(tags, "tag", t.Str("tag"));
        ComicRefs.AddTag(tags, "type", r.Str("type"));
        int pages = r.Arr("files").Count();
        return new GallerySource("hitomi.la", id, r.Str("title"), r.Str("japanese_title"), lang, pages, tags);
    }
}

/// <summary>AniList (free GraphQL, no key, 30 requests a minute): anime for videos, manga for comics. Adult entries
/// only when adult sources are shown.</summary>
public sealed class AniListProvider : ITagProvider
{
    readonly bool _manga;
    public AniListProvider(bool manga) => _manga = manga;
    public string Name => _manga ? L.T("lookup.anilistManga", "Manga (AniList)") : L.T("lookup.anilistAnime", "Anime (AniList)");
    public string? Unavailable => null;
    public bool Adult { get; set; }

    public async Task<List<LookupCandidate>> SearchAsync(string query, CancellationToken ct)
    {
        var filter = Adult ? "" : ",isAdult:false";
        var gql = "query($q:String){Page(perPage:10){media(search:$q,type:" + (_manga ? "MANGA" : "ANIME") + filter + ")" +
                  "{id title{romaji english native} format episodes volumes startDate{year} genres tags{name rank isMediaSpoiler isGeneralSpoiler}" +
                  " studios(isMain:true){nodes{name}} staff(perPage:8,sort:RELEVANCE){edges{role node{name{full}}}}}}}";
        var body = JsonSerializer.Serialize(new { query = gql, variables = new { q = query } });
        var text = await PoliteHttp.Text("https://graphql.anilist.co", ct, 2.1, body);
        var list = new List<LookupCandidate>();
        if (text == null) return list;
        using var doc = JsonDocument.Parse(text);
        var qkey = ComicRefs.Norm(query);
        foreach (var m in doc.RootElement.Obj("data").Obj("Page").Arr("media"))
        {
            var t = m.Obj("title");
            var romaji = t.Str("romaji");
            var titles = new[] { romaji, t.Str("english"), t.Str("native") }.Where(s => s != "").ToList();
            var tags = new List<TagSuggestion>();
            TagText.Add(tags, romaji != "" ? romaji : titles.FirstOrDefault() ?? "", "Series");
            foreach (var g in m.Arr("genres")) TagText.Add(tags, g.GetString() ?? "", "Genre", lower: true);
            foreach (var s in m.Obj("studios").Arr("nodes")) TagText.Add(tags, s.Str("name"), "Studio");
            foreach (var e in m.Obj("staff").Arr("edges"))
            {
                var role = e.Str("role");
                if (_manga && (role.StartsWith("Story") || role.StartsWith("Art") || role.StartsWith("Original Creator")))
                    TagText.Add(tags, e.Obj("node").Obj("name").Str("full"), "Artist");
            }
            foreach (var k in m.Arr("tags"))
            {
                if (k.TryGetProperty("isMediaSpoiler", out var sp) && sp.ValueKind == JsonValueKind.True) continue;
                if (k.TryGetProperty("isGeneralSpoiler", out var gs) && gs.ValueKind == JsonValueKind.True) continue;
                int rank = k.TryGetProperty("rank", out var rk) && rk.ValueKind == JsonValueKind.Number ? rk.GetInt32() : 0;
                if (rank >= 60) TagText.Add(tags, k.Str("name"), "Keyword", lower: true, on: rank >= 80);
            }
            var year = m.Obj("startDate").TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number ? y.GetInt32().ToString() : "";
            var count = m.TryGetProperty(_manga ? "volumes" : "episodes", out var n) && n.ValueKind == JsonValueKind.Number
                ? (_manga ? L.F("lookup.volumes", "{0} volumes", n.GetInt32()) : L.F("lookup.episodes", "{0} episodes", n.GetInt32())) : "";
            list.Add(new LookupCandidate
            {
                Provider = this, Id = m.TryGetProperty("id", out var id) ? id.GetRawText() : "", Title = titles.FirstOrDefault() ?? "?",
                Kind = _manga ? "comic" : "anime", Tags = tags,
                Subtitle = string.Join(" · ", new[] { m.Str("format"), year, count, titles.Skip(1).FirstOrDefault() ?? "" }.Where(s => s != "")),
                Exact = false,
            });
        }
        return MarkExact(list, qkey, c => new[] { c.Title, c.Subtitle });
    }

    public Task<List<TagSuggestion>> TagsAsync(LookupCandidate c, CancellationToken ct) => Task.FromResult(c.Tags ?? new());

    /// <summary>One hit whose title is the query itself counts as exact; two or more (a remake, a movie) don't.</summary>
    internal static List<LookupCandidate> MarkExact(List<LookupCandidate> list, string qkey, Func<LookupCandidate, string[]> titles)
    {
        if (qkey.Length < 3) return list;
        var same = list.Where(c => titles(c).SelectMany(s => s.Split(" · ")).Any(s => ComicRefs.Norm(s) == qkey)).ToList();
        if (same.Count != 1) return list;
        var one = same[0];
        var exact = new LookupCandidate
        {
            Provider = one.Provider, Id = one.Id, Title = one.Title, Subtitle = one.Subtitle, Kind = one.Kind, Tags = one.Tags, Exact = true,
        };
        return new[] { exact }.Concat(list.Where(c => c != one)).ToList();
    }

    static readonly Regex Episode = new(@"\s(?:-\s*)?(?:S\d{1,2}E\d{1,4}|E[Pp]?\s?\d{1,4}|\d{1,4})(?:v\d)?(?:\s.*)?$|\s-\s.*$", RegexOptions.Compiled);

    /// <summary>The show's title in an anime file name: "[Group] Title - 05 (1080p) [hash]" → "Title".</summary>
    public static string AnimeTitle(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        var t = Regex.Replace(name, @"\[[^\]]*\]|\([^)]*\)|【[^】]*】", " ");
        t = Regex.Replace(t, @"[_]+|\.(?=\S)", " ");
        t = Regex.Replace(t, @"\s+", " ").Trim();
        var cut = Episode.Replace(t, "").Trim(' ', '-');
        return cut != "" ? cut : t != "" ? t : name;
    }

    /// <summary>A release-style anime name: "[Group] Title - 05 …".</summary>
    public static bool LooksLikeAnime(string fileName) =>
        Regex.IsMatch(Path.GetFileNameWithoutExtension(fileName), @"^\s*\[[^\]]+\]\s*[^\[]+?\s-\s*\d{1,4}(?:v\d)?\b");
}

/// <summary>MyAnimeList through Jikan (free, no key; 3 requests a second, 60 a minute → 1.1 s spacing): anime for videos.
/// Covers adult OVAs that AniList lacks; those (rating "Rx") only when adult sources are shown.</summary>
public sealed class JikanProvider : ITagProvider
{
    public string Name => L.T("lookup.mal", "Anime (MyAnimeList)");
    public string? Unavailable => null;
    public bool Adult { get; set; }

    public async Task<List<LookupCandidate>> SearchAsync(string query, CancellationToken ct)
    {
        var url = "https://api.jikan.moe/v4/anime?limit=10&q=" + Uri.EscapeDataString(query) + (Adult ? "" : "&sfw=true");
        var text = await PoliteHttp.Text(url, ct, 1.1);
        var list = new List<LookupCandidate>();
        if (text == null) return list;
        using var doc = JsonDocument.Parse(text);
        var seen = new HashSet<string>();
        foreach (var m in doc.RootElement.Arr("data"))
        {
            var id = m.TryGetProperty("mal_id", out var mid) ? mid.GetRawText() : "";
            if (!seen.Add(id)) continue; // Jikan can repeat an entry across its result pages
            var rating = m.Str("rating");
            if (!Adult && rating.StartsWith("Rx")) continue;
            var main = m.Str("title");
            var titles = new[] { main, m.Str("title_english"), m.Str("title_japanese") }.Where(s => s != "").Distinct().ToList();
            var tags = new List<TagSuggestion>();
            TagText.Add(tags, main != "" ? main : titles.FirstOrDefault() ?? "", "Series");
            foreach (var g in m.Arr("genres").Concat(m.Arr("explicit_genres")).Concat(m.Arr("themes")))
                TagText.Add(tags, g.Str("name"), "Genre", lower: true);
            foreach (var g in m.Arr("demographics")) TagText.Add(tags, g.Str("name"), "Genre", lower: true, on: false);
            foreach (var s in m.Arr("studios")) TagText.Add(tags, s.Str("name"), "Studio");
            var type = m.Str("type");
            if (type != "") TagText.Add(tags, type, "Format", lower: true, on: false);
            int? year = m.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number ? y.GetInt32()
                : m.Obj("aired").Obj("prop").Obj("from").TryGetProperty("year", out var fy) && fy.ValueKind == JsonValueKind.Number ? fy.GetInt32() : null;
            var count = m.TryGetProperty("episodes", out var n) && n.ValueKind == JsonValueKind.Number
                ? L.F("lookup.episodes", "{0} episodes", n.GetInt32()) : "";
            // Synonyms count for the exact check but stay out of the subtitle.
            var synonyms = m.Arr("title_synonyms").Select(s => s.GetString() ?? "").Where(s => s != "");
            list.Add(new LookupCandidate
            {
                Provider = this, Id = id, Title = titles.FirstOrDefault() ?? "?", Kind = "anime", Tags = tags,
                Subtitle = string.Join(" · ", new[] { type, year?.ToString() ?? "", count, rating.StartsWith("Rx") ? "18+" : "",
                    titles.Skip(1).FirstOrDefault() ?? "" }.Where(s => s != "")),
                Exact = false,
            });
            _alt.AddOrUpdate(list[^1], synonyms.Concat(titles).ToArray());
        }
        return AniListProvider.MarkExact(list, ComicRefs.Norm(query), c => _alt.TryGetValue(c, out var a) ? a : new[] { c.Title });
    }

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<LookupCandidate, string[]> _alt = new();

    public Task<List<TagSuggestion>> TagsAsync(LookupCandidate c, CancellationToken ct) => Task.FromResult(c.Tags ?? new());
}

/// <summary>MangaDex (public API, no key): title, authors and genre tags only. Pages and chapters are never read.</summary>
public sealed class MangaDexProvider : ITagProvider
{
    public string Name => L.T("lookup.mangadex", "Manga (MangaDex)");
    public string? Unavailable => null;
    public bool Adult { get; set; }

    public async Task<List<LookupCandidate>> SearchAsync(string query, CancellationToken ct)
    {
        var ratings = Adult ? new[] { "safe", "suggestive", "erotica", "pornographic" } : new[] { "safe", "suggestive" };
        var url = "https://api.mangadex.org/manga?limit=10&includes[]=author&includes[]=artist&order[relevance]=desc&title="
                  + Uri.EscapeDataString(query) + string.Concat(ratings.Select(r => "&contentRating[]=" + r));
        var text = await PoliteHttp.Text(url, ct, 0.5);
        var list = new List<LookupCandidate>();
        if (text == null) return list;
        using var doc = JsonDocument.Parse(text);
        foreach (var m in doc.RootElement.Arr("data"))
        {
            var a = m.Obj("attributes");
            string First(JsonElement o) => o.ValueKind == JsonValueKind.Object
                ? (o.Str("en") is { Length: > 0 } en ? en : o.Str("ja-ro") is { Length: > 0 } jr ? jr : o.EnumerateObject().Select(p => p.Value.GetString() ?? "").FirstOrDefault() ?? "") : "";
            var title = First(a.Obj("title"));
            var alts = a.Arr("altTitles").Select(First).Where(s => s != "").ToList();
            var tags = new List<TagSuggestion>();
            TagText.Add(tags, title, "Series");
            foreach (var r in m.Arr("relationships"))
                if (r.Str("type") is "author" or "artist") TagText.Add(tags, r.Obj("attributes").Str("name"), "Artist");
            foreach (var t in a.Arr("tags"))
            {
                var ta = t.Obj("attributes");
                var name = ta.Obj("name").Str("en");
                switch (ta.Str("group"))
                {
                    case "genre": TagText.Add(tags, name, "Genre", lower: true); break;
                    case "theme": TagText.Add(tags, name, "Keyword", lower: true); break;
                    default: TagText.Add(tags, name, "Format", lower: true, on: false); break;
                }
            }
            var year = a.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number ? y.GetInt32().ToString() : "";
            list.Add(new LookupCandidate
            {
                Provider = this, Id = m.Str("id"), Title = title == "" ? "?" : title, Kind = "comic", Tags = tags,
                Subtitle = string.Join(" · ", new[] { year, a.Str("status"), alts.FirstOrDefault(s => s != title) ?? "" }.Where(s => s != "")),
            });
        }
        return AniListProvider.MarkExact(list, ComicRefs.Norm(query), c => new[] { c.Title });
    }

    public Task<List<TagSuggestion>> TagsAsync(LookupCandidate c, CancellationToken ct) => Task.FromResult(c.Tags ?? new());
}
