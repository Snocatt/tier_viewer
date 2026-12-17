using System.IO;

namespace TierViewer;

/// <summary>The app's public name in one place: window titles, the data folder, registry keys for
/// "Open with" and Default Apps, the single-instance pipe. The exe name is AssemblyName in the .csproj.
/// (The code namespace stays TierViewer, the app's former name; users never see it.)</summary>
public static class AppInfo
{
    public const string Name = "Tier Player";
    /// <summary>No spaces: data folder, ProgIDs, registry keys.</summary>
    public const string Id = "TierPlayer";
    public const string Description = "Watch and rate videos into tiers";

    /// <summary>The running exe (installed copy or a dev build).</summary>
    public static string ExePath => Environment.ProcessPath!;

    /// <summary>%APPDATA%\TierPlayer: settings, library.json, moments.</summary>
    // Debug builds take TIERP_DATA_DIR instead, so a first run can be tested without touching real settings.
    public static readonly string DataDir =
#if DEBUG
        Environment.GetEnvironmentVariable("TIERP_DATA_DIR") is { Length: > 0 } testDir ? testDir :
#endif
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Id);

    /// <summary>The first run after the rename copies %APPDATA%\TierViewer into the new folder.
    /// The old folder stays as it is, as a fallback.</summary>
    public static void MigrateData()
    {
        var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TierViewer");
        if (Directory.Exists(DataDir) || !Directory.Exists(old)) return;
        var temp = DataDir + ".migrating";
        try
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            foreach (var file in Directory.EnumerateFiles(old, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(temp, Path.GetRelativePath(old, file));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest);
            }
            Directory.Move(temp, DataDir); // all or nothing
        }
        catch { try { Directory.Delete(temp, true); } catch { } }
    }
}
