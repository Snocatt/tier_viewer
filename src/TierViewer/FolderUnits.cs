using System.IO;
using System.Text.Json.Nodes;

namespace TierViewer;

/// <summary>
/// Rating unit per folder (image viewer slice 11, spec "폴더별 평가 단위 바꾸기"). Normally the deepest folder of
/// pictures is one volume. "images": every picture in the folder is an item of its own, keyed name|size like a
/// video (photo books, illustration folders). "merged": the folder and all its sub-folders are read and rated as one
/// volume (serials kept as hundreds of chapter folders). Stored in .tags.json settings.units, paths relative to the
/// library root, lowercased, '/' separated: { "photos/2024": "images", "weekly/serial x": "merged" }.
/// </summary>
public static class FolderUnits
{
    public const string Images = "images", Merged = "merged";

    /// <summary>Full folder path (lowercased, no trailing slash) → unit, for the open local library.</summary>
    static readonly Dictionary<string, string> Map = new(StringComparer.Ordinal);

    static string Norm(string dir) => Path.GetFullPath(dir).TrimEnd('\\', '/').ToLowerInvariant();

    static string RelKey(string root, string dir) => Path.GetRelativePath(root, dir).Replace('\\', '/').ToLowerInvariant();

    /// <summary>Takes the units of the library at <paramref name="root"/> (called before its files are listed).</summary>
    public static void Load(string root, JsonObject settings)
    {
        Map.Clear();
        if (settings["units"] is not JsonObject units) return;
        foreach (var (rel, value) in units)
            if (value?.GetValue<string>() is Images or Merged)
                try { Map[Norm(Path.Combine(root, rel))] = value.GetValue<string>(); } catch (Exception) { }
    }

    public static string? Of(string dir) => Map.Count == 0 ? null : Map.GetValueOrDefault(Norm(dir));

    /// <summary>Sets or clears (null) the unit of a folder in the library's database.</summary>
    public static void Set(TagDb db, string root, string dir, string? unit)
    {
        var units = db.Settings["units"] as JsonObject ?? (JsonObject)(db.Settings["units"] = new JsonObject());
        var key = RelKey(root, dir);
        if (unit == null) units.Remove(key); else units[key] = unit;
        if (units.Count == 0) db.Settings.Remove("units");
        if (unit == null) Map.Remove(Norm(dir)); else Map[Norm(dir)] = unit;
    }

    /// <summary>The nearest folder at or above <paramref name="dir"/> read as one volume, or null.</summary>
    public static string? MergedAt(string dir)
    {
        if (Map.Count == 0) return null;
        for (var d = Path.GetFullPath(dir).TrimEnd('\\', '/'); !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
            if (Map.GetValueOrDefault(d.ToLowerInvariant()) == Merged) return d;
        return null;
    }
}

public sealed partial class Library
{
    /// <summary>A moved item keeps its folder's rating unit: a picture rated on its own makes its new folder a
    /// pictures-one-by-one folder too; a joined volume stays joined under its new name.</summary>
    void UnitFollows(MediaItem item, string from, string to)
    {
        if (item.IsFolder)
        {
            if (FolderUnits.Of(from) != FolderUnits.Merged) return;
            FolderUnits.Set(Db, Root, from, null);
            FolderUnits.Set(Db, Root, to, FolderUnits.Merged);
        }
        else if (Volumes.IsImage(to) && Path.GetDirectoryName(from) is { } oldDir && Path.GetDirectoryName(to) is { } newDir
                 && FolderUnits.Of(oldDir) == FolderUnits.Images)
        {
            if (FolderUnits.Of(newDir) == null) FolderUnits.Set(Db, Root, newDir, FolderUnits.Images);
            // The last picture left: the old folder's entry goes (it comes back with an undo).
            bool left;
            try { left = Directory.Exists(oldDir) && Directory.EnumerateFiles(oldDir).Any(Volumes.IsImage); } catch (Exception) { left = true; }
            if (!left) FolderUnits.Set(Db, Root, oldDir, null);
        }
        else return;
        Save();
    }
}

public sealed partial class Library
{
    /// <summary>"This page as cover": the volume's cover becomes this page (0-based); null = the first page again.</summary>
    public void SetCover(MediaItem item, int? page, string crop = "")
    {
        if (!item.IsVolume || item.IsPicture) return;
        if (!Db.Volumes.TryGetValue(item.Key, out var rec)) Db.Volumes[item.Key] = rec = new VolumeRecord { Pages = item.Pages };
        rec.Cover = page is > 0 ? page : null;
        item.CoverPage = rec.Cover;
        rec.CoverCrop = item.CoverCrop = crop;
        Save();
        RaiseChanged();
    }
}
