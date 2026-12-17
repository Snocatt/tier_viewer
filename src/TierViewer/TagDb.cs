using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TierViewer;

/// <summary>A rating/tag record. Tier is the tier folder name, e.g. "1_S".</summary>
public sealed class Entry
{
    public string? Tier { get; set; }
    public List<string> Tags { get; set; } = new();

    public bool IsEmpty => Tier == null && Tags.Count == 0;
    public Entry Clone() => new() { Tier = Tier, Tags = new List<string>(Tags) };

    public int TagIndex(string tag) =>
        Tags.FindIndex(t => TagDb.AsciiLower(t) == TagDb.AsciiLower(tag));
}

/// <summary>An online video kept in a library (YouTube / Dailymotion), keyed "yt:id" / "dm:id".</summary>
public sealed class OnlineRecord
{
    public string Title { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Thumb { get; set; } = "";
    public DateTime Added { get; set; } = DateTime.Now;
    /// <summary>The playlist it was brought in from, if any.</summary>
    public string Playlist { get; set; } = "";
    /// <summary>The address of that playlist / channel, to look for new videos later.</summary>
    public string Source { get; set; } = "";
    /// <summary>The page address, for videos from other sites (YouTube / Dailymotion addresses come from the key).</summary>
    public string Url { get; set; } = "";
    /// <summary>
    /// Shown in the player's list. The Streaming Center keeps every video it read; the player's list holds the
    /// ones added to it (taking one out of the list leaves it in the Center). Older files: all listed.
    /// </summary>
    public bool Listed { get; set; } = true;
    /// <summary>The license the site states ("" = none stated / not read yet).</summary>
    public string License { get; set; } = "";
    /// <summary>The streaming account it was read with (Liked videos, Watch later, private playlists).</summary>
    public string Account { get; set; } = "";
    /// <summary>Site numbers for arena filters: views, likes (null = not known), upload day "yyyyMMdd", hashtags and site tags (lowercase).</summary>
    public long? Views { get; set; }
    public long? Likes { get; set; }
    public string Uploaded { get; set; } = "";
    public List<string> Hashtags { get; set; } = new();
    /// <summary>When the full details (likes, upload day, hashtags) were last read from the site.</summary>
    public DateTime? Checked { get; set; }
}

/// <summary>A list of online videos as the site has it: liked, Watch later, a playlist or channel.</summary>
public sealed class StreamList
{
    /// <summary>"liked", "later" or "playlist".</summary>
    public string Kind { get; set; } = "playlist";
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    /// <summary>The account it is read with ("" = public).</summary>
    public string Account { get; set; } = "";
    /// <summary>Its videos in the site's order (removed ones left out).</summary>
    public List<string> Keys { get; set; } = new();
    public DateTime? Synced { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string Id => Account + "|" + Url;
}

/// <summary>
/// The library database, <c>&lt;root&gt;/.tags.json</c>. Same format as the original tier-tagger script:
/// keys are "lowercased filename|size" (or "dir:&lt;name&gt;" for comics) so ratings survive moves.
/// </summary>
public sealed class TagDb
{
    public const string FileName = ".tags.json";

    public string Root { get; }
    public string Path { get; }
    public JsonObject Settings { get; private set; } = new();
    public Dictionary<string, Entry> Files { get; } = new(StringComparer.Ordinal);
    /// <summary>Item key -> play time in seconds (a cache for the Time column).</summary>
    public Dictionary<string, double> Meta { get; } = new(StringComparer.Ordinal);
    /// <summary>Online videos added to this library (key "yt:id" -> details). Older readers ignore it.</summary>
    public Dictionary<string, OnlineRecord> Online { get; } = new(StringComparer.Ordinal);
    /// <summary>Comic volumes (key -> pages, folder fingerprint, place). Saved under "volumes"; older readers ignore it.</summary>
    public Dictionary<string, VolumeRecord> Volumes { get; } = new(StringComparer.Ordinal);
    /// <summary>Comic series and their parts (key = lowercased path from the top series folder, "starship/part 2")
    /// -> tier and tags; volumes under them inherit the tags. Saved under "series".</summary>
    public Dictionary<string, Entry> Series { get; } = new(StringComparer.Ordinal);
    /// <summary>Streaming lists (id = account|url). Saved under "lists".</summary>
    public Dictionary<string, StreamList> Lists { get; } = new(StringComparer.Ordinal);

    TagDb(string root)
    {
        Root = root;
        Path = System.IO.Path.Combine(root, FileName);
        StorePath = StoreFile(root);
    }

    /// <summary>Where folder databases go when Preferences says not to write .tags.json into folders.</summary>
    public static string StoreDir { get; } = System.IO.Path.Combine(AppInfo.DataDir, "folders");

