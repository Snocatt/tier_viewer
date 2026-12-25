using System.IO;
using System.IO.Compression;
using SharpCompress.Archives;
using SharpCompress.Readers;

namespace TierViewer;

/// <summary>
/// The pages of a comic archive, read straight from it in memory, nothing unpacked to disk (docs/image-viewer,
/// decision 2): ZIP and CBZ through .NET, RAR, CBR, 7Z and CB7 (and password-protected ZIPs) through SharpCompress.
/// A solid archive (most 7z files, some RARs) can only be read from the start, so its pages are unpacked one after
/// another in the background into memory and each page waits for its turn; other archives read any page directly.
/// Read is safe to call from any thread.
/// </summary>
public sealed class ArchiveBook : IDisposable
{
    public enum Result { Ok, NeedsPassword, WrongPassword, Failed }

    /// <summary>Page names inside the archive (entry paths), in natural order.</summary>
    public IReadOnlyList<string> Pages { get; }

    readonly object _lock = new();
    ZipArchive? _zip;
    readonly Dictionary<string, ZipArchiveEntry>? _zipEntries;
    IArchive? _archive;
    readonly Dictionary<string, IArchiveEntry>? _entries;
    readonly Dictionary<string, TaskCompletionSource<byte[]?>>? _solid; // page name → its bytes once unpacked
    readonly CancellationTokenSource _cancel = new();
    bool _disposed;

    /// <summary>Passwords typed this session, tried first on the next locked archive. Kept in memory only.</summary>
    public static readonly List<string> KnownPasswords = new();

    /// <summary>The archive's ComicInfo.xml (zip and non-solid archives), or null.</summary>
    public string? ComicInfo { get; private init; }

    static bool IsComicInfo(string key) => Path.GetFileName(key.Replace('\\', '/')).Equals("ComicInfo.xml", StringComparison.OrdinalIgnoreCase);

    static bool IsZip(string path) => Path.GetExtension(path).ToLowerInvariant() is ".zip" or ".cbz";

    static bool IsPage(string key) =>
        Volumes.IsImage(key) && !key.Contains("__MACOSX", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(key).StartsWith("._");

    static List<string> Sort(IEnumerable<string> keys) =>
        keys.OrderBy(k => MediaItem.NaturalKey(k.Replace('\\', '/')), StringComparer.Ordinal).ToList();

    ArchiveBook(ZipArchive zip, Dictionary<string, ZipArchiveEntry> entries)
    {
        _zip = zip;
        _zipEntries = entries;
        Pages = Sort(entries.Keys);
    }

    ArchiveBook(IArchive archive, Dictionary<string, IArchiveEntry> entries)
    {
        _archive = archive;
        _entries = entries;
        Pages = Sort(entries.Keys);
        if (archive.IsSolid)
        {
            _solid = entries.Keys.ToDictionary(k => k, _ => new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously));
            Task.Run(UnpackSolid);
        }
    }

    /// <summary>Open an archive. With a locked archive and no (or a wrong) password, says so instead.</summary>
    public static Result Open(string path, string? password, out ArchiveBook? book)
    {
        book = null;
        try
        {
            if (IsZip(path) && password == null)
            {
                var zip = ZipFile.OpenRead(path);
                string? comicInfo = null;
                var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
                bool locked = false;
                foreach (var e in zip.Entries)
                {
                    if (comicInfo == null && IsComicInfo(e.FullName) && !e.IsEncrypted && e.Length < 1_000_000)
                        try { using var r = new StreamReader(e.Open()); comicInfo = r.ReadToEnd(); } catch (Exception) { }
                    if (e.Length <= 0 || !IsPage(e.FullName)) continue;
                    if (e.IsEncrypted) { locked = true; break; }
                    entries.TryAdd(e.FullName, e);
                }
                if (!locked) { book = new ArchiveBook(zip, entries) { ComicInfo = comicInfo }; return Result.Ok; }
                zip.Dispose(); // .NET can't decrypt: SharpCompress reads it
                return Result.NeedsPassword;
            }

            var options = new ReaderOptions { Password = password, LeaveStreamOpen = false };
            IArchive archive;
            Dictionary<string, IArchiveEntry> found;
            try
            {
                archive = ArchiveFactory.OpenArchive(path, options);
                found = new(StringComparer.Ordinal);
                foreach (var e in archive.Entries)
                    if (!e.IsDirectory && e.Key != null && e.Size > 0 && IsPage(e.Key)) found.TryAdd(e.Key, e);
            }
            catch (Exception) when (password == null && HeadersLocked(path)) { return Result.NeedsPassword; }
            catch (Exception) when (password != null) { return Result.WrongPassword; }

            if (found.Values.Any(e => e.IsEncrypted))
            {
                if (password == null) { archive.Dispose(); return Result.NeedsPassword; }
                if (!PasswordWorks(found.Values.OrderBy(e => e.Key).First())) { archive.Dispose(); return Result.WrongPassword; }
            }
            string? info = null;
            if (!archive.IsSolid && archive.Entries.FirstOrDefault(e => !e.IsDirectory && e.Key != null && IsComicInfo(e.Key)) is { Size: < 1_000_000 } ci)
                try { using var r = new StreamReader(ci.OpenEntryStream()); info = r.ReadToEnd(); } catch (Exception) { }
            book = new ArchiveBook(archive, found) { ComicInfo = info };
            return Result.Ok;
        }
        catch (Exception) { return Result.Failed; }
    }

