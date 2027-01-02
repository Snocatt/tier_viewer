using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TierViewer;

/// <summary>Repeat: off, the whole list, the playing item's group, or one file.</summary>
public enum RepeatMode { Off, All, Group, One }

/// <summary>
/// App-wide preferences, saved in %APPDATA%\TierPlayer\settings.json.
/// Library-specific options (auto-move after rating) stay in the library's .tags.json.
/// </summary>
public sealed class Settings
{
    public double SeekStep { get; set; } = 5;
    public double SeekStepLong { get; set; } = 60;
    public double SeekStepHuge { get; set; } = 300;
    /// <summary>Filters saved from the Filters menu: name and search text.</summary>
    public List<SavedFilter> Filters { get; set; } = new();
    /// <summary>Saved views (whole list layouts: columns, sort, grouping, filter). Collections (Filters) stay filter-only.</summary>
    public List<SavedView> Views { get; set; } = new();
    /// <summary>The layout from before the first view was applied ("Back to my default view"); null = none applied.</summary>
    public SavedView? DefaultView { get; set; }
    /// <summary>The three starter views were added or declined.</summary>
    public bool StarterViewsOffered { get; set; }
    /// <summary>Tag colours (lowercase tag -> #RRGGBB) and categories (lowercase tag -> category).</summary>
    public Dictionary<string, string> TagColors { get; set; } = new();
    public Dictionary<string, string> TagCategories { get; set; } = new();
    /// <summary>Folder (inside the library) where clean-up candidates are set aside.</summary>
    public string HoldFolder { get; set; } = "_Hold";
    /// <summary>UI language code (en, ko, ja; see <see cref="L"/>). Applies on the next start.</summary>
    public string Language { get; set; } = "en";
    /// <summary>Last folder template and file-name pattern of the folder reorganizer.</summary>
    public string? ReorganizeTemplate { get; set; }
    public string? ReorganizeMother { get; set; }
    /// <summary>Days a file must stay in the top tier to enter the Hall of Fame (Trophy Room).</summary>
    public int HallOfFameDays { get; set; } = 30;
    /// <summary>Folder names (lowercase) the user said not to offer as tags again.</summary>
    public HashSet<string> IgnoredFolderTags { get; set; } = new();
    /// <summary>Tag pairs ("a|b", lowercase) the user said are not the same: not suggested for merging again.</summary>
    public HashSet<string> IgnoredMerges { get; set; } = new();

    /// <summary>A daily backup of library.json (and the folder databases kept in this PC); see <see cref="Backups"/>.</summary>
    public bool BackupAuto { get; set; } = true;
    /// <summary>How many backups to keep (newest first).</summary>
    public int BackupKeep { get; set; } = 7;
    /// <summary>Keep each library's database in %APPDATA% instead of writing .tags.json into the folder (<see cref="TagDb.StoreDir"/>).</summary>
    public bool NoFolderDb { get; set; }