    /// <summary>This library's database in <see cref="StoreDir"/>: same format as .tags.json, named by a hash of the
    /// folder path (no folder names in %APPDATA%).</summary>
    public string StorePath { get; }

    static string StoreFile(string root)
    {
        var norm = System.IO.Path.GetFullPath(root).TrimEnd('\\', '/').ToLowerInvariant();
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(norm)))[..16].ToLowerInvariant();
        return System.IO.Path.Combine(StoreDir, hash + ".json");
    }

    /// <summary>The folder has a database: its .tags.json or one kept in this PC.</summary>
    public static bool Exists(string dir) =>
        File.Exists(System.IO.Path.Combine(dir, FileName)) || File.Exists(StoreFile(dir));

    /// <summary>The file saves go to now.</summary>
    public string SavePath => TierViewer.Settings.Current.NoFolderDb ? StorePath : Path;

    /// <summary>Of the folder's .tags.json and the copy kept in this PC, the newer one (the option may have been
    /// switched since either was written).</summary>
    string? Source()
    {
        bool f = File.Exists(Path), s = File.Exists(StorePath);
        if (f && s) return File.GetLastWriteTimeUtc(StorePath) > File.GetLastWriteTimeUtc(Path) ? StorePath : Path;
        return f ? Path : s ? StorePath : null;
    }