    /// <summary>The archive's file list itself is encrypted (RAR "encrypt file names", 7z "encrypt headers").</summary>
    static bool HeadersLocked(string path)
    {
        try { using var a = ArchiveFactory.OpenArchive(path, new ReaderOptions()); _ = a.Entries.Count(); return a.IsEncrypted; }
        catch (Exception ex) { return ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase) || ex is System.Security.Cryptography.CryptographicException; }
    }

    static bool PasswordWorks(IArchiveEntry entry)
    {
        try
        {
            using var s = entry.OpenEntryStream();
            var buffer = new byte[4096];
            while (s.Read(buffer, 0, buffer.Length) > 0) { }
            return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Number of pages, from the file list only (no page is read). Null when the list is locked or unreadable.</summary>
    public static int? CountPages(string path)
    {
        try
        {
            if (IsZip(path))
            {
                using var zip = ZipFile.OpenRead(path);
                return zip.Entries.Count(e => e.Length > 0 && IsPage(e.FullName));
            }
            using var archive = ArchiveFactory.OpenArchive(path, new ReaderOptions());
            return archive.Entries.Count(e => !e.IsDirectory && e.Key != null && e.Size > 0 && IsPage(e.Key));
        }
        catch (Exception) { return null; }
    }

    /// <summary>The bytes of page <paramref name="index"/>, or null when it can't be read.</summary>
    public byte[]? Read(int index)
    {
        if (index < 0 || index >= Pages.Count) return null;
        var key = Pages[index];
        if (_solid != null)
        {
            try { return _solid[key].Task.Wait(TimeSpan.FromMinutes(2)) ? _solid[key].Task.Result : null; }
            catch (Exception) { return null; }
        }
        lock (_lock)
        {
            if (_disposed) return null;
            try
            {
                using var stream = _zipEntries != null ? _zipEntries[key].Open() : _entries![key].OpenEntryStream();
                var ms = new MemoryStream();
                stream.CopyTo(ms);
                return ms.ToArray();
            }
            catch (Exception) { return null; }
        }
    }

    /// <summary>The first <paramref name="max"/> bytes of a page (enough to read its picture size), or the whole page
    /// of a solid archive (already in memory). Null when it can't be read.</summary>
    public byte[]? ReadHead(int index, int max)
    {
        if (_solid != null) return Read(index);
        if (index < 0 || index >= Pages.Count) return null;
        var key = Pages[index];
        lock (_lock)
        {
            if (_disposed) return null;
            try
            {
                using var stream = _zipEntries != null ? _zipEntries[key].Open() : _entries![key].OpenEntryStream();
                var buffer = new byte[max];
                int n = 0, got;
                while (n < max && (got = stream.Read(buffer, n, max - n)) > 0) n += got;
                return n == max ? buffer : buffer[..n];
            }
            catch (Exception) { return null; }
        }
    }

    int _unpacked; // solid archive: pages unpacked so far

    /// <summary>A solid archive still being unpacked: how far it is (0-1). Null when every page can be read at once.</summary>
    public double? Unpacking => _solid == null || _solid.Count == 0 || _unpacked >= _solid.Count ? null : (double)_unpacked / _solid.Count;

    /// <summary>Solid archive: unpack every entry once, in archive order, keeping the pages.</summary>
    void UnpackSolid()
    {
        try
        {
            using var reader = _archive!.ExtractAllEntries();
            while (!_cancel.IsCancellationRequested && reader.MoveToNextEntry())
            {
                var entry = reader.Entry;
                if (entry.IsDirectory || entry.Key == null || !_solid!.TryGetValue(entry.Key, out var slot) || slot.Task.IsCompleted) continue;
                try
                {
                    using var s = reader.OpenEntryStream();
                    var ms = new MemoryStream(entry.Size is > 0 and < int.MaxValue ? (int)entry.Size : 0);
                    s.CopyTo(ms);
                    slot.TrySetResult(ms.Length == ms.Capacity ? ms.GetBuffer() : ms.ToArray()); // no second copy of the page
                }
                catch (Exception) { slot.TrySetResult(null); }
                _unpacked++;
            }
        }
        catch (Exception) { }
        finally { _archive!.Dispose(); } // everything needed is in memory now
        _unpacked = _solid!.Count;
        foreach (var slot in _solid!.Values) slot.TrySetResult(null); // pages never reached
    }

    public void Dispose()
    {
        _cancel.Cancel(); // a solid archive's unpacking stops at the next page and closes the file
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            if (_solid == null) { _zip?.Dispose(); _archive?.Dispose(); }
        }
        if (_solid != null) foreach (var slot in _solid.Values) slot.TrySetResult(null);
    }
}