    /// <summary>Quick skim: seconds shown at each of five points of a file.</summary>
    public double SkimSeconds { get; set; } = 4;
    /// <summary>Reader slideshow: seconds per page; in vertical scroll, scroll speed in DIP per second.</summary>
    public double SlideSeconds { get; set; } = 5;
    public double ScrollSpeed { get; set; } = 90;
    /// <summary>Continue a file where it was left. Off by default.</summary>
    public bool Resume { get; set; }
    /// <summary>Comic reader: the view used for volumes with no settings of their own or of their series (the last
    /// choice made; see <see cref="ReaderPrefs"/>), small pages grown to the window, and the widest a vertical
    /// scroll (webtoon) gets.</summary>
    public string ReaderView { get; set; } = "";
    public bool ReaderEnlarge { get; set; } = true;
    public double ReaderStripWidth { get; set; } = 800;
    /// <summary>Comic reader: the zoom stays when a page is turned (else each page starts at its fit size), and the
    /// colour behind the pages: black, gray, white or edge (the colour of the page border).</summary>
    public bool ReaderKeepZoom { get; set; }
    public string ReaderBackground { get; set; } = "black";
    /// <summary>Tiers view: a comic series shows as one line (in the tier of the series) until it is opened.</summary>
    public bool SeriesCollapse { get; set; } = true;
    /// <summary>Comic reader: turning past the last page shows a rating card before the next volume.</summary>
    public bool ReaderAskRating { get; set; } = true;
    /// <summary>Comic reader: a click on the left / right half turns the page (off: clicks do nothing, as in most image viewers).</summary>
    public bool ReaderClickTurn { get; set; }
    /// <summary>Insight shows: "all", "video" or "comic".</summary>
    public string InsightKind { get; set; } = "all";
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RepeatMode Repeat { get; set; } = RepeatMode.Off;
    /// <summary>Display names by stars (folder names like "1_S" don't change).</summary>
    public Dictionary<int, string> TierNames { get; set; } = new();
    /// <summary>Tiers the user added below the five fixed ones (worst last). Ratings store the folder name.</summary>
    public List<ExtraTier> ExtraTiers { get; set; } = new();
    /// <summary>Tier colours chosen by the user: tier folder name -> #RRGGBB.</summary>
    public Dictionary<string, string> TierColors { get; set; } = new();
    public string TagKeys { get; set; } = Config.TagSpec;
    /// <summary>Command -> keys, only where the user changed the default.</summary>
    public Dictionary<string, List<string>> Hotkeys { get; set; } = new();
    // Tag search keys as older versions kept them, in plain text. They move to the Credential Manager at the first
    // start (SiteKeys.MoveOld) and are then no longer written here. Use SiteKeys to read them.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? TmdbKey { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Rule34UserId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Rule34ApiKey { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? StashDbKey { get; set; }
    /// <summary>Default AI provider (<see cref="Ai.Providers"/> id; "none" = AI off). API keys live in the Credential Manager.</summary>
    public string AiProvider { get; set; } = Ai.None;
    /// <summary>Per provider: chosen model and server address (empty = the provider's default).</summary>
    public Dictionary<string, string> AiModels { get; set; } = new();
    public Dictionary<string, string> AiUrls { get; set; } = new();
    /// <summary>Per feature (<see cref="Ai.Features"/>): its own provider; missing or empty = the default provider.</summary>
    public Dictionary<string, string> AiFeatures { get; set; } = new();
    /// <summary>Per feature: its own model name (missing or empty = the provider's model), e.g. a bigger model for subtitles.</summary>
    public Dictionary<string, string> AiFeatureModels { get; set; } = new();
    /// <summary>AI subtitles: languages to translate the Japanese transcript into, and the one to show.</summary>
    public List<string> SubtitleLanguages { get; set; } = new() { "ko", "en" };
    public string SubtitleShow { get; set; } = "ko";
    /// <summary>Subtitle size (mpv sub-scale, 1 = normal) and whether it grows and shrinks with the window.</summary>
    public double SubtitleScale { get; set; } = 1;
    public bool SubtitleAutoSize { get; set; } = true;
    /// <summary>AI subtitles: Whisper model for Faster-Whisper-XXL (large-v2 hallucinates less on Japanese; large-v3-turbo is faster).</summary>
    public string WhisperModel { get; set; } = "large-v2";
    /// <summary>Whisper batched mode: lines heard at once (8 is about 7x faster than one by one on an RTX 5080; 0 = one by one, less graphics memory).</summary>
    public int WhisperBatch { get; set; } = 8;
    /// <summary>AI subtitles: moans and other wordless sounds (ああ…, はぁはぁ) are left out of the translated subtitles.</summary>
    public bool SubtitleSkipSounds { get; set; } = true;
    /// <summary>AI jobs pause while the graphics card is at or above this temperature (°C; 0 = never pause).</summary>
    public int GpuTempLimit { get; set; } = 85;
    /// <summary>Tag search source last picked: 0 auto, 1 TMDB, 2 R18.dev, 3 Rule34, 4 Rule34video, 5 StashDB, 6 online video.</summary>
    public int TagSearchPick { get; set; }
    /// <summary>Old name of <see cref="TagSearchPick"/>, read once from older settings files (ThePornDB was 6, online video 7). Never written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int TagSearchSource { get => 0; set => TagSearchPick = value == 6 ? 0 : value == 7 ? 6 : value; }
    /// <summary>Tag search source last picked for videos, by key (auto, tmdb, anilist, r18, r34, r34v, stash, online); "" = read the old number.</summary>
    public string TagSearchKey { get; set; } = "";
    /// <summary>Tag search source last picked for comics (auto, eh, anilist, mangadex).</summary>
    public string ComicSearchKey { get; set; } = "";
    /// <summary>Tag search shows sources for adult content (Preferences › Tags). Null = never chosen: on for people who used
    /// the app before these were hidden (they had them), off for new installs.</summary>
    public bool? AdultSources { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool ShowAdultSources => AdultSources ?? Existing;
    /// <summary>Adult feature, off by default: File › "Open a gallery by number or address…" fetches a gallery with the optional
    /// gallery-dl helper (hitomi.la, nhentai, E-Hentai only). Shown only while <see cref="ShowAdultSources"/> is on.</summary>
    public bool GalleryOpen { get; set; }
    /// <summary>The site a bare gallery number means (hitomi.la, nhentai).</summary>
    public string GallerySite { get; set; } = "hitomi.la";
    [System.Text.Json.Serialization.JsonIgnore] public bool ShowGalleryOpen => GalleryOpen && ShowAdultSources;
    /// <summary>YouTube accounts for the Streaming library (Firefox profiles or cookies.txt files).</summary>
    public List<StreamingAccount> StreamingAccounts { get; set; } = new();
    /// <summary>Show Download for every site, not only free-licensed videos (off by default: the user's call and responsibility).</summary>
    public bool DownloadAnySite { get; set; }
    /// <summary>Highest video height for online videos (0 = best available).</summary>
    public int StreamQuality { get; set; }
    /// <summary>Where downloads go ("" = Videos\Tier Player).</summary>
    public string DownloadFolder { get; set; } = "";
    /// <summary>The account last shown in the Streaming Center ("" = none).</summary>
    public string StreamingAccount { get; set; } = "";
    /// <summary>Recently opened folders and files, newest first.</summary>
    public List<string> Recent { get; set; } = new();

    public void AddRecent(IEnumerable<string> paths)
    {
        if (!Modes.KeepRecent) return;
        foreach (var p in paths.Reverse())
        {
            Recent.RemoveAll(r => string.Equals(r, p, StringComparison.OrdinalIgnoreCase));
            Recent.Insert(0, p);
        }
        if (Recent.Count > 12) Recent.RemoveRange(12, Recent.Count - 12);
        Save();
    }

    /// <summary>Resume positions, oldest first; only the most recent are kept.</summary>
    public List<Position> Positions { get; set; } = new();

    /// <summary>Main window size and place at the last close (device pixels), restored on start.</summary>
    public WindowBounds? Window { get; set; }
    /// <summary>Volume at the last close; null until the app has closed once.</summary>
    public double? Volume { get; set; }
    public bool Mute { get; set; }
    /// <summary>The control bar shows the time left instead of the time played.</summary>
    public bool ShowRemaining { get; set; }
    /// <summary>Open the last library again when the app starts without files to open.</summary>
    public bool ReopenLast { get; set; }
    /// <summary>Start playing right away when a folder is opened (off: show the Insight home screen first).</summary>
    public bool PlayOnOpen { get; set; }
    /// <summary>Opening files or folders while a list is open: "ask", "add" (to the open list) or "new" (open as a new list).</summary>
    public string OpenWhileLoaded { get; set; } = "ask";
    /// <summary>The "Tier Player" submenu in Explorer's right-click menu on media files and folders (ExplorerMenu.cs).</summary>
    public bool ExplorerMenu { get; set; } = true;
    /// <summary>"Set as default player" also offers Tier Player for pictures / comic archives (.cbz .cbr .cb7).</summary>
    public bool AssocImages { get; set; }
    public bool AssocComics { get; set; }
    /// <summary>Insight cover cards play a short muted preview on mouse-over.</summary>
    /// <summary>Insight cards show pictures (thumbnails); off = file names only (and no hover preview).</summary>
    public bool InsightThumbnails { get; set; } = true;
    public bool InsightPreview { get; set; } = true;

    // Personal mode (Modes.cs). In Privacy mode the items below and ReopenLast, Resume, InsightThumbnails count as off.
    /// <summary>Opening something inside one of these starts Tier Player in personal mode.</summary>
    public List<string> TrustedFolders { get; set; } = new();
    /// <summary>Keep the "Open recent" list (and let open dialogs add to Windows' recent items).</summary>
    public bool KeepRecent { get; set; } = true;
    /// <summary>The playing file's name in the window title (and so on the taskbar).</summary>
    public bool TitleShowsName { get; set; } = true;
    /// <summary>The one-time note about Privacy and personal mode has been shown.</summary>
    public bool ModesExplained { get; set; }
    /// <summary>The a / d keys were handed to previous / next (2026-12-24); see <see cref="MoveKeysAd"/>.</summary>
    public bool KeysAd { get; set; }
    /// <summary>"Remember" chosen at the first run (or in Preferences): every start is personal mode.</summary>
    public bool AlwaysPersonal { get; set; }
    /// <summary>The first-run welcome (remember question, guide offer) has been shown.</summary>
    public bool Welcomed { get; set; }

    /// <summary>True when settings.json existed at start (an existing user, not a first install).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Existing { get; private set; }
    /// <summary>What was open at the last close: the paths given to the last open.</summary>
    public List<string> LastOpened { get; set; } = new();
    /// <summary>Playlist layout at the last close.</summary>
    public PlaylistState Playlist { get; set; } = new();
    /// <summary>Other windows' sizes (DIPs) by window name.</summary>
    public Dictionary<string, Size2> WindowSizes { get; set; } = new();
    /// <summary>The separate playlist window's place, when the playlist was detached.</summary>
    public WindowBounds? PlaylistWindow { get; set; }

    public sealed record Size2(double Width, double Height);

    public sealed class PlaylistState
    {
        public double Width { get; set; } = 660;
        public bool Visible { get; set; } = true;
        public bool Detached { get; set; }
        public string View { get; set; } = "tiers";
        public string SortKey { get; set; } = "number";
        public bool SortDescending { get; set; }
        public List<string> Folded { get; set; } = new();
        /// <summary>Visible column ids in display order (PlaylistColumns). Empty = not migrated yet.</summary>
        public List<string> Columns { get; set; } = new();
        /// <summary>Column id -> width (header text before 2026-12-16).</summary>
        public Dictionary<string, double> ColumnWidths { get; set; } = new();
        /// <summary>Old (header texts); only read once to build <see cref="Columns"/>.</summary>
        public List<string> HiddenColumns { get; set; } = new();
    }

    public sealed record WindowBounds(int Left, int Top, int Width, int Height, bool Maximized);
    public sealed record Position(string Key, double Seconds);
    public sealed record SavedFilter(string Name, string Query);
    public sealed class SavedView
    {
        public string Name { get; set; } = "";
        public List<string> Columns { get; set; } = new();
        public Dictionary<string, double> Widths { get; set; } = new();
        public string SortKey { get; set; } = "number";
        public bool SortDescending { get; set; }
        /// <summary>"tiers", "folders", "tags" or a groupable column id.</summary>
        public string Group { get; set; } = "tiers";
        public string Filter { get; set; } = "";
    }
    /// <summary>An added tier: its folder on disk ("6_E", fixed once made) and its display name.</summary>
    public sealed record ExtraTier(string Folder, string Name);

    const int MaxPositions = 500;

    public static string FilePath { get; } = Path.Combine(
        AppInfo.DataDir, "settings.json");

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Settings Current { get; private set; } = Load();

    static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new();
                s.Existing = true;
                if (!s.KeysAd) s.MoveKeysAd();
                SiteKeys.MoveOld(s);
                return s;
            }
        }
        catch { /* a broken file falls back to defaults; it is rewritten on the next save */ }
        return new() { KeysAd = true };
    }

    /// <summary>Atomic: write .tmp, keep .bak, then replace.</summary>
    /// <summary>
    /// One-time change for settings from before a / d meant previous / next: quick tags on a or d keep their place
    /// in the list without a key, and key lists the user changed get the new keys (viewer: fit on s, layout on w).
    /// Keys the user gave to other commands are left alone.
    /// </summary>
    void MoveKeysAd()
    {
        KeysAd = true;
        TagKeys = string.Join(",", Config.ParseTags(TagKeys).Select(p => $"{(p.Item1 is "a" or "d" ? Config.NoKey : p.Item1)}:{p.Item2}"));
        void Add(string id, string key) { if (Hotkeys.TryGetValue(id, out var keys) && !keys.Contains(key)) keys.Add(key); }
        void Swap(string id, string from, string? to)
        {
            if (!Hotkeys.TryGetValue(id, out var keys) || !keys.Remove(from)) return;
            if (to != null && !keys.Contains(to)) keys.Add(to);
        }
        Add("next", "d"); Add("prev", "a"); Add("view:next", "d"); Add("view:prev", "a");
        Swap("view:layout", "d", "w"); Swap("view:shift", "D", "W"); Swap("view:fit", "a", "s"); Swap("view:fitback", "A", null);
        Save();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak");
            else File.Move(tmp, FilePath);
        }
        catch (Exception ex) { Crash.Log("saving settings", ex); /* preferences are not worth crashing over */ }
    }

    public double? GetPosition(string key) => Positions.FindLast(p => p.Key == key)?.Seconds;

    public void SetPosition(string key, double? seconds)
    {
        Positions.RemoveAll(p => p.Key == key);
        if (seconds is { } s) Positions.Add(new Position(key, Math.Round(s, 1)));
        if (Positions.Count > MaxPositions) Positions.RemoveRange(0, Positions.Count - MaxPositions);
    }
}
