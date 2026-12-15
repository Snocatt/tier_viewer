using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace TierViewer;

/// <summary>One video waiting for (or done with) AI subtitles.</summary>
public sealed class SubtitleQueueItem
{
    public string Video { get; set; } = "";
    public List<string> Languages { get; set; } = new();
    /// <summary>waiting, working, done, failed (run again to go on) or stopped (by the user; stays until started again).</summary>
    public string State { get; set; } = "waiting";
    public string Message { get; set; } = "";
    public DateTime Added { get; set; }
    public DateTime? Finished { get; set; }
}

public sealed class SubtitleQueueFile
{
    public List<SubtitleQueueItem> Items { get; set; } = new();
    public bool Paused { get; set; }
}

/// <summary>What the worker is doing right now (status.json, rewritten about once a second).</summary>
public sealed class SubtitleWorkerStatus
{
    public string Video { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime Updated { get; set; }
}

/// <summary>
/// The list of videos to subtitle, in %APPDATA%\TierPlayer\Subtitles\queue.json. The player's windows change
/// it; a separate worker (tierp --subtitles-worker, one at a time) works through it, so the work goes on when
/// the player is closed and picks up again after a crash or a restart. Both sides change the file under one
/// named mutex.
/// </summary>
public static class SubtitleQueue
{
    static string QueuePath => Path.Combine(SubtitleWork.Root, "queue.json");
    static string StatusPath => Path.Combine(SubtitleWork.Root, "status.json");
    const string FileLock = "TierPlayer.SubtitleQueue", WorkerLock = "TierPlayer.SubtitleWorker";

    public static SubtitleQueueFile Read()
    {
        try { return JsonSerializer.Deserialize<SubtitleQueueFile>(File.ReadAllText(QueuePath)) ?? new(); }
        catch (Exception) { return new(); }
    }

