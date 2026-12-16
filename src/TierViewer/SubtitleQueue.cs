using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace TierViewer;

/// <summary>One video waiting for (or done with) AI subtitles.</summary>
public sealed class SubtitleQueueItem
{
    public string Video { get; set; } = "";
    public List<string> Languages { get; set; } = new();
    /// <summary>Whisper batch size for this video (8 = fast, 0 = one line at a time); null = the setting.</summary>
    public int? Batch { get; set; }
    /// <summary>Leave moans and other wordless sounds out of the translations (the setting when the video was added).</summary>
    public bool? SkipSounds { get; set; }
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
    public static int Add(IEnumerable<string> videos, List<string> languages, int? batch = null) => Change(q =>
    {
        int n = 0;
        foreach (var v in videos)
        {
            var item = q.Items.FirstOrDefault(i => Same(i.Video, v));
            if (item == null) q.Items.Add(item = new SubtitleQueueItem { Video = v, Added = DateTime.UtcNow });
            else if (item.State == "working") continue;
            item.Languages = languages.ToList();
            item.Batch = batch;
            item.SkipSounds = Settings.Current.SubtitleSkipSounds;
            item.State = "waiting";
            item.Message = "";
            item.Finished = null;
            n++;
        }
        return n;
    });

    /// <summary>A listed video was moved or renamed: the list follows it. One being worked on stops and starts again at the
    /// new place, going on from its saved lines (those are kept by file name and size, not by path).</summary>
    public static void Moved(string from, string to)
    {
        if (!File.Exists(QueuePath)) return;
        Change(q =>
        {
            foreach (var i in q.Items.Where(i => Same(i.Video, from)))
            {
                i.Video = to;
                if (i.State == "working") i.State = "waiting";
            }
            return 0;
        });
    }

    /// <summary>Take videos off the list. Half-made lines of an unfinished one are thrown away (Stop keeps them).</summary>
    public static void Remove(IEnumerable<string> videos)
    {
        var gone = Change(q =>
        {
            var hit = q.Items.Where(i => videos.Any(v => Same(v, i.Video))).ToList();
            q.Items.RemoveAll(hit.Contains);
            return hit;
        });
        foreach (var i in gone.Where(i => i.State != "working")) SubtitleWork.Find(i.Video)?.Delete();
    }

    /// <summary>The subtitle languages the AI makes (Japanese first), for finding and deleting its files.</summary>
    public static List<string> AiLanguages() =>
        new[] { "ja", "ko", "en" }.Concat(Settings.Current.SubtitleLanguages).Distinct().ToList();

    /// <summary>Whether a video has AI-style subtitle files beside it (name.ja.srt / .ko.srt / .en.srt).</summary>
    public static bool HasSubtitles(string video) => AiLanguages().Any(l => File.Exists(Srt.PathFor(video, l)));

    /// <summary>Throw a video's subtitles away so they can be made again: the files beside it go to the Recycle Bin,
    /// it leaves the list and its half-made work is deleted. Returns how many files went.</summary>
    public static int DeleteSubtitles(string video)
    {
        Remove(new[] { video });
        SubtitleWork.Find(video)?.Delete();
        int gone = 0;
        foreach (var lang in AiLanguages())
        {
            var path = Srt.PathFor(video, lang);
            if (!File.Exists(path)) continue;
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                gone++;
            }
            catch (Exception) { }
        }
        return gone;
    }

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

    /// <summary>This program is the worker itself (its tray loop starts the work again when something is added).</summary>
    public static bool IsWorkerProcess;
    public const string AnnounceSwitch = "--announce";

    public static bool WorkerRunning()
    {
        try { using var m = Mutex.OpenExisting(WorkerLock); return true; }
        catch (Exception) { return false; }
    }

    /// <summary>Start the worker when something waits and none runs. It is its own program: closing the player leaves it working.</summary>
    /// <param name="announce">The worker's tray icon says how many videos are waiting (Explorer's "Make AI subtitles").</param>
    public static void StartWorker(bool announce = false)
    {
        if (IsWorkerProcess || WorkerRunning() || !Read().Items.Any(i => i.State is "waiting" or "working")) return;
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--subtitles-worker" + (announce ? " " + AnnounceSwitch : "")) { UseShellExecute = false, CreateNoWindow = true });
        }
        catch (Exception) { }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);

    /// <summary>Keep the PC from going to sleep for as long as the calling thread lives (the worker's main thread).</summary>
    public static void KeepAwake() => SetThreadExecutionState(0x80000001); // ES_CONTINUOUS | ES_SYSTEM_REQUIRED

    /// <summary>What <see cref="RunWorker"/> returns when another worker has the job already.</summary>
    public const int AlreadyRunning = -1;

    /// <summary>The worker: one video after another until nothing waits. Returns how many did not finish.</summary>
    public static async Task<int> RunWorker()
    {
        using var mine = new Mutex(true, WorkerLock, out bool first);
        if (!first) return AlreadyRunning;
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
                    Video = video, Length = ShellDuration.Get(video), Client = Ai.For("subtitles"), Languages = item.Languages, Batch = item.Batch, SkipSounds = item.SkipSounds,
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
            catch (OperationCanceledException)
            {
                (state, message) = ("stopped", "stopped");
                // Taken off the list while it was worked on: its half-made lines go too (not when the video was moved: the list follows it).
                if (File.Exists(video) && !Read().Items.Any(i => Same(i.Video, video))) SubtitleWork.Find(video)?.Delete();
            }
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