    static JsonObject? Read(string file)
    {
        try { return JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8)) as JsonObject; }
        catch (Exception) { return null; }
    }

    /// <summary>Lowercase ASCII letters only, exactly like Lua's string.lower, so existing keys still match.</summary>
    public static string AsciiLower(string s)
    {
        var chars = s.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (chars[i] is >= 'A' and <= 'Z') chars[i] = (char)(chars[i] + 32);
        return new string(chars);
    }

    public static string FileKey(string path) =>
        AsciiLower(System.IO.Path.GetFileName(path)) + "|" + new FileInfo(path).Length;

    public static string DirKey(string dir) =>
        "dir:" + AsciiLower(System.IO.Path.GetFileName(dir.TrimEnd('\\', '/')));

    /// <summary>Online videos taken out of this library: a playlist read again does not bring them back.</summary>
    public HashSet<string> Removed
    {
        get
        {
            if (_removed != null) return _removed;
            _removed = new(StringComparer.Ordinal);
            if (Settings["removed"] is JsonArray a)
                foreach (var n in a) if (n is JsonValue v && v.TryGetValue<string>(out var k)) _removed.Add(k);
            return _removed;
        }
    }
    HashSet<string>? _removed;

    /// <summary>Write <see cref="Removed"/> back into the settings (saved with the next save).</summary>
    public void StoreRemoved() =>
        Settings["removed"] = new JsonArray(Removed.Order(StringComparer.Ordinal).Select(k => (JsonNode?)k).ToArray());

    /// <summary>Folder (relative to the library root) each held file came from, so "return" puts it back.</summary>
    public JsonObject HeldFrom => Settings["heldFrom"] as JsonObject ?? (JsonObject)(Settings["heldFrom"] = new JsonObject());

    public Entry? Get(string key) => Files.GetValueOrDefault(key);

    /// <summary>Keys changed since the last save (Library copies them to other copies of the same online video).</summary>
    public HashSet<string> Touched { get; } = new(StringComparer.Ordinal);

    public Entry GetOrCreate(string key)
    {
        Touched.Add(key);
        if (!Files.TryGetValue(key, out var e)) Files[key] = e = new Entry();
        return e;
    }

    public void Set(string key, Entry? entry)
    {
        Touched.Add(key);
        if (entry == null || entry.IsEmpty) Files.Remove(key);
        else Files[key] = entry;
    }

    public IEnumerable<string> KnownTags()
    {
        var set = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (_, tag) in Config.TagKeys) set.TryAdd(AsciiLower(tag), tag);
        foreach (var e in Files.Values)
            foreach (var t in e.Tags) set.TryAdd(AsciiLower(t), t);
        foreach (var t in CentralDb.Current.RegisteredTags) set.TryAdd(AsciiLower(t), t);
        return set.Values.OrderBy(t => t, StringComparer.OrdinalIgnoreCase);
    }

    public static TagDb Load(string root)
    {
        var db = new TagDb(root);
        if (db.Source() is not { } file) return db;
        // A damaged file falls back to its .bak (the save before), so one bad write doesn't lose the folder's ratings.
        if ((Read(file) ?? Read(file + ".bak")) is not { } obj) return db;

        // Lua writes an empty table as [] or {}; only an object carries settings.
        if (obj["settings"] is JsonObject settings) db.Settings = (JsonObject)settings.DeepClone();

        static void ReadEntries(JsonNode? from, Dictionary<string, Entry> into)
        {
            if (from is not JsonObject files) return;
            foreach (var (key, node) in files)
            {
                if (node is not JsonObject e) continue;
                var entry = new Entry { Tier = e["tier"] is JsonValue tv && tv.TryGetValue<string>(out var tier) ? tier : null };
                if (e["tags"] is JsonArray tags)
                    foreach (var t in tags)
                        if (t is JsonValue v && v.TryGetValue<string>(out var s)) entry.Tags.Add(s);
                into[key] = entry;
            }
        }
        ReadEntries(obj["files"], db.Files);
        ReadEntries(obj["series"], db.Series);

        if (obj["meta"] is JsonObject meta)
            foreach (var (key, node) in meta)
                if (node is JsonValue v && v.TryGetValue<double>(out var secs)) db.Meta[key] = secs;

        if (obj["online"] is JsonObject online)
            foreach (var (key, node) in online)
            {
                if (node is not JsonObject o) continue;
                string S(string n) => o[n] is JsonValue sv && sv.TryGetValue<string>(out var str) ? str : "";
                db.Online[key] = new OnlineRecord
                {
                    Title = S("title"), Channel = S("channel"), Thumb = S("thumb"), Playlist = S("playlist"), Source = S("source"), Account = S("account"), Url = S("url"), License = S("license"),
                    Added = DateTime.TryParse(S("added"), System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.RoundtripKind, out var when) ? when : DateTime.Now,
                    Listed = o["listed"] is not JsonValue lv || !lv.TryGetValue<bool>(out var listed) || listed,
                    Views = o["views"] is JsonValue vv && vv.TryGetValue<long>(out var views) ? views : null,
                    Likes = o["likes"] is JsonValue kv && kv.TryGetValue<long>(out var likes) ? likes : null,
                    Uploaded = S("uploaded"),
                    Hashtags = o["hashtags"] is JsonArray ha ? ha.Select(h => h is JsonValue hv && hv.TryGetValue<string>(out var hs) ? hs : "").Where(h => h != "").ToList() : new(),
                    Checked = DateTime.TryParse(S("checked"), System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.RoundtripKind, out var chk) ? chk : null,
                };
            }
        if (obj["volumes"] is JsonObject volumes)
            foreach (var (key, node) in volumes)
            {
                if (node is not JsonObject o) continue;
                string S(string n) => o[n] is JsonValue sv && sv.TryGetValue<string>(out var str) ? str : "";
                db.Volumes[key] = new VolumeRecord
                {
                    Pages = o["pages"] is JsonValue pv && pv.TryGetValue<int>(out var pages) ? pages : null,
                    Fp = S("fp"), Path = S("path"),
                    Cover = o["cover"] is JsonValue cv && cv.TryGetValue<int>(out var cover) ? cover : null,
                    CoverCrop = S("coverCrop"),
                };
            }
        if (obj["lists"] is JsonArray lists)
            foreach (var node in lists)
            {
                try
                {
                    if (node?.Deserialize<StreamList>() is { Url.Length: > 0 } l) db.Lists[l.Id] = l;
                }
                catch (JsonException) { }
            }
        return db;
    }

    static readonly JsonSerializerOptions WriteOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // keep non-ASCII names readable
    };

    /// <summary>Atomic save: write .tmp, keep the previous file as .bak, then rename.</summary>
    public bool Save()
    {
        static JsonObject WriteEntries(Dictionary<string, Entry> from)
        {
            var files = new JsonObject();
            foreach (var (key, e) in from.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (e.IsEmpty) continue;
                var o = new JsonObject();
                if (e.Tier != null) o["tier"] = e.Tier;
                if (e.Tags.Count > 0) o["tags"] = new JsonArray(e.Tags.Select(t => (JsonNode?)t).ToArray());
                files[key] = o;
            }
            return files;
        }
        var root = new JsonObject
        {
            ["version"] = 1,
            ["settings"] = Settings.DeepClone(),
            ["files"] = WriteEntries(Files),
        };
        if (Series.Values.Any(e => !e.IsEmpty)) root["series"] = WriteEntries(Series);
        if (Meta.Count > 0)
        {
            var meta = new JsonObject();
            foreach (var (key, secs) in Meta.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                meta[key] = Math.Round(secs, 2);
            root["meta"] = meta;
        }

        if (Online.Count > 0)
        {
            var online = new JsonObject();
            foreach (var (key, o) in Online)
            {
                var j = new JsonObject { ["title"] = o.Title, ["added"] = o.Added.ToString("o") };
                if (o.Channel != "") j["channel"] = o.Channel;
                if (o.Thumb != "") j["thumb"] = o.Thumb;
                if (o.Playlist != "") j["playlist"] = o.Playlist;
                if (o.Source != "") j["source"] = o.Source;
                if (o.Account != "") j["account"] = o.Account;
                if (o.Url != "") j["url"] = o.Url;
                if (o.License != "") j["license"] = o.License;
                if (!o.Listed) j["listed"] = false;
                if (o.Views is { } ov) j["views"] = ov;
                if (o.Likes is { } ol) j["likes"] = ol;
                if (o.Uploaded != "") j["uploaded"] = o.Uploaded;
                if (o.Hashtags.Count > 0) j["hashtags"] = new JsonArray(o.Hashtags.Select(h => (JsonNode?)JsonValue.Create(h)).ToArray());
                if (o.Checked is { } oc) j["checked"] = oc.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
                online[key] = j;
            }
            root["online"] = online;
        }

        if (Volumes.Count > 0)
        {
            var volumes = new JsonObject();
            foreach (var (key, v) in Volumes.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var j = new JsonObject();
                if (v.Pages is { } vp) j["pages"] = vp;
                if (v.Fp != "") j["fp"] = v.Fp;
                if (v.Path != "") j["path"] = v.Path;
                if (v.Cover is { } vc) j["cover"] = vc;
                if (v.CoverCrop != "") j["coverCrop"] = v.CoverCrop;
                volumes[key] = j;
            }
            root["volumes"] = volumes;
        }

        if (Lists.Count > 0)
            root["lists"] = new JsonArray(Lists.Values.Select(l => JsonSerializer.SerializeToNode(l)).ToArray());

        // A folder only opened (nothing rated, tagged or chosen) gets no file: play times and page counts are
        // just caches and are read again next time.
        if (!File.Exists(Path) && !File.Exists(StorePath) && !HasUserData) return true;

        if (TierViewer.Settings.Current.NoFolderDb)
        {
            // Kept in this PC only: a plain file in %APPDATA%, with the folder it belongs to for a person reading it.
            if (CentralDb.Frozen) return true; // a restore is putting these back; the app restarts
            root["root"] = Root;
            try
            {
                Directory.CreateDirectory(StoreDir);
                var t = StorePath + ".tmp";
                File.WriteAllText(t, root.ToJsonString(WriteOptions), new UTF8Encoding(false));
                if (File.Exists(StorePath)) File.Replace(t, StorePath, StorePath + ".bak", ignoreMetadataErrors: true);
                else File.Move(t, StorePath);
                return true;
            }
            catch (Exception ex) { Crash.Log("saving " + StorePath, ex); return false; }
        }

        var tmp = Path + ".tmp";
        var bak = Path + ".bak";
        try
        {
            // The files are hidden so they don't clutter the user's folders. Windows refuses to overwrite a hidden
            // file by creating it anew, so the old ones are made plain for the swap and hidden again after.
            Unhide(tmp);
            File.Delete(tmp);
            File.WriteAllText(tmp, root.ToJsonString(WriteOptions), new UTF8Encoding(false));
            if (File.Exists(Path))
            {
                Unhide(Path);
                Unhide(bak);
                File.Replace(tmp, Path, bak, ignoreMetadataErrors: true);
            }
            else File.Move(tmp, Path);
            Hide(Path);
            Hide(bak);
            return true;
        }
        catch (Exception ex)
        {
            Crash.Log("saving " + Path, ex);
            return false;
        }
    }

    /// <summary>Something the user made or chose: a rating or tag (file or series), online videos and lists, a picked
    /// cover, folder units, items taken out of the list, held files. Caches alone (play times, page counts,
    /// fingerprints, "offered once" flags) are not.</summary>
    bool HasUserData =>
        Files.Values.Any(e => !e.IsEmpty) || Series.Values.Any(e => !e.IsEmpty) || Online.Count > 0 || Lists.Count > 0 ||
        Volumes.Values.Any(v => v.Cover != null || v.CoverCrop != "") ||
        Settings.Any(kv => kv.Key is not "comicTagsOffered" && kv.Value is not null &&
                           !(kv.Value is JsonObject o && o.Count == 0) && !(kv.Value is JsonArray a && a.Count == 0));

    static void Unhide(string file)
    {
        try { if (File.Exists(file)) File.SetAttributes(file, File.GetAttributes(file) & ~(FileAttributes.Hidden | FileAttributes.ReadOnly)); }
        catch (Exception) { }
    }

    static void Hide(string file)
    {
        try { if (File.Exists(file)) File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.Hidden); }
        catch (Exception) { }
    }
}
