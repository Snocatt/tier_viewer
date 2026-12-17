using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TierViewer;

/// <summary>What is saved about a half-made set of subtitles, so the work can go on after a stop or a crash.</summary>
public sealed class SubtitleState
{
    public string Video { get; set; } = "";
    /// <summary>lowercased name|size, as in .tags.json: the work belongs to this file wherever it moves.</summary>
    public string Key { get; set; } = "";
    public double Length { get; set; }
    public string Model { get; set; } = "";
    /// <summary>Whisper heard the whole file.</summary>
    public bool HeardDone { get; set; }
    /// <summary>The video is heard in this many pieces (see <see cref="Whisper.Piece"/>), and this many are done.</summary>
    public int Pieces { get; set; }
    public int PiecesDone { get; set; }
    /// <summary>Lines per language that came back untranslated and kept the Japanese.</summary>
    public Dictionary<string, int> Kept { get; set; } = new();
    public DateTime Updated { get; set; }
}

/// <summary>
/// The work folder of one video: %APPDATA%\TierPlayer\Subtitles\&lt;id&gt; with state.json and the growing
/// ja.srt / ko.srt / en.srt. Lines are saved here as they are made; a finished language is copied beside
/// the video as name.&lt;lang&gt;.srt, and the folder goes away when all of it is there.
/// </summary>
public sealed class SubtitleWork
{
    public static readonly string Root = System.IO.Path.Combine(AppInfo.DataDir, "Subtitles");

    public string Dir { get; }
    public SubtitleState State { get; private set; }

    SubtitleWork(string dir, SubtitleState state) { Dir = dir; State = state; }

    static string KeyOf(string video)
    {
        long size = 0;
        try { size = new FileInfo(video).Length; } catch (Exception) { }
        return System.IO.Path.GetFileName(video).ToLowerInvariant() + "|" + size;
    }

    static string DirOf(string key) =>
        System.IO.Path.Combine(Root, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant());

    /// <summary>The saved state of a video's unfinished subtitles, or null when there is none.</summary>
    public static SubtitleWork? Find(string video)
    {
        var key = KeyOf(video);
        var dir = DirOf(key);
        try
        {
            var file = System.IO.Path.Combine(dir, "state.json");
            if (!File.Exists(file)) return null;
            var state = JsonSerializer.Deserialize<SubtitleState>(File.ReadAllText(file));
            return state?.Key == key ? new SubtitleWork(dir, state) : null;
        }
        catch (Exception) { return null; }
    }

    public static SubtitleWork Open(string video)
    {
        if (Find(video) is { } found) { found.State.Video = video; return found; }
        var key = KeyOf(video);
        var dir = DirOf(key);
        if (Directory.Exists(dir)) try { Directory.Delete(dir, true); } catch (Exception) { }
        Directory.CreateDirectory(dir);
        var work = new SubtitleWork(dir, new SubtitleState { Video = video, Key = key });
        work.Save();
        return work;
    }

    public string Path(string lang) => System.IO.Path.Combine(Dir, lang + ".srt");

    public void Save()
    {
        State.Updated = DateTime.UtcNow;
        var file = System.IO.Path.Combine(Dir, "state.json");
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(State, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(file + ".tmp", file, true);
    }

    /// <summary>How far Whisper got, 0-100, from the last saved line.</summary>
    public int HeardPercent()
    {
        return State.HeardDone ? 100 : State.Pieces > 0 ? Math.Min(99, State.PiecesDone * 100 / State.Pieces) : 0;
    }

    public void Delete() { try { Directory.Delete(Dir, true); } catch (Exception) { } }
}

/// <summary>
/// Makes the subtitles of one video: Japanese transcript (Whisper), then each target language (AI), every
/// step saved as it goes (<see cref="SubtitleWork"/>). Run it again after a stop, a crash or a closed player
/// and it goes on after the last saved line: Whisper from the end of the last line heard, each translation
/// from its last translated line.
/// </summary>
public static class SubtitleJob
{
    public sealed class Options
    {
        public string Video = "";
        public TimeSpan? Length;
        /// <summary>Target languages in the order to make them (the one on screen first).</summary>
        public List<string> Languages = new();
        public AiClient? Client;
        /// <summary>Whisper batch size (8 = fast, 0 = one line at a time); null = the setting.</summary>
        public int? Batch;
        /// <summary>Leave moans and other wordless sounds out of the translated subtitles; null = the setting.</summary>
        public bool? SkipSounds;
        /// <summary>Translate the pieces already heard while Whisper hears the rest (subtitles show sooner, both models share the card).</summary>
        public bool TranslateWhileListening;
        public Action<string>? Status;
        /// <summary>Asked every few seconds: true freezes the work until it says false.</summary>
        public Func<bool>? Pause;
        /// <summary>A subtitle file was written: language, its path, and the work file it replaces (when a finished
        /// language moved beside the video).</summary>
        public Action<string, string, string?>? Wrote;
    }

