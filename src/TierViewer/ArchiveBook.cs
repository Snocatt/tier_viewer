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

    /// <summary>The most one page may unpack to. A tiny "archive bomb" can claim or hold far more and would fill the memory.</summary>
    const long MaxPage = 512L * 1024 * 1024;

    /// <summary>The rest of a stream, refusing one that goes past <see cref="MaxPage"/> whatever size its archive states.</summary>
    static byte[] ReadPage(Stream s, long size)
    {
        var ms = new MemoryStream(size is > 0 and <= MaxPage ? (int)size : 0);
        var buffer = new byte[1 << 16];
        int n;
        while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (ms.Length + n > MaxPage) throw new InvalidDataException("The page is too large.");
            ms.Write(buffer, 0, n);
        }
        return ms.Length == ms.Capacity ? ms.GetBuffer() : ms.ToArray(); // no second copy of the page
    }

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

    readonly string? _path, _password; // for the native unpacker of solid archives

    ArchiveBook(IArchive archive, Dictionary<string, IArchiveEntry> entries, string path, string? password)
    {
        _path = path;
        _password = password;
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
            book = new ArchiveBook(archive, found, path, password) { ComicInfo = info };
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
                return ReadPage(stream, _zipEntries != null ? _zipEntries[key].Length : _entries![key].Size);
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

    /// <summary>A solid archive still being unpacked: how far it is (0-1). Null when every page can be read at once.</summary>
    public double? Unpacking => _solid is not { Count: > 0 } || _solid.Values.Count(s => s.Task.IsCompleted) is var done && done >= _solid.Count ? null : (double)done / _solid.Count;

    /// <summary>
    /// Solid archive, the quick way: 7-Zip's own library (7z.dll, shipped with the app) unpacks on several threads,
    /// about 15 times faster than SharpCompress. It writes files, so the pages pass through a temporary folder and are
    /// read into memory from there; it only lets go of the files when the whole archive is done, so the first pages
    /// come from SharpCompress, which runs alongside until this is through. False when it could not do the job (library
    /// missing, a format or password it refuses); pages already unpacked stay, the rest fall to SharpCompress.
    /// </summary>
    bool UnpackSolidNative()
    {
        string dir = Path.Combine(Path.GetTempPath(), "TierPlayer-unpack", Guid.NewGuid().ToString("N"));
        var waiting = new List<(TaskCompletionSource<byte[]?> Slot, string File, long Size)>();
        void Finish(bool all)
        {
            for (int i = 0; i < waiting.Count; i++)
            {
                var (slot, file, size) = waiting[i];
                byte[]? bytes = null;
                try
                {
                    if (new FileInfo(file).Length == size || all)
                        using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) // fails while 7-Zip still writes it
                        {
                            bytes = new byte[s.Length];
                            s.ReadExactly(bytes);
                        }
                }
                catch (Exception) { bytes = null; }
                if (bytes == null && !all) continue;
                try { File.Delete(file); } catch (Exception) { }
                if (bytes != null && bytes.Length > 0) slot.TrySetResult(bytes);
                waiting.RemoveAt(i--);
            }
        }
        try
        {
            // Folders left by a run that was cut off (a crash, the power).
            var root = Path.GetDirectoryName(dir)!;
            if (Directory.Exists(root))
                foreach (var old in Directory.GetDirectories(root))
                    try { if (Directory.GetCreationTimeUtc(old) < DateTime.UtcNow.AddHours(-12)) Directory.Delete(old, true); } catch (Exception) { }
            Directory.CreateDirectory(dir);
            var slots = _solid!.ToDictionary(p => p.Key.Replace('\\', '/'), p => p.Value, StringComparer.Ordinal);
            // Our own copy by its full path, never one found elsewhere on the PC.
            using var seven = new SevenZipExtractor.ArchiveFile(_path!, Path.Combine(AppContext.BaseDirectory, "x64", "7z.dll"));
            int n = 0;
            seven.Extract(entry =>
            {
                if (_cancel.IsCancellationRequested) throw new OperationCanceledException();
                Finish(all: false);
                if (entry.IsFolder || entry.FileName == null || !slots.TryGetValue(entry.FileName.Replace('\\', '/'), out var slot) || slot.Task.IsCompleted) return null;
                if (entry.Size > (ulong)MaxPage) return null;
                string file = Path.Combine(dir, (n++).ToString("00000"));
                waiting.Add((slot, file, (long)entry.Size));
                return file;
            }, _password);
            Finish(all: true);
            return true;
        }
        catch (Exception) { return false; }
        finally
        {
            try { Finish(all: true); } catch (Exception) { }
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    /// <summary>Solid archive: unpack every entry once, in archive order, keeping the pages.</summary>
    void UnpackSolid()
    {
        Task<bool>? native = null;
        try
        {
            native = Task.Run(UnpackSolidNative);
            using var reader = _archive!.ExtractAllEntries();
            while (!_cancel.IsCancellationRequested && !(native.IsCompletedSuccessfully && native.Result) && reader.MoveToNextEntry()) // stops once the quick way is through
            {
                var entry = reader.Entry;
                if (entry.IsDirectory || entry.Key == null || !_solid!.TryGetValue(entry.Key, out var slot) || slot.Task.IsCompleted) continue;
                try
                {
                    using var s = reader.OpenEntryStream();
                    slot.TrySetResult(ReadPage(s, entry.Size));
                }
                catch (Exception) { slot.TrySetResult(null); }
            }
        }
        catch (Exception) { }
        finally { _archive!.Dispose(); } // everything needed is in memory now
        try { native?.Wait(); } catch (Exception) { }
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
