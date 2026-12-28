using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TierViewer;

/// <summary>
/// One database for every library, in %APPDATA%\TierPlayer\library.json, keyed by content fingerprint.
/// It lets ratings and tags follow a file through renames and moves between folders, drives and libraries.
/// Each library's .tags.json stays the main record (and keeps working with the mpv script); this mirrors it.
/// Used on the UI thread only.
/// </summary>
public sealed class CentralDb
{
    public sealed class Record
    {
        public string? Tier { get; set; }
        public List<string> Tags { get; set; } = new();
        /// <summary>The .tags.json key it was last saved under ("name|size").</summary>
        public string? Key { get; set; }
        public string? Path { get; set; }
    }

    /// <summary>A computed fingerprint, valid while the file's size and modified time don't change.</summary>
    public sealed record Hash(long Size, long Modified, string Fp);

    public Dictionary<string, Record> Items { get; set; } = new(StringComparer.Ordinal);

    /// <summary>How much a file has been watched: plays and seconds, by fingerprint (or "key:name|size").</summary>
    public sealed class Usage
    {
        public int Plays { get; set; }
        public double Seconds { get; set; }
        public DateTime? LastPlayed { get; set; }
        /// <summary>Tournament matches won and lost.</summary>
        public int Wins { get; set; }
        public int Losses { get; set; }
        /// <summary>Times opened, left within 10 s (skipped), and watched to 90 % or more.</summary>
        public int Opens { get; set; }
        public int Skips { get; set; }
        public int Finished { get; set; }
        /// <summary>Tournament strength (Elo); null = never in a match (counts as 1500).</summary>
        public double? Elo { get; set; }
        /// <summary>Subtitle tracks inside the file, seen when it last played; null = not known.</summary>
        public int? Subs { get; set; }
        /// <summary>Comic volumes: the page to open at next time (0-based; written only in personal mode), the furthest
        /// page seen, and the pages seen as 1-based ranges ("1-48,60-72").</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? LastPage { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? MaxPage { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? Read { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public double Rating => Elo ?? 1500;
        /// <summary>Share of opens watched to the end (90 %), or null before the first open.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public double? FinishRate => Opens > 0 ? 100.0 * Finished / Opens : null;
    }

