using System.IO;
using Microsoft.Win32;

namespace TierViewer;

/// <summary>
/// The Explorer right-click menu: a "Tier Player" submenu on media files and folders with Play (as a new list),
/// Add to current playlist, and Make AI subtitles (videos and folders only; goes straight to the background worker).
/// Per user (HKCU, no admin). It is the classic menu: on Windows 11 it sits under "Show more options"
/// (or Shift+right-click), because the new top-level menu only takes packaged, signed apps.
/// </summary>
public static class ExplorerMenu
{
    public const string PlaySwitch = "--play", AddSwitch = "--add", SubtitlesSwitch = "--subtitles-menu";
    const string Key = AppInfo.Id + ".Menu";
    static readonly HashSet<string> Audio = new([".mp3", ".flac", ".m4a", ".aac", ".wav", ".ogg", ".opus", ".wma"], StringComparer.OrdinalIgnoreCase);

    static IEnumerable<(string Path, bool Subtitles)> Places =>
        Config.MediaExtensions.Select(e => ($@"Software\Classes\SystemFileAssociations\{e.ToLowerInvariant()}\shell\{Key}", !Audio.Contains(e)))
            // Pictures (the folder opens as a volume at that page) and comic archives: no AI subtitles.
            .Concat(Volumes.ImageExtensions.Concat(Volumes.ArchiveExtensions)
                .Select(e => ($@"Software\Classes\SystemFileAssociations\{e.ToLowerInvariant()}\shell\{Key}", false)))
            .Append(($@"Software\Classes\Directory\shell\{Key}", true));

    static string Exe => AppInfo.ExePath;
    static string Cmd(string sw) => $"\"{Exe}\" {sw} \"%1\"";

    /// <summary>The exe the folder menu points at, or null when there is no menu.</summary>
    static string? RegisteredExe()
    {
        using var k = Registry.CurrentUser.OpenSubKey($@"Software\Classes\Directory\shell\{Key}\shell\1play\command");
        return k?.GetValue("") is string s && s.StartsWith('"') && s.IndexOf('"', 1) is > 1 and var end ? s[1..end] : null;
    }

    public static bool IsRegistered => string.Equals(RegisteredExe(), Exe, StringComparison.OrdinalIgnoreCase);

    public static void Register()
    {
        foreach (var (path, subtitles) in Places)
        {
            using var menu = Registry.CurrentUser.CreateSubKey(path);
            menu.SetValue("MUIVerb", AppInfo.Name);
            menu.SetValue("Icon", $"\"{Exe}\",0");
            menu.SetValue("SubCommands", "");
            menu.SetValue("MultiSelectModel", "Player");
            Verb(menu, "1play", "Play", PlaySwitch);
            Verb(menu, "2add", "Add to current playlist", AddSwitch);
            if (subtitles) Verb(menu, "3subs", "Make AI subtitles", SubtitlesSwitch);
            else menu.DeleteSubKeyTree(@"shell\3subs", false);
        }
        // The old single "Open in Tier Player" folder entry is replaced by the submenu.
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\Directory\shell\{AppInfo.Id}", false);
    }

    static void Verb(RegistryKey menu, string name, string text, string sw)
    {
        using var v = menu.CreateSubKey($@"shell\{name}");
        v.SetValue("MUIVerb", text);
        v.SetValue("MultiSelectModel", "Player");
        using var c = v.CreateSubKey("command");
        c.SetValue("", Cmd(sw));
    }

    public static void Unregister()
    {
        foreach (var (path, _) in Places) Registry.CurrentUser.DeleteSubKeyTree(path, false);
    }

    /// <summary>At start: add the menu when the preference is on and there is none, or it points at an exe that is gone.
    /// A menu of another copy that still exists (the installed one, seen from a dev build) is left alone.</summary>
    public static void Sync()
    {
        if (!Settings.Current.ExplorerMenu) return;
        try
        {
            var exe = RegisteredExe();
            if (exe == null || !File.Exists(exe)) Register();
            else if (string.Equals(exe, Exe, StringComparison.OrdinalIgnoreCase))
            {
                // A menu made before pictures and comic archives had one gets them.
                using var k = Registry.CurrentUser.OpenSubKey($@"Software\Classes\SystemFileAssociations\.cbz\shell\{Key}");
                if (k == null) Register();
            }
        }
        catch (Exception) { }
    }

    /// <summary>"Make AI subtitles" from Explorer: videos (folders searched inside) go on the worker's list, minus those
    /// that already have the subtitles. Returns how many were added.</summary>
    public static int QueueSubtitles(IEnumerable<string> paths)
    {
        var langs = Settings.Current.SubtitleLanguages.ToList();
        var need = langs.Prepend("ja").ToList();
        var videos = paths.SelectMany(Videos).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(v => !need.All(l => File.Exists(Srt.PathFor(v, l)))).ToList();
        if (videos.Count == 0) return 0;
        SubtitleQueue.Add(videos, langs, Settings.Current.WhisperBatch);
        SubtitleQueue.StartWorker(announce: true);
        return videos.Count;
    }

    static IEnumerable<string> Videos(string path)
    {
        static bool IsVideo(string f) => Config.MediaExtensions.Contains(Path.GetExtension(f)) && !Audio.Contains(Path.GetExtension(f));
        if (File.Exists(path)) return IsVideo(path) ? [Path.GetFullPath(path)] : [];
        if (!Directory.Exists(path)) return [];
        try
        {
            return Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Where(IsVideo).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception) { return []; }
    }
}
