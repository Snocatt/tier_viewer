using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SharpCompress.Archives;


namespace TierViewer;

/// <summary>
/// Tags a comic already carries, read offline (image viewer slice 10): its folder or file name in the usual forms
/// "(Event) [Circle (Artist)] Title (Original) [Language] [Translator]", "[Artist] Title v01", "Title 第01巻",
/// "Title - c012", and the info files inside it: ComicInfo.xml, and info.json / info.txt left by downloaders.
/// Only what is written there is used; nothing is guessed (no reading of pictures, no artist guessing).
/// Tags get a category (Artist, Circle, Series, Language, Event, Genre, Character) through the tag category system.
/// </summary>
public static class ComicTags
{
    public sealed record Found(string Tag, string? Category);

    static readonly Regex Doujin = new(
        @"^\s*(?:\((?<event>[^()]+)\)\s*)?\[(?<circle>[^\[\]()]+?)(?:\s*\((?<artist>[^()]+)\))?\]\s*(?<title>[^\[\]()]*?)\s*(?:\((?<orig>[^()]+)\))?\s*(?<rest>(?:[\[{][^\]}]+[\]}]\s*)*)$");
    static readonly Regex Brackets = new(@"[\[{]([^\]}]+)[\]}]");

    static readonly Dictionary<string, string> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["english"] = "english", ["eng"] = "english", ["japanese"] = "japanese", ["jpn"] = "japanese", ["日本語"] = "japanese",
        ["korean"] = "korean", ["kor"] = "korean", ["한국어"] = "korean", ["한국어 번역"] = "korean", ["chinese"] = "chinese",
        ["中国翻訳"] = "chinese", ["中国語"] = "chinese", ["中文"] = "chinese", ["汉化"] = "chinese", ["漢化"] = "chinese",
        ["spanish"] = "spanish", ["español"] = "spanish", ["french"] = "french", ["german"] = "german", ["russian"] = "russian",
        ["portuguese"] = "portuguese", ["thai"] = "thai", ["vietnamese"] = "vietnamese", ["italian"] = "italian",
        ["english translated"] = "english", ["korean translated"] = "korean",
    };

    // Words in brackets that describe the file, not who made it.
    static readonly Regex NotTags = new(@"^(digital|decensored|uncensored|colorized|full color|dl版|無修正|textless|incomplete|ongoing|complete|\d{3,4}x\d{3,4}|\d+p|webp|png|jpg|jpeg|v\d+)$",
        RegexOptions.IgnoreCase);

    static string? Language(string s) => Languages.TryGetValue(s.Trim(), out var l) ? l
        : s.Contains("翻訳") || s.Contains("汉化") || s.Contains("漢化") ? "chinese" : null;

    /// <summary>Tags in a folder or file name (no extension).</summary>
    public static List<Found> FromName(string name)
    {
        var found = new List<Found>();
        name = Path.GetFileNameWithoutExtension(name);
        var m = Doujin.Match(name);
        if (!m.Success) return found;
        void Add(string? value, string? cat)
        {
            value = value?.Trim();
            if (string.IsNullOrEmpty(value) || NotTags.IsMatch(value)) return;
            foreach (var part in value.Split(new[] { ',', '、' }, StringSplitOptions.RemoveEmptyEntries))
                if (part.Trim() is { Length: > 0 } p && !found.Any(f => f.Tag.Equals(p, StringComparison.OrdinalIgnoreCase))) found.Add(new(p, cat));
        }
        bool hasArtist = m.Groups["artist"].Success;
        Add(m.Groups["event"].Value, "Event");
        // [Circle (Artist)]; a lone [Name] is the artist.
        Add(m.Groups["circle"].Value, hasArtist ? "Circle" : "Artist");
        if (hasArtist) Add(m.Groups["artist"].Value, "Artist");
        if (m.Groups["orig"].Success && Language(m.Groups["orig"].Value) is not { } && !NotTags.IsMatch(m.Groups["orig"].Value.Trim()))
            Add(m.Groups["orig"].Value, "Series");
        foreach (Match b in Brackets.Matches(m.Groups["rest"].Value))
            if (Language(b.Groups[1].Value) is { } lang) Add(lang, "Language");
        return found;
    }

    /// <summary>Tags in ComicInfo.xml.</summary>
    public static List<Found> FromComicInfo(string xml)
    {
        var found = new List<Found>();
        XElement root;
        try { root = XElement.Parse(xml); } catch (Exception) { return found; }
        string V(string n) => root.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(n, StringComparison.OrdinalIgnoreCase))?.Value.Trim() ?? "";
        void Split(string value, string? cat)
        {
            foreach (var p in value.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).Where(p => p != ""))
                if (!found.Any(f => f.Tag.Equals(p, StringComparison.OrdinalIgnoreCase))) found.Add(new(p, cat));
        }
        Split(V("Writer"), "Artist");
        Split(V("Penciller"), "Artist");
        Split(V("Series"), "Series");
        Split(V("Genre"), "Genre");
        Split(V("Characters"), "Character");
        Split(V("Tags"), null);
        if ((Language(V("LanguageISO")) ?? IsoLanguage(V("LanguageISO"))) is { } lang) Split(lang, "Language");
        return found;
    }

    static string? IsoLanguage(string iso) => iso.ToLowerInvariant() switch
    {
        "en" => "english", "ja" => "japanese", "ko" => "korean", "zh" => "chinese", "es" => "spanish", "fr" => "french",
        "de" => "german", "ru" => "russian", "pt" => "portuguese", "th" => "thai", "vi" => "vietnamese", "it" => "italian", _ => null,
    };

    static readonly Dictionary<string, string?> Namespaces = new(StringComparer.OrdinalIgnoreCase)
    {
        ["artist"] = "Artist", ["group"] = "Circle", ["parody"] = "Series", ["language"] = "Language", ["character"] = "Character",
        ["female"] = null, ["male"] = null, ["mixed"] = null, ["other"] = null, ["misc"] = null, ["tag"] = null, ["general"] = null,
    };

    /// <summary>"namespace:value" tags from a downloader (gallery-dl info.json, E-Hentai Downloader info.txt).</summary>
    static void AddNamespaced(List<Found> found, string ns, string value)
    {
        value = value.Trim();
        ns = ns.Trim();
        if (value == "" || ns.Equals("language", StringComparison.OrdinalIgnoreCase) && value is "translated" or "rewrite") return;
        if (!Namespaces.TryGetValue(ns.Trim(), out var cat)) return; // reclass, cosplayer… are left out
        if (!found.Any(f => f.Tag.Equals(value, StringComparison.OrdinalIgnoreCase))) found.Add(new(value, cat));
    }

    public static List<Found> FromInfoJson(string json)
    {
        var found = new List<Found>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return found;
            if (doc.RootElement.TryGetProperty("tags", out var tags))
            {
                if (tags.ValueKind == JsonValueKind.Array)
                    foreach (var t in tags.EnumerateArray())
                        if (t.ValueKind == JsonValueKind.String && t.GetString() is { } s)
                        {
                            int c = s.IndexOf(':');
                            if (c > 0) AddNamespaced(found, s[..c], s[(c + 1)..]); else AddNamespaced(found, "tag", s);
                        }
                if (tags.ValueKind == JsonValueKind.Object) // {"artist": ["a"], "female": ["b"]}
                    foreach (var p in tags.EnumerateObject())
                        if (p.Value.ValueKind == JsonValueKind.Array)
                            foreach (var t in p.Value.EnumerateArray())
                                if (t.GetString() is { } s) AddNamespaced(found, p.Name, s);
            }
            foreach (var key in new[] { "artist", "group", "parody", "character", "language", "lang" })
                if (doc.RootElement.TryGetProperty(key, out var v))
                {
                    var ns = key == "lang" ? "language" : key;
                    if (v.ValueKind == JsonValueKind.String) AddNamespaced(found, ns, Language(v.GetString()!) ?? IsoLanguage(v.GetString()!) ?? v.GetString()!);
                    else if (v.ValueKind == JsonValueKind.Array)
                        foreach (var t in v.EnumerateArray()) if (t.GetString() is { } s) AddNamespaced(found, ns, s);
                }
        }
        catch (Exception) { }
        return found;
    }

    /// <summary>E-Hentai Downloader info.txt: a "Tags:" block of "> namespace: a, b" lines.</summary>
    public static List<Found> FromInfoText(string text)
    {
        var found = new List<Found>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith('>')) continue;
            int c = line.IndexOf(':');
            if (c < 2) continue;
            foreach (var v in line[(c + 1)..].Split(',')) AddNamespaced(found, line[1..c], v);
        }
        return found;
    }

    /// <summary>Everything a volume says about itself: its name, then its info files (folder files or archive entries).</summary>
    public static List<Found> ForVolume(MediaItem item)
    {
        var found = FromName(item.Name);
        void Merge(IEnumerable<Found> more)
        {
            foreach (var f in more)
                if (!found.Any(x => x.Tag.Equals(f.Tag, StringComparison.OrdinalIgnoreCase))) found.Add(f);
        }
        foreach (var (name, text) in InfoFiles(item))
            Merge(name.ToLowerInvariant() switch
            {
                "comicinfo.xml" => FromComicInfo(text),
                "info.json" => FromInfoJson(text),
                _ => FromInfoText(text),
            });
        return found;
    }

    /// <summary>The text of each info file of a volume (for gallery numbers and addresses).</summary>
    public static IEnumerable<string> InfoTexts(MediaItem item) => InfoFiles(item).Select(f => f.Text);

    static bool IsInfo(string name) => Path.GetFileName(name.Replace('\\', '/')).ToLowerInvariant() is "comicinfo.xml" or "info.json" or "info.txt";

    /// <summary>The info files of a volume (name, text). Locked and solid archives are skipped.</summary>
    static List<(string Name, string Text)> InfoFiles(MediaItem item)
    {
        var list = new List<(string, string)>();
        try
        {
            if (item.IsFolder)
            {
                foreach (var f in Directory.EnumerateFiles(item.FullPath))
                    if (IsInfo(f) && new FileInfo(f).Length < 1_000_000) list.Add((Path.GetFileName(f), File.ReadAllText(f)));
                return list;
            }
            if (Path.GetExtension(item.FullPath).ToLowerInvariant() is ".zip" or ".cbz")
            {
                using var zip = ZipFile.OpenRead(item.FullPath);
                foreach (var e in zip.Entries.Where(e => IsInfo(e.FullName) && !e.IsEncrypted && e.Length < 1_000_000))
                {
                    using var r = new StreamReader(e.Open());
                    list.Add((Path.GetFileName(e.FullName), r.ReadToEnd()));
                }
                return list;
            }
            using var archive = ArchiveFactory.OpenArchive(item.FullPath, new SharpCompress.Readers.ReaderOptions());
            if (archive.IsSolid) return list;
            foreach (var e in archive.Entries.Where(e => !e.IsDirectory && e.Key != null && IsInfo(e.Key) && !e.IsEncrypted && e.Size < 1_000_000))
            {
                using var r = new StreamReader(e.OpenEntryStream());
                list.Add((Path.GetFileName(e.Key!), r.ReadToEnd()));
            }
        }
        catch (Exception) { }
        return list;
    }
}