    public Dictionary<string, Usage> Stats { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Favourite moments (seconds), by the same id as <see cref="Stats"/>.</summary>
    public Dictionary<string, List<double>> Moments { get; set; } = new(StringComparer.Ordinal);

    public List<double> MomentsOf(MediaItem item) =>
        Moments.GetValueOrDefault(StatsId(item)) ?? (item.Fingerprint != null ? Moments.GetValueOrDefault("key:" + item.Key) : null) ?? new List<double>();

    public void SetMoments(MediaItem item, List<double> moments)
    {
        if (item.Fingerprint != null) Moments.Remove("key:" + item.Key);
        if (moments.Count == 0) Moments.Remove(StatsId(item));
        else Moments[StatsId(item)] = moments.OrderBy(t => t).ToList();
        _dirty = true;
    }

    public static string StatsId(MediaItem item) => item.Fingerprint ?? "key:" + item.Key;

    public Usage? UsageOf(MediaItem item) =>
        Stats.GetValueOrDefault(StatsId(item)) ?? (item.Fingerprint != null ? Stats.GetValueOrDefault("key:" + item.Key) : null);

    /// <summary>Count a tournament match (delta -1 takes it back).</summary>
    Usage GetOrAdd(MediaItem i)
    {
        var id = StatsId(i);
        if (!Stats.TryGetValue(id, out var u)) Stats[id] = u = new Usage();
        return u;
    }

    /// <summary>Remember how many subtitle tracks are inside the file (read from mpv when it plays).</summary>
    public void SetSubs(MediaItem item, int count)
    {
        var u = GetOrAdd(item);
        if (u.Subs == count) return;
        u.Subs = count;
        _dirty = true;
    }

    /// <summary>Count a tournament match and move both Elo ratings. Returns the points that changed hands.</summary>
    public double AddMatch(MediaItem winner, MediaItem loser)
    {
        var w = GetOrAdd(winner);
        var l = GetOrAdd(loser);
        w.Wins++;
        l.Losses++;
        double expected = 1 / (1 + Math.Pow(10, (l.Rating - w.Rating) / 400));
        double points = Math.Round(32 * (1 - expected), 1);
        w.Elo = w.Rating + points;
        l.Elo = l.Rating - points;
        _dirty = true;
        return points;
    }

    /// <summary>Take a match back (the points <see cref="AddMatch"/> returned).</summary>
    public void UndoMatch(MediaItem winner, MediaItem loser, double points)
    {
        var w = GetOrAdd(winner);
        var l = GetOrAdd(loser);
        w.Wins = Math.Max(0, w.Wins - 1);
        l.Losses = Math.Max(0, l.Losses - 1);
        w.Elo = w.Wins + w.Losses == 0 ? null : w.Rating - points;
        l.Elo = l.Wins + l.Losses == 0 ? null : l.Rating + points;
        _dirty = true;
    }

    /// <summary>One viewing session ended: was it a skip (left within 10 s) or watched to the end?</summary>
    public void AddSession(MediaItem item, bool skipped, bool finished)
    {
        var u = GetOrAdd(item);
        u.Opens++;
        if (skipped) u.Skips++;
        if (finished) u.Finished++;
        _dirty = true;
    }


    /// <summary>A comic page (0-based) was shown: note it in the pages read, the furthest page and, with
    /// <paramref name="remember"/>, the page to open at next time.</summary>
    public void ReadPage(MediaItem item, int page, bool remember)
    {
        var u = GetOrAdd(item);
        if (remember && u.LastPage != page) { u.LastPage = page; _dirty = true; }
        if (u.MaxPage is not { } max || page > max) { u.MaxPage = page; _dirty = true; }
        var read = AddToRanges(u.Read, page + 1);
        if (read != u.Read) { u.Read = read; _dirty = true; }
    }

    /// <summary>Add a page number to a range list such as "1-48,60-72" (kept sorted and merged).</summary>
    public static string AddToRanges(string? ranges, int n)
    {
        var list = new List<(int A, int B)>();
        foreach (var part in (ranges ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var ab = part.Split('-');
            if (int.TryParse(ab[0], out var a)) list.Add((a, ab.Length > 1 && int.TryParse(ab[1], out var b) ? b : a));
        }
        list.Add((n, n));
        list.Sort();
        var merged = new List<(int A, int B)>();
        foreach (var r in list)
            if (merged.Count > 0 && r.A <= merged[^1].B + 1) merged[^1] = (merged[^1].A, Math.Max(merged[^1].B, r.B));
            else merged.Add(r);
        return string.Join(",", merged.Select(r => r.A == r.B ? r.A.ToString() : $"{r.A}-{r.B}"));
    }
    public void AddWatch(MediaItem item, double seconds, bool countsAsPlay)
    {
        var id = StatsId(item);
        if (!Stats.TryGetValue(id, out var u))
        {
            // Watched before its fingerprint was known: carry that over.
            if (item.Fingerprint != null && Stats.Remove("key:" + item.Key, out var early)) u = early;
            Stats[id] = u ??= new Usage();
        }
        u.Seconds = Math.Round(u.Seconds + seconds, 1);
        AddDaily(id, seconds);
        if (countsAsPlay) { u.Plays++; u.LastPlayed = DateTime.Now; }
        _dirty = true;
    }
    public Dictionary<string, Hash> Hashes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // ---------------- tag registry ----------------

    /// <summary>
    /// Every tag ever used or made, in any library (lowercased name → name as written). A tag stays here
    /// with no files until it is deleted, so autocomplete and menus know it in every library.
    /// Colours and categories stay in settings.json (already global).
    /// </summary>
    public Dictionary<string, string>? Tags { get; set; }

    /// <summary>
    /// Tag renames and deletes not yet applied everywhere (lowercased old name → new name, "" = deleted).
    /// A library's .tags.json gets them when it is next opened.
    /// </summary>
    public Dictionary<string, string> TagRenames { get; set; } = new(StringComparer.Ordinal);

    Dictionary<string, string> Registry
    {
        get
        {
            if (Tags != null) return Tags;
            // First run with a registry: start from every tag the central records know.
            Tags = new(StringComparer.Ordinal);
            foreach (var r in Items.Values)
                foreach (var t in r.Tags) Tags.TryAdd(TagDb.AsciiLower(t), t);
            _dirty = true;
            return Tags;
        }
    }

    public IEnumerable<string> RegisteredTags => Registry.Values;

    /// <summary>A pending rename to another tag or a delete (not just a change of case).</summary>
    static bool IsMove(string key, string to) => to == "" || TagDb.AsciiLower(to) != key;

    /// <summary>Remember these tags (a tag in use again cancels a pending delete or rename of it).</summary>
    public void RegisterTags(IEnumerable<string> tags)
    {
        foreach (var t in tags)
        {
            var k = TagDb.AsciiLower(t);
            if (Registry.TryAdd(k, t)) _dirty = true;
            // A case-only rename (spelling to use everywhere) stays.
            if (TagRenames.TryGetValue(k, out var to) && IsMove(k, to)) { TagRenames.Remove(k); _dirty = true; }
        }
    }

    /// <summary>
    /// Rename a tag everywhere (to an existing tag: merge), or delete it (newTag null): the registry,
    /// every central record, and, through <see cref="TagRenames"/>, other libraries when they open.
    /// </summary>
    public void RenameTag(string tag, string? newTag)
    {
        var k = TagDb.AsciiLower(tag);
        Registry.Remove(k);
        if (newTag != null)
        {
            var nk = TagDb.AsciiLower(newTag);
            if (nk == k) Registry[k] = newTag; // case change only: the new spelling everywhere
            else { Registry.TryAdd(nk, newTag); newTag = Registry[nk]; } // merging: keep the existing spelling
            if (nk != k && TagRenames.TryGetValue(nk, out var pending) && IsMove(nk, pending)) TagRenames.Remove(nk);
        }
        // Earlier renames into this tag now lead to its new name.
        foreach (var (old, to) in TagRenames.ToList())
            if (to != "" && TagDb.AsciiLower(to) == k) TagRenames[old] = newTag ?? "";
        TagRenames[k] = newTag ?? "";
        foreach (var r in Items.Values)
        {
            var tags = ApplyRenames(r.Tags, out bool changed);
            if (changed) r.Tags = tags;
        }
        _dirty = true;
    }

    /// <summary>A copy of the tag registry, pending renames and every record's tags, to undo a tag clean-up.</summary>
    public sealed record TagState(Dictionary<string, string> Registry, Dictionary<string, string> Renames, Dictionary<string, List<string>> RecordTags);

    public TagState SaveTagState() => new(
        new Dictionary<string, string>(Registry, StringComparer.Ordinal),
        new Dictionary<string, string>(TagRenames, StringComparer.Ordinal),
        Items.ToDictionary(p => p.Key, p => new List<string>(p.Value.Tags), StringComparer.Ordinal));

    public void RestoreTagState(TagState s)
    {
        Tags = new Dictionary<string, string>(s.Registry, StringComparer.Ordinal);
        TagRenames = new Dictionary<string, string>(s.Renames, StringComparer.Ordinal);
        foreach (var (key, tags) in s.RecordTags)
            if (Items.TryGetValue(key, out var r)) r.Tags = new List<string>(tags);
        _dirty = true;
    }

    /// <summary>The tags after pending renames and deletes (sorted like .tags.json), and whether any changed.</summary>
    public List<string> ApplyRenames(List<string> tags, out bool changed)
    {
        changed = false;
        if (TagRenames.Count == 0 || tags.Count == 0) return tags;
        var result = new List<string>();
        foreach (var t in tags)
        {
            var to = TagRenames.TryGetValue(TagDb.AsciiLower(t), out var n) ? n : t;
            if (!string.Equals(to, t, StringComparison.Ordinal)) changed = true;
            if (to != "" && !result.Any(x => TagDb.AsciiLower(x) == TagDb.AsciiLower(to))) result.Add(to);
            else if (to != "") changed = true;
        }
        if (!changed) return tags;
        result.Sort(StringComparer.Ordinal);
        return result;
    }

    /// <summary>
    /// Files carrying each tag across every library: this library's items, plus central records of files
    /// outside it. Keyed by lowercased tag.
    /// </summary>
    public Dictionary<string, int> GlobalTagCounts(IReadOnlyCollection<MediaItem> here)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        void Add(IEnumerable<string> tags)
        {
            foreach (var k in tags.Select(TagDb.AsciiLower).Distinct())
                counts[k] = counts.GetValueOrDefault(k) + 1;
        }
        var fps = new HashSet<string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in here)
        {
            if (i.Fingerprint != null) fps.Add(i.Fingerprint);
            paths.Add(i.FullPath);
            Add(i.Tags);
        }
        foreach (var (fp, r) in Items)
            if (!fps.Contains(fp) && (r.Path == null || !paths.Contains(r.Path))) Add(r.Tags);
        return counts;
    }

