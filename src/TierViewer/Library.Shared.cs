using System.IO;

namespace TierViewer;

/// <summary>
/// One tier for every identical copy of a file (hard links included), in this library and in the others.
/// Tags of copies stay their own; only the tier is shared.
/// Copies that already had different tiers keep them until one of them is rated: that rating then goes to all of them.
/// </summary>
public sealed partial class Library
{
    /// <summary>What a shared tier change replaced, so undo puts back exactly that.</summary>
    sealed record SharedUndo(string Fp, CentralDb.SharedTier? Before, string? RecordTier, List<(MediaItem Item, string? Tier)> Copies);

    /// <summary>Ratings made before the file's fingerprint was read: shared once it arrives.</summary>
    readonly Dictionary<MediaItem, EntryUndo> _early = new();

    /// <summary>Whole files only: the fingerprint of a picture folder changes with every picture added to it.</summary>
    static bool Shares(string? fp) => fp != null && fp.StartsWith("v1:", StringComparison.Ordinal);

    /// <summary>The item's tier was just decided (rated, cleared): every copy takes it, here now and in other libraries when they open.</summary>
    SharedUndo? ShareTier(MediaItem item)
    {
        if (item.Fingerprint is not { } fp || !Shares(fp)) return null;
        var central = CentralDb.Current;
        var tier = item.Stars is { } s ? Config.ByStars(s)?.Folder : null;
        var copies = Items.Where(i => i != item && i.Fingerprint == fp).ToList();
        var undo = new SharedUndo(fp, central.SharedTiers.GetValueOrDefault(fp), central.Get(fp)?.Tier,
            copies.Where(c => c.Key != item.Key).Select(c => (c, Db.Get(c.Key)?.Tier)).ToList());
        central.ShareTier(fp, tier, copies.Prepend(item).Select(i => i.FullPath));
        central.SetTier(fp, tier, Db.Get(item.Key), item.Key, item.FullPath);
        foreach (var c in copies)
            if (c.Key == item.Key) RefreshCopy(c); // same name and size: one entry for both
            else SetCopyTier(c, tier);
        return undo;
    }

    void UndoShared(SharedUndo u)
    {
        var central = CentralDb.Current;
        central.RestoreShared(u.Fp, u.Before);
        central.SetTier(u.Fp, u.RecordTier, null, null, null);
        foreach (var (item, tier) in u.Copies)
        {
            var e = Db.GetOrCreate(item.Key);
            e.Tier = tier;
            Db.Set(item.Key, e);
        }
        foreach (var i in Items.Where(i => i.Fingerprint == u.Fp)) RefreshCopy(i);
    }

    void SetCopyTier(MediaItem item, string? tier)
    {
        var e = Db.GetOrCreate(item.Key);
        e.Tier = tier ?? (FolderStars(item) != null ? "" : null);
        Db.Set(item.Key, e);
        RefreshCopy(item);
    }

    void RefreshCopy(MediaItem item) { using (Source("copy")) Refresh(item); }

    /// <summary>
    /// The tier a copy has from a decision made on another copy. True when this item's tier changed.
    /// A copy already brought in line that differs again was changed by another program: that is the newer decision.
    /// </summary>
    bool FollowShared(MediaItem item, string fp)
    {
        var central = CentralDb.Current;
        if (!Shares(fp) || central.SharedTiers.GetValueOrDefault(fp) is not { } shared) return false;
        var want = Config.StarsOf(shared.Tier);
        if (shared.Tier != null && want == null) return false; // a tier that no longer exists
        bool changed = false;
        if (item.Stars != want)
        {
            if (shared.Has(item.FullPath)) ShareTier(item);
            else { SetCopyTier(item, shared.Tier); FixUndo(item.Key, e => e.Tier = Db.Get(item.Key)?.Tier); }
            changed = true;
        }
        central.NoteShared(fp, item.FullPath);
        return changed;
    }

    /// <summary>
    /// Mirror an entry into the central record. The record of another copy that still exists and has a different tier
    /// is left alone: opening a library must not decide which of two ratings counts.
    /// </summary>
    void PutRated(string fp, MediaItem item)
    {
        var central = CentralDb.Current;
        var entry = Db.Get(item.Key);
        if (Shares(fp) && central.Get(fp) is { Tier: not null, Path: { } path } rec && rec.Tier != entry?.Tier
            && !Same(path, item.FullPath) && File.Exists(path)) return;
        central.Put(fp, entry, item.Key, item.FullPath);
    }

