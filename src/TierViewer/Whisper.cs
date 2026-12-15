using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>
/// Japanese speech → timed .srt with Faster-Whisper-XXL (Purfview's standalone build, an optional download).
/// Its built-in VAD (silero) skips stretches without speech, which keeps Whisper from inventing lines there.
/// RTX 50 cards need float16: the bundled cuBLAS refuses the int8 default on them.
/// </summary>
public static class Whisper
{
    const string Exe = "faster-whisper-xxl.exe";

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

    /// <summary>Write the Japanese transcript of a video to <paramref name="target"/>. Returns an error, or null.</summary>
    public static async Task<string?> TranscribeAsync(string video, string target, IProgress<int>? progress, CancellationToken ct)
    {
        if (Find() is not { } exe) return "The speech recognition engine (Faster-Whisper-XXL) is not installed.";
        var outDir = Path.Combine(Path.GetTempPath(), AppInfo.Id + "-whisper-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(outDir);
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(exe)!,
            };
            foreach (var a in new[]
            {
                video, "-l", "ja", "-m", Settings.Current.WhisperModel, "-d", "cuda", "-ct", "float16",
                "--vad_filter", "True", "--output_format", "srt", "--output_dir", outDir, "--beep_off", "--print_progress",
            }) psi.ArgumentList.Add(a);
            psi.Environment["PYTHONIOENCODING"] = "utf-8";
            using var p = Process.Start(psi)!;
            var tail = new StringBuilder();
            void Read(string? line)
            {
                if (line == null) return;
                lock (tail) { tail.AppendLine(line); if (tail.Length > 4000) tail.Remove(0, tail.Length - 4000); }
                if (Regex.Match(line, @"(\d{1,3})%") is { Success: true } m) progress?.Report(int.Parse(m.Groups[1].Value));
            }
            p.OutputDataReceived += (_, e) => Read(e.Data);
            p.ErrorDataReceived += (_, e) => Read(e.Data);
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            try { await p.WaitForExitAsync(ct); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw; }
            var srt = Directory.GetFiles(outDir, "*.srt").FirstOrDefault();
            if (srt == null)
            {
                string log; lock (tail) log = tail.ToString();
                var last = log.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Contains("Error", StringComparison.OrdinalIgnoreCase)) ?? "no subtitle was written";
                return "Speech recognition failed: " + last;
            }
            File.Move(srt, target, true);
            return null;
        }
        finally { try { Directory.Delete(outDir, true); } catch { } }
    }
}
