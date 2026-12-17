using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>
/// Adult feature (off by default, Preferences › Tags): open a gallery by number or address with the optional gallery-dl
/// helper. Only hitomi.la, nhentai and E-Hentai are accepted; any other address is refused, so pages are never fetched
/// from official, licensed manga sites. gallery-dl writes the pages and an info.json (read by the comic tag reader).
/// </summary>
public static class Gallery
{
    const string ToolUrl = "https://github.com/mikf/gallery-dl/releases/latest/download/gallery-dl.exe";

    public sealed record Target(string Site, string Id, string Url);

    /// <summary>Sites a bare number can mean (E-Hentai addresses carry a token, so they need the whole address).</summary>
    public static readonly string[] NumberSites = { "hitomi.la", "nhentai" };

    /// <summary>Where pages read without saving go; emptied when the app starts and closes.</summary>
    public static string TempRoot => Path.Combine(Path.GetTempPath(), AppInfo.Id, "galleries");

    /// <summary>A number (with the site it means) or an address of an accepted site; null with a reason otherwise.</summary>
    public static Target? Parse(string text, string numberSite, out string error)
    {
        error = "";
        text = text.Trim();
        if (Regex.IsMatch(text, @"^#?\d{1,9}$"))
        {
            var n = text.TrimStart('#');
            return numberSite == "nhentai" ? new("nhentai", n, $"https://nhentai.net/g/{n}/") : new("hitomi.la", n, $"https://hitomi.la/galleries/{n}.html");
        }
        if (!text.Contains("://")) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            error = L.T("gallery.notUnderstood", "Type a gallery number or paste its address.");
            return null;
        }
        string host = uri.Host.ToLowerInvariant();
        bool On(string domain) => host == domain || host.EndsWith("." + domain);
        Match m;
        if (On("hitomi.la") && (m = Regex.Match(uri.AbsolutePath, @"(\d+)\.html$")).Success) return new("hitomi.la", m.Groups[1].Value, uri.ToString());
        if (On("nhentai.net") && (m = Regex.Match(uri.AbsolutePath, @"^/g/(\d+)")).Success) return new("nhentai", m.Groups[1].Value, $"https://nhentai.net/g/{m.Groups[1].Value}/");
        if (On("e-hentai.org") && (m = Regex.Match(uri.AbsolutePath, @"^/g/(\d+)/([0-9a-f]+)")).Success)
            return new("E-Hentai", m.Groups[1].Value, $"https://e-hentai.org/g/{m.Groups[1].Value}/{m.Groups[2].Value}/");
        error = On("hitomi.la") || On("nhentai.net") || On("e-hentai.org")
            ? L.T("gallery.notGallery", "That address is not a gallery page.")
            : L.T("gallery.otherSite", "Only hitomi.la, nhentai and E-Hentai gallery addresses can be opened here.");
        return null;
    }

    /// <summary>gallery-dl.exe beside the app or in the user's tools folder, or null.</summary>
    public static string? Tool =>
        new[] { Path.Combine(AppContext.BaseDirectory, "gallery-dl.exe"), Path.Combine(OnlineTools.UserDir, "gallery-dl.exe") }.FirstOrDefault(File.Exists);

    /// <summary>Fetch gallery-dl from its official GitHub releases.</summary>
    public static async Task<string> DownloadTool(Action<double> progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppInfo.Id}/1.0");
        var dir = OnlineTools.TargetDir();
        var tmp = Path.Combine(dir, "gallery-dl.exe.part");
        await OnlineTools.Fetch(http, ToolUrl, tmp, progress, ct);
        var exe = Path.Combine(dir, "gallery-dl.exe");
        File.Move(tmp, exe, true);
        return exe;
    }

    /// <summary>Run gallery-dl into <paramref name="dir"/>; <paramref name="page"/> gets the count of pages written so far.
    /// Returns the error text, or "" on success.</summary>
    public static async Task<string> Fetch(string tool, Target t, string dir, Action<int> page, CancellationToken ct)
    {
        Directory.CreateDirectory(dir);
        var psi = new ProcessStartInfo(tool)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "--directory", dir, "--write-info-json", "--no-part", t.Url }) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("gallery-dl did not start");
        var errors = new StringBuilder();
        int count = 0;
        p.OutputDataReceived += (_, e) => { if (e.Data is { Length: > 0 } line && !line.StartsWith('#')) page(++count); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } line) lock (errors) errors.AppendLine(line); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        try { await p.WaitForExitAsync(ct); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw; }
        bool pages = Directory.EnumerateFiles(dir).Any(Volumes.IsImage);
        if (p.ExitCode == 0 && pages) return "";
        var text = errors.ToString().Trim();
        return text == "" ? L.F("gallery.exitCode", "gallery-dl stopped (code {0}) without pages.", p.ExitCode) : text.Split('\n').Last().Trim();
    }

    /// <summary>A folder name from the gallery's info.json title: "Title [site id]", made safe for Windows.</summary>
    public static string FolderName(string dir, Target t)
    {
        string title = "";
        try
        {
            var info = Path.Combine(dir, "info.json");
            if (File.Exists(info))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(info));
                // The romanized title keeps the "(Event) [Circle (Artist)] Title" form the comic name reader understands.
                foreach (var key in new[] { "title", "title_jpn", "title_original" })
                    if (doc.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s) { title = s; break; }
            }
        }
        catch (Exception) { }
        foreach (var c in Path.GetInvalidFileNameChars()) title = title.Replace(c, ' ');
        title = Regex.Replace(title, @"\s+", " ").Trim().TrimEnd('.');
        if (title.Length > 120) title = title[..120].Trim();
        var tag = $"[{t.Site} {t.Id}]";
        return title == "" ? tag : $"{title} {tag}";
    }

    /// <summary>Remove pages read without saving (not in use any more).</summary>
    public static void ClearTemp()
    {
        try { if (Directory.Exists(TempRoot)) Directory.Delete(TempRoot, true); } catch (Exception) { }
    }
}