    /// <summary>
    /// Fingerprints arrived for these items. An item with an entry here is copied into the central database; one without
    /// gets its rating and tags back from there when it was renamed or moved, or the tier alone when it is a copy.
    /// </summary>
    public void ApplyFingerprints(IEnumerable<(MediaItem Item, string Fp)> found)
    {
        var central = CentralDb.Current;
        int restored = 0, copied = 0;
        var here = Items.ToHashSet();
        var list = found.Where(f => here.Contains(f.Item)).ToList();
        foreach (var (item, fp) in list) item.Fingerprint = fp;
        // Several unrated identical copies: no way to tell which one was renamed, so none gets the old one's tags.
        var unrated = Items.Where(i => i.Fingerprint != null && Db.Get(i.Key) is not { IsEmpty: false })
            .GroupBy(i => i.Fingerprint!).ToDictionary(g => g.Key, g => g.Count());

        // Rated ones first, so copies without a tier find it whatever the order.
        var rated = list.Where(f => Db.Get(f.Item.Key)?.Tier != null || _early.ContainsKey(f.Item)).ToList();
        foreach (var (item, fp) in rated)
        {
            if (_early.Remove(item, out var rec)) { rec.Shared = ShareTier(item); _saveDirty = true; }
            else if (FollowShared(item, fp)) copied++;
            if (Db.Get(item.Key) is { IsEmpty: false }) PutRated(fp, item);
        }
        foreach (var (item, fp) in list.Except(rated).ToList())
        {
            var rec = central.Get(fp);
            if (Db.Get(item.Key) is not { IsEmpty: false } && rec != null && (rec.Tier != null || rec.Tags.Count > 0)
                // The rated file still exists where it was: this is an identical copy, not the same file.
                && !(rec.Path != null && !Same(rec.Path, item.FullPath) && (File.Exists(rec.Path) || item.IsFolder && Directory.Exists(rec.Path)))
                && unrated.GetValueOrDefault(fp) <= 1)
            {
                Db.Set(item.Key, CentralDb.ToEntry(rec));
                // Renamed inside this library: drop the entry left under the old name.
                if (rec.Key is { } oldKey && oldKey != item.Key && !Items.Any(i => i.Key == oldKey))
                {
                    Db.Files.Remove(oldKey);
                    Db.Volumes.Remove(oldKey);
                    if (Db.Meta.Remove(oldKey, out var secs)) Db.Meta.TryAdd(item.Key, secs);
                }
                Refresh(item);
                restored++;
            }
            if (FollowShared(item, fp)) copied++;
            else if (Shares(fp) && item.Stars == null && Db.Get(item.Key)?.Tier == null && !central.SharedTiers.ContainsKey(fp)
                     && rec is { Tier: { } tier } && Config.StarsOf(tier) != null && !(rec.Path != null && Same(rec.Path, item.FullPath)))
            {
                SetCopyTier(item, tier);
                FixUndo(item.Key, e => e.Tier ??= tier);
                copied++;
            }
            if (Db.Get(item.Key) is { IsEmpty: false }) PutRated(fp, item);
        }

        if (restored + copied > 0)
        {
            _saveDirty = true;
            if (restored > 0)
                Say(restored == 1 ? L.T("library.Found 1 rating for a renamed or moved file", "Found 1 rating for a renamed or moved file")
                                  : L.F("library.Found {} ratings for renamed or moved files", "Found {0} ratings for renamed or moved files", restored));
            else if (copied > 0) Say(L.F("library.copiesFollowed", "{0} files took the tier of an identical copy", copied));
            RaiseChanged();
        }
        if (_saveDirty) Flush();
        else central.SaveIfChanged();
    }

    /// <summary>Carry a change that is not on the undo stack into the entries undo and redo would put back.</summary>
    void FixUndo(string key, Action<Entry> change)
    {
        Entry? Fixed(Entry? old)
        {
            var e = old?.Clone() ?? new Entry();
            change(e);
            return e.IsEmpty ? null : e;
        }
        foreach (var r in _undo.SelectMany(u => u switch
                 {
                     EntryUndo e => new[] { e },
                     GroupUndo g => g.Parts.ToArray(),
                     _ => Array.Empty<EntryUndo>(),
                 }).Concat(_redo).Where(r => r.Key == key))
        {
            r.Prev = Fixed(r.Prev);
            r.After = Fixed(r.After);
        }
        foreach (var b in _undo.OfType<BatchUndo>())
            if (b.Prevs.TryGetValue(key, out var prev)) b.Prevs[key] = Fixed(prev);
    }
}
