using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace TierViewer;

/// <summary>
/// Backups of the central database: zip files in %APPDATA%\TierPlayer\backups holding library.json and the
/// folder databases kept in this PC (<see cref="TagDb.StoreDir"/>). One a day (on start and after a save), the
/// newest <see cref="Settings.BackupKeep"/> kept. A library.json that can't be read is replaced by the newest good copy.
/// </summary>
public static class Backups
{
    public static string Dir { get; } = Path.Combine(AppInfo.DataDir, "backups");
    const string Prefix = "library-";
    const string CentralEntry = "library.json";
    const string StoreFolder = "folders/";

    /// <summary>A backup file and when it was made.</summary>
    public sealed record Info(string Path, DateTime Made, long Size, bool BeforeRestore);

    public static List<Info> List()
    {
        try
        {
            if (!Directory.Exists(Dir)) return new();
            return Directory.EnumerateFiles(Dir, Prefix + "*.zip")
                .Select(f => new FileInfo(f))
                .Select(f => new Info(f.FullName, f.LastWriteTime, f.Length, f.Name.Contains("-before-restore")))
                .OrderByDescending(i => i.Made).ToList();
        }
        catch (Exception) { return new(); }
    }

    static DateTime _last = DateTime.MinValue;
    static int _busy;

    /// <summary>Back up when automatic backups are on and the newest one is a day old or more.</summary>
    public static void MaybeDaily(string centralJson)
    {
        if (!Settings.Current.BackupAuto) return;
        if (_last == DateTime.MinValue) _last = List().FirstOrDefault()?.Made ?? DateTime.MinValue.AddDays(1);
        if (DateTime.Now - _last < TimeSpan.FromHours(24)) return;
        _last = DateTime.Now;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        Task.Run(() => { try { Make(centralJson); } catch (Exception) { } finally { _busy = 0; } });
    }

    /// <summary>Write a backup now from the given library.json text (default: the file on disk). Returns its path.</summary>
    public static string Make(string? centralJson = null, string suffix = "")
    {
        centralJson ??= File.Exists(CentralDb.FilePath) ? File.ReadAllText(CentralDb.FilePath, Encoding.UTF8) : "{}";
        Directory.CreateDirectory(Dir);
        var name = Prefix + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + suffix + ".zip";
        var path = Path.Combine(Dir, name);
        var tmp = path + ".tmp";
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry(CentralEntry, CompressionLevel.Optimal).Open(), new UTF8Encoding(false)))
                w.Write(centralJson);
            if (Directory.Exists(TagDb.StoreDir))
                foreach (var f in Directory.EnumerateFiles(TagDb.StoreDir, "*.json"))
                    try { zip.CreateEntryFromFile(f, StoreFolder + Path.GetFileName(f), CompressionLevel.Optimal); }
                    catch (Exception) { /* one unreadable folder file doesn't stop the backup */ }
        }
        File.Move(tmp, path, overwrite: true);
        _last = DateTime.Now;
        Prune();
        return path;
    }

    /// <summary>Keep the newest N (at least 2).</summary>
    static void Prune()
    {
        int keep = Math.Max(2, Settings.Current.BackupKeep);
        foreach (var old in List().Skip(keep))
            try { File.Delete(old.Path); } catch (Exception) { }
    }

    /// <summary>The library.json text inside a backup, or null when it can't be read.</summary>
    public static string? ReadCentral(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var e = zip.GetEntry(CentralEntry);
            if (e == null) return null;
            using var r = new StreamReader(e.Open(), Encoding.UTF8);
            return r.ReadToEnd();
        }
        catch (Exception) { return null; }
    }

    /// <summary>Put a backup back: first a backup of the data as it is now, then library.json and the folder
    /// databases from the zip. Saving stops for the rest of this run; the caller restarts the app.</summary>
    public static void Restore(string zipPath)
    {
        CentralDb.Current.SaveIfChanged();
        Make(suffix: "-before-restore");
        CentralDb.Frozen = true;
        using var zip = ZipFile.OpenRead(zipPath);
        var central = zip.GetEntry(CentralEntry) ?? throw new InvalidDataException("No library.json in this backup.");
        var tmp = CentralDb.FilePath + ".tmp";
        central.ExtractToFile(tmp, overwrite: true);
        if (File.Exists(CentralDb.FilePath)) File.Replace(tmp, CentralDb.FilePath, CentralDb.FilePath + ".bak", ignoreMetadataErrors: true);
        else File.Move(tmp, CentralDb.FilePath);
        foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith(StoreFolder) && e.Name.EndsWith(".json")))
        {
            Directory.CreateDirectory(TagDb.StoreDir);
            e.ExtractToFile(Path.Combine(TagDb.StoreDir, e.Name), overwrite: true);
        }
    }

    /// <summary>Start a new copy of the app once this one has exited (it waits for this process), then close.</summary>
    public static void RestartApp()
    {
        var args = $"--after={Environment.ProcessId}" + (Modes.Private ? "" : " " + Modes.PersonalSwitch);
        try { Process.Start(new ProcessStartInfo(AppInfo.ExePath, args) { UseShellExecute = false }); } catch (Exception) { }
        System.Windows.Application.Current.Shutdown();
    }

    /// <summary>"--after=pid": wait (up to 15 s) for the old copy to exit before starting.</summary>
    public static void WaitForPrevious(string[] args)
    {
        var a = args.FirstOrDefault(x => x.StartsWith("--after=", StringComparison.Ordinal));
        if (a == null || !int.TryParse(a["--after=".Length..], out var pid)) return;
        try { using var p = Process.GetProcessById(pid); p.WaitForExit(15000); } catch (Exception) { }
    }
}
