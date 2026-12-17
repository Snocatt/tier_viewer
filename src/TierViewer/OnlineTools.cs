using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>
/// The optional "online video support" tools (yt-dlp, Deno, ffmpeg). The installer can leave them out;
/// then the first online video offers to fetch them. yt-dlp keeps itself up to date (once a day at most).
/// </summary>
public static class OnlineTools
{
    const string YtDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    const string DenoUrl = "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip";
    const string FfmpegUrl = "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip";

    /// <summary>Fallback folder when the app's own folder can't be written.</summary>
    public static readonly string UserDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Id, "tools");

    internal static string TargetDir()
    {
        var dir = AppContext.BaseDirectory;
        try
        {
            var probe = Path.Combine(dir, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return dir;
        }
        catch { Directory.CreateDirectory(UserDir); return UserDir; }
    }

    static bool _offering;

    /// <summary>Ask to download the tools, then fetch them with a small progress window. True when yt-dlp is there.</summary>
    public static async Task<bool> Offer(Window owner)
    {
        if (YtDlp.Missing == null) return true;
        if (_offering) return false;
        _offering = true;
        try
        {
            var answer = MessageBox.Show(owner,
                L.T("onlinetools.Online videos need three free helper programs th", "Online videos need three free helper programs that are not installed yet:\n\n  • yt-dlp (reads video sites)\n  • Deno (needed by YouTube)\n  • ffmpeg (joins the best video and audio)\n\nDownload them now from their official GitHub pages? (about 200 MB)"),
                AppInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return false;

            var text = new TextBlock { Text = L.T("onlinetools.Starting…", "Starting…"), Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap };
            var bar = new ProgressBar { Height = 14, Margin = new Thickness(16, 0, 16, 16), Minimum = 0, Maximum = 100 };
            var cts = new CancellationTokenSource();
            var win = new Window
            {
                Title = L.T("onlinetools.Online video support", "Online video support"), Owner = owner, Width = 420, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
                Content = new StackPanel { Children = { text, bar } },
            };
            win.Closed += (_, _) => cts.Cancel();
            win.Show();
            try
            {
                await Download(TargetDir(), (msg, pct) => { text.Text = msg; bar.Value = pct; }, cts.Token);
                win.Close();
            }
            catch (Exception ex)
            {
                win.Close();
                if (!cts.IsCancellationRequested)
                    MessageBox.Show(owner, L.T("onlinetools.Could not download the online video tools:", "Could not download the online video tools:\n") + ex.Message, AppInfo.Name);
            }
            YtDlp.Reset();
            return YtDlp.Missing == null;
        }
        finally { _offering = false; }
    }

    static async Task Download(string dir, Action<string, double> progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppInfo.Id}/1.0");
        var tmp = Path.Combine(Path.GetTempPath(), AppInfo.Id + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            // Deno and ffmpeg first: yt-dlp's arrival is what marks the set as present.
            var deno = Path.Combine(tmp, "deno.zip");
            await Fetch(http, DenoUrl, deno, p => progress(L.T("onlinetools.Downloading Deno…", "Downloading Deno…"), p * 0.3), ct);
            Extract(deno, "deno.exe", dir);
            var ff = Path.Combine(tmp, "ffmpeg.zip");
            await Fetch(http, FfmpegUrl, ff, p => progress(L.T("onlinetools.Downloading ffmpeg…", "Downloading ffmpeg…"), 30 + p * 0.55), ct);
            Extract(ff, "ffmpeg.exe", dir);
            var y = Path.Combine(tmp, "yt-dlp.exe");
            await Fetch(http, YtDlpUrl, y, p => progress(L.T("onlinetools.Downloading yt-dlp…", "Downloading yt-dlp…"), 85 + p * 0.15), ct);
            File.Move(y, Path.Combine(dir, "yt-dlp.exe"), true);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    internal static async Task Fetch(HttpClient http, string url, string file, Action<double> progress, CancellationToken ct)
    {
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? 0;
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(file);
        var buf = new byte[1 << 16];
        long done = 0;
        int n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            done += n;
            if (total > 0) progress(100.0 * done / total);
        }
    }

    static void Extract(string zip, string name, string dir)
    {
        using var z = ZipFile.OpenRead(zip);
        var entry = z.Entries.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"{name} was not in the download");
        entry.ExtractToFile(Path.Combine(dir, name), true);
    }

    /// <summary>Run "yt-dlp -U" in the background, at most once a day: sites change and old yt-dlp stops working.</summary>
    public static void UpdateInBackground()
    {
        if (YtDlp.Path_ is not { } exe) return;
        var stamp = Path.Combine(AppInfo.DataDir, "yt-dlp-update.txt");
        try
        {
            if (File.Exists(stamp) && DateTime.UtcNow - File.GetLastWriteTimeUtc(stamp) < TimeSpan.FromDays(1)) return;
            Directory.CreateDirectory(AppInfo.DataDir);
            File.WriteAllText(stamp, DateTime.UtcNow.ToString("o"));
        }
        catch { return; }
        Task.Run(() =>
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo(exe, "-U")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
                p?.WaitForExit(120_000);
            }
            catch { }
        });
    }
}
