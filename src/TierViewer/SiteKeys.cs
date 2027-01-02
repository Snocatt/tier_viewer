using System.Collections.Concurrent;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TierViewer;

/// <summary>
/// Keys for the tag-search sites, kept in the Windows Credential Manager (<see cref="Secrets"/>). Versions before
/// 1.0 kept them as plain text in settings.json; <see cref="MoveOld"/> moves those over once.
/// </summary>
public static class SiteKeys
{
    /// <summary>TMDB: v3 key or v4 read access token.</summary>
    public const string Tmdb = "tags:tmdb";
    /// <summary>rule34.xxx account number. Kept like a key: people paste the site's whole line, key included, into either box.</summary>
    public const string Rule34User = "tags:rule34-user";
    public const string Rule34 = "tags:rule34";
    public const string StashDb = "tags:stashdb";

    static readonly ConcurrentDictionary<string, string> Cache = new();

    /// <summary>The key, or "" when there is none.</summary>
    public static string Get(string site) => Cache.GetOrAdd(site, s => Secrets.Get(s)?.Trim() ?? "");

    /// <summary>Store a key (empty removes it). Throws when Windows refuses.</summary>
    public static void Set(string site, string? key)
    {
        key = key?.Trim() ?? "";
        if (key == Get(site)) return;
        Secrets.Set(site, key);
        Cache[site] = key;
    }

    static readonly string[] OldNames = [nameof(Settings.TmdbKey), nameof(Settings.Rule34UserId), nameof(Settings.Rule34ApiKey), nameof(Settings.StashDbKey)];

    /// <summary>
    /// Move keys found in an older settings.json. A key leaves the file only after it was read back from the Credential
    /// Manager; if Windows refuses, it stays in the file, works for this run, and is tried again at the next start.
    /// </summary>
    public static void MoveOld(Settings s)
    {
        if (s.TmdbKey == null && s.Rule34UserId == null && s.Rule34ApiKey == null && s.StashDbKey == null) return;
        s.TmdbKey = Move(Tmdb, s.TmdbKey);
        s.Rule34UserId = Move(Rule34User, s.Rule34UserId);
        s.Rule34ApiKey = Move(Rule34, s.Rule34ApiKey);
        s.StashDbKey = Move(StashDb, s.StashDbKey);
        s.Save();
        if (s.TmdbKey != null || s.Rule34UserId != null || s.Rule34ApiKey != null || s.StashDbKey != null) return;
        // Older copies of the file hold the same keys: the .bak and others beside it, and the folder from before the rename.
        CleanCopies(AppInfo.DataDir);
        if (AppInfo.SecretsId != AppInfo.Id) return; // a test run leaves real folders alone
        CleanCopies(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TierViewer"));
    }

    static void CleanCopies(string folder)
    {
        try { foreach (var file in Directory.Exists(folder) ? Directory.GetFiles(folder, "settings.json*") : []) Clean(file); }
        catch (Exception ex) { Crash.Log("looking for old settings files", ex); }
    }

    /// <summary>Null when the key is safe (or there was none), else the key.</summary>
    static string? Move(string site, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        key = key.Trim();
        try
        {
            Secrets.Set(site, key);
            if (Secrets.Get(site) != key) throw new InvalidOperationException("The saved key could not be read back.");
            Cache[site] = key;
            return null;
        }
        catch (Exception ex)
        {
            Crash.Log("moving a tag search key to the Credential Manager", ex); // never the key itself
            Cache[site] = key;
            return key;
        }
    }

    /// <summary>Take the keys out of an old settings file; everything else in it stays.</summary>
    static void Clean(string file)
    {
        try
        {
            if (!File.Exists(file) || JsonNode.Parse(File.ReadAllText(file)) is not JsonObject o) return;
            bool any = false;
            foreach (var name in OldNames) any |= o.Remove(name);
            if (!any) return;
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            File.Move(tmp, file, overwrite: true);
        }
        catch (Exception ex) { Crash.Log("cleaning an old settings file", ex); }
    }
}
