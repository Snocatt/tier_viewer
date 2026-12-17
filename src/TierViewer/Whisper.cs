using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>
/// Japanese speech → timed lines with Faster-Whisper-XXL (Purfview's standalone build, an optional download).
/// Its built-in VAD (silero) skips stretches without speech, which keeps Whisper from inventing lines there.
/// RTX 50 cards need float16: the bundled cuBLAS refuses the int8 default on them.
///
/// A long video is heard in pieces of <see cref="Piece"/> (its sound is cut into small files first, no
/// re-encoding), all in one Whisper run so the model loads once. Whisper writes one .srt per piece as it
/// goes; each is handed over at once, so a stop or a crash loses one piece at most and the next run starts
/// at the first piece not heard yet. Pieces overlap by <see cref="Overlap"/> so a sentence across a cut is
/// whole in the earlier piece (see <see cref="Merge"/>).
///
/// Measured on an RTX 5080 with a 4-hour video (large-v2, float16): one by one about 8x play speed and
/// 5.7 GB of graphics memory; batched (--batched --batch_size 8) about 60x and 7 GB. Batched lines come out
/// as long blocks unless --sentence splits them, and only the .srt has the split lines (not the printed ones).
/// </summary>
public static class Whisper
{
    const string Exe = "faster-whisper-xxl.exe";
    public static readonly TimeSpan Piece = TimeSpan.FromMinutes(20), Overlap = TimeSpan.FromSeconds(30);

    /// <summary>A line Whisper prints while it works: "[01:02.340 --> 01:04.000]  text" (hours when needed).</summary>
    static readonly Regex Segment = new(@"^\s*\[((?:\d+:)?\d+:\d+(?:\.\d+)?)\s*-->\s*((?:\d+:)?\d+:\d+(?:\.\d+)?)\]\s*(.*)$");
    static readonly Regex Starting = new(@"Starting to process:.*?piece(\d+)\.mka");
    /// <summary>The model is fetched on its first use (large-v3-turbo: 1.6 GB): "model.bin:  42%|####  | 0.68G/1.62G ...".</summary>
    static readonly Regex Download = new(@"model\.bin:\s*(\d+)%");

    /// <summary>Lines Whisper makes up from silence, music or moans (learned from video endings): never real dialogue here.</summary>
    static readonly string[] MadeUp =
    {
        "次の動画でお会いしましょう", "ご視聴ありがとうございました", "チャンネル登録", "最後までご視聴", "字幕視聴ありがとうございました",
    };
    static bool IsMadeUp(string text) => MadeUp.Any(m => text.Contains(m));
    /// <summary>Counting made up from rhythmic sound: "5、6、7、8、…、30" (six numbers in a row or more).</summary>
    static readonly Regex Counting = new(@"(?:\d+\s*[、,，\s]\s*){5,}\d+");

    static TimeSpan Stamp(string s)
    {
        var parts = s.Split(':');
        double sec = double.Parse(parts[^1], CultureInfo.InvariantCulture);
        int min = int.Parse(parts[^2]), hr = parts.Length > 2 ? int.Parse(parts[0]) : 0;
        return TimeSpan.FromSeconds(hr * 3600 + min * 60 + sec);
    }