    /// <summary>Read, change and save the list as one step.</summary>
    public static T Change<T>(Func<SubtitleQueueFile, T> change)
    {
        using var mutex = new Mutex(false, FileLock);
        bool held = false;
        try
        {
            try { held = mutex.WaitOne(5000); } catch (AbandonedMutexException) { held = true; }
            var queue = Read();
            var result = change(queue);
            Directory.CreateDirectory(SubtitleWork.Root);
            File.WriteAllText(QueuePath + ".tmp", JsonSerializer.Serialize(queue, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(QueuePath + ".tmp", QueuePath, true);
            return result;
        }
        finally { if (held) mutex.ReleaseMutex(); }
    }

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Add videos (one already in the list goes back to waiting with the new languages). Returns how many.</summary>
    public static int Add(IEnumerable<string> videos, List<string> languages) => Change(q =>
    {
        int n = 0;
        foreach (var v in videos)
        {
            var item = q.Items.FirstOrDefault(i => Same(i.Video, v));
            if (item == null) q.Items.Add(item = new SubtitleQueueItem { Video = v, Added = DateTime.UtcNow });
            else if (item.State == "working") continue;
            item.Languages = languages.ToList();
            item.State = "waiting";
            item.Message = "";
            item.Finished = null;
            n++;
        }
        return n;
    });

    public static void Remove(IEnumerable<string> videos) => Change(q => q.Items.RemoveAll(i => videos.Any(v => Same(v, i.Video))));

    /// <summary>Stop a video's work; what was made stays saved.</summary>
    public static void Stop(IEnumerable<string> videos) => Change(q =>
    {
        foreach (var i in q.Items.Where(i => i.State is "waiting" or "working" && videos.Any(v => Same(v, i.Video))))
        { i.State = "stopped"; i.Message = "stopped"; }
        return 0;
    });

    public static void ClearFinished() => Change(q => q.Items.RemoveAll(i => i.State == "done"));

    public static void Move(string video, int by) => Change(q =>
    {
        int at = q.Items.FindIndex(i => Same(i.Video, video)), to = Math.Clamp(at + by, 0, q.Items.Count - 1);
        if (at < 0 || to == at) return 0;
        var item = q.Items[at];
        q.Items.RemoveAt(at);
        q.Items.Insert(to, item);
        return 0;
    });

    public static void SetPaused(bool paused) => Change(q => q.Paused = paused);

    public static SubtitleWorkerStatus? Status()
    {
        try
        {
            var s = JsonSerializer.Deserialize<SubtitleWorkerStatus>(File.ReadAllText(StatusPath));
            return s != null && (DateTime.UtcNow - s.Updated).TotalSeconds < 15 ? s : null;
        }
        catch (Exception) { return null; }
    }

    public static bool WorkerRunning()
    {
        try { using var m = Mutex.OpenExisting(WorkerLock); return true; }
        catch (Exception) { return false; }
    }

    /// <summary>Start the worker when something waits and none runs. It is its own program: closing the player leaves it working.</summary>
    public static void StartWorker()
    {
        if (WorkerRunning() || !Read().Items.Any(i => i.State is "waiting" or "working")) return;
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--subtitles-worker") { UseShellExecute = false, CreateNoWindow = true });
        }
        catch (Exception) { }
    }

    /// <summary>The worker: one video after another until nothing waits. Returns how many did not finish.</summary>
    public static async Task<int> RunWorker()
    {
        using var mine = new Mutex(true, WorkerLock, out bool first);
        if (!first) return 0;
        Directory.CreateDirectory(SubtitleWork.Root);
        var log = Path.Combine(SubtitleWork.Root, "worker.log");
        void Log(string s) { try { File.AppendAllText(log, $"{DateTime.Now:MM-dd HH:mm:ss} {s}\n"); } catch (Exception) { } }
        try { if (new FileInfo(log) is { Exists: true, Length: > 1_000_000 }) File.Delete(log); } catch (Exception) { }
        int bad = 0;
        // A video left "working" by a worker that died goes on first.
        Change(q => { foreach (var i in q.Items.Where(i => i.State == "working")) i.State = "waiting"; return 0; });
        while (true)
        {
            var item = Change(q =>
            {
                var next = q.Items.FirstOrDefault(i => i.State == "waiting");
                if (next != null) { next.State = "working"; next.Message = "starting"; }
                return next;
            });
            if (item == null) break;
            var video = item.Video;
            Log("start " + video);
            using var cts = new CancellationTokenSource();
            bool paused = false;
            string text = "starting", logged = "";
            // Follow the list: a stop or a removal ends this video, the pause switch freezes it.
            var watch = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    var q = Read();
                    var me = q.Items.FirstOrDefault(i => Same(i.Video, video));
                    paused = q.Paused;
                    if (me is not { State: "working" }) { cts.Cancel(); break; }
                    try
                    {
                        File.WriteAllText(StatusPath + ".tmp", JsonSerializer.Serialize(new SubtitleWorkerStatus { Video = video, Text = text, Updated = DateTime.UtcNow }));
                        File.Move(StatusPath + ".tmp", StatusPath, true);
                    }
                    catch (Exception) { }
                    try { await Task.Delay(1000, cts.Token); } catch (OperationCanceledException) { break; }
                }
            });
            string state, message;
            try
            {
                if (!File.Exists(video)) throw new FileNotFoundException("the file is not there (moved, renamed or its drive is not connected)");
                var r = await SubtitleJob.RunAsync(new SubtitleJob.Options
                {
                    Video = video, Length = ShellDuration.Get(video), Client = Ai.For("subtitles"), Languages = item.Languages,
                    Pause = () => paused,
                    Status = s =>
                    {
                        text = s;
                        var brief = s.Split(" · ")[0];
                        if (brief != logged) Log("  " + (logged = brief));
                    },
                }, cts.Token);
                (state, message) = (r.Unfinished ? "failed" : "done", r.Summary);
            }
            catch (OperationCanceledException) { (state, message) = ("stopped", "stopped"); }
            catch (Exception ex) { (state, message) = ("failed", ex.Message); }
            cts.Cancel();
            try { await watch; } catch (Exception) { }
            Log(state + ": " + message);
            if (state != "done") bad++;
            Change(q =>
            {
                // Removed or stopped by the user meanwhile: leave it as they put it.
                if (q.Items.FirstOrDefault(i => Same(i.Video, video)) is { State: "working" } me)
                { me.State = state; me.Message = message; me.Finished = DateTime.UtcNow; }
                return 0;
            });
        }
        try { File.Delete(StatusPath); } catch (Exception) { }
        return bad;
    }
}
