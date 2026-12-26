using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace TierViewer;

/// <summary>
/// Comic volumes: a leaf folder of images or an archive (.zip .cbz .rar .cbr .7z .cb7) is one item, like a video file.
/// Folder rules (docs/image-viewer): a folder with 2+ images directly in it is a volume; a folder that also holds
/// videos counts only its videos (cover or poster images don't become volumes); images next to subfolders are one
/// volume and each subfolder is looked at on its own.
/// </summary>
public static class Volumes
{
    /// <summary>The everyday picture types (also the ones offered in Windows default apps).</summary>
    public static readonly HashSet<string> CommonImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".avif", ".jxl", ".heic", ".heif" };

    /// <summary>Camera raw files (decoded by Magick.NET; a page takes longer than a JPEG).</summary>
    public static readonly HashSet<string> RawExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".dng", ".cr2", ".cr3", ".crw", ".nef", ".nrw", ".arw", ".sr2", ".orf", ".rw2", ".pef", ".raf" };

    /// <summary>Every picture type the reader opens: the common ones, Photoshop, game textures, JPEG 2000, JPEG XR,
    /// older formats and camera raw.</summary>
    public static readonly HashSet<string> ImageExtensions = new(CommonImageExtensions
        .Concat([".psd", ".psb", ".tga", ".dds", ".jp2", ".j2k", ".jxr", ".wdp", ".hdp", ".ico", ".pcx", ".ppm", ".pgm", ".pnm", ".qoi"])
        .Concat(RawExtensions), StringComparer.OrdinalIgnoreCase);

    public static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".zip", ".cbz", ".rar", ".cbr", ".7z", ".cb7" };

    public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path));
    public static bool IsArchive(string path) => ArchiveExtensions.Contains(Path.GetExtension(path));

    /// <summary>Folders and names that never hold pages (macOS archive leftovers).</summary>
    static bool Junk(string name) => name.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase) || name.StartsWith("._");

    static readonly EnumerationOptions Flat = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };

    /// <summary>The pages of a folder volume: images directly in it, in natural order. A merged folder
    /// (FolderUnits) adds its sub-folders' pages after them, each sub-folder in natural order.</summary>
    public static List<FileInfo> FolderPages(string dir)
    {
        var pages = DirectPages(dir);
        if (FolderUnits.Of(dir) == FolderUnits.Merged) pages.AddRange(Chapters(dir).SelectMany(DirectPages));
        return pages;
    }

    /// <summary>The sub-folders of a merged volume that hold pages, in reading order (chapter marks).</summary>
    public static List<string> Chapters(string dir)
    {
        var found = new List<string>();
        void Walk(string d)
        {
            List<string> subs;
            try
            {
                subs = Directory.EnumerateDirectories(d, "*", Flat).Where(s => !Path.GetFileName(s).StartsWith('.') && !Junk(Path.GetFileName(s)))
                    .OrderBy(s => MediaItem.NaturalKey(Path.GetFileName(s)), StringComparer.Ordinal).ToList();
            }
            catch (Exception) { return; }
            foreach (var s in subs)
            {
                found.Add(s);
                Walk(s);
            }
        }
        Walk(dir);
        return found;
    }

    static List<FileInfo> DirectPages(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).EnumerateFiles("*", Flat)
                .Where(f => IsImage(f.Name) && !Junk(f.Name))
                .OrderBy(f => MediaItem.NaturalKey(f.Name), StringComparer.Ordinal).ToList();
        }
        catch (Exception) { return new(); }
    }

    /// <summary>Whether this one folder makes a volume: two or more pictures directly in it and no videos.</summary>
    public static bool IsVolumeFolder(string dir)
    {
        try
        {
            int images = 0;
            foreach (var f in Directory.EnumerateFiles(dir, "*", Flat))
            {
                if (Library.IsMedia(f)) return false;
                if (IsImage(f) && !Junk(Path.GetFileName(f))) images++;
            }
            return images >= 2;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Folder volumes in and under <paramref name="root"/> (the root itself included).
    /// Folders whose name starts with "." are skipped, like for videos.</summary>
    public static List<string> FindFolders(string root, CancellationToken cancel = default, Action? seen = null)
    {
        var found = new List<string>();
        // Inside a folder read as one volume (a chapter folder opened from Explorer): that whole volume.
        if (FolderUnits.MergedAt(root) is { } merged) return [merged];
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            seen?.Invoke(); // progress: folders count as looked at too
            var dir = stack.Pop();
            int images = 0;
            bool video = false;
            switch (FolderUnits.Of(dir))
            {
                case FolderUnits.Merged: // one volume for the whole tree; its sub-folders are its chapters
                    if (FolderPages(dir).Count > 0) found.Add(dir);
                    continue;
                case FolderUnits.Images: // each picture an item; sub-folders go on as usual
                    try
                    {
                        found.AddRange(Directory.EnumerateFiles(dir, "*", Flat).Where(f => IsImage(f) && !Junk(Path.GetFileName(f))));
                        foreach (var sub in Directory.EnumerateDirectories(dir, "*", Flat))
                            if (!Path.GetFileName(sub).StartsWith('.') && !Junk(Path.GetFileName(sub))) stack.Push(sub);
                    }
                    catch (Exception) { }
                    continue;
            }
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*", Flat))
                {
                    var name = Path.GetFileName(f);
                    if (Library.IsMedia(f)) { video = true; break; }
                    if (IsImage(name) && !Junk(name)) images++;
                }
                foreach (var sub in Directory.EnumerateDirectories(dir, "*", Flat))
                {
                    var name = Path.GetFileName(sub);
                    if (!name.StartsWith('.') && !Junk(name)) stack.Push(sub);
                }
            }
            catch (Exception) { continue; }
            if (!video && images >= 2) found.Add(dir);
        }
        return found;
    }

    /// <summary>Database key of a folder volume: "dir:lowercased folder name|total bytes of its pages".
    /// Folders named alike in different series don't collide, and a moved folder keeps its key.</summary>
    public static string FolderKey(string dir, long bytes) =>
        "dir:" + TagDb.AsciiLower(Path.GetFileName(dir.TrimEnd('\\', '/'))) + "|" + bytes;

    /// <summary>The key comics had in the mpv script: "dir:lowercased folder name". Still read.</summary>
    public static string LegacyKey(string dir) => TagDb.DirKey(dir);

    /// <summary>Pages in an archive, or null when it can't be counted (file list locked by a password, damaged).</summary>
    public static int? ArchivePages(string path) => IsImage(path) ? 1 : ArchiveBook.CountPages(path);

    const int Chunk = 64 * 1024;

    /// <summary>
    /// Content fingerprint of a folder volume ("d1:"): page count, every page's size and the first 64 KB of the
    /// first three pages. Survives renaming or moving the folder; adding pages makes a new one.
    /// </summary>
    public static string? FolderFingerprint(string dir)
    {
        var pages = FolderPages(dir);
        if (pages.Count == 0) return null;
        try
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(BitConverter.GetBytes(pages.Count));
            foreach (var p in pages) sha.AppendData(BitConverter.GetBytes(p.Length));
            var buffer = new byte[Chunk];
            foreach (var p in pages.Take(3))
            {
                using var fs = new FileStream(p.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, Chunk);
                int read = 0, n;
                while (read < Chunk && (n = fs.Read(buffer, read, Chunk - read)) > 0) read += n;
                sha.AppendData(buffer, 0, read);
            }
            return "d1:" + Convert.ToHexString(sha.GetHashAndReset(), 0, 16).ToLowerInvariant();
        }
        catch (Exception) { return null; } // unreadable right now; tried again next time
    }
}

/// <summary>What .tags.json keeps about a volume (section "volumes"): pages, folder fingerprint and the path
/// relative to the library root, so a folder that gained pages (new key) is found again by its place.</summary>
public sealed class VolumeRecord
{
    public int? Pages { get; set; }
    public string Fp { get; set; } = "";
    public string Path { get; set; } = "";
    /// <summary>The page shown as the cover (0-based), when the user picked one ("this page as cover").</summary>
    public int? Cover { get; set; }
    /// <summary>The part of the cover page shown as the cover, as shares of the page: "x,y,w,h" (invariant, 0-1); empty = all.</summary>
    public string CoverCrop { get; set; } = "";
}