    /// <summary>The engine: beside tierp.exe or in %LOCALAPPDATA%\TierPlayer\tools, inside its Faster-Whisper-XXL folder.</summary>
    public static string? Find()
    {
        foreach (var dir in new[] { AppContext.BaseDirectory, OnlineTools.UserDir })
        {
            var path = Path.Combine(dir, "Faster-Whisper-XXL", Exe);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    /// <summary>How many pieces a video of this length is heard in (1 when the length is not known or short).</summary>
    public static int Pieces(TimeSpan? length) =>
        length is { } l && l > Piece + Piece / 2 ? (int)Math.Ceiling(l.TotalSeconds / Piece.TotalSeconds) : 1;

    public sealed class Run
    {
        public string Video = "";
        public TimeSpan? Length;
        /// <summary>The first piece to hear (the ones before it were heard in an earlier run).</summary>
        public int First;
        /// <summary>Lines heard at once (--batched); 0 or 1 = one by one: slower, a little more careful, less graphics memory.</summary>
        public int Batch;
        /// <summary>Folder for the cut sound files (emptied as pieces are heard).</summary>
        public string WorkDir = "";
        /// <summary>A piece is done: its number and lines (times from the start of the video; empty when nobody spoke).</summary>
        public Action<int, List<Cue>> OnPiece = (_, _) => { };
        /// <summary>Seconds of the video heard so far, and what is going on ("" while listening).</summary>
        public Action<double, string>? Progress;
        public Action<GpuStatus, bool>? OnGpu;
        public Func<bool>? Pause;
    }

    /// <summary>Hear a video from piece <see cref="Run.First"/> to its end. Returns an error, or null.</summary>
    public static async Task<string?> TranscribeAsync(Run run, CancellationToken ct)
    {
        if (Find() is not { } exe) return L.T("whisper.The speech recognition engine (Faster-Whisper-XX", "The speech recognition engine (Faster-Whisper-XXL) is not installed.");
        int count = Pieces(run.Length);
        var outDir = Path.Combine(Path.GetTempPath(), AppInfo.Id + "-whisper-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(outDir);
        try
        {
            // One piece: Whisper reads the video itself. More: cut the sound of each piece still to hear.
            var inputs = new List<(int Piece, string Path)>();
            if (count == 1) inputs.Add((0, run.Video));
            else
            {
                Directory.CreateDirectory(run.WorkDir);
                for (int k = run.First; k < count; k++)
                {
                    var file = Path.Combine(run.WorkDir, $"piece{k:000}.mka");
                    run.Progress?.Invoke(k * Piece.TotalSeconds, L.F("whisper.reading the sound, part {} of {}", "reading the sound, part {0} of {1}", k - run.First + 1, count - run.First));
                    if (!File.Exists(file) && !await CutAudio(exe, run.Video, k * Piece, k == count - 1 ? null : Piece + Overlap, file, ct))
                        return L.T("whisper.could not read the sound of the video", "could not read the sound of the video");
                    inputs.Add((k, file));
                }
            }

            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(exe)!,
            };
            foreach (var (_, path) in inputs) psi.ArgumentList.Add(path);
            foreach (var a in new[]
            {
                "-l", "ja", "-m", Settings.Current.WhisperModel, "-d", "cuda", "-ct", "float16",
                "--vad_filter", "True", "--sentence", "--output_format", "srt", "--output_dir", outDir, "--beep_off",
            }) psi.ArgumentList.Add(a);
            // One by one (Careful): a lower speech threshold also hears whispers, breaths and short words, and not
            // feeding the last line back in stops one wrong line from turning into a loop. Compared on three real
            // clips (2026-12-16): heard whole dialogue stretches that batched mode skipped, no "選手権?" x40 loops.
            // -hst 2 (hallucination_silence_threshold): a line that looks made up is heard again, skipping the silence
            // around it. A/B on an adult clip (2026-12-17): moans no longer became "休憩してください"/"お腹が痛い", invented
            // stories (diet, love story) were gone; suspicious lines 55 -> 21 in 90 minutes. Slower in long moan stretches.
            // Vocal separation (mdx_kim2), kotoba-whisper, anime-whisper and large-v3-turbo were all worse overall.
            if (run.Batch <= 1)
                foreach (var a in new[] { "--condition_on_previous_text", "False", "--vad_threshold", "0.3", "-hst", "2" }) psi.ArgumentList.Add(a);
            if (run.Batch > 1) { psi.ArgumentList.Add("--batched"); psi.ArgumentList.Add("--batch_size"); psi.ArgumentList.Add(run.Batch.ToString()); }
            psi.Environment["PYTHONIOENCODING"] = "utf-8";
            psi.Environment["PYTHONUNBUFFERED"] = "1";
            using var p = Process.Start(psi)!;
            ChildProcesses.Tie(p);
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }

            var tail = new StringBuilder();
            var gate = new object();
            int at = 0;          // index in inputs of the piece being heard
            int delivered = 0;   // pieces handed over so far

            // Hand over every piece before `upTo`: its .srt (none when nobody spoke), times moved to the video's clock.
            void Deliver(int upTo)
            {
                lock (gate)
                    for (; delivered < upTo && delivered < inputs.Count; delivered++)
                    {
                        var (piece, path) = inputs[delivered];
                        var srt = Path.Combine(outDir, Path.GetFileNameWithoutExtension(path) + ".srt");
                        var cues = File.Exists(srt) ? Srt.Read(srt) : new List<Cue>();
                        var shift = count == 1 ? TimeSpan.Zero : piece * Piece;
                        foreach (var c in cues) { c.Start += shift; c.End += shift; }
                        run.OnPiece(piece, cues);
                        if (count > 1) try { File.Delete(path); } catch (Exception) { }
                    }
            }

            void Read(string? line)
            {
                if (line == null) return;
                lock (tail) { tail.AppendLine(line); if (tail.Length > 4000) tail.Remove(0, tail.Length - 4000); }
                if (count > 1 && Starting.Match(line) is { Success: true } s)
                {
                    int piece = int.Parse(s.Groups[1].Value), index = inputs.FindIndex(i => i.Piece == piece);
                    if (index > at) { at = index; Deliver(index); }
                    return;
                }
                if (Download.Match(line) is { Success: true } d)
                {
                    run.Progress?.Invoke(run.First * Piece.TotalSeconds, L.F("whisper.downloading the speech model ({}), {}%", "downloading the speech model ({0}), {1}%", Settings.Current.WhisperModel, d.Groups[1].Value));
                    return;
                }
                if (Segment.Match(line) is { Success: true } m)
                    run.Progress?.Invoke((count == 1 ? 0 : inputs[at].Piece * Piece.TotalSeconds) + Stamp(m.Groups[2].Value).TotalSeconds, "");
            }
            p.OutputDataReceived += (_, e) => { try { Read(e.Data); } catch (Exception) { } };
            p.ErrorDataReceived += (_, e) => { try { Read(e.Data); } catch (Exception) { } };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            using var watch = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var guard = Guard(p, run.OnGpu, run.Pause, watch.Token);
            try { await p.WaitForExitAsync(ct); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw; }
            finally { watch.Cancel(); try { await guard; } catch (Exception) { } }
            p.WaitForExit(); // lets the last printed lines arrive
            if (p.ExitCode == 0) { Deliver(inputs.Count); return null; }
            string log; lock (tail) log = tail.ToString();
            if (log.Contains("out of memory", StringComparison.OrdinalIgnoreCase)) return OutOfMemory;
            var last = log.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Contains("Error", StringComparison.OrdinalIgnoreCase));
            return L.T("whisper.speech recognition failed:", "speech recognition failed: ") + (last ?? L.T("whisper.exit code", "exit code ") + p.ExitCode);
        }
        finally { try { Directory.Delete(outDir, true); } catch { } }
    }

