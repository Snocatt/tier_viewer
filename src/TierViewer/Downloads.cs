using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>
/// Saving an online video as a file (yt-dlp). On by itself only for videos whose stated license allows it
/// (Creative Commons, public domain); for any other video only when the user turned it on in Preferences.
/// The file is named "Title [id].ext" with its .info.json beside it, so it keeps the online item's tier and tags.
/// </summary>
public static class Downloads
{
    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), AppInfo.Name);
    public static string Folder => Settings.Current.DownloadFolder is { Length: > 0 } f ? f : DefaultFolder;

    static readonly Regex FreeRx = new(@"creative\s*commons|public\s*domain|\bcc[\s-]?(by|0)\b|^by(-[a-z]+)*$|\bcc0\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A license that allows copying (Creative Commons of any kind, public domain).</summary>
    public static bool IsFree(string license) => license != "" && FreeRx.IsMatch(license.Trim());

    public static bool Allowed(OnlineRecord rec) => Settings.Current.DownloadAnySite || IsFree(rec.License);

    /// <summary>ffmpeg beside yt-dlp (or on PATH) lets yt-dlp join the best video and audio; without it, the best single file.</summary>
    public static string? Ffmpeg()
    {
        if (YtDlp.Path_ is { } y && Path.GetDirectoryName(y) is { } dir && File.Exists(Path.Combine(dir, "ffmpeg.exe"))) return Path.Combine(dir, "ffmpeg.exe");
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try { var p = Path.Combine(d.Trim('"'), "ffmpeg.exe"); if (File.Exists(p)) return p; }
            catch (ArgumentException) { }
        }
        return null;
    }

    static readonly Regex PercentRx = new(@"(\d+(?:\.\d+)?)%", RegexOptions.Compiled);

    /// <summary>Save one video into the download folder. Reports "45%" style progress; returns the saved file.</summary>
    public static async Task<string> Save(VideoRef v, Action<string> progress, CancellationToken ct, StreamingAccount? account = null)
    {
        var exe = YtDlp.Prepare() ?? throw new InvalidOperationException(YtDlp.Missing);
        Directory.CreateDirectory(Folder);
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";
        var ffmpeg = Ffmpeg();
        foreach (var a in new[]
        {
            "--ignore-config", "--no-warnings", "--encoding", "utf-8", "--newline", "--no-playlist",
            "-P", Folder, "-o", "%(title).150B [%(id)s].%(ext)s", "--write-info-json", "--no-mtime",
            "-f", ffmpeg != null ? "bv*+ba/b" : "b/bv*+ba",
            "--print", "after_move:filepath", "--progress", // --print is quiet: --progress keeps the percentages
        }) psi.ArgumentList.Add(a);
        foreach (var a in account?.Args() ?? Array.Empty<string>()) psi.ArgumentList.Add(a);
        if (ffmpeg != null) { psi.ArgumentList.Add("--ffmpeg-location"); psi.ArgumentList.Add(ffmpeg); }
        psi.ArgumentList.Add(v.Url);

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("yt-dlp did not start");
        using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
        string? saved = null;
        var errors = new StringBuilder();
        var errTask = Task.Run(async () =>
        {
            while (await p.StandardError.ReadLineAsync() is { } line)
            {
                if (line.StartsWith("ERROR")) errors.AppendLine(line);
                else if (line.Contains("[download]") && PercentRx.Match(line) is { Success: true } m) progress(m.Groups[1].Value + "%");
            }
        });
        while (await p.StandardOutput.ReadLineAsync(ct) is { } line)
        {
            if (line.StartsWith("[download]") && PercentRx.Match(line) is { Success: true } m) progress(m.Groups[1].Value + "%");
            else if (!line.StartsWith('[') && File.Exists(line.Trim())) saved = line.Trim();
        }
        await p.WaitForExitAsync(ct);
        await errTask;
        if (saved == null)
        {
            var msg = Regex.Replace(errors.ToString().Trim(), @"^ERROR:\s*(\[[^\]]+\]\s*)?", "");
            throw new InvalidOperationException(msg == "" ? L.T("downloads.yt-dlp saved nothing", "yt-dlp saved nothing") : msg.Length > 200 ? msg[..200] : msg);
        }
        return saved;
    }
}