    bool _dirty;

    public static string FilePath { get; } = System.IO.Path.Combine(
        AppInfo.DataDir, "library.json");

    // ---------------- one tier for identical copies ----------------

    /// <summary>The last decision about the tier of a file and all its identical copies (by fingerprint).</summary>
    public sealed class SharedTier
    {
        /// <summary>Tier folder name; null = the rating was cleared.</summary>
        public string? Tier { get; set; }
        /// <summary>When it was decided (UTC).</summary>
        public DateTime At { get; set; }
        /// <summary>Copies that already have it. Any other copy takes it when its library opens.</summary>
        public List<string> Paths { get; set; } = new();
        public bool Has(string path) => Paths.Contains(path, StringComparer.OrdinalIgnoreCase);
    }

    public Dictionary<string, SharedTier> SharedTiers { get; set; } = new(StringComparer.Ordinal);

    public void ShareTier(string fp, string? tier, IEnumerable<string> paths)
    {
        SharedTiers[fp] = new SharedTier { Tier = tier, At = DateTime.UtcNow, Paths = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList() };
        _dirty = true;
    }

    public void NoteShared(string fp, string path)
    {
        if (SharedTiers.GetValueOrDefault(fp) is not { } s || s.Has(path)) return;
        s.Paths.Add(path);
        _dirty = true;
    }