    public const string OutOfMemory = "the graphics card ran out of memory";

    /// <summary>Add a piece's lines to what was heard before. The piece before it ran <see cref="Overlap"/> into
    /// this one, so lines that start before its last line ended were heard already (and whole) there; and lines
    /// that start in this piece's own overlap are left to the next piece.</summary>
    public static void Merge(List<Cue> heard, int piece, int pieces, List<Cue> cues)
    {
        var from = heard.Count > 0 ? heard[^1].End : TimeSpan.Zero;
        var to = piece >= pieces - 1 ? TimeSpan.MaxValue : (piece + 1) * Piece;
        foreach (var c in cues.Where(c => c.Start >= from - TimeSpan.FromMilliseconds(100) && c.Start < to).OrderBy(c => c.Start))
        {
            // Whisper sometimes gets stuck and repeats one line dozens of times: keep three in a row at most.
            c.Text = SubtitleTranslator.Tidy(c.Text);
            if (heard.Count >= 3 && heard[^1].Text == c.Text && heard[^2].Text == c.Text && heard[^3].Text == c.Text) continue;
            // ...also when it takes turns with another line ("選手権?" "戦う?" "選手権?" ...): at most 3 times in 15 seconds.
            if (heard.Skip(Math.Max(0, heard.Count - 10)).Count(h => h.Text == c.Text && c.Start - h.Start < TimeSpan.FromSeconds(15)) >= 3) continue;
            if (IsMadeUp(c.Text) || Counting.IsMatch(c.Text)) continue;
            // The same line again right after itself is one line said (or heard) twice: show it once, longer.
            if (heard.Count > 0 && heard[^1].Text == c.Text && c.Start - heard[^1].End < TimeSpan.FromSeconds(2))
            {
                if (c.End > heard[^1].End) heard[^1].End = c.End;
                continue;
            }
            heard.Add(c);
        }
    }

    /// <summary>Copy the sound of a video from a time on (no re-encoding) with the ffmpeg that comes with Whisper.</summary>
    static async Task<bool> CutAudio(string whisperExe, string video, TimeSpan from, TimeSpan? length, string target, CancellationToken ct)
    {
        var ffmpeg = Path.Combine(Path.GetDirectoryName(whisperExe)!, "ffmpeg.exe");
        if (!File.Exists(ffmpeg)) return false;
        var part = target + ".part";
        try
        {
            var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true };
            var args = new List<string> { "-v", "error", "-y", "-ss", from.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture), "-i", video };
            if (length is { } l) args.AddRange(new[] { "-t", l.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) });
            args.AddRange(new[] { "-vn", "-sn", "-dn", "-map", "0:a:0", "-c:a", "copy", "-f", "matroska", part });
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            ChildProcesses.Tie(p);
            try { await p.WaitForExitAsync(ct); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw; }
            if (p.ExitCode != 0 || new FileInfo(part).Length == 0) return false;
            File.Move(part, target, true);
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return false; }
        finally { try { File.Delete(part); } catch (Exception) { } }
    }

    /// <summary>Watches the graphics card while Whisper runs: freezes Whisper when the card gets too hot
    /// (<see cref="Settings.GpuTempLimit"/>) until it has cooled by 8°C, and while <paramref name="pause"/> says so.</summary>
    static async Task Guard(Process p, Action<GpuStatus, bool>? onGpu, Func<bool>? pause, CancellationToken ct)
    {
        bool frozen = false, hot = false;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var gpu = await Task.Run(GpuStatus.Read, ct);
                int limit = Settings.Current.GpuTempLimit;
                if (gpu != null && limit > 0) hot = hot ? gpu.Temperature > limit - 8 : gpu.Temperature >= limit;
                bool want = hot || pause?.Invoke() == true;
                if (want != frozen) { GpuStatus.Suspend(p, want); frozen = want; }
                if (gpu != null) onGpu?.Invoke(gpu, frozen);
                await Task.Delay(frozen ? 2000 : 5000, ct);
            }
        }
        catch (OperationCanceledException) { }
        finally { if (frozen) GpuStatus.Suspend(p, false); } // a frozen process cannot be ended cleanly
    }
}