    public sealed class Result
    {
        public string Summary = "";
        /// <summary>Something is left to do: run again to go on.</summary>
        public bool Unfinished;
    }

    static string Label(string lang) => lang == "ja" ? L.T("subtitlejob.Japanese", "Japanese") : SubtitleTranslator.Languages.GetValueOrDefault(lang, lang);

    public static async Task<Result> RunAsync(Options o, CancellationToken ct)
    {
        var video = o.Video;
        var work = SubtitleWork.Open(video);
        var st = work.State;
        if (o.Length is { TotalSeconds: > 0 } len) st.Length = len.TotalSeconds;
        st.Model = Settings.Current.WhisperModel;

        // What was heard so far: a finished transcript beside the video, else the saved lines of an earlier run.
        var heard = new List<Cue>();
        var jaFinal = Srt.PathFor(video, "ja");
        if (File.Exists(work.Path("ja")))
        {
            heard = Srt.Read(work.Path("ja"));
            // Lines heard by an earlier version may still hold endless "ああああ": clean them where they are saved.
            bool cleaned = false;
            foreach (var c in heard)
                if (SubtitleTranslator.Tidy(c.Text) is var tidy && tidy != c.Text) { c.Text = tidy; cleaned = true; }
            if (cleaned) Srt.Write(work.Path("ja"), heard);
        }
        else if (File.Exists(jaFinal)) { heard = Srt.Read(jaFinal); st.HeardDone = heard.Count > 0; }
        bool skipSounds = o.SkipSounds ?? Settings.Current.SubtitleSkipSounds;
        // The lines to translate: all that was heard, without the wordless sounds when those are left out.
        List<Cue> Lines() { lock (heard) return (skipSounds ? heard.Where(c => !SubtitleTranslator.IsSound(c.Text)) : heard).ToList(); }
        work.Save();

        Task<string?>? listening = null;
        bool listenClosed = false;
        string? listenError = null;
        int percent = 0;
        string eta = "", gpuText = "", doing = "";
        bool frozen = false;
        var report = new List<string>();
        bool unfinished = false;

        void Publish(string lang)
        {
            var target = Srt.PathFor(video, lang);
            try
            {
                File.Copy(work.Path(lang), target + ".tmp", true);
                File.Move(target + ".tmp", target, true);
                o.Wrote?.Invoke(lang, target, work.Path(lang));
            }
            catch (Exception)
            {
                // Read-only folder or the drive is gone: the lines stay in the work folder.
                unfinished = true;
                report.Add(L.F("subtitlejob.{} could not be saved beside the video (kept in", "{0} could not be saved beside the video (kept in Tier Player's folder)", Label(lang)));
            }
        }

        try
        {
            // Heard in an earlier run, but the file could not be put beside the video then (drive gone, read-only).
            if (st.HeardDone && File.Exists(work.Path("ja")) && !File.Exists(jaFinal)) Publish("ja");
            if (!st.HeardDone)
            {
                int pieces = Whisper.Pieces(o.Length);
                if (st.Pieces != pieces || st.PiecesDone == 0) { st.Pieces = pieces; st.PiecesDone = 0; heard.Clear(); }
                var started = DateTime.UtcNow;
                double first = st.PiecesDone * Whisper.Piece.TotalSeconds;
                if (st.Length > 0) percent = (int)Math.Min(99, first * 100 / st.Length);
                listening = Task.Run(async () =>
                {
                    int batch = o.Batch ?? Settings.Current.WhisperBatch;
                    // Short of graphics memory (a translation model still loaded, mostly): ask the AI server to let go
                    // of it, and if it is still tight, hear one line at a time, which needs less.
                    int need = batch > 1 ? 7500 : 6000;
                    if (!o.TranslateWhileListening && o.Client != null && GpuStatus.Read() is { } before && before.MemoryFree < need)
                    {
                        doing = L.T("subtitlejob.freeing graphics memory", "freeing graphics memory");
                        await o.Client.UnloadAsync(ct);
                        await Task.Delay(2000, ct);
                        doing = "";
                    }
                    if (batch > 1 && GpuStatus.Read() is { } now && now.MemoryFree < need) batch = now.MemoryFree < 6500 ? 0 : 4;
                    while (true)
                    {
                        var error = await Whisper.TranscribeAsync(new Whisper.Run
                        {
                            Video = video, Length = o.Length, First = st.PiecesDone, Batch = batch,
                            WorkDir = System.IO.Path.Combine(work.Dir, "audio"),
                            OnPiece = (piece, cues) =>
                            {
                                lock (heard)
                                {
                                    Whisper.Merge(heard, piece, pieces, cues);
                                    Srt.Write(work.Path("ja"), heard);
                                    st.PiecesDone = piece + 1;
                                    work.Save();
                                }
                                o.Wrote?.Invoke("ja", work.Path("ja"), null);
                            },
                            Progress = (seconds, note) =>
                            {
                                doing = note;
                                if (st.Length <= 0 || note != "") return;
                                percent = (int)Math.Min(99, seconds * 100 / st.Length);
                                double done = seconds - first, spent = (DateTime.UtcNow - started).TotalSeconds;
                                if (done > 60 && spent > 20) eta = ", " + Minutes((st.Length - seconds) * spent / done) + L.T("subtitlejob.left", " left");
                            },
                            OnGpu = (gpu, paused) => { gpuText = " · " + gpu; frozen = paused; },
                            Pause = o.Pause,
                        }, ct);
                        // Not enough graphics memory: hear the rest in smaller batches, at last one line at a time.
                        if (error != Whisper.OutOfMemory || batch <= 1) return error;
                        batch = batch > 4 ? batch / 2 : 0;
                    }
                });
            }

            // True once Whisper has ended; the first time, the transcript is saved (and published when whole).
            async Task<bool> HeardAll()
            {
                if (listening == null) return true;
                if (!listening.IsCompleted) return false;
                if (listenClosed) return true;
                listenError = await listening;
                listenClosed = true;
                lock (heard)
                {
                    if (heard.Count > 0) Srt.Write(work.Path("ja"), heard);
                    st.HeardDone = listenError == null && heard.Count > 0;
                    work.Save();
                }
                if (st.HeardDone) Publish("ja");
                return true;
            }

            string Listening() => (frozen ? o.Pause?.Invoke() == true ? L.F("subtitlejob.paused at {}%", "paused at {0}%", percent) : L.F("subtitlejob.cooling the graphics card, paused at {}%", "cooling the graphics card, paused at {0}%", percent)
                : doing != "" ? doing : L.F("subtitlejob.listening {}%{}", "listening {0}%{1}", percent, eta)) + gpuText;

            // Whisper and the translation model together need more graphics memory than most cards have,
            // so unless asked otherwise the translation waits until everything is heard.
            while (!o.TranslateWhileListening && !await HeardAll())
            {
                o.Status?.Invoke(Listening());
                await Task.Delay(1000, ct);
            }

            foreach (var lang in o.Client == null ? new List<string>() : o.Languages.Where(l => l != "ja").ToList())
            {
                var label = Label(lang);
                var path = work.Path(lang);
                List<Cue> source;
                source = Lines();
                // Lines translated before: the saved ones that still sit on the same times as the transcript.
                var saved = File.Exists(path) ? Srt.Read(path) : File.Exists(Srt.PathFor(video, lang)) ? Srt.Read(Srt.PathFor(video, lang)) : new();
                int same = 0;
                while (same < saved.Count && same < source.Count && Math.Abs((saved[same].Start - source[same].Start).TotalMilliseconds) < 5) same++;
                var output = saved.Take(same).ToList();
                int next = same, kept = same > 0 ? st.Kept.GetValueOrDefault(lang) : 0;
                string? error = null;
                bool failed = false;
                while (true)
                {
                    bool heardAll = await HeardAll();
                    source = Lines();
                    if (next >= source.Count && heardAll) break;
                    int n = Math.Min(SubtitleTranslator.BatchSize, source.Count - next);
                    if (n <= 0 || (n < SubtitleTranslator.BatchSize && !heardAll))
                    {
                        o.Status?.Invoke(L.F("subtitlejob.{}, {} {} lines", "{0}, {1} {2} lines", Listening(), label, output.Count));
                        await Task.Delay(1000, ct);
                        continue;
                    }
                    while (o.Pause?.Invoke() == true)
                    {
                        o.Status?.Invoke(L.F("subtitlejob.paused, {} {} lines", "paused, {0} {1} lines", label, output.Count));
                        await Task.Delay(1000, ct);
                    }
                    var (lines, err) = await SubtitleTranslator.TranslateBatchAsync(source, next, n, lang, o.Client!, ct);
                    error = err;
                    // A whole batch got nothing back: the AI is not reachable. Stop this language; it goes on next time.
                    if (lines.Count == 0 && SubtitleTranslator.IsUnreachable(err)) { failed = true; break; }
                    for (int i = next; i < next + n; i++)
                    {
                        if (!lines.TryGetValue(i, out var text)) { text = source[i].Text; kept++; }
                        output.Add(new Cue { Start = source[i].Start, End = source[i].End, Text = text });
                    }
                    next += n;
                    Srt.Write(path, output);
                    lock (heard) { st.Kept[lang] = kept; work.Save(); }
                    o.Wrote?.Invoke(lang, path, null);
                    o.Status?.Invoke(listening is { IsCompleted: false } ? L.F("subtitlejob.{}, {} {} lines", "{0}, {1} {2} lines", Listening(), label, output.Count)
                        : $"{label} {next * 100 / Math.Max(1, source.Count)}%");
                }
                if (failed) { unfinished = true; report.Add(L.F("subtitlejob.{} stopped at line {} ({})", "{0} stopped at line {1} ({2})", label, next, error)); }
                else if (st.HeardDone)
                {
                    if (same < source.Count || !File.Exists(Srt.PathFor(video, lang))) { if (!File.Exists(path)) Srt.Write(path, output); Publish(lang); }
                    report.Add(kept > 0 ? L.F("subtitlejob.{}: {} lines kept in Japanese", "{0}: {1} lines kept in Japanese", label, kept) : label);
                }
            }

            while (!await HeardAll())
            {
                o.Status?.Invoke(Listening());
                await Task.Delay(1000, ct);
            }

            if (heard.Count == 0)
            {
                work.Delete();
                return new Result { Summary = listenError ?? L.T("subtitlejob.no speech found", "no speech found") };
            }
            if (listenError != null)
            {
                unfinished = true;
                report.Insert(0, L.F("subtitlejob.listening stopped at {}% ({})", "listening stopped at {0}% ({1})", percent, listenError));
            }
            else report.Insert(0, L.F("subtitlejob.{} lines", "{0} lines", heard.Count));
            if (o.Client == null) report.Add(L.T("subtitlejob.Japanese only: turn AI on in Preferences › AI to", "Japanese only: turn AI on in Preferences › AI to translate"));
            if (!unfinished) work.Delete();
            return new Result { Summary = string.Join(" · ", report), Unfinished = unfinished };
        }
        finally
        {
            // Stopped or failed: wait for Whisper to end, then keep every line it gave.
            if (listening != null && !listenClosed)
            {
                try { await listening; } catch (Exception) { }
                try { lock (heard) if (heard.Count > 0 && Directory.Exists(work.Dir)) { Srt.Write(work.Path("ja"), heard); work.Save(); } }
                catch (Exception) { }
            }
        }
    }

    public static string Minutes(double seconds) =>
        seconds < 90 ? L.T("subtitlejob.about a minute", "about a minute") : seconds < 5400 ? L.F("subtitlejob.about {} min", "about {0:0} min", Math.Round(seconds / 60)) : L.F("subtitlejob.about {} h", "about {0:0.#} h", seconds / 3600);
}
