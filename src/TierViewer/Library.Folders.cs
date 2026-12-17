using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>
/// Folder tree reorganizer: files are moved into folders built from a template of tag categories and file
/// facts ("{Artist}/{Series}", "{Channel}/{year}"). A plan is shown first; running it writes a move log so
/// the whole run can be undone, also after a restart.
/// </summary>
public sealed partial class Library
{
    public const string Unsorted = "_Unsorted";

    /// <summary>Template words that are not tag categories.</summary>
    public static readonly string[] FactWords = { "tier", "year", "month", "ext", "folder", "title" };

    public sealed class FolderMove
    {
        public required MediaItem Item { get; init; }
        public required string From { get; init; }          // relative to the library folder
        public required string Base { get; init; }          // the mother folder the new tree is built in
        public string To { get; set; } = "";                  // relative to Base
        public bool Include { get; set; } = true;
        public bool Edited { get; set; }
        public List<string> Missing { get; } = new();         // template words with no value
        public List<string> Several { get; } = new();         // categories with more than one tag (the first was used)
        public bool Conflict { get; set; }                    // another file ends up with the same path
        public string ToFull => Path.Combine(Base, To);
        public bool Unchanged => string.Equals(Item.FullPath, ToFull, StringComparison.OrdinalIgnoreCase);

        int? _subs;
        /// <summary>Subtitle files beside the video that move with it.</summary>
        public int Subtitles => _subs ??= Item.IsFolder || Item.IsOnline ? 0 : SubtitleInfo.SidecarFiles(Item.FullPath).Count;

        public string Note
        {
            get
            {
                var parts = new List<string>();
                if (Conflict) parts.Add(L.T("library.folders.same name: gets (1)", "same name: gets (1)"));
                if (Missing.Count > 0) parts.Add("no " + string.Join(", ", Missing));
                if (Several.Count > 0) parts.Add("several " + string.Join(", ", Several) + L.T("library.folders.: first used", ": first used"));
                if (Edited) parts.Add("edited");
                if (Subtitles > 0) parts.Add(L.F("reorg.subs", "+{0} subtitles", Subtitles));
                return string.Join(" · ", parts);
            }
        }
    }

    public sealed record FolderOptions(string Template, string NamePattern, bool MergeSingle);

