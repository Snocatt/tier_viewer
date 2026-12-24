using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TierViewer;

/// <summary>
/// Registers the app as a media player for the current user (HKCU, no admin): ProgIDs, "Open with"
/// entries, Capabilities + RegisteredApplications so it shows in Windows Default Apps. (The right-click menu is
/// ExplorerMenu.cs.) Windows 10/11 never let an app make itself the default silently, so after
/// registering we open the Default Apps page and the user picks it there.
/// </summary>
public static class FileAssociations
{
    static readonly string[] Audio = [".mp3", ".flac", ".m4a", ".aac", ".wav", ".ogg", ".opus", ".wma"];

    static string VideoProgId => AppInfo.Id + ".Video";
    static string AudioProgId => AppInfo.Id + ".Audio";
    static string CapabilitiesKey => $@"Software\{AppInfo.Id}\Capabilities";
    static string ExeName => Path.GetFileName(AppInfo.ExePath);
    static string Command => $"\"{AppInfo.ExePath}\" \"%1\"";
    static string Icon => $"\"{AppInfo.ExePath}\",0";

    static string ImageProgId => AppInfo.Id + ".Image";
    static string ComicProgId => AppInfo.Id + ".Comic";
    /// <summary>Comic archives offered as a default app. Plain .zip/.rar/.7z never are (spec): they hold anything.</summary>
    static readonly string[] Comics = [".cbz", ".cbr", ".cb7"];

    static IEnumerable<(string Ext, string ProgId)> MediaTypes =>
        Config.MediaExtensions.Select(e => (e.ToLowerInvariant(), Audio.Contains(e, StringComparer.OrdinalIgnoreCase) ? AudioProgId : VideoProgId));
    static IEnumerable<(string Ext, string ProgId)> ImageTypes => Volumes.CommonImageExtensions.Select(e => (e.ToLowerInvariant(), ImageProgId));
    static IEnumerable<(string Ext, string ProgId)> ComicTypes => Comics.Select(e => (e, ComicProgId));

    /// <summary>What Register offers: videos and music always; pictures and comic archives when chosen in Preferences.</summary>
    static IEnumerable<(string Ext, string ProgId)> Types => MediaTypes
        .Concat(Settings.Current.AssocImages ? ImageTypes : []).Concat(Settings.Current.AssocComics ? ComicTypes : []);
    static IEnumerable<(string Ext, string ProgId)> AllTypes => MediaTypes.Concat(ImageTypes).Concat(ComicTypes);

    /// <summary>True when the registration points at this exe.</summary>
    public static bool IsRegistered
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{VideoProgId}\shell\open\command");
            return string.Equals(k?.GetValue("") as string, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Register()
    {
        var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
        WriteProgId(classes, VideoProgId, "Video file");
        WriteProgId(classes, AudioProgId, "Audio file");
        WriteProgId(classes, ImageProgId, "Picture");
        WriteProgId(classes, ComicProgId, "Comic");
        // A kind turned off since the last time loses its "Open with" entries.
        foreach (var (ext, progId) in AllTypes.Except(Types))
            using (var k = classes.OpenSubKey($@"{ext}\OpenWithProgids", writable: true)) k?.DeleteValue(progId, false);

        using (var app = classes.CreateSubKey($@"Applications\{ExeName}"))
        {
            app.SetValue("FriendlyAppName", AppInfo.Name);
            using (var c = app.CreateSubKey(@"shell\open\command")) c.SetValue("", Command);
            using (var i = app.CreateSubKey("DefaultIcon")) i.SetValue("", Icon);
            app.DeleteSubKeyTree("SupportedTypes", false);
            using var supported = app.CreateSubKey("SupportedTypes");
            foreach (var (ext, _) in Types) supported.SetValue(ext, "");
        }

        foreach (var (ext, progId) in Types)
            using (var k = classes.CreateSubKey($@"{ext}\OpenWithProgids"))
                k.SetValue(progId, Array.Empty<byte>(), RegistryValueKind.None);

        classes.Dispose(); // the folder right-click entry is the Explorer menu now (ExplorerMenu.cs)

        using (var cap = Registry.CurrentUser.CreateSubKey(CapabilitiesKey))
        {
            cap.SetValue("ApplicationName", AppInfo.Name);
            cap.SetValue("ApplicationDescription", AppInfo.Description);
            cap.SetValue("ApplicationIcon", Icon);
            cap.DeleteSubKeyTree("FileAssociations", false);
            using var fa = cap.CreateSubKey("FileAssociations");
            foreach (var (ext, progId) in Types) fa.SetValue(ext, progId);
        }
        using (var reg = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            reg.SetValue(AppInfo.Name, CapabilitiesKey);

        NotifyShell();
    }

    public static void Unregister()
    {
        using (var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes", writable: true))
        {
            if (classes != null)
            {
                classes.DeleteSubKeyTree(VideoProgId, false);
                classes.DeleteSubKeyTree(AudioProgId, false);
                classes.DeleteSubKeyTree(ImageProgId, false);
                classes.DeleteSubKeyTree(ComicProgId, false);
                classes.DeleteSubKeyTree($@"Applications\{ExeName}", false);
                classes.DeleteSubKeyTree($@"Directory\shell\{AppInfo.Id}", false);
                foreach (var (ext, progId) in AllTypes)
                    using (var k = classes.OpenSubKey($@"{ext}\OpenWithProgids", writable: true))
                        k?.DeleteValue(progId, false);
            }
        }
        using (var reg = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true))
            reg?.DeleteValue(AppInfo.Name, false);
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\{AppInfo.Id}", false);
        NotifyShell();
    }

    /// <summary>Windows Settings → Default apps, on this app's page when Windows supports it.</summary>
    public static void OpenDefaultAppsSettings()
    {
        try { Process.Start(new ProcessStartInfo($"ms-settings:defaultapps?registeredAppUser={Uri.EscapeDataString(AppInfo.Name)}") { UseShellExecute = true }); }
        catch { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); }
    }

    static void WriteProgId(RegistryKey classes, string progId, string kind)
    {
        using var k = classes.CreateSubKey(progId);
        k.SetValue("", $"{kind} ({AppInfo.Name})");
        k.SetValue("FriendlyTypeName", $"{kind} ({AppInfo.Name})");
        using (var i = k.CreateSubKey("DefaultIcon")) i.SetValue("", Icon);
        using (var c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", Command);
    }

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    static void NotifyShell() => SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
}
