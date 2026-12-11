using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TierViewer;

/// <summary>
/// One database for every library, in %APPDATA%\TierViewer\library.json, keyed by content fingerprint.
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
    public void AddMatch(MediaItem winner, MediaItem loser, int delta)
    {
        Usage Get(MediaItem i)
        {
            var id = StatsId(i);
            if (!Stats.TryGetValue(id, out var u)) Stats[id] = u = new Usage();
            return u;
        }
        Get(winner).Wins = Math.Max(0, Get(winner).Wins + delta);
        Get(loser).Losses = Math.Max(0, Get(loser).Losses + delta);
        _dirty = true;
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
        if (countsAsPlay) { u.Plays++; u.LastPlayed = DateTime.Now; }
        _dirty = true;
    }
    public Dictionary<string, Hash> Hashes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    bool _dirty;

    public static string FilePath { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TierViewer", "library.json");

    static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static CentralDb Current { get; } = Load();

    static CentralDb Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var db = JsonSerializer.Deserialize<CentralDb>(File.ReadAllText(FilePath, Encoding.UTF8), Json);
                if (db != null)
                {
                    db.Items = new(db.Items, StringComparer.Ordinal);
                    db.Hashes = new(db.Hashes, StringComparer.OrdinalIgnoreCase);
                    db.Stats = new(db.Stats ?? new(), StringComparer.Ordinal);
                    db.Moments = new(db.Moments ?? new(), StringComparer.Ordinal);
                    return db;
                }
            }
        }
        catch (Exception) { /* unreadable: start empty; the .bak keeps the last good copy */ }
        return new CentralDb();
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
        if (!_dirty) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json), new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak", ignoreMetadataErrors: true);
            else File.Move(tmp, FilePath);
            _dirty = false;
        }
        catch (Exception) { /* tried again on the next change */ }
    }
}