    /// <summary>Undo: the decision before (null = there was none).</summary>
    public void RestoreShared(string fp, SharedTier? before)
    {
        if (before == null) SharedTiers.Remove(fp); else SharedTiers[fp] = before;
        _dirty = true;
    }

    /// <summary>Change only the tier of a record, whichever copy it is about. Made from <paramref name="entry"/> when there is none.</summary>
    public void SetTier(string fp, string? tier, Entry? entry, string? key, string? path)
    {
        if (Items.TryGetValue(fp, out var r))
        {
            if (r.Tier == tier) return;
            r.Tier = tier;
            if (tier == null && r.Tags.Count == 0) Items.Remove(fp);
        }
        else if (tier != null) Items[fp] = new Record { Tier = tier, Tags = new List<string>(entry?.Tags ?? new()), Key = key, Path = path };
        else return;
        _dirty = true;
    }

    static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };


    // ---------------- tier history ----------------

    /// <summary>One tier change. Tiers are stored as folder names ("1_S"; null = unrated) so they stay valid
    /// when tiers are renamed and when ratings later move out of folders into this database.</summary>
    public sealed class TierChange
    {
        /// <summary>When it happened (UTC).</summary>
        public DateTime At { get; set; }
        public string? From { get; set; }
        public string? To { get; set; }
        /// <summary>What changed it: manual, arena, undo, cleanup, duplicates, tier deleted, outside (moved by another program),
        /// copy (a different tier an identical copy had before it took this one).</summary>
        public string Src { get; set; } = "manual";
    }

    /// <summary>Tier changes, oldest first, by the same id as <see cref="Stats"/> (content fingerprint, so moves keep it).</summary>
    public Dictionary<string, List<TierChange>> TierHistory { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The file's tier changes, oldest first (also those saved before its fingerprint was known).</summary>
    public List<TierChange> TierHistoryOf(MediaItem item)
    {
        var list = new List<TierChange>(TierHistory.GetValueOrDefault(StatsId(item)) ?? new());
        if (item.Fingerprint != null && TierHistory.GetValueOrDefault("key:" + item.Key) is { } early) list.AddRange(early);
        return list.OrderBy(c => c.At).ToList();
    }

    /// <summary>Record a tier change. Changes within a minute from the same source fold into one
    /// (rating keys pressed in a row), and one that ends where it started disappears.</summary>
    public void RecordTier(MediaItem item, string? from, string? to, string src) => RecordTier(StatsId(item), from, to, src);

    /// <summary>A tier change of anything with an id: a file's stats id, or "series:&lt;key&gt;" for a comic series.</summary>
    public void RecordTier(string id, string? from, string? to, string src)
    {
        if (from == to) return;
        if (!TierHistory.TryGetValue(id, out var list)) TierHistory[id] = list = new();
        var now = DateTime.UtcNow;
        if (list.Count > 0 && list[^1] is { } last && last.Src == src && last.To == from && now - last.At < TimeSpan.FromMinutes(1))
        {
            last.To = to;
            last.At = now;
            if (last.From == last.To) list.RemoveAt(list.Count - 1);
        }
        else list.Add(new TierChange { At = now, From = from, To = to, Src = src });
        if (list.Count == 0) TierHistory.Remove(id);
        _dirty = true;
    }

    /// <summary>A copy took the shared tier. That decision is in the history already (copies have one history), so only a
    /// rating that would be lost without a trace is written down.</summary>
    public void RecordCopyTier(MediaItem item, string? from, string? to)
    {
        if (from == null || TierHistoryOf(item).Any(c => c.From == from || c.To == from)) return;
        RecordTier(item, from, to, "copy");
    }

    /// <summary>On opening: a file whose tier differs from its last recorded one was changed elsewhere (moved by hand).</summary>
    public void CheckTier(MediaItem item, string? now)
    {
        var list = TierHistoryOf(item);
        if (list.Count > 0 && list[^1].To != now) RecordTier(item, list[^1].To, now, "outside");
    }


    // ---------------- trophy room ----------------

    /// <summary>Seconds watched per day ("yyyy-MM-dd" → id → seconds), for tags of the week / month. Kept 400 days.</summary>
    public Dictionary<string, Dictionary<string, double>> Daily { get; set; } = new(StringComparer.Ordinal);

    void AddDaily(string id, double seconds)
    {
        var day = DateTime.Now.ToString("yyyy-MM-dd");
        if (!Daily.TryGetValue(day, out var d))
        {
            Daily[day] = d = new(StringComparer.Ordinal);
            var cut = DateTime.Now.AddDays(-400).ToString("yyyy-MM-dd");
            foreach (var old in Daily.Keys.Where(k => string.CompareOrdinal(k, cut) < 0).ToList()) Daily.Remove(old);
        }
        d[id] = Math.Round(d.GetValueOrDefault(id) + seconds, 1);
    }

    /// <summary>Seconds watched per id from this day on (local date).</summary>
    public Dictionary<string, double> WatchedSince(DateTime from)
    {
        var start = from.ToString("yyyy-MM-dd");
        var sum = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (day, d) in Daily)
            if (string.CompareOrdinal(day, start) >= 0)
                foreach (var (id, s) in d) sum[id] = sum.GetValueOrDefault(id) + s;
        return sum;
    }

    /// <summary>A Hall of Fame place: once in, a file stays (it keeps its place even if it drops out of S).</summary>
    public sealed class Fame
    {
        public DateTime At { get; set; }
        /// <summary>"s-tier" (held S long enough) or "champion" (won a tournament).</summary>
        public string Why { get; set; } = "";
        /// <summary>The name when it got in, to show it even when the file is gone or in another library.</summary>
        public string Name { get; set; } = "";
        public string Note { get; set; } = "";
    }

    /// <summary>Hall of Fame by the same id as <see cref="Stats"/>.</summary>
    public Dictionary<string, Fame> HallOfFame { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Puts a file in the Hall of Fame (first reason wins). True when it is new there.</summary>
    public bool Induct(MediaItem item, string why, string note)
    {
        var id = StatsId(item);
        if (HallOfFame.ContainsKey(id) || (item.Fingerprint != null && HallOfFame.ContainsKey("key:" + item.Key))) return false;
        HallOfFame[id] = new Fame { At = DateTime.UtcNow, Why = why, Name = item.Name, Note = note };
        _dirty = true;
        return true;
    }


    // ---------------- comic reader views ----------------

    /// <summary>Comic reader view settings (<see cref="ReaderPrefs"/> text): by volume (same id as <see cref="Stats"/>)
    /// and by series ("series:" + the series folder's full path, lowercase).</summary>
    public Dictionary<string, string> ReaderViews { get; set; } = new(StringComparer.Ordinal);

    public string? ReaderViewOf(MediaItem item) => ReaderViews.GetValueOrDefault(StatsId(item));
    public string? SeriesViewOf(string folder) => ReaderViews.GetValueOrDefault("series:" + folder.ToLowerInvariant());

    public void SetReaderView(MediaItem item, string? series, ReaderPrefs volume, ReaderPrefs forSeries)
    {
        ReaderViews[StatsId(item)] = volume.ToString();
        if (series != null) ReaderViews["series:" + series.ToLowerInvariant()] = forSeries.ToString();
        _dirty = true;
    }

    // ---------------- date added, picture size ----------------

    /// <summary>When a file first appeared in any library (UTC), by the same id as <see cref="Stats"/>.
    /// Files the app knew before this was kept (2026-12-16) got their file creation time once.</summary>
    public Dictionary<string, DateTime> Added { get; set; } = new(StringComparer.Ordinal);

    public DateTime? AddedOf(MediaItem item) =>
        item.Online is { } rec ? rec.Added
        : Added.TryGetValue(StatsId(item), out var t) || (item.Fingerprint != null && Added.TryGetValue("key:" + item.Key, out t)) ? t.ToLocalTime()
        : null;

    /// <summary>Remember the first-seen time of a file not seen before (<paramref name="known"/>: the app already
    /// knew it, so use its creation time instead of now).</summary>
    public void NoteAdded(MediaItem item, bool known)
    {
        if (item.IsOnline || AddedOf(item) != null) return;
        Added[StatsId(item)] = known ? item.Created.ToUniversalTime() : DateTime.UtcNow;
        _dirty = true;
    }

    /// <summary>Picture size and frame rate read from Windows; 0×0 = Windows has none (kept so it isn't read again).</summary>
    public sealed record Picture(int W, int H, double Fps)
    {
        /// <summary>The shorter side, as in "1080p" (also for portrait videos).</summary>
        [System.Text.Json.Serialization.JsonIgnore] public int Lines => Math.Min(W, H);
    }

    public Dictionary<string, Picture> Pictures { get; set; } = new(StringComparer.Ordinal);

    public Picture? PictureOf(MediaItem item) =>
        Pictures.GetValueOrDefault(StatsId(item)) ?? (item.Fingerprint != null ? Pictures.GetValueOrDefault("key:" + item.Key) : null);

    public void SetPicture(MediaItem item, Picture p)
    {
        // Identical copies share an id: a copy Windows can't read (odd extension) must not wipe a known size.
        if (p.W == 0 && PictureOf(item) is { W: > 0 }) return;
        Pictures[StatsId(item)] = p;
        _dirty = true;
    }

    public static CentralDb Current { get; } = Load();

    /// <summary>Set by a restore: nothing is saved for the rest of this run (the app restarts).</summary>
    public static bool Frozen { get; set; }

    /// <summary>Why library.json was replaced on start (it couldn't be read), for a message; null = it was fine.</summary>
    public static string? Recovered { get; private set; }

    static CentralDb Load()
    {
        if (!File.Exists(FilePath)) return new CentralDb();
        string? text = null;
        for (int i = 0; i < 5 && text == null; i++) // a virus scanner or sync tool may hold it for a moment
        {
            try { text = File.ReadAllText(FilePath, Encoding.UTF8); }
            catch (Exception) { Thread.Sleep(200); }
        }
        if (text != null && Parse(text) is { } db)
        {
            Backups.MaybeDaily(text);
            return db;
        }

        // Damaged or unreadable: keep it aside (the next save would push it over the good .bak), then take the
        // newest copy that reads: the .bak, else the backups.
        var broken = System.IO.Path.Combine(AppInfo.DataDir, $"library.broken-{DateTime.Now:yyyy-MM-dd_HHmmss}.json");
        try { File.Copy(FilePath, broken, overwrite: true); } catch (Exception) { broken = ""; }
        var sources = new List<(string Name, Func<string?> Read)>
        {
            (L.T("backup.fromBak", "the previous save (library.json.bak)"), () => File.Exists(FilePath + ".bak") ? File.ReadAllText(FilePath + ".bak", Encoding.UTF8) : null),
        };
        foreach (var b in Backups.List())
            sources.Add((L.F("backup.fromZip", "the backup of {0}", b.Made.ToString("g")), () => Backups.ReadCentral(b.Path)));
        foreach (var (name, read) in sources)
        {
            string? t = null;
            try { t = read(); } catch (Exception) { }
            if (t == null || Parse(t) is not { } good) continue;
            try { File.WriteAllText(FilePath, t, new UTF8Encoding(false)); } catch (Exception) { good._dirty = true; }
            Recovered = L.F("backup.recovered", "The library database (library.json) could not be read, so Tier Player restored {0}.", name)
                + (broken != "" ? "\n\n" + L.F("backup.keptBroken", "The damaged file was kept as {0}.", broken) : "");
            return good;
        }
        Recovered = L.T("backup.lost", "The library database (library.json) could not be read and no backup could be read either, so Tier Player started with an empty one. Ratings and tags in your folders' .tags.json files are still there.")
            + (broken != "" ? "\n\n" + L.F("backup.keptBroken", "The damaged file was kept as {0}.", broken) : "");
        return new CentralDb();
    }

    static CentralDb? Parse(string text)
    {
        try
        {
            {
                var db = JsonSerializer.Deserialize<CentralDb>(text, Json);
                if (db != null)
                {
                    db.Items = new(db.Items, StringComparer.Ordinal);
                    db.Hashes = new(db.Hashes, StringComparer.OrdinalIgnoreCase);
                    db.Stats = new(db.Stats ?? new(), StringComparer.Ordinal);
                    db.Moments = new(db.Moments ?? new(), StringComparer.Ordinal);
                    db.TierHistory = new(db.TierHistory ?? new(), StringComparer.Ordinal);
                    db.Daily = new(db.Daily ?? new(), StringComparer.Ordinal);
                    db.HallOfFame = new(db.HallOfFame ?? new(), StringComparer.Ordinal);
                    db.Added = new(db.Added ?? new(), StringComparer.Ordinal);
                    db.Pictures = new(db.Pictures ?? new(), StringComparer.Ordinal);
                    db.SharedTiers = new(db.SharedTiers ?? new(), StringComparer.Ordinal);
                    if (db.Tags != null) db.Tags = new(db.Tags, StringComparer.Ordinal);
                    db.TagRenames = new(db.TagRenames ?? new(), StringComparer.Ordinal);
                    return db;
                }
            }
        }
        catch (Exception) { }
        return null;
    }

    // ---------------- fingerprints ----------------

    public string? CachedFingerprint(string path, long size, DateTime modified) =>
        Hashes.TryGetValue(path, out var h) && h.Size == size && h.Modified == modified.ToUniversalTime().Ticks ? h.Fp : null;

    public void RememberFingerprint(string path, long size, DateTime modified, string fp)
    {
        var h = new Hash(size, modified.ToUniversalTime().Ticks, fp);
        if (Hashes.TryGetValue(path, out var old) && old == h) return;
        Hashes[path] = h;
        _dirty = true;
    }

    // ---------------- records ----------------

    public Record? Get(string fp) => Items.GetValueOrDefault(fp);

    /// <summary>Mirror an entry (null or empty removes it).</summary>
    public void Put(string fp, Entry? entry, string key, string path)
    {
        if (entry == null || entry.IsEmpty)
        {
            if (Items.Remove(fp)) _dirty = true;
            return;
        }
        if (Items.TryGetValue(fp, out var r) && r.Tier == entry.Tier && r.Tags.SequenceEqual(entry.Tags)
            && r.Key == key && string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase)) return;
        Items[fp] = new Record { Tier = entry.Tier, Tags = new List<string>(entry.Tags), Key = key, Path = path };
        _dirty = true;
    }

    public static Entry ToEntry(Record r) => new() { Tier = r.Tier, Tags = new List<string>(r.Tags) };

    // ---------------- saving ----------------

    /// <summary>Atomic: write .tmp, keep .bak, then replace.</summary>
    public void SaveIfChanged()
    {
        if (!_dirty || Frozen) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            var text = JsonSerializer.Serialize(this, Json);
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak", ignoreMetadataErrors: true);
            else File.Move(tmp, FilePath);
            _dirty = false;
            Backups.MaybeDaily(text);
        }
        catch (Exception ex) { Crash.Log("saving the central database", ex); /* tried again on the next change */ }
    }
}
