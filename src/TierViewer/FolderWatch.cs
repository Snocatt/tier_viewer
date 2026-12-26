using System.IO;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>
/// Watches the open folders and tells which files settled: new, rewritten, renamed or deleted, and no longer being
/// written. A picture generator or a download writes a file over some time, so a path is only reported after
/// <see cref="Quiet"/> without changes and once nobody holds it open for writing.
/// </summary>
public sealed class FolderWatch : IDisposable
{
    /// <param name="Deep">Sub-folders too, and videos and archives; else only the pictures directly in the folder.</param>
    public sealed record Root(string Dir, bool Deep);

    static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);

    readonly List<FileSystemWatcher> _watchers = new();
    readonly Dictionary<string, DateTime> _dirty = new(StringComparer.OrdinalIgnoreCase); // path -> its last change (UTC); also the lock
    readonly DispatcherTimer _timer;
    readonly Func<List<string>, Task> _settled;
    bool _busy, _disposed;

    /// <param name="settled">Called on the UI thread with the settled paths (files or folders; one that no longer exists
    /// was deleted or renamed away). The next call waits until its task is done.</param>
    public FolderWatch(IEnumerable<Root> roots, Dispatcher dispatcher, Func<List<string>, Task> settled)
    {
        _settled = settled;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick(), dispatcher);
        foreach (var root in roots)
        {
            FileSystemWatcher? w = null;
            try
            {
                w = new FileSystemWatcher(root.Dir)
                {
                    IncludeSubdirectories = root.Deep, InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                };
                w.Created += (_, e) => Note(root, e.FullPath, folders: true);
                w.Deleted += (_, e) => Note(root, e.FullPath, folders: true);
                w.Changed += (_, e) => Note(root, e.FullPath, folders: false); // a folder "changes" with every file in it
                w.Renamed += (_, e) => { Note(root, e.OldFullPath, folders: true); Note(root, e.FullPath, folders: true); };
                // Too many changes at once and some were lost: look at the whole folder again.
                w.Error += (_, _) => { lock (_dirty) _dirty[root.Dir] = DateTime.UtcNow; };
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception ex) // a drive that can't be watched: the list works as before, without live changes
            {
                w?.Dispose();
                Crash.Log("Can't watch " + root.Dir, ex);
            }
        }
    }

    /// <summary>Paths still being written (or just changed): not to be shown yet.</summary>
    public HashSet<string> Unfinished()
    {
        lock (_dirty) return new(_dirty.Keys, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Treat this folder or file as changed.</summary>
    public void Look(string path)
    {
        lock (_dirty) _dirty[path] = DateTime.UtcNow;
    }

    void Note(Root root, string path, bool folders)
    {
        bool image = Volumes.IsImage(path);
        if (!root.Deep && !image) return;
        if (!image && !Library.IsMedia(path) && !Volumes.IsArchive(path) && !(folders && !File.Exists(path))) return;
        if (Path.GetRelativePath(root.Dir, path).Split(Path.DirectorySeparatorChar).Any(p => p.StartsWith('.') || p == "__MACOSX")) return;
        lock (_dirty) _dirty[path] = DateTime.UtcNow;
    }

    async void Tick()
    {
        if (_busy || _disposed) return;
        var now = DateTime.UtcNow;
        Dictionary<string, DateTime> quiet;
        lock (_dirty) quiet = _dirty.Where(kv => now - kv.Value >= Quiet).ToDictionary(kv => kv.Key, kv => kv.Value);
        if (quiet.Count == 0) return;
        _busy = true;
        try
        {
            var done = await Task.Run(() => quiet.Keys.Where(Finished).ToList());
            lock (_dirty)
            {
                foreach (var (path, at) in quiet)
                    if (_dirty.TryGetValue(path, out var last) && last != at) done.Remove(path); // changed again meanwhile
                    else if (!done.Contains(path)) _dirty[path] = DateTime.UtcNow;               // still written: try again a little later
                foreach (var path in done) _dirty.Remove(path);
            }
            if (done.Count > 0 && !_disposed) await _settled(done);
        }
        catch (Exception ex) { Crash.Log("Live folder update", ex); }
        finally { _busy = false; }
    }

    static bool Finished(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return true; // a folder, or gone
            if (info.Length == 0) return false;
            // Fails while another program has the file open for writing.
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return true;
        }
        catch (UnauthorizedAccessException) { return true; }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (IOException) { return false; }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
    }
}
