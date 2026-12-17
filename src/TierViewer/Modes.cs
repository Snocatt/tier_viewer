using System.IO;

namespace TierViewer;

/// <summary>Privacy and personal (convenience) mode, decided once per launch.
/// A plain launch (desktop, Start menu, Win+R) is always Privacy: nothing is reopened, remembered or shown that the
/// person did not open in this session. Personal mode comes only from the "--personal" switch (the personal shortcut
/// made in Preferences) or from opening something inside one of the trusted folders. In personal mode the stored
/// settings below apply as set; in Privacy mode each of them counts as off (the stored values are left alone).</summary>
public static class Modes
{
    public const string PersonalSwitch = "--personal";

    /// <summary>True for this whole run unless the launch was personal.</summary>
    public static bool Private { get; private set; } = true;

    /// <summary>Decide the mode from the launch arguments (switches and paths).</summary>
    public static void Decide(IEnumerable<string> args)
    {
        var list = args.ToList();
        Private = !(Settings.Current.AlwaysPersonal || list.Contains(PersonalSwitch, StringComparer.OrdinalIgnoreCase) || list.Where(a => !IsSwitch(a)).Any(IsTrusted));
    }

    /// <summary>The first-run choice applies to this run at once.</summary>
    public static void SetPrivate(bool value) => Private = value;

    /// <summary>A switch such as --personal or the Explorer menu's --play / --add, not a path.</summary>
    public static bool IsSwitch(string arg) => arg.StartsWith("--", StringComparison.Ordinal);

    /// <summary>The launch arguments without switches.</summary>
    public static string[] Paths(IEnumerable<string> args) => args.Where(a => !IsSwitch(a)).ToArray();

    public static bool IsTrusted(string path)
    {
        if (path.Contains("://")) return false;
        string full;
        try { full = Path.GetFullPath(path).TrimEnd('\\') + "\\"; } catch { return false; }
        return Settings.Current.TrustedFolders.Any(t =>
            t.Trim() != "" && full.StartsWith(Path.GetFullPath(t.Trim()).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
    }

    static Settings S => Settings.Current;
    public static bool ReopenLast => !Private && S.ReopenLast;
    public static bool KeepRecent => !Private && S.KeepRecent;
    public static bool Resume => !Private && S.Resume;
    public static bool Thumbnails => !Private && S.InsightThumbnails;
    public static bool Preview => Thumbnails && S.InsightPreview;
    public static bool TitleShowsName => !Private && S.TitleShowsName;

    public static string Name => Private ? L.T("modes.Privacy mode", "Privacy mode") : L.T("modes.Personal mode", "Personal mode");

    /// <summary>A shortcut that starts Tier Player in personal mode.</summary>
    public static void MakeShortcut(string lnkPath)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host is not available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(lnkPath);
            var exe = Environment.ProcessPath!;
            link.TargetPath = exe;
            link.Arguments = PersonalSwitch;
            link.WorkingDirectory = Path.GetDirectoryName(exe);
            link.IconLocation = exe + ",0";
            link.Description = AppInfo.Name + L.T("modes.in personal mode", " in personal mode");
            link.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    /// <summary>Ask where to save a personal shortcut and make it. Returns the error, or null.</summary>
    public static string? AskShortcut(System.Windows.Window owner)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("modes.Save the personal shortcut", "Save the personal shortcut"),
            FileName = AppInfo.Name + " (personal).lnk",
            Filter = "Shortcut|*.lnk",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            AddToRecent = false,
        };
        if (dlg.ShowDialog(owner) != true) return null;
        try { MakeShortcut(dlg.FileName); return null; }
        catch (Exception ex) { return L.T("modes.Could not make the shortcut:", "Could not make the shortcut: ") + ex.Message; }
    }

    /// <summary>Shown once (first start, or the first start after this update).</summary>
    public static void Explain(System.Windows.Window owner, Action openPreferences)
    {
        var s = Settings.Current;
        var w = new System.Windows.Window
        {
            Title = AppInfo.Name, Owner = owner, Width = 520, SizeToContent = System.Windows.SizeToContent.Height,
            ResizeMode = System.Windows.ResizeMode.NoResize, WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner,
        };
        Ui.Dress(w);
        var page = new System.Windows.Controls.StackPanel { Margin = new System.Windows.Thickness(20, 8, 20, 16) };
        page.Children.Add(Ui.Heading(L.T("modes.Privacy mode is the default", "Privacy mode is the default")));
        page.Children.Add(Ui.Note(L.T("modes.Started from the desktop, the Start menu or Win+", "Started from the desktop, the Start menu or Win+R, ") + AppInfo.Name + L.T("modes.is in Privacy mode: it opens nothing by itself,", " is in Privacy mode: it opens nothing by itself, keeps no recent list, shows file names instead of covers, doesn't continue where you left off and keeps file names out of the window title and taskbar.")));
        page.Children.Add(Ui.Note(L.T("modes.Personal mode turns those on as you set them in", "Personal mode turns those on as you set them in Preferences › General") +
            (s.Existing ? L.T("modes.(your current settings are kept there)", " (your current settings are kept there)") : "") + L.T("modes.. It starts from a personal shortcut, or when yo", ". It starts from a personal shortcut, or when you open something inside a trusted folder.")));
        page.Children.Add(Ui.Note(L.T("modes.Press B at any time to pause, mute and hide the", "Press B at any time to pause, mute and hide the player at once."), top: 4));
        var error = new System.Windows.Controls.TextBlock { Foreground = System.Windows.Media.Brushes.IndianRed, TextWrapping = System.Windows.TextWrapping.Wrap };
        page.Children.Add(error);
        var prefs = false;
        page.Children.Add(Ui.Buttons(
            Ui.Btn(L.T("modes.Make a personal shortcut…", "Make a personal shortcut…"), () => { error.Text = AskShortcut(w) ?? ""; }),
            Ui.Btn(L.T("modes.Preferences…", "Preferences…"), () => { prefs = true; w.Close(); }),
            Ui.Btn("OK", () => w.Close())));
        w.Content = page;
        w.ShowDialog();
        s.ModesExplained = true;
        s.Save();
        if (prefs) openPreferences();
    }

    /// <summary>Windows keeps a taskbar jump list per app. Tier Player never fills it; clear anything an older
    /// version or Windows itself put there, so a right-click on the taskbar icon shows no folders.</summary>
    public static void ClearJumpList()
    {
        try
        {
            var list = new System.Windows.Shell.JumpList { ShowRecentCategory = false, ShowFrequentCategory = false };
            System.Windows.Shell.JumpList.SetJumpList(System.Windows.Application.Current, list);
            list.Apply();
        }
        catch { /* not worth failing over */ }
    }
}