    /// <summary>Every local file under the library folder (not the hold folder) with where the template puts it
    /// under the mother folder.</summary>
    public List<FolderMove> PlanFolders(FolderOptions opt, string mother, string? holdDir)
    {
        var plan = new List<FolderMove>();
        // Folders that hold an item somewhere below them.
        var holders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var it in Items.Where(i => !i.IsOnline))
            for (var d = Path.GetDirectoryName(it.FullPath); d != null && d.Length >= Root.Length && holders.Add(d); d = Path.GetDirectoryName(d)) { }
        var segments = opt.Template.Split('/', '\\').Select(s => s.Trim()).Where(s => s != "").ToList();
        foreach (var item in Items)
        {
            if (item.IsOnline || !IsUnder(item.FullPath, Root)) continue;
            if (holdDir != null && IsUnder(item.FullPath, holdDir)) continue;
            // A folder volume moves whole; one that also holds other items (its sub-folders are volumes of their own)
            // would carry them along, so it stays where it is.
            if (item.IsFolder && holders.Contains(item.FullPath)) continue;
            var m = new FolderMove { Item = item, From = Path.GetRelativePath(Root, item.FullPath), Base = mother };
            var dirs = new List<string>();
            foreach (var seg in segments)
            {
                var value = Fill(seg, item, m);
                if (value == "")
                {
                    // A file without a value stops here: <earlier folders>/_Unsorted.
                    dirs.Add(Unsorted);
                    break;
                }
                dirs.Add(value);
            }
            var name = item.Name;
            if (opt.NamePattern.Trim() != "")
            {
                var stem = Tidy(Fill(opt.NamePattern, item, m, keepEmpty: true));
                if (stem != "") name = item.IsFolder ? stem : stem + Path.GetExtension(item.Name);
            }
            m.To = Path.Combine(dirs.Append(name).ToArray());
            plan.Add(m);
        }
        if (opt.MergeSingle) MergeSingles(plan);
        Validate(plan);
        return plan;
    }

    /// <summary>A folder that would hold only one file and nothing else: put the file one level up.</summary>
    static void MergeSingles(List<FolderMove> plan)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Count(string rel)
        {
            for (var d = Path.GetDirectoryName(rel); !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
                counts[d] = counts.GetValueOrDefault(d) + 1;
        }
        foreach (var m in plan) Count(m.To);
        foreach (var m in plan)
        {
            var dir = Path.GetDirectoryName(m.To);
            if (string.IsNullOrEmpty(dir) || counts[dir] != 1 || Path.GetFileName(dir) == Unsorted) continue;
            m.To = Path.Combine(Path.GetDirectoryName(dir) ?? "", Path.GetFileName(m.To));
        }
    }

    /// <summary>Mark files that end up on the same path as another planned file or a file that stays.</summary>
    public void Validate(List<FolderMove> plan)
    {
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in plan)
        {
            var at = m.Include ? m.ToFull : m.Item.FullPath;
            used[at] = used.GetValueOrDefault(at) + 1;
        }
        var planned = new HashSet<string>(plan.Select(p => p.Item.FullPath), StringComparer.OrdinalIgnoreCase);
        foreach (var m in plan)
        {
            var full = m.ToFull;
            m.Conflict = m.Include && !m.Unchanged &&
                         (used[full] > 1 || ((File.Exists(full) || Directory.Exists(full)) && !planned.Contains(full)));
        }
    }

    /// <summary>Fill the {words} of a template piece for one file. Empty when a word has no value
    /// (unless keepEmpty, used for file names, where the word just drops out).</summary>
    static string Fill(string piece, MediaItem item, FolderMove m, bool keepEmpty = false)
    {
        bool empty = false;
        var text = Regex.Replace(piece, @"\{([^{}]+)\}", match =>
        {
            var word = match.Groups[1].Value.Trim();
            var v = Value(word, item, m);
            if (v == "") { empty = true; if (!m.Missing.Contains(word)) m.Missing.Add(word); }
            return v;
        });
        if (empty && !keepEmpty) return "";
        return keepEmpty ? text : Safe(text);
    }

    static string Value(string word, MediaItem item, FolderMove m)
    {
        // A tag category of that name wins over a file fact.
        var cats = Settings.Current.TagCategories;
        if (cats.Values.Any(c => string.Equals(c, word, StringComparison.OrdinalIgnoreCase)))
        {
            var tags = item.Tags.Where(t => string.Equals(TagStyle.CategoryOf(t), word, StringComparison.OrdinalIgnoreCase)).ToList();
            if (tags.Count > 1 && !m.Several.Contains(word)) m.Several.Add(word);
            return tags.Count > 0 ? Safe(tags[0]) : "";
        }
        return word.ToLowerInvariant() switch
        {
            "tier" => item.Stars is { } s ? Config.ByStars(s)?.Folder ?? "" : "",
            "year" => item.Modified.Year.ToString(),
            "month" => item.Modified.ToString("yyyy-MM"),
            "ext" => Path.GetExtension(item.Name).TrimStart('.').ToLowerInvariant(),
            "folder" => Path.GetFileName(Path.GetDirectoryName(item.FullPath) ?? ""),
            "title" => Path.GetFileNameWithoutExtension(item.Name),
            _ => "",
        };
    }

    /// <summary>A usable folder or file name: no characters Windows refuses, no trailing dots or spaces.</summary>
    public static string Safe(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        s = Regex.Replace(s, @"\s+", " ").Trim().TrimEnd('.', ' ');
        return s.Length > 100 ? s[..100].TrimEnd() : s;
    }

    /// <summary>Drop brackets left empty by missing words ("[] title ()" → "title").</summary>
    static string Tidy(string s)
    {
        s = Regex.Replace(s, @"\[\s*\]|\(\s*\)|\{\s*\}", "");
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', '-', '_', '.');
        return Safe(s);
    }

    // ---------------- running and undoing ----------------

    public sealed class MoveLog
    {
        public string Root { get; set; } = "";
        public DateTime At { get; set; }
        public List<string[]> Moves { get; set; } = new();     // [from, to], full paths, in the order done
        public List<string> RemovedDirs { get; set; } = new();  // folders emptied and removed by the run
        public bool Undone { get; set; }
        public string? File;
    }

    public static string LogDir => Path.Combine(AppInfo.DataDir, "MoveLogs");

    /// <summary>Move the included files. Playing files are left where they are. Returns the log written.</summary>
    public MoveLog RunFolders(List<FolderMove> plan, bool removeEmpty, out int skipped, out int failed)
    {
        Flush();
        skipped = failed = 0;
        var log = new MoveLog { Root = Root, At = DateTime.Now };
        var oldDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fm in plan.Where(p => p.Include && !p.Unchanged))
        {
            if (fm.Item == Playing || !(File.Exists(fm.Item.FullPath) || fm.Item.IsFolder && Directory.Exists(fm.Item.FullPath))) { skipped++; continue; }
            var to = fm.ToFull;
            var move = new Move { Item = fm.Item, From = fm.Item.FullPath, ToDir = Path.GetDirectoryName(to)!, Db = Db, NewName = Path.GetFileName(to) };
            if (DoMove(move, out _))
            {
                // [from, to, then each subtitle file's from, to]
                log.Moves.Add(new[] { move.From, move.To! }.Concat(move.Sidecars.SelectMany(s => s)).ToArray());
                oldDirs.Add(Path.GetDirectoryName(move.From)!);
            }
            else failed++;
        }
        // A mother folder outside the library gets its own database, so tiers and tags go along.
        var outside = plan.Where(p => log.Moves.Any(mv => Same(mv[1], p.Item.FullPath)) && !IsUnder(p.Item.FullPath, Root)).ToList();
        if (outside.Count > 0)
            foreach (var g in outside.GroupBy(p => p.Base, StringComparer.OrdinalIgnoreCase))
            {
                var dest = TagDb.Load(g.Key);
                foreach (var p in g) if (Db.Get(p.Item.Key) is { } e) dest.Files[p.Item.Key] = e.Clone();
                dest.Save();
            }
        if (removeEmpty)
            foreach (var dir in oldDirs.OrderByDescending(d => d.Length))
                RemoveEmptyUp(dir, log.RemovedDirs);
        WriteLog(log);
        if (log.Moves.Count > 0)
        {
            _undo.Add(new ActionUndo(() => UndoFolders(log)));
            _redo.Clear();
        }
        foreach (var i in Items) Refresh(i);
        MirrorToCentral();
        Save();
        RaiseChanged();
        return log;
    }

    /// <summary>Delete a folder left empty, then its parents, never the library folder itself.</summary>
    void RemoveEmptyUp(string dir, List<string> removed)
    {
        for (var d = dir; d != null && IsUnder(d, Root); d = Path.GetDirectoryName(d))
        {
            try
            {
                if (!Directory.Exists(d) || Directory.EnumerateFileSystemEntries(d).Any()) return;
                Directory.Delete(d);
                removed.Add(d);
            }
            catch (Exception) { return; }
        }
    }

    static void WriteLog(MoveLog log)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            log.File ??= Path.Combine(LogDir, $"reorganize-{log.At:yyyyMMdd-HHmmss}.json");
            File.WriteAllText(log.File, JsonSerializer.Serialize(log, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        }
        catch (Exception ex) { Crash.Log("writing the reorganize log", ex); /* the in-app undo still works */ }
    }

    /// <summary>The newest run of this library that was not undone (from the logs on disk).</summary>
    public MoveLog? LastFolderRun()
    {
        try
        {
            if (!Directory.Exists(LogDir)) return null;
            foreach (var file in Directory.GetFiles(LogDir, "reorganize-*.json").OrderDescending())
            {
                var log = JsonSerializer.Deserialize<MoveLog>(File.ReadAllText(file));
                if (log == null || !Same(log.Root, Root)) continue;
                if (log.Undone || log.Moves.Count == 0) continue;
                log.File = file;
                return log;
            }
        }
        catch (Exception) { }
        return null;
    }

    /// <summary>Put every file of a run back, recreate the folders it removed, and drop folders it made that are empty again.</summary>
    public void UndoFolders(MoveLog log)
    {
        if (log.Undone) { Say(L.T("library.folders.That reorganize was already undone", "That reorganize was already undone")); return; }
        foreach (var d in log.RemovedDirs) try { Directory.CreateDirectory(d); } catch (Exception) { }
        int restored = 0, failed = 0;
        var newDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = log.Moves.Count - 1; i >= 0; i--)
        {
            var (from, to) = (log.Moves[i][0], log.Moves[i][1]);
            var item = Items.FirstOrDefault(x => Same(x.FullPath, to));
            if (item != null && item == Playing) { failed++; continue; }
            bool folder = Directory.Exists(to); // a folder volume
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(from)!);
                if (folder) Directory.Move(to, from); else File.Move(to, from);
                newDirs.Add(Path.GetDirectoryName(to)!);
                restored++;
            }
            catch (Exception ex) { Crash.Log($"undo reorganize: moving {to} -> {from}", ex); failed++; continue; }
            if (!folder)
            {
                SidecarsBack(log.Moves[i].Skip(2).Chunk(2).Where(p => p.Length == 2));
                SubtitleQueue.Moved(to, from);
            }
            if (item != null) UnitFollows(item, to, from);
            if (folder)
            {
                if (item == null) continue;
                var movedKey = item.Key;
                item.SetPath(from);
                if (movedKey != item.Key && Db.Files.Remove(movedKey, out var fe)) Db.Files[item.Key] = fe;
                continue;
            }
            // Renamed files change their database key back.
            var size = new FileInfo(from).Length;
            var newKey = TagDb.AsciiLower(Path.GetFileName(to)) + "|" + size;
            var oldKey = TagDb.AsciiLower(Path.GetFileName(from)) + "|" + size;
            if (item != null) item.SetPath(from);
            if (newKey != oldKey)
            {
                if (Db.Files.Remove(newKey, out var e)) Db.Files[oldKey] = e;
                if (Db.Meta.Remove(newKey, out var secs)) Db.Meta[oldKey] = secs;
            }
        }
        foreach (var dir in newDirs.OrderByDescending(d => d.Length)) RemoveEmptyUp(dir, new List<string>());
        log.Undone = failed == 0;
        WriteLog(log);
        _undo.RemoveAll(u => u is ActionUndo);
        foreach (var i in Items) Refresh(i);
        _saveDirty = true;
        Flush();
        Say(L.F("library.folders.Reorganize undone: {} files back", "Reorganize undone: {0} files back", restored) + (failed > 0 ? L.F("library.folders., {} could not be moved (playing or locked)", ", {0} could not be moved (playing or locked)", failed) : ""));
        RaiseChanged();
    }

    sealed record ActionUndo(Action Run);
}
