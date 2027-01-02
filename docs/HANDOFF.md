# Tier Player handoff

The app is **Tier Player** (exe `tierp.exe`), renamed from TierViewer on 2026-12-11. The name lives in
`AppInfo.cs` (Name, Id = "TierPlayer", DataDir); the exe name is AssemblyName in the .csproj. The code
namespace, project folder `src/TierViewer`, local folder and GitHub repo keep the old name.

This is the reference for every feature, not something to read whole: start with `dt resume` (see CLAUDE.md), then grep here
and read the section you need. CLAUDE.md still holds the original spec and data rules. State as of 2026-12-12. Work continued on branch `claude/project-thread-h8di0p` (from `feat/ui-mockup`).

## Working with Sean
- Reply in **Korean**: short and plain. Code, comments, commits and docs are in English.
- **One-hand keyboard control** is the design goal. No mouse one-hand mode. Keep the info area minimal.
- When a fix works and needs no decision from Sean, **commit and reinstall without asking**.
- **Fix small bugs as soon as you spot them.**
- Never push or open a PR unless Sean asks. Ask before installing new tools.
- Tournaments never change tiers by themselves. They only record wins and losses.
- Be token-lean: grep, then read only ranges. Keep idea discussion in the project chat, and give
  threads only work that is already decided.
- **All new UI text goes through the string system** (`Loc.cs`, `L.T("area.what", "English")` in C#, `{local:T key, En=...}` in XAML), the image/comic viewer especially. Add only the English in code; Korean/Japanese go in `Lang/ko.json`, `Lang/ja.json`. Full translation is planned right before 1.0.
- **Korean UI is complete** (2026-12-17, ~2,100 keys in `Lang/ko.json`). Release targets Korean and English communities; Japanese is deferred past 1.0. Keys from the bulk move are `<file area>.<English, cut at 48 chars>`. Not translated on purpose: tag category names (Artist, Genre, … are data), AI prompts, mpv/registry/Explorer-menu strings, key names, file-dialog filters for videos/subtitles. When adding text, add its Korean to ko.json in the same commit.

## Build and install
- Brand assets: `assets/brand` (tierp.ico, icon PNGs, wordmark, logo_wide), built from `assets/design2.0` by
  `tools/make-brand.ps1` (icon redrawn as vectors; 16-32 px are a simplified pixel-snapped variant). The exe,
  window and default-app registration all use `tierp.ico`; Help → About (`AboutWindow`) shows `logo_wide.png`.
- Debug build: `dotnet build src/TierViewer`. Output goes to `bin\Debug\net10.0-windows\tierp.exe`.
- libmpv: `lib/libmpv-2.dll` (shinchiro x64 build, gitignored). `tools/get-libmpv.ps1` fetches it again.
- .NET 10 since 2027-01-02 (.NET 8 support ended 2026-11-10). The published app carries the runtime, so build releases with the newest SDK patch.
- 7-Zip: `lib/7z.dll` (pinned version and checksum in `tools/get-7zip.ps1`), copied to `x64\7z.dll`; the old one inside the SevenZipExtractor package is left out.
- Install: `tools/install.ps1` publishes Release to `%LOCALAPPDATA%\Programs\TierPlayer` (tierp.exe), adds Win+R `tierp` (App Paths) and a
  Start menu shortcut. Run it in Sean's real terminal (Terminal panel, `run_in_terminal`). The app's
  own shell redirects %APPDATA%/%LOCALAPPDATA%. For the same reason you can't read Sean's real
  `%APPDATA%\TierPlayer\*` from your own shell.
- Before installing, stop the installed copy only:
  `Get-Process tierp | ? Path -like '*Programs\TierPlayer*' | Stop-Process`.
- Test library (scratchpad, may be gone): `...\Temp\claude\s\294714368084\scratchpad\lib`.
- Computer-use can't send right Ctrl, number pad keys, or injected key events.
- Stability (2026-12-17): `Crash.cs` catches unhandled errors (UI, background, tasks), writes `%APPDATA%\TierPlayer\crash.log`
  (rotates to crash.old.log at 1 MB) and shows a dialog (UI errors: keep going or close). Use `Crash.Log("what", ex)` in
  catches around saves and file moves. Debug builds: env `TIERP_TEST_CRASH=ui|bg` throws a test error 4 s after start.
- Folder opening scans off the UI thread (`MainWindow.Scan.cs`, `Library.Prepare/Scan/Open`), with a progress box and
  Cancel after 0.4 s; inaccessible and system folders are skipped. The main mpv uses `hwdec=auto-safe` (Mpv.cs).

## Versions
Sean (2026-12-12): first installer = 1.0.0-alpha (GitHub release/tag v1.0), the build he had installed = 1.0.0-beta,
the tier-editor build = 1.0.0-beta.2, tiers-in-DB + folder reorganizer = 1.0.0-beta.3 (2026-12-13). The official 1.0.0 was to come only after the
image/comic viewer worked; the 1.0.0 installer was built on 2026-12-22, on 2026-12-26 with the viewer and moving-picture work, on 2026-12-27 with picture folder watching, and on 2027-01-01 for a friend (main b97df04 + the new English guide; `dist\For friend (2027-01-01)`; packaged app starts, setup wizard and uninstall not run) (no GitHub Release yet; tag v1.0 still marks the 12-12 alpha).
`<Version>` in the .csproj carries the label (About shows the informational version); the .iss has `AppVersion`
(label) and `AppNumVersion` (numeric, for Windows file version fields).

## Release (v1.0.0, tagged v1.0 on 2026-12-12)
- Version is `<Version>` in the .csproj (About shows it). `tools/build-installer.ps1` publishes self-contained to `dist\app`
  and runs Inno Setup 6 (installed via winget) on `installer/TierPlayer.iss` → `dist\TierPlayer-<ver>-Setup.exe` (~180 MB).
  It refuses to build if user-data-looking files are in the output. `dist/` is gitignored.
- Installer: per-user (`{localappdata}\Programs\TierPlayer`, no admin), Korean/English, GPL license page, Start menu
  shortcuts (app + GUIDE.html), optional desktop icon, App Paths `tierp`. Component "online video support"
  (yt-dlp, Deno, ffmpeg), on by default. Uninstall runs `tierp --unregister` (default-player entries) and keeps %APPDATA%\TierPlayer.
- `OnlineTools.cs`: if yt-dlp is missing, opening an address offers to download the three tools (beside the exe, else
  `%LOCALAPPDATA%\TierPlayer\tools`); `yt-dlp -U` runs in the background at most once a day.
- `installer/GUIDE.html` (English, rewritten 2027-01-01 with embedded screenshots; prints to a clean PDF with Edge headless) and `GUIDE-ko.html` (Korean, older text) is copied to the output; Help → User guide opens it.
  `LICENSE.txt` (GPL-3.0), `THIRD-PARTY-NOTICES.txt` at the repo root. The uninstall step was not tested on Sean's PC
  (it would have removed his default-player registration).

## Data
- `<library root>/.tags.json` is the primary DB. Keys are `lowercased name|size`. Writes are atomic
  (.tmp, then .bak, then rename). Never write tags into the media files.
- **Backups** (`Backups.cs`, Preferences › Data and backup, 2026-12-16): once a day (on start and after a save, from the
  text just read/written) `backups\library-<date>.zip` holds library.json + `folders\*.json`; newest `BackupKeep` (7) kept,
  `BackupAuto` on by default. "Back up now", "Restore the selected backup…" (first a `-before-restore` backup, then
  `CentralDb.Frozen` stops saves and the app restarts itself with `--after=<pid>`, which waits for the old copy to exit).
  A library.json that won't parse is copied to `library.broken-<date>.json` and replaced by the .bak or the newest readable
  backup, with a message on start (`CentralDb.Recovered`). A damaged .tags.json falls back to its .bak.
- **No .tags.json in folders** (`Settings.NoFolderDb`, off by default): TagDb saves to `%APPDATA%\TierPlayer\folders\<sha1 of
  path, 16 hex>.json` (same format plus `root`). Load reads the newer of the folder file and the stored one, so switching
  either way carries data over; `TagDb.Exists` (both) is used for finding a library root.
- `%APPDATA%\TierPlayer\library.json` (CentralDb) is keyed by content fingerprint (partial hash), so
  ratings survive renames and moves. It also holds the global **tag registry** (`Tags`: every tag in
  any library, kept with 0 files until deleted) and `TagRenames` (renames/deletes applied to other
  libraries' .tags.json when they next open). `Library.TagCounts()` lists registry tags too;
  `GlobalTagCounts()` counts across libraries. `Usage` per file: Plays, Seconds, LastPlayed, Wins, Losses,
  Opens, Skips, Finished, Elo (K=32, starts at 1500). Moments are stored here too.
  **Tier history** (`TierHistory`, same id as Stats: fingerprint, else `key:name|size`): every tier change as `{At (UTC), From, To, Src}`,
  tiers as folder names (`1_S`, null = unrated) so renames and a later move of ratings out of folders keep it valid. Recorded in
  `Library.Refresh` whenever an item's shown tier changes (rating, batches, undo, tier from folder all count); `using (lib.Source("arena"))`
  sets the source (manual, arena, undo, cleanup, duplicates, tier deleted). On opening, a file whose tier differs from its last recorded
  one gets an `outside` entry (`CheckTier`); files with no history get none. Same-source changes within a minute fold into one.
  `TierHistoryWindow` (H, Tiers menu, file right-click) shows the chain B → A → S, "S since <date>" and each change. Meant to feed a
  later Trophy Room (time held in S, monthly promotions/demotions). Filter words `up<31`, `down<31`, `tierdays>90` read it
  (`PlaylistView.TierDays`; files with no such change never match); F presets "Promoted / Demoted this month".
- **Collections** (smart collections = `Settings.Filters`, the saved filters): w (`ShowCollections`, Tools menu) lists them numbered
  1–9 with live counts (`PlaylistView.CountMatching`); a number applies one as the list filter (play follows), the active one again
  or 0 turns it off; "Save the current filter as a collection…" (also in F). No separate engine: any search words work.
- **Insight** (`Insight.cs` groups + `InsightView`, `MainWindow.Insight.cs`): rule-based groups in 3 sections. Enjoy: Your Favorites
  (plays + 2×finished + 3×moments), On This Day (`CentralDb.Daily` for the date a year ago), Random Pick (5, seeded by the date,
  not played in the last week). Rediscover: Forgotten Gems (top two tiers, not played 60+ days or never), Never Watched (no usage).
  Re-rate: Rising Stars (not top tier, 3+ plays), Fading Stars (top tier, finish < 40 % with 3+ opens or skips > finished),
  Underdogs (C or lower / unrated, 3+ matches, win ≥ 60 % or Elo ≥ 1550), Skip Often. Empty groups are hidden; top 5 then
  "Show all"; reason badge per file; header buttons on hover: Play (`Playlist.PlayOnly`), Tournament (random 64), Re-rate
  (plays the group; rating a file moves on to the next one not yet re-rated, `RerateAfter`). **Home screen**: large cover cards
  in the video area whenever a library is open and nothing plays (folder opened, q stop, end of the list); the mpv host is
  hidden then (WPF can't draw over it). Covers: online thumbnail, else the first moment picture, else the Windows shell
  thumbnail (`ShellThumb`, cached, 2 at a time). Clicking a cover plays its group from there. `i` (command `home`) toggles it
  over a playing video (pauses, and resumes on the way back). The side panel has a Playlist / Insight switch (compact rows).
  A folder opens to the home screen; `Settings.PlayOnOpen` (Preferences, default off) plays at once; a file opened directly
  always plays, then an OSD line sums up Insight. Space with nothing loaded plays the first file in scope. A folder opened as a new
  list stops the playing video first (it used to keep playing behind the home screen). Opening files or folders (menus, recent, drop,
  Explorer hand-off) while a local list is open asks `OpenChoiceDialog`: add to the current list (A / 1 / Enter, `Library.AddFiles`,
  playing video keeps playing, ratings go to the open library's .tags.json) or open as new (S / 2); D ticks "remember", which sets
  `Settings.OpenWhileLoaded` ask/add/new (Preferences, Library and Insight). Reopen-last at startup never asks.
  **Hover preview** (`CardPreview.cs`): 0.3 s over a cover card plays a muted 4 s loop in the cover (ab-loop from a random favourite
  moment, else 20-80 %; clips <= 6 s loop whole) in one shared small mpv (no audio/OSD/keys, hwdec, skip loop filter). The video
  window takes the mouse, so a 120 ms cursor check ends it; a click on it plays like the card. Local files only.
  `Settings.InsightPreview` (Preferences, default on).
- Home screen (large Insight only) starts with NEXT STEPS cards (Rate: unrated, Tag: untagged → bulk look-up, Organize: `TagClusters.Find`, Enjoy: top-tier tournament; a stage with nothing to do is hidden) and ends with a TOOLS row (Arena, Trophy Room, Streaming Center, AI subtitles, Clean-up, Reorganize). Built in `HomeSteps`/`HomeTools` from the list filter words and the command table.
  Preferences "Insight cards show": Thumbnails (default) or File names only (`Settings.InsightThumbnails`; text cards with tier,
  reason and length, no pictures and no hover preview).
- **Trophy Room** (menu next to Arena, O; `TrophyRoomWindow`, pages 1-3 by number key): Hall of Fame (`CentralDb.HallOfFame`, id → At, Why
  s-tier/champion, Name, Note; permanent): a tournament winner with 4+ entries (`TournamentWindow.ShowResult`), or a file whose last
  tier change put it in the top tier at least `Settings.HallOfFameDays` (30, settings.json only) ago, checked when the room opens.
  Tags of the week / month: most watched tag per category over the last 7 / 30 days from `CentralDb.Daily` (day → id → seconds,
  filled by `AddWatch`, kept 400 days; starts empty), each with a Tournament button (that tag's files, random, up to 64).
  Promotions and demotions: net tier change this month per file from the tier history. Statistics and Dashboard moved here from Tools.
  Newly added tags are not tracked (no tag timestamps), so tags are ranked by watch time only.
- `%APPDATA%\TierPlayer\settings.json` holds Settings: seek steps (short/long/huge), hotkeys, tiers,
  quick tags, saved filters, HoldFolder ("_Hold"), TagColors, TagCategories, IgnoredFolderTags,
  and recent files. It also keeps the "as last closed" state: main window placement (Win32 placement, device pixels;
  Windows moves it back on screen if a monitor is gone), Volume, Mute, ShowRemaining, Playlist (width, visible,
  detached, view, sort, folded groups, column widths, hidden columns), PlaylistWindow, WindowSizes (other windows,
  via `WindowPlacement.RememberSize(this, name)`), ReopenLast + LastOpened (Preferences option). See `MainWindow.State.cs`.
- **First run** (2026-12-17, `Welcome.cs`, `MainWindow.Tour.cs`): a new install (no settings.json) shows one window: "Remember" /
  "Don't remember" (must pick one; 1/2 or ←/→ keys) and "Show me around (1 minute)" / "Skip the guide". Remember sets
  `Settings.AlwaysPersonal` (every launch is personal mode, `Modes.Decide`) and `Resume`; Don't remember = Privacy mode as before.
  Both set `Welcomed` and `ModesExplained`. Existing installs never see it. Preferences › General has the "Always remember" box.
  The guide is a popup bubble at the bottom of the video area (hidden while the window is inactive) whose steps advance only
  when the user does the thing: open a folder → videos: play, rate (`Library.Did` "rate"), tag (`Did` "tag"), Tab finder;
  comics-only folder: open a book, turn a page (`TurnPage`/`ScreenStep`), change the view (`ViewChanged`), rate, Tab finder.
  Hooks call `TourSaw(...)`. Help › Guided tour (command `tour`) runs it again. Debug builds read `TIERP_DATA_DIR` to test a
  first run without touching real settings (`AppInfo.DataDir`).
- **Privacy and personal mode** (`Modes.cs`, 2026-12-15): decided once per launch in `App.OnStartup` (`Modes.Decide`). A plain launch is Privacy:
  `ReopenLast`, `KeepRecent`, `Resume`, `InsightThumbnails` (+ preview) and `TitleShowsName` count as off (`Modes.ReopenLast` etc.; stored
  values untouched), `LastOpened`/`Recent` are not written, open dialogs don't add to Windows recent items. Personal mode = `--personal`
  (shortcut made by Preferences › General "Make a personal shortcut…", a WScript.Shell .lnk; the user picks place and name) or a launch path
  inside `Settings.TrustedFolders`. A later launch handed to a running window keeps that window's mode. The taskbar jump list is cleared at
  every start and never filled (it would show folders in a plain launch). `ModesExplained`: one-time note at the first start after the update.
  Tray notices of the subtitle worker are not mode-aware (counts only, no names).
- `%APPDATA%\TierPlayer\moments\` holds the hover pictures for favourite moments.
- The first run after the rename copies `%APPDATA%\TierViewer` to `%APPDATA%\TierPlayer` (`AppInfo.MigrateData`); the old folder stays as a fallback.

## Key files (src/TierViewer)
- `MainWindow.xaml(.cs)`: window setup and info bar; the rest lives in partials below. Key handling:
  `Lookup(e)` / `Hotkeys.Names`. mpv keys reach the app through `_mpv.BindKey(key, "tv cmd")`.
- `MainWindow.*.cs` partials:
  - `Keys` (shell hand-off, close, key lookup), `Commands` (`CommandTable`: every command's id, name, menu group, default keys and action, in one place; `RunCommand` runs by id; menus and buttons use `Tag="key:<id>"` + `Command_Click`), `Opening` (open library, fingerprint and
    play-time scans), `Playback` (order, scope, history), `Player` (mpv properties), `Fullscreen`, `Menu`
    (menu, control bar, library actions), `Panel` (attached or separate playlist window).
  - `MenuBar`: the menu bar, built from `MenuLayout` (command ids, "=Label" overrides, "#HEADING", "@part" built on opening); every menu is rebuilt when it opens. `Menus.Item` (Menus.cs) is the one helper for menu entries.
  - `Activity`: the activity chip at the right of the menu bar (`SetActivity(id, text|null, tip, click)`; AI subtitles and downloads use it) and the CC button (opens the Subtitles menu). Control bar play modes (random, repeat, unrated only, skim) are all drawn by `UpdateModes` in `Modes`.
  - `PlaylistView.Menus` (list right-click menus; `SortMenu`, `AddHiddenItems`, `AddColumnItems` are also View-menu parts) and `PlaylistView.Search` (`WordMatches`: the filter words). Video right-click = `VideoMenuLayout` in `MenuBar`. The F menu (`Filters`) has FIND / Collections / DO WITH THE N MATCHING FILES headings, with counts per preset. "Find a command" box at the right of the menu bar runs `finder`.
  - `Filters`: F menu, presets, dashboard launch.
  - `Info`: info area, tag chips (fold at 3 lines).
  - `Modes`: random, repeat, group jumps, tier steps, right Ctrl bridge, quick tag pick.
  - `Moments`, `Stats` (watch time, skip/finish), `Tracks`.
  - `State` (save/restore the last-closed layout), `Controls` (tooltips with keys, speaker-icon mute, time click,
    seek-bar hover time, emergency key).
- `Library.cs`: items, rating, moves (pending while a file plays), undo/redo (`EntryUndo`,
  `BatchUndo`), tag ops, folder→tag candidates, old tier folders as a fallback tier (`FolderStars`). `Library.Folders.cs`: folder reorganizer (`PlanFolders`, `RunFolders`,
  `UndoFolders`, move logs). `FolderReorganizeWindow.cs`: its dialog. Every file move (`DoMove`) takes the video's subtitle files along (`SubtitleInfo.SidecarFiles`: same base name, with or without a language part, renamed to the new name), logged with the move (extra pairs after [from, to] in a move log) and put back by undo; the AI subtitle list follows moved videos (`SubtitleQueue.Moved`).
- `TagDb.cs`: .tags.json. `CentralDb.cs`: library.json. `Fingerprint.cs`. `Settings.cs`. `Config.cs` (tiers).
- `PlaylistView.Selection.cs` (2026-12-16): Explorer-style drag box (Canvas `BoxLayer` over the list; plain / Ctrl / Shift drag, edge auto-scroll, Esc restores), rows found by index + measured heights; "N selected · min · size" in the header text. Column sort: header click (`SortBy`; numbers/dates start largest first), ▲▼ via `ColumnSort.Glyph` in the App.xaml header template. Plan: `docs/playlist-overhaul/SPEC.md` (slices 0-15 done).
- `PlaylistView.xaml(.cs)`: list, columns, views (tiers/folders/tags), scope, and the search language
  (`WordMatches`: `a|b`, `-x`, `?`, `untagged`, `held`, `#tag`, rules such as
  `plays>=3 win<40 elo<1450 …`). Number rule words come from the column registry (`ColumnDef.Rule/Number/Unit`, table `RuleOf` in
  `PlaylistColumns.cs`; `up`/`down` added in `PlaylistView.Rules`): a new number column gets its word there.
- Filters UI (2026-12-16, `PlaylistView.Filters.cs`, `PlaylistView.FilterPopups.cs`): chips under the search box mirror its words
  (✕ removes one, Clear, Save as collection); header right-click → "Filter by <col>…" (number popup or tick list, written back as
  words); "?" cheat sheet built from the registry; `#` suggests tags. Column chooser menu = one submenu per section with shown/all
  counts, ticks stay open. Sort key `o` (`PlaylistView.SortKey.cs`, command `sort`): numbered visible columns, same digit reverses.
- Grouping, totals, computed columns, saved views (2026-12-16, slices 12-15, `PlaylistView.Groups.cs`): a fourth tab "More ▾" groups by any
  column with `PlaylistColumns.Grouping` (resolution, type, channel, added/created/modified/tier-since month, last played bucket, each tag
  category); ids `<colId>:<value>`, changing it drops scope/hidden ids of the old one; v still cycles the three tabs; header right-click
  "Group by this column". Group headers show total time · size · avg Elo · avg finish % of the rows shown (`Row.Summary`); HeaderText tooltip
  = totals of the filtered list. Computed columns (hidden by default): Elo vs tier (`edge`, 3+ matches), Watch / GB (`value`), Trend
  (`trend` = last-30-day minutes, arrow vs the 30 before); tier averages and Daily sums cached per rebuild (`ResetComputed`). Rule numbers
  may be negative now (`edge<-50`). Saved views = `Settings.Views` (columns, widths, sort, grouping, filter), listed under the collections
  in w (numbers continue), View › Saved views, "+" menu "Save this view…"; `Settings.DefaultView` = layout before the first view
  ("Back to my default view"); starter views Clean-up / Arena / Catalogue offered once (`StarterViewsOffered`).
- Windows:
  - Tournaments and stats: `TournamentWindow` / `Tournament` (setup + bracket), `StatsWindow`, `DashboardWindow`.
  - Tags: `TagManagerWindow`, `TagBox` (autocomplete + `TagStyle`), `FolderTagsWindow`.
  - `PreferencesWindow` (2026-12-15): left page list in flow order (General, Playback, Subtitles, Tiers, Tags and tag search, Library and
    Insight, Streaming, AI, Shortcuts), one partial file per page group (`.General`, `.Subtitles`, `.Tiers`, `.Tags` = tags + streaming, `.Ai`).
    Settings search (Ctrl+F, focused on open; Korean page words in `AddPage`) shows matching rows of every page; `Section()` titles hide with
    their rows. Each page ends with RELATED links that run command ids (`subhelper` = AI subtitle helper). Exposes former json-only values:
    WhisperModel, WhisperBatch, GpuTempLimit, HoldFolder, HallOfFameDays, subtitle show/size. `OpenPreferences(page)` opens a page.
  - `Loc.cs` (2026-12-15): UI language. `L.T(key, English)` / `L.F` (format) / `L.Cmd`; XAML `{local:T key, En=...}`. Files `Lang/<code>.json` (flat key → text, embedded resources, comments allowed); English is the fallback for any missing key. `Settings.Language` (Preferences › General › Language) applies on restart. Keys: `cmd.<id>` (Hotkeys.Command.Name, En = English), `menu.<id>` (MenuLayout "=label"; falls back to the translated command name), `menu.<Text>` (menu titles with an _ access key, #HEADINGS, submenus), `cmd.rate:n` / `cmd.rate:extra` / `cmd.tag:n`, `prefs.*`, `ctrl.*`. Converted so far: command names, menu bar, the language section and the volume tooltip; ko/ja have sample strings only.
  - `Ui.cs`: shared Heading / Section / Note / Row / Btn / Buttons / Link and `Ui.Dress(window)` (dark colours), used by most windows.
    App.xaml has dark implicit ComboBox (editable too) and PasswordBox styles.
  - Other: `HistoryWindow`, `DuplicatesWindow`, `RenameWindow`,
    `TierListImage`, `FullscreenOverlay`.

## Features
Done and verified in the app unless marked otherwise:
- **Library**: open folders or files, play, tiers S–D with rating keys 1–5. **Tiers live only in the DB** (since
  1.0.0-beta.3): auto-move (M) and the tier-folder reorganize are gone; rating never moves files. Sean said no tier
  migration step (2026-12-13): instead `EffectiveStars` = saved tier, else the tier of an old tier folder the file sits in
  (`FolderStars`, extras and Topic\2_A count). Clearing a rating in a tier folder saves `"tier": ""` so it stays unrated.
  `DoMove` saves a folder-only tier before any move, so files keep it when they leave the folder. The old `move` setting is
  ignored. Hold folder: "return" uses `heldFrom` (origin folder per key in .tags.json settings).
  **Reorganize folders (R, Tools)**: Browse a mother folder (default the library folder, remembered), then
  `Mother \ [level ▾] \ [▾]`: dropdown buttons (dark ContextMenu, not ComboBox) per level from tier (folder name such as 1_S) + tag categories + year/month/ext;
  choosing adds the next one, "(stop here)" ends the tree. First tag of the category is used ("several" noted); no value →
  `_Unsorted` at that level. Now/After folder trees + list of moving files (untick or Space leaves out, double-click/F2 edits a
  path); same names get " (1)" on run. Remove-empty-folders checkbox. Run writes `%APPDATA%\TierPlayer\MoveLogs\reorganize-<stamp>.json`;
  "Undo last reorganize" (also u) moves back, recreates removed folders, rekeys renamed files. A mother folder outside the library
  gets the moved files' entries in its own .tags.json. Playing files are skipped; online items and the hold folder are left out.
  The engine (`Library.Folders.cs`) still supports a file-name pattern and merging single-file folders; the UI hides them.
  Folder names → tags (I) with a preview and a level choice; new names are offered once when a
  library opens, and declined names are remembered.
- **Multi-select** in the list: Ctrl/Shift+click, drag, Ctrl+A. Rating, tier step, tags, Del and
  Shift+Del (asks first) act on all selected files, undone as one step (`Library.Batch`, `GroupUndo`).
  ←/→ with several rows selected fold/unfold their groups (Ctrl+A, ← folds all).
- **Tiers** (`Config.BuildTiers`, Preferences › Tiers and tags): S..D (folders 1_S..5_D, stars 5..1, keys 5..1) are fixed but
  renamable (`Settings.TierNames`). Up to 4 tiers can be added after D (`Settings.ExtraTiers`: folder fixed when made, e.g.
  6_E, plus a name); they get stars 0, -1, … (order only; `StarsText` shows none) and keys 6-9 (`Tier.Key`, `Config.ByKey`).
  No inserting between tiers (Sean). Ratings stay stored as folder names, so existing data is untouched. Colours:
  `Settings.TierColors` (folder → hex), else S..D's App.xaml colours, else `Theme.ExtraTierColors`. Deleting an added tier
  moves the open library's files in it to a picked tier (one undo step); other libraries keep the old folder name and show
  those files unrated. Unrated sorts below every tier (`Config.UnratedRank`).
- **Views**: tiers / folders / tags (v). Columns are selectable and sortable: Plays, Watched, Marks,
  W, L, Win %, Elo, Skips, Finish %, and more. Double-click a group header to play only that group.
- **Control bar**: S..Unrated segments light the playing video's tier and rate it on click; small key hints under
  prev/play/next and the segments follow the current shortcuts. Tier chips above the list pick tiers to play.
- **Playback**: random (r), repeat modes (l), unrated-only (U), quick skim (k), speed and frame steps,
  audio/video/subtitle menus, fullscreen with an overlay controller.
- **Tags**: dropdown with counts ("+ new tag" row on top: Enter takes it unless an existing tag starts with the
  typed text, then it is one ↑ away; `category:tag` gives the tag that category, made if missing, and limits suggestions to it; list menu has "Add tag to N files…" at top level), chips fold after 3 lines into "+N", colours and categories,
  look-alike merge, rename/merge/delete, quick tag Num / then 1–9. Manage Tags takes several tags
  (Ctrl/Shift+click, Shift+arrows) and merges them into one kept or typed name; Del deletes, Enter/F2 names.
- **Clean-up** (F): 10 presets and saved filters. Actions: move to the hold folder and back, one tier
  lower, add a tag, send to the Recycle Bin.
- **Tournaments** (Shift+T): both sides play highlights at once (moments, else 20/40/60/80%; clips <= 20 s play whole, looped); the
  watched side is bright with sound, the other dimmed (mpv OSD overlay) and muted, switching every 5 s and jumping to a
  later highlight from its second turn. 1/2 or Enter/W pick (L: the other), ←/→ watch a side (again: later highlight), ↓ later
  highlight, Tab other side, H hold, Space pause, ↑ undo; a moved mouse over a side watches it and pauses switching. The result
  suggests one tier up (beat a higher tier) or down (lost to a lower one) with per-file and "Apply all" buttons (one undo step).
  Kinds: random / promotion / relegation / tag vs tag, an optional tag filter, round of
  up to 128, Elo.
- **Menus**: right-click on the video (`ShowVideoContextMenu`, Tracks.cs) shows display-only items shared with the Video menu (`AddPictureItems`: aspect, crop, zoom, rotate, flip via mpv `vf` hflip/vflip, brightness/contrast) plus fullscreen and reset; Ctrl+R also clears `vf`. With nothing playing it shows open items (`ShowEmptyVideoMenu`, `AddOpenItems` in Opening.cs: files, folder, address, recent), Streaming Center, tournament, fullscreen, preferences. The list's empty-area menu (`BuildListMenu`) adds the same open items, go to the playing video, select all / clear selection, fold, View and Sort by submenus, filters, and Clear the list (asks; takes all out of the list, u undoes). List right-click has file / selection / group / empty-area menus with icons and live keys
  (`PlaylistView` BuildFileMenu etc.). Menu-bar entries tagged `key:<command>` show the current key
  (and `Command_Click` runs that command). Menu bar: File · Edit (undo, history, search) · Playback ·
  Audio · Video · Tiers (rate, tier steps, tier names, image, tier history) · Tags (add, quick
  tag, manage, folder names) · Arena (tournament, tag vs tag, unrated only, skim) · Trophy Room (Hall of Fame, tags of the
  week/month, promotions/demotions, statistics, dashboard) · Tools (filters, collections,
  duplicates, preferences) · Help.
  Help → Keyboard shortcuts (F1, `ShortcutsWindow`) is the one place to see and change shortcuts.
- **Windows integration**: Preferences → "Set as default player" registers per user (HKCU, `FileAssociations.cs`:
  ProgIDs TierPlayer.Video/Audio, Open with, Capabilities + RegisteredApplications) and opens Settings → Default apps; "Remove from Windows" undoes it. One window
  per exe (`SingleInstance.cs`, named pipe): later launches hand their paths to it, batched 400 ms.
- **Explorer right-click menu** (`ExplorerMenu.cs`, 2026-12-15, Sean: only three items): a "Tier Player" submenu on media files
  (`SystemFileAssociations\<ext>`) and folders (`Directory\shell\TierPlayer.Menu`), HKCU, classic menu (Windows 11: "Show more
  options"; the new top-level menu needs a signed sparse package + IExplorerCommand, not done). Play = `--play` (new list, plays even a
  folder), Add to current playlist = `--add` (no list open: just opens), Make AI subtitles = `--subtitles-menu` (videos only; folders
  searched inside; skips videos that have ja + chosen languages; queue + `StartWorker(announce)`, no player; the tray says "N videos
  added"; nothing to add = a message box). One launch per selected file (MultiSelectModel Player); switches travel through the pipe,
  `Modes.IsSwitch` keeps them out of paths and the trusted-folder check. Preferences › General › Windows toggle (`ExplorerMenu`, on);
  `ExplorerMenu.Sync` at start adds it when missing or its exe is gone; install.ps1 and the Setup run `--register-menu`, uninstall
  `--unregister` removes it. Tested 2026-12-15 by command line on the installed copy (play, add, play folder, subtitles for a folder);
  the menu itself in Explorer not clicked by hand yet.
- **Tag search** (e, or "Tag search" next to "+ Tag"): `TagSearchWindow` + `TagLookup.cs` (`ITagProvider`). The file name is parsed
  (`ParsedName`: JAV code like ABP-108, else title + year + SxxEyy). Auto sends a code to R18.dev (unofficial JSON
  `r18.dev/videos/vod/movies/detail/-/dvd_id=CODE/json`, no key; it blocks browser-like user agents, so keep the honest
  `TierPlayer/1.0` one) and falls back to TMDB (`/search/multi`, then `/{movie|tv}/{id}?append_to_response=credits,keywords`;
  key in Preferences → Tag search, v3 key or v4 token). Ticked tags get a category (Genre, Actor, Studio, Series, Director,
  Label, Keyword) unless they have one. Rule34 (`Rule34Provider`, rule34.xxx dapi, needs user id + API key):
  tags-only search; an md5 file name searches `md5:hash`, else Artist-category tags and the file's folder (not root/tier/hold)
  plus `video`; same-resolution posts rank first (the API has no duration). Tag types come from `fields=tag_info` in the same search (artist, copyright → Series, character ticked; general unticked; metadata dropped); videos rank above pictures. Checked with a real key via curl.
  Plain words are matched to real tags via `autocomplete.php` (exact names only), then searched rarest first, dropping
  the commonest until something is found; hits sharing more words rank first. Posts have no titles, so file-name words only
  help when they are tags. The last picked source is remembered (`TagSearchSource`).
  Rule34video (`Rule34VideoProvider`): no API, reads public pages with the honest user agent (a browser-like one gets 403
  from its DDoS-Guard). DDoS-Guard also answers 403 "Access denied." to an address that sent too many requests (batch
  lookups did), so `Get` caches pages for the run, spaces requests 2 s apart, skips page 2 after an exact hit, and after a
  403/429/503 stops asking for 10 min (doubling to 60) with a "try again after HH:mm" message. While it is blocked
  (`Rule34VideoProvider.Blocked`), the Rule34video source falls back to rule34.xxx with `_r34Query` (Sean, 2026-12-14).
  rule34.xxx has no length or title (posts are tags only); `Rule34Provider.Resolve` maps each word to the autocomplete
  tag whose parts are all query words ("samus aran" → samus_aran), drops tags a longer one covers, and ranks by
  shared words in tags + source. `/search/word-word/` (+`?from_videos=2`) matches titles; cards give id, time, title. Tags come from
  the video page's player settings `video_tags` / `video_models` (Artist) / `video_categories`; "name (series)" tags
  become Character + Series. Ranked by same title + length (±3 s), same length, shared words.
  **Exact matches** (`LookupCandidate.Exact`: R18 code from the file name, Rule34 md5, Rule34video same title and length)
  found by the search on opening add their default-ticked tags and close without asking (Sean: the user cleans up later).
  **Cleanup** (`TagCleanup.Clean`, on every result): Manage Tags renames/merges (`CentralDb.TagRenames`) act as aliases
  (deleted tags are dropped), a trailing "(series)" is cut, an existing tag's spelling wins (letters/digits key), and
  "a_b" made of two existing tags becomes both. Manage Tags suggestions also pair "x (series)"/"x" and, for named
  categories (artist, character, series, actor, director, studio), "samus"/"samus_aran"; "Not the same" remembers
  the pair (`Settings.IgnoredMerges`).
  **Clean-up wizard** (Tags → Clean up similar tags, or the button in Manage Tags; `TagCleanupWindow` + `TagClusters`; optional AI via `TagCleanupAi`):
  groups tags linked by spelling (case, _ - spaces, plural incl. -ies, "(series)"), one typo, a name inside a name (named
  categories; other tags need a 5+ letter whole word at the start or end), or 80 %+ shared files (3+ each). Loose links
  may not grow a group past 6. "Find same meaning with AI…" asks the "tags" AI provider (200 tags per question) for
  same-meaning tags in other spellings/languages (KO/JA/EN translations, abbreviations, romanizations, synonyms); they become
  extra groups marked "same meaning (AI)", never ticked, kept until the window closes; off when AI is off.
  Spelling/typo are ticked, looser ones not. Keys: ↑↓ group, Space tick group, 1–9 tick a tag,
  Shift+1–9 or double-click keep that name, F2 type a name, N not the same, A tick all, Enter merge all ticked, Ctrl+Z/u undo.
  Merges go through `ReplaceTags` (aliases in TagRenames); unticked tags of a merged group are remembered as different.
  Undo restores the library entries, `CentralDb.SaveTagState/RestoreTagState`, IgnoredMerges and tag colours/categories.
  **AI** (`Ai.cs`, `PreferencesWindow.Ai.cs`; 2026-12-15): Preferences › AI picks the default provider (`Settings.AiProvider`: none
  (default) / ollama / gemini / grok / openai = any OpenAI-compatible server), server address and model per provider (`AiUrls`, `AiModels`;
  ↻ loads the list from Ollama `/api/tags` or `/models`), Test connection, and a provider per feature (`AiFeatures`, `Ai.Features`;
  only "tags" so far). API keys go to the Windows Credential Manager (`Secrets`, target `TierPlayer:ai:<provider>`), never settings.json.
  Badges: Ollama no limits, Grok mostly allowed, Gemini may block, OpenAI/Claude often refuse. `OllamaClient` uses `/api/chat` with a
  JSON-schema `format` and `think:false` (gpt-oss: "low"); `OpenAiClient` sends `response_format` json_schema and retries without it on 400.
  `AiReply.Blocked` = content_filter / refusal / empty answer. Default Ollama model `gemma4:12b` (picked 2026-12-15 on Sean's RTX 5080
  16 GB: best JA→KO of qwen3:14b, gpt-oss:20b, qwen3.5:9b, qwen3.5-abliterated:9b; none refused adult lines; gemma4:26b MoE is a little
  better and fast but fills the 16 GB). **Sort tags into categories with AI** (Tags menu, or "Sort with AI…" in Manage Tags;
  `TagAiWindow`): tags without a category (or all, by checkbox) go to the AI in batches of 40 with up to 2 example file names each;
  categories come from the existing ones (else Actor/Character/Series/Studio/Genre/Keyword), plus "Unknown" which is left out.
  Rows: tick + editable category; Apply ticked writes `Settings.TagCategories` once; Undo restores the categories before the last Apply.
  Blocked/failed batches keep their tags as they were and are counted in the status line.
  **AI subtitles** (Video › Subtitles; `MainWindow.Subtitles.cs`, `Whisper.cs`, `Subtitles.cs`): Japanese transcript by Faster-Whisper-XXL r245.4
  (optional, `%LOCALAPPDATA%\TierPlayer\tools\Faster-Whisper-XXL` or beside the exe; `-l ja -m <Settings.WhisperModel, large-v2> -d cuda -ct float16`,
  VAD on; RTX 50 cards fail with the int8 default: CUBLAS_STATUS_NOT_SUPPORTED), saved as `name.ja.srt`; then each language in
  `Settings.SubtitleLanguages` (ko, en) translated straight from Japanese in numbered batches of 20 (3 lines of context) via AI feature
  "subtitles" (own model: Preferences › AI, e.g. gemma4:26b, `Settings.AiFeatureModels`). Missing/blocked/still-kana lines retry alone,
  then keep the Japanese; the count is in the status line. "Show AI subtitles in" sets mpv `slang` (`Settings.SubtitleShow`).
  **Background worker and helper (2026-12-15, Sean: no "real-time", a wizard, resumable, show GPU use).** Nothing runs inside the player
  any more. `SubtitleQueue.cs`: the list `%APPDATA%\TierPlayer\Subtitles\queue.json` (items: video, languages, batch, state
  waiting/working/done/failed/stopped; `Paused`) changed under a named mutex; the worker is `tierp --subtitles-worker` (no window, one
  at a time, keeps the PC awake, writes `status.json` each second and `worker.log`), started by the player (`StartWorker`, also at
  player start when something waits) and independent of it. `tierp --subtitles <files>` adds files and works (used for tests).
  `SubtitleJob.cs`: one video; `SubtitleWork` = work folder `Subtitles\<sha1 of name|size>` with `state.json`, the growing
  `ja/ko/en.srt` and `audio\pieceNNN.mka`. A finished language is copied beside the video (if that fails, e.g. drive gone, it stays in
  the work folder and the item is "failed" until started again); the folder is deleted when all is there. Resume: Whisper from the first
  piece not heard, each translation from the longest prefix whose times still match the transcript.
  `Whisper.cs`: videos over 30 min are heard in 20-minute pieces (+30 s overlap, `Merge` drops what the earlier piece already has; sound
  cut with the bundled ffmpeg, stream copy) in ONE Whisper run (model loads once; one .srt per piece is the checkpoint).
  `--batched --batch_size 8 --sentence` by default (`Settings.WhisperBatch`, 0 = one by one). Measured on the RTX 5080 with a 4-hour
  video: one by one ~8x play speed / 5.7 GB VRAM, batch 8 ~60x / 7 GB, batch 16 ~80x / 9.3 GB. Batched output is 20-second blocks
  unless `--sentence` splits it, and only the .srt has the split lines (the printed lines are used for progress only).
  Careful (batch 0) adds `--condition_on_previous_text False --vad_threshold 0.3` (2026-12-16, Sean: moans/whispers/short words missed or
  made up). Compared on 3 real clips: batched mode skipped whole dialogue stretches and looped (a word x40, "戻ってきました" x5,
  "おやすみなさい"/"次の動画でお会いしましょう" on music); Careful heard them; ~4x play speed (20-min clip in 314 s).
  `Merge` also drops a line seen 3 times in 15 s (alternating loops) and known made-up lines (`MadeUp`). The first use of a model
  downloads it (large-v3-turbo 1.6 GB): progress shows as "downloading the speech model, N%" (before, it looked stuck at 0%).
  large-v3-turbo works once downloaded, but made up more on moans than large-v2 Careful.
  2026-12-17 (Sean: adult subtitles misheard, translation fine): Careful also passes `-hst 2`. A/B on a 6-min adult clip + 90 min of the
  same video: invented stories gone, suspicious lines 55 -> 21; slower in long moan stretches. Tried and rejected: vocal separation
  (`--ff_vocal_extract mdx_kim2`, mixed, ~9x slower), kotoba-whisper-v2.0-faster (best words but drops/merges lines; XXL segfaults until
  config.json alignment_heads is set to [[1,0..19]] for its 2-layer decoder), anime-whisper CT2 (writes moans as long onomatopoeia,
  needs --without_timestamps). Still wrong: 気持ちいい heard as 気持ち悪い. `Merge` also drops counting lines ("5、6、7…30") and joins a
  line repeated right after itself (<2 s gap). `MadeUp` was double-encoded (mojibake) and never matched before this fix.
  The subtitle window shows an "experimental for adult videos" note when adult sources are on.
  Delete AI subtitles (2026-12-16, Sean): list right-click "Delete AI subtitles (N)" when a file has .ja/.ko/.en.srt beside it
  (`SubtitleQueue.DeleteSubtitles`: files to the Recycle Bin, off the list, half-made work deleted). Making subtitles for videos that
  have them asks "Make them again?" (Yes = old files recycled first); the helper's unticked Skip does the same. Not clicked in testing.
  `--clip_timestamps` is NOT used: it switches VAD off and batched mode ignores it. Whisper (and ffmpeg) are tied to their parent with a
  job object (`ChildProcesses`), so none is left running: before this an orphan Whisper kept the GPU busy and halved the speed.
  GPU care (`GpuStatus.cs`, nvidia-smi): status shows load/VRAM/temperature; Whisper is frozen (NtSuspendProcess) at
  `Settings.GpuTempLimit` (85 °C) until 8 °C cooler and while the list is paused; translation waits until listening is done (both models
  do not fit in 16 GB); before listening, if free VRAM is short the Ollama models are unloaded (`AiClient.UnloadAsync`) and the batch
  lowered; "out of memory" from Whisper retries the rest with batch 4, then one by one.
  `SubtitleQueueWindow` (Video › Subtitles › AI subtitle helper): this video / selected / everything shown, languages, Fast or Careful,
  skip videos that have subtitles, time estimate, the list with progress, Pause (Space), Stop (S), Start again (R), Remove (Del), order.
  `SubtitleTray.cs` (Sean: a tray icon, and it should open the helper, not the player): the worker shows a notification-area icon
  while it runs (hover = status; double-click = the helper window inside the worker process, `standalone: true`, where videos come from
  "Files…" / "Folder…" only; menu: helper, pause, open the player, stop everything and quit). It leaves when the list is finished and
  the helper is closed; with the helper open it stays and starts working again when something is added. The worker changes are seen by
  Claude's shell only through a private copy of %APPDATA% once it has written a file there: delete that copy to see the real one.
  The player follows the worker with a 2 s timer (`WatchSubtitleWork`): the playing video's work files are loaded and reloaded as they
  grow (`ShowWorkSubtitles`), then swapped for the finished ones; an OSD line says when a video is done.
  Tested 2026-12-15: 50-min and 8-min clips of real Japanese audio through the worker (kill mid-run and resume, pause, stop, KO+EN);
  the helper window was drawn with `tierp --shot-subtitles <png>` (DEBUG only). Not tested by hand: the menu items and buttons, the
  in-player reload while a video plays, overheat and out-of-memory paths (no such situation came up).
  Not built: "pause while a video plays" option (Whisper only runs at below-normal CPU priority), non-Japanese audio.
  **Suggest tags from file names** / **Spread names within folders** (Tags menu; `TagSuggestWindow`, modes FileNames / Spread):
  file names that look random are skipped without asking the AI (`Meaningless`: hex/mixed-case hash tokens, GUIDs, digits or dates only,
  VID_/IMG_/screen recording names, under 3 letters). Existing tags written in a name as whole words are ticked; the AI (provider of
  "tags") reads performers, characters, titles, studios and codes from the rest, and only names whose letters/digits really occur in the
  file name are kept (no guesses); `TagCleanup.Clean` maps them to existing spellings; new tags start unticked and get the AI's category
  on Add. Spread (rules, no AI): in a folder (not the root, a tier folder or the hold folder) where files carry exactly one tag of a name
  category (actor/artist/creator/model/performer/channel), files with none of that category are offered it; folders with several names are
  skipped. Add goes through `Library.AddFolderTags(chosen, what)` = one undo step (u). Sean (2026-12-15): no watermark/OCR reading, no
  guessing creator names, no face recognition. Planned next AI uses: file name → tag
  suggestions, subtitles (Whisper JA, then JA→KO and JA→EN separately), natural-language search into collections.
  StashDB (`StashDbProvider`, GraphQL, header `ApiKey`; ThePornDB was removed in Dec 2026, it never worked): the file's OSHASH
  (`OsHash`) is looked up first (`findScenesBySceneFingerprints`) and counts as exact; then text
  (`searchScenes{scenes}`). Queries validated against the live schema; not yet run with real keys. TMDB has not been tried with a real key yet.
  **Subtitles filter** (2026-12-15, `SubtitleInfo.cs`): `nosubs`/`subs`, `nosubs:ko`/`subs:ko` (sidecars .srt/.ass/.vtt… beside the video,
  AI ones too; tracks inside the file counted by mpv when it plays, `CentralDb.Usage.Subs`, unknown until played). Subs column (hidden by
  default), F presets "No subtitles" / "No Korean subtitles", F › "Make AI subtitles for them" (`QueueSubtitles`).
  **Missing info / batch lookup**: filter word `no:<category>` (no tag in that category, e.g. `no:actor`); F preset "Missing info" = `?|untagged|no:actor`. F › "Look up tags online, one by one…" runs `LookUpTagsBatch` (MainWindow.Info.cs): the tag search opens for each matching file with "n / N" in the title; exact matches add themselves and move on, Esc skips, Stop ends. Local files have no cover/date fields, so gaps are tier and tag categories only.
  Moans: `SubtitleTranslator.Tidy` shortens held letters and repeated sounds as lines are heard (endless "ああああ" made
  gemma stop with "token repeat limit reached" and blocked every later line); `IsSound` lines are left out of the
  translations (`Settings.SubtitleSkipSounds`, helper checkbox, on by default; the Japanese file keeps them); a failed
  batch is retried line by line, a line that still fails keeps the Japanese, only an unreachable server stops a language.
  Checked on START-367 (stuck at line 360 before): 518 lines, 466 translated in Korean and English.
  List right-click "Make AI subtitles" (files, selection, group) and the menu bar progress button are in; menu not clicked in testing.
- **Online videos** (`OnlineVideo.cs`, `MainWindow.Online.cs`): YouTube / Dailymotion addresses open with Ctrl+L
  (File → Open address), Ctrl+V, a dropped link or a command-line URL. One video is added and played at once (details
  fill in after); a playlist / channel is read with `yt-dlp -J --flat-playlist` and added in one go. With no library
  open they go to File → Online videos (`%APPDATA%\TierPlayer\Online\.tags.json`). Online items live in the
  library's `.tags.json` under `"online"` (key `yt:<id>` / `dm:<id>`: title, channel, thumb, added, playlist; length
  in `meta`), use the same key in `files`, and have `Fingerprint` = that key, so stats, Elo, moments and the central
  DB work unchanged. `MediaItem.IsOnline` / `Video`; FullPath is the URL (moves, reorganize, Recycle Bin skip them;
  Del forgets them). A saved file whose video id is known (`VideoRef.FromFile`: `.info.json` beside it, a yt-dlp
  "[id]" name, or (tag search only) the source URL embedded near the start/end of the file) shares tier and tags with
  the online item: in one library via `TagDb.Touched` + `Library.SyncVideos`, across libraries via CentralDb key
  `yt:<id>` (`LinkVideos` on open fills empty entries). Playback: mpv's ytdl hook with `ytdl_hook-ytdl_path`;
  `YtDlp.Prepare` puts yt-dlp's folder (with deno.exe) first on PATH, since YouTube needs Deno now.
  **Quality** (`MainWindow.Quality.cs`): `Settings.StreamQuality` (highest height, 0 = best; Preferences › Streaming) sets mpv `ytdl-format` before each online Play. Video right-click › Quality (online items only) lists the heights from mpv `user-data/mpv/ytdl/json-subprocess-result` (else a standard list) and reloads at the current position; that pick lasts for the run, until Preferences is saved.
  yt-dlp.exe + deno.exe live in `lib/` (gitignored, `tools/get-ytdlp.ps1`, copied to the output and installed).
  Tag search source "YouTube / Dailymotion" (`OnlineVideoProvider`): a known id is an exact match (channel, category,
  #hashtags ticked; site tags unticked); else file-name words are searched on both sites (YouTube via `ytsearch`,
  Dailymotion public API, no key), same length first.
  **Covers**: Streaming Center shows a thumbnail column (`MediaItem.CoverUrl`: YouTube `i.ytimg.com/vi/<id>/mqdefault.jpg`, else the saved `thumb`), downloaded by WPF and decoded at 192 px.
  **Streaming library** (Sean: a library, not a YouTube tab): every online video goes to `%APPDATA%\TierPlayer\Online`
  (`Library.StreamingRoot`, `IsStreaming`). **Streaming Center** (`StreamingCenter.cs`; menu bar "Streaming" before
  Arena, V): account drop-down (none = public videos), sections (account: Liked, Watch later, own playlists; none:
  "Added by address" = `LooseOnline()`, public playlists/channels), video grid (tier, title, channel, time, tags) with
  Sync / Play (`Playlist.PlayOnly`) / Arena / Download / Remove. Lists are `TagDb.Lists` (`"lists"` array in .tags.json:
  kind, title, url, account, keys in site order, synced). Streaming › "Show the streaming videos in the list" switches
  the main list to it (Folders relabelled Sources). Remove (Del) puts the key in `settings.removed` (`TagDb.Removed`):
  a reread list skips it, opening its own address brings it back; removing 2+ asks first and is undoable (u / Ctrl+Z
  in the Center; `OnlineUndo`). DEBUG builds log every online removal with a stack trace to
  `%APPDATA%\TierPlayer\remove-trace.log`. A list is removed with its right-click menu or Del
  (`Library.RemoveList`: its videos no other list holds go too, not marked removed; undoable). The Center has
  right-click menus for videos and lists.
  **Any website**: non-YouTube/Dailymotion addresses go through `YtDlp.Page` (site extractor or generic finder); one
  video is added and played (key `web:<sha1(page)[..12]>`, record `Url`), several are picked in `Dialogs.PickVideos`.
  **Download** (`Downloads.cs`): on by itself only for a stated free license (Creative Commons / public domain, yt-dlp
  "license"); every site only with Preferences › Streaming "allow downloads from any site" (off by default). Saves
  "Title [id].ext" + .info.json to `Settings.DownloadFolder` (default Videos\Tier Player), so the file shares tier/tags.
  ffmpeg.exe (yt-dlp FFmpeg-Builds, GPL, ~170MB, no ffprobe) sits beside yt-dlp, so downloads join the best video+audio (BBB 4K60 = 730MB); without it the best single file (often 360p).
  **Center vs player list** (Sean): the Center keeps every video it read; `OnlineRecord.Listed` ("listed": false in
  .tags.json) says whether it shows in the player's list (`PlaylistView.Shown`). Synced account lists come in unlisted;
  an address opened on purpose, Play from the Center and "Add to list" list them. Del in the player's list only unlists
  (`Library.SetListed`); Del in the Center removes (settings.removed). Sync (F5) also
  brings removed ones back (`SyncList(restore: true)`; Sean wanted one button). Center keys: Ctrl+A, Enter, 1-5/0, Del, Ctrl+C, F5, u/Ctrl+Z. Column "In list" (✓).
  **In-app sign-in** (`YouTubeSignIn.cs`, WebView2 package): Google let the embedded window sign in (Sean tested).
  One profile per account in `%APPDATA%\TierPlayer\Accounts\<id>\web`; the youtube.com cookies are written to
  `cookies.txt` there (Netscape) for yt-dlp, again before each read (`Refresh`, hidden window, every 5 min at most).
  Name: YouTube's account_menu (SAPISIDHASH) or account switcher, via a web message (ExecuteScriptAsync does not
  await promises); else the user is asked. Rename: Accounts window or right-click the Center's account box.
  **Accounts** (`StreamingAccounts.cs`, Streaming › Accounts, `Settings.StreamingAccounts`): Sean chose Firefox
  profiles (`--cookies-from-browser firefox:<folder>`, profiles.ini); fallback cookies.txt (`--cookies`), with a hint when
  Firefox is missing (Chrome/Edge/Brave cookies are app-bound encrypted since 2024). Liked (list=LL), Watch later
  (WL), own playlists (feed/playlists). Not tried with a real sign-in yet; in-app sign-in window (WebView2) not tried.
  **Account button** (2026-12-15, replaces the Center drop-down; Sean found "Manage accounts" with Firefox unintuitive): picture + name
  (`StreamingAccount.Shown`/`Details`: privacy mode shows only "YouTube account N", a person icon, no e-mail/handle/picture; personal mode
  shows all). Click = menu: switch account, no account, Sign in (WebView2), Sign in again, Rename, Sign out (`YouTubeSignIn.SignOut`: deletes
  the kept profile, lists stay), "Other ways to sign in" = the old `AccountsWindow` (Firefox, cookies.txt). Sign-in also reads the handle and
  `accountPhoto` (saved as `avatar.jpg` in the profile). `Refresh` sets `SignedOut` (button says "Signed out · click to sign in again");
  `StreamingAccount.Changed` redraws open Centers. Real Google sign-in with the new button not tried by me (Sean signed in before).
  **Arena picker** (`ArenaPickWindow`, 2026-12-15): Center Arena opens it first: channel, words or #hashtag, views, likes, upload day,
  length, entrants 4-64, seeding (random draw or top N by views/likes/newest/oldest/length/tier; `Tournament(entries, seeded)` puts
  a power of two in bracket order 1v8 4v5 2v7 3v6; labels "#1 · 1.2M views"). `OnlineRecord` keeps views, likes, uploaded, hashtags
  (hashtags + site tags), checked; flat list reads give views when the site does; "Read details" runs `YtDlp.Info` 3 at a time.
  Queued: Installer: ask about yt-dlp/Deno. Installer: ask about yt-dlp/Deno ("online
  video support", on by default); yt-dlp should update itself.
- **Statistics**: Statistics (per tier, per tag, tournament record), Dashboard (D), Recent changes
  (Ctrl+H), duplicates, tier list image export, rename with a tier prefix (manual).

## Hotkeys (defaults, rebindable in Preferences)
- **Playback**: Space/Num0 play-pause · q stop (clears the screen; play starts it again) · b boss key (pause, mute, blank the window, minimize; restoring shows it again, still paused and muted) · m mute ·
  ←/→, Shift+←/→, RightCtrl+←/→ three seek steps ·
  ↑/↓, Num+/Num- volume · [ ] Backspace speed · , . frame step · f fullscreen · Shift+PgUp/PgDn chapter ·
  y audio track · N even out loudness (dynaudnorm) · x subtitle track · X subtitles on/off · A aspect ratio ·
  Ctrl+= / Ctrl+- / Ctrl+0 zoom · Ctrl+t rotate · Ctrl+1/2 contrast · Ctrl+3/4 brightness · Ctrl+5 picture reset.
- **Moving around**: n/PgDn/NumEnter next · p/PgUp/NumDel previous · Home/End first/last of the group.
- **Rating**: 1–5 and Num1–5 rate · 0 or ` clears · Shift+↑/↓ one tier up/down.
- **Tags and marks**: t tag · Num / quick tag · c/Num* mark a moment · C remove a moment.
- **Edit**: u undo · Ctrl+Y redo · Del remove from the list · Shift+Del Recycle Bin.
- **Online**: Ctrl+L open address · Ctrl+V open the address on the clipboard.
- **Find a command**: Tab / Ctrl+P / F1 (`ShortcutsWindow`: search, Enter runs, F2 changes the key, Keyboard map tab).
- **Tools**: i Insight home · T tournament · F filters · D dashboard · R reorganize folders · I folder tags · v view ·
  / search · Ctrl+A select all in the list · F1 shortcuts · Ctrl+H history · Ctrl+R reset player · Ctrl+, preferences.

## Image/comic viewer (spec: docs/image-viewer/index.html, slices 1-16)
- **Slice 1, volumes (2026-12-16)**: `Volumes.cs` finds volumes (folder with 2+ images and no video directly in it;
  archives .zip .cbz .rar .cbr .7z .cb7; "." folders and `__MACOSX` skipped). `MediaItem.Kind` Video/Volume, `IsFolder`,
  `Pages` (Time column / Insight show "N p"; zip/cbz counted with System.IO.Compression, rar/7z wait for slice 3).
  Folder key `dir:<name>|<total page bytes>`; archives keep `name|size`. Fingerprint `d1:` (page count, page sizes,
  first 64 KB of 3 pages) cached in .tags.json `volumes` {pages, fp, path}; library.json follows it like videos.
  `Library.NoteVolumes`: an old `dir:<name>` entry (mpv script) or the entry of the same path before pages were added
  moves to the new key. Playing a volume (`MainWindow.Viewer.cs`, `ShowVolume`) only stops video and makes it current
  (rating/tag keys work) with an OSD note; the reader is slice 2. Volumes are left out of AI subtitles and hover preview;
  Del sends a folder volume to the Recycle Bin whole. Not yet: reorganizer moves of folder volumes (slice 11).
- **Slice 2, reader skeleton (2026-12-16)**: `ReaderView.cs` (picture area: fit to window, page number, click right/left
  half = next/previous page, wheel, double-click fullscreen, mouse back/forward = previous/next item, `Overlay` canvas kept
  for later) sits over the video area; mpv is untouched while reading (VideoHost hidden, `_stopped` true). `MainWindow.Viewer.cs`:
  `ShowVolume` opens a folder volume (`Volumes.FolderPages`), `ShowPage` decodes in the background to the area's device-pixel
  size (`PageDecoder.cs`: WIC for jpg/png/gif/bmp/tif/webp, Magick.NET-Q8-x64 15.1.2 for AVIF/JXL/HEIC and as fallback), keeps
  2 pages ahead in the reading direction and 1 behind, re-decodes after a resize. The seek bar is the page slider (`UpdateTime`/
  `Seek` branch on `ReaderOpen`). Past the last page = next item, before page 1 = previous item on its last page. q closes to
  home; i shows home over the page and back. Viewer commands are group `Viewer` (ids `view:*`) in the command table: a second
  key layer (`Hotkeys.Map(viewer: true)`, `_viewerKeyMap`, checked first in `Lookup` while reading; the shortcuts window counts
  clashes per layer). Video-only commands (seek, speed, audio, subtitles, picture, moments, skim) do nothing while reading
  (`VideoOnly`). Reading record in library.json `Usage`: `LastPage` (personal mode + Resume only; opens there next time),
  `MaxPage`, `Read` ranges ("1-11,14-15"), Seconds (max 2 min per page), Plays after 30 s, Opens, Finished = reached last page.
  Measured (window 520x736 / fullscreen 1016x1439 target): JPEG 2400x3400 8-20 ms, PNG 12-16 ms, WebP (WIC) 36-93 ms,
  JXL (Magick) ~165 ms, AVIF (Magick) ~350 ms per page; prefetch hides these at reading pace. Magick adds ~27.5 MB to the
  app folder (native dll 25 MB). Env var `TIERP_READER_LOG=<file>` logs each decode. Archives show a "later update" note (slice 3).
  Not yet: lazy mpv start for image-only launches (comes with opening images from Explorer, slice 11).
- **Slice 3, archives (2026-12-16)**: `ArchiveBook.cs` reads pages straight from the archive in memory: .zip/.cbz with
  System.IO.Compression, .rar/.cbr/.7z/.cb7 and password-protected zips with SharpCompress 0.50.12 (MIT; API is
  `ArchiveFactory.OpenArchive(path, ReaderOptions)`). Pages = image entries (any folder depth, `__MACOSX`/`._` skipped) in
  natural order of the entry path. Solid archives (most 7z) are unpacked once in the background in archive order into
  memory (whole volume held while open; a very large solid 7z would use that much RAM) and each page waits for its turn;
  others read the asked page under a lock. The reader's 2-ahead/1-behind prefetch works unchanged (`PageTask` reads from
  `_book`). Locked archives: `OpenArchive` in `MainWindow.Viewer.cs` tries passwords typed this session
  (`ArchiveBook.KnownPasswords`, memory only, never saved), then `Dialogs.AskPassword` (PasswordBox, "wrong" line on retry);
  Cancel leaves a note in the reader, rating/tags still work. Page counts: `Volumes.ArchivePages` â†’ `ArchiveBook.CountPages`
  (file list only); an archive whose file list is encrypted counts once opened (`Library.NoteVolumePages`). Archive keys and
  fingerprints stay as slice 1 (`name|size`, file `Fingerprint.Compute` like videos). Tested: zip, cbz, solid cb7, stored 7z,
  7z with encrypted headers, ZipCrypto zip, wrong password, password reuse. RAR: only opening/listing was tested (no RAR
  with images on the PC and no way to make one; WinRAR isn't installed). Test archives were made with Bandizip's `bz.exe`.

- **Slice 4, view modes (2026-12-16)**: `ReaderModes.cs` (`ReaderLayout` Single/Spread/Strip, `ReaderFit` Whole/Width/Height/
  Original, `ReaderPrefs` text "layout=spread;fit=width;dir=rtl;shift=1", `ReaderLayouts.Spreads`), `ReaderView.cs` now a hidden-bar
  ScrollViewer with 1-2 Images (paged) or one Image per page (vertical scroll, pictures only near the screen), smooth scrolling.
  Keys (viewer layer): d 1 page → 2 pages → vertical scroll, Shift+D move pairs by one (cover pairs; after a wide page the next
  page stands alone), y direction, a / A fit (vertical scroll: limited width ↔ window width), ↑↓ scroll then turn, Space/Num0 and
  Shift+Space/Num. one screen then turn, → ← PgDn PgUp whole page (vertical scroll: top of next/this page). Clicks follow the reading
  direction; arrows don't. Spreads: cover alone, wide pages (w > h) alone; page sizes are read from headers (`PageDecoder.Measure`,
  `ArchiveBook.ReadHead` 256 KB) for the first 6 pages before showing, the rest in the background. Opens in vertical scroll when most
  measured pages are ≥ 2:1 tall. RTL from ComicInfo.xml `Manga=YesAndRightToLeft` (folder file or archive entry; not solid 7z) or
  tags japanese / language:japanese. Memory: volume (CentralDb `ReaderViews` by stats id) → series = parent folder unless it is
  the library root ("series:<path>") → detected → global `Settings.ReaderView` (last book choice; vertical scroll changes never
  touch it) → 1 page, fit page, LTR. Settings `ReaderEnlarge` (View › Comic reader › Enlarge small pages, no key) and
  `ReaderStripWidth` (800 DIP, no UI yet). Mode line shows bottom-left for 2.5 s. Note: viewer keys a, d, D, y shadow quick tags
  a/d, Dashboard and audio while reading (spec). Not yet: zoom/pan (slice 5), auto-scroll (slideshow, slice 11), series view in a
  real series tree (slice 7 may change the series key), split drawing of >16k px strips.

- **Slice 5, zoom and picture (2026-12-16)**: `ReaderView` has `Zoom` (times the fit size; paged: image sizes, vertical scroll: the
  strip width via `StripWidth()`), `SetZoom(z, at)` keeps the point under the mouse, a turn/mirror `LayoutTransform` on the page panel
  (`SetTurn`; a quarter turn swaps the area and fit width/height, `TurnedFit`; not in vertical scroll), a magnifier lens (VisualBrush of
  the scroll area, 2.5x, round, follows the mouse; shown while the key is held, polled with `Keyboard.IsKeyDown(_lastKey)`), drag to pan
  (a press moving > 6 px pans instead of turning), Ctrl+wheel zoom at the mouse, middle click = next fit, and the background (black, gray,
  white, edge = average colour of the page border; `Settings.ReaderBackground`). Keys (viewer layer): = + Num+ zoom in, - Num- out,
  Ctrl+0 fit, z magnifier, Ctrl+T rotate; view:mirror, view:background, view:keepzoom have no key (View › Comic reader). The video
  picture commands act on pages while reading (`ReaderPicture`: Ctrl+= / Ctrl+-, Ctrl+1-4 contrast/brightness, Ctrl+5, Ctrl+R resets
  zoom/turn/picture). Brightness/contrast are applied at decode (`PageDecoder.Adjust`, LUT; this run only); the cache key is
  (size, brightness, contrast). Sharpness: after zooming stops (300 ms) or with the lens, pages are decoded again at zoom (or 2.5x) times
  the screen size, never past the file's size (`Redecode`, keeps the part shown via `ShowPaged(from: 0)`). Zoom resets on a page turn
  unless `ReaderKeepZoom`, and on a layout/fit change; turn and mirror reset per volume. Magick path converts colour profiles / CMYK to
  sRGB. Not done: tiled drawing of > 10k px pages. Note: screenshots on Sean's HDR screen show pale page colours as white.

- **Slice 6, thumbnails (2026-12-16)**: `VolumeThumbs.cs` makes page pictures (box in device px) from page bytes with `PageDecoder`;
  memory cache always (rough cap 2000), disk cache `%LOCALAPPDATA%\TierPlayer\thumbs\<sha1>.jpg` only in personal mode (Privacy mode
  writes nothing; spec decision 5). Key = item key | path | page | box. `Cover(item, box)` = first page (folder file or archive entry;
  locked archives use passwords typed this run, else none). Covers: Insight cards (`LoadCover`, Uniform stretch) and a cover popup when
  the mouse rests 0.45 s on a volume row in the list (`PlaylistView.Covers.cs`); both only when `Modes.Thumbnails` (personal mode +
  Insight pictures on), as the spec hides covers in Privacy mode. Reader: the page slider tip shows the page picture (`ShowPageTip` in
  MainWindow.Controls.cs, `ThumbTask`), g opens `PageGrid` over the pages (all pages, pictures load nearest first; arrows, PgUp/PgDn,
  Home/End, Enter/click open, Esc/g/q or a click on the background close; it takes every key while open via `GridKey`), Ctrl+G asks a
  page number. Not done: chapter ticks / favourite dots / read ranges on the slider (slices 7-8), "this page as cover" (slice 11).

- **Slices 7-10 (2026-12-16, branch claude/project-thread-xgtlcq, commits d0dd093, 9e9893f, c7e5328, bd43328)**: built while Sean was
  away; checked in the installed app afterwards (series line, series rating and tags, inherited chips, rating card, next volume, Insight Read section, comic tag offer). Not checked on screen:
  e on a volume, Insight kind switch (needs a mixed list), Read % column, Missing Volumes. Installed 2026-12-16.
  - 7 series: `Library.Series.cs` (`SeriesNode`: every folder between the root and a volume, tier folders and hold folder skipped;
    key = lowercased path from the top folder; `.tags.json` "series" {key: {tier, tags}}; volumes inherit tags: `MediaItem.Tags` = own +
    inherited, `Inherited` lists the inherited ones, dashed chips in the info area, removable only on the series; `RateSeries`,
    `ToggleSeriesTag`, `AddSeriesTags` with `SeriesUndo`; tier history id "series:<key>"). `PlaylistView.Series.cs`: tiers view shows a
    series with 2+ volumes as one line (`SeriesRowStyle`) in the tier of the series (own, else the rounded average, dashed badge);
    its volumes are listed AND played in that group (`TierOf`), open with arrow/→, Enter/double-click reads the first unfinished
    volume, right-click menu (rate, tags per part, folder, history). A selected series line takes 1-5, 0, Shift+↑↓, t and quick
    tags (`MainWindow.Series.cs`). `Settings.SeriesCollapse` (View › Comic series as one line). Not done: unit changes per folder
    (single images / merge chapter folders) → slice 11; renamed series folders are not followed yet.
  - 8 (`MainWindow.ReadEnd.cs`): moment keys mark favourite pages while reading (stored as 1-based page numbers in Moments; gold dots
    on the page slider, click goes there, right-click removes). Past the last page: rating card (`ReaderView.ShowCard`), digits rate,
    Tab volume ↔ series (series first on the last volume), t tags, a page turn goes on to the next volume of the series
    (`Reading.InOrder`), Esc closes. `Settings.ReaderAskRating` (View › Comic reader).
  - 9: `Reading.cs` (pages read, Read %, unread / in progress, volume numbers from names, missing numbers), Insight section "Read"
    (`Insight.Reading.cs`: Continue Reading, Next Volume, New Volumes, Missing Volumes), All / Videos / Comics switch when both kinds
    are listed (`Settings.InsightKind`), columns Pages and Read % (rule words pages, read), words kind:comic|video, unread, reading,
    series:name. Not done: per-row progress bar in the list.
  - 10: `ComicTags.cs` reads names ("(Event) [Circle (Artist)] Title (Original) [Language]", lone [Name] = artist), ComicInfo.xml,
    info.json, info.txt (offline); `Library.ComicTags.cs` plans/applies (volume tags one undo step; series folder name tags go to the
    series, no undo). e on a volume applies at once; Tag menu "Tags from comic names and info files…" previews for all; offered once
    per library on opening (.tags.json settings comicTagsOffered).
- **Slice 11, Windows and tidy-up (2026-12-16, commits 1127530, 13c1251, 1bc6499, d79aa46, 875517a; installed)**:
  - Explorer menu (`ExplorerMenu.cs`) also on pictures and all archive types (no AI subtitles there); `Sync` adds them to an older menu.
    Default apps (`FileAssociations.cs`): ProgIds `TierPlayer.Image` / `TierPlayer.Comic`, offered only when Preferences › General ticks
    "Also for pictures" / "Also for comic archives (.cbz .cbr .cb7)" (`Settings.AssocImages/AssocComics`); plain .zip/.rar/.7z never.
  - A picture passed in (`OpenArgs`) opens its folder as a volume at that page (`_openAtFile`, `OpenedPicture`); the only picture in a
    folder opens as itself; a chapter picture of a joined volume opens that volume at that page. No tag offers for picture opens
    (`_quietReopen`). Light start: launched with pictures/archives only, mpv starts 1.5 s later or when a video plays (`StartMpv()`,
    idempotent; `Play` calls it; `_loaded` replaces the old `_mpv == null` checks in opening paths).
  - `MainWindow.Slideshow.cs`: reader skim (k = 8 evenly spread pages, `SkimTarget` in `TurnPage`), slideshow S (Shift+S) with , / . for
    pace (`Settings.SlideSeconds`, vertical scroll: `ScrollSpeed` px/s via `ReaderView.Creep`); waits while the rating card / grid is open
    or the window is inactive. `Osd` shows on the reader's mode line while reading (mpv's text is hidden there).
  - `FolderUnits.cs`: .tags.json settings.units {relpath: "images" | "merged"}, loaded in `Library.Open` before listing. "images": each
    picture an item (`MediaItem.IsPicture`: Kind Volume, file key name|size, 1 page, no rating card); "merged": `Volumes.FolderPages`
    adds sub-folder pages (`Chapters`), grey chapter ticks on the slider. Menus: volume row (pictures one by one / join with sub-folders /
    read parent as one / back), series line ("Read the series folder as one volume"); `ChangeUnit` reopens the list (`Library.Opened`).
    Units follow moves (`UnitFollows`). While reading, rating keys always rate the open volume (`SeriesCommand` checks `ReaderOpen`).
  - Reorganize/auto-move: folder volumes `Directory.Move` whole (`DoMove`, `MoveBack`, `UndoFolders`); a folder volume that also holds
    other items is left out of the plan; the open volume is `Library.Playing` so its moves wait until reading ends. Tested: plan, move,
    undo on a test library. Not done: "move a series together" option.
  - `AnimatedPages.cs`: animated GIF / WebP / APNG / AVIF (header check) (how frames are read: "Moving pictures", 2026-12-26), looped by
    `ReaderView.Animate` (paged layouts; first animated page of a spread; vertical scroll keeps the first frame; no brightness/contrast
    on frames). Tested GIF and WebP. Not mpv (its window would take the keys away from the viewer layer).
  - `MainWindow.PageFiles.cs`: reader right-click menu, Ctrl+C copies the page (picture + file), show in Explorer, "Use this page as
    the cover" (`VolumeRecord.Cover`, `MediaItem.CoverPage`, used by `VolumeThumbs.Cover`).
  - .tags.json (2026-12-16, Sean): written only once the folder has user data (`TagDb.HasUserData`: a rating, tag, series entry,
    online video/list, cover, folder unit, removed/held items; caches such as play times and page counts alone never create it);
    .tags.json and .bak are saved with the Hidden attribute (cleared for the swap, set again after), for videos and comics alike.

- **Slice 12, online tags (2026-12-16)**: `ComicLookup.cs` (`ComicRefs`, `EHentaiProvider`, `AniListProvider`, `MangaDexProvider`),
  `PoliteHttp.cs` (per-host one-at-a-time with spacing, answers cached for the run, 429/503/509/403 → host rests 5 min doubling to 60,
  Retry-After honoured). e on a volume (`ComicTagSearch`): name + info files are added first (slice 10), then the tag search opens in
  comic mode; online results only fill gaps (Artist/Circle/Series/Language the volume already has start unticked, `Adjust`); exact
  matches add their ticked tags and close as for videos. E-Hentai: gallery address / gallery-dl gid+token → `gdata` API (exact);
  `nhentai:N` (API v2 `nhentai.net/api/v2/galleries/N`) and `hitomi:N` (`ltn.gold-usergeneratedcontent.net/galleries/N.js`, then
  ltn.hitomi.la) give title, language and page count, then E-Hentai is searched by title: same title core + language = exact (several:
  the one with the same page count); the source's own gallery is listed last with its tags. Numbers come from the name ("nhentai 123",
  "hitomi-123", addresses) or info files; a bare-number name (≤6 digits nhentai, else hitomi) is used only when the page count agrees.
  Title search: the public search page (only gallery ids are read; it answers 451 with the listing from Australia, which is accepted),
  then `gdata`; same title + same page count = exact. Namespaces: artist→Artist, group→Circle, parody→Series, character→Character,
  language→Language (ticked); female/male/other/plain → Content, category → Format (unticked). AniList (GraphQL, no key, 30/min →
  2.1 s spacing): anime for videos (`AnimeTitle`: "[Group] Title - 05 (1080p) [hash]" → "Title"; `LooksLikeAnime` makes Auto try AniList
  first and start on Auto), manga for comics (series folder name when the volume name is "v03"/"03"); Series = romaji title, genres,
  studios, Story/Art staff → Artist, tags rank ≥60 as Keyword (ticked ≥80, no spoilers); a single hit whose title equals the query is
  exact. MangaDex: title, author/artist, genre/theme tags; never chapters or pages. `isAdult:false` / content ratings safe+suggestive
  unless adult sources are on. **Adult sources** (`Settings.AdultSources`, Preferences › Tags "Show sources for adult content (18+)";
  null = on for existing installs, off for new): hides E-Hentai, R18.dev, Rule34, Rule34video, StashDB. Sources are keyed now
  (`TagSearchKey`, `ComicSearchKey`; old `TagSearchPick` number read once). AniDB skipped (client registration + strict limits).
  **MyAnimeList via Jikan** (2026-12-17, `JikanProvider` in ComicLookup.cs, source key "mal", no key, 1.1 s spacing): anime for
  videos, mainly adult OVAs AniList lacks (rating "Rx" only with adult sources on, else `sfw=true`). Series = MAL title, genres +
  explicit genres + themes → Genre, demographics (unticked), studios, type → Format (unticked); synonyms count for the exact check.
  Auto on an anime name: AniList → if no exact hit, MAL too (an exact MAL hit leads, else AniList's list first) → TMDB. Rule34
  stays a separate source for detailed tags. PoliteHttp: an unreachable host (connect error/timeout) rests 2 min. Not tested live:
  api.jikan.moe timed out everywhere on 2026-12-17.
  Tested in the app on a test library: doujin name → E-Hentai exact (only the missing character tag added), "nhentai 500000" → E-Hentai
  exact, "Yotsuba to!\Yotsuba to! v01" → AniList manga exact, "[SubsPlease] Sousou no Frieren - 05" → AniList anime exact. Not tested
  in the app: MangaDex hits, hitomi numbers (API checked with curl), adult sources off, Danbooru/SauceNAO for single pictures (not built).
- **Viewer clicks, selection and menus (2026-12-16, Sean's review)**: a click that closes any menu (ContextMenu or menu bar list) never
  reaches the page (`ReaderView.ClickClosesMenu`, class handlers, 300 ms). Click-to-turn is an option, off by default
  (`Settings.ReaderClickTurn`, view:clickturn); double-click fullscreen stays. Drag selects a part of a page when there is nothing to pan
  (else pans; Shift+drag or the select tool view:select always selects); a bar under it: Copy (also Ctrl+C), Save…, Use as cover, Zoom to
  it; Esc or a click clears it (`MainWindow.Selection.cs`, `ReaderView.SelectionOnPage` gives the slot and the part as shares, cut from a
  full-size decode). Cover part: .tags.json volumes `coverCrop` "x,y,w,h" shares (`VolumeThumbs.Cover` crops). New commands: rotateleft,
  actual (original size / fit), savepage, copypath, openwith (archive pages via %TEMP%\TierPlayer\pages), trashpage (folder pages only,
  reopens the volume), info. While reading the menu bar swaps Playback/Audio/Video/Subtitles for Page and Image (`UpdateMenuBar`);
  View › Comic reader moved there. Right-click menu got Rotate and zoom / View submenus and the file items. Tested in the app: menu
  dismissal, no click turn, selection copy (full-res crop checked), zoom to it, cover part saved, info, Esc, menu swap back.
  Not checked: the cropped cover drawn in the list/Insight, save dialogs, open with, trash page.
- **Slices 13-14 + two extras (2026-12-17, branch claude/project-thread-kaeey1, commits 54517d3, 2a1ec81, f682705, 63d2fcc + fix; installed)**:
  - Comic Arena (`ComicArena.cs`, `TournamentWindow`): the tournament setup has "Entrants" when the library has comics: Videos / Comic
    volumes / Comic series (top series with 2+ volumes) / Favourite pages. Videos and comics never mix. A series or page enters as a stand-in
    `MediaItem` whose Fingerprint is "series:key" / "<volume id>#p<n>", so Wins/Elo/Hall of Fame need nothing new; tier buttons go through
    `RateEntry` (series → `RateSeries`, page → its volume). Sides show pictures (`VolumeThumbs.DecodePage`, not cached) instead of mpv:
    ← / → again or ↓ = next picture (volume: cover, favourite pages, 20/40/60/80 %; series: each volume's cover); no auto switch.
    Page arena keeps no record (`record: false`). `Pool` now also finds folder volumes (it used File.Exists only).
  - Cover tier board (`CoverBoardWindow`, Rate › Cover tier board…, command `coverboard`): a row per tier + Unrated, covers (comics) or shell
    thumbnails (videos), Comics/Videos/All switch, series collapse as in the list; click selects, 1-9/0 rate, arrows, Enter/double-click
    opens, drag a cover to another row (OLE drag, needs real mouse moves), "Save as picture…" (`TierListImage.SaveElement`). The old tier
    list picture now uses comic covers too. Memory-only covers in Privacy mode (VolumeThumbs rule).
  - Find the artist online (`ArtistSearch.cs`): volume and series right-click, for Artist/Circle tags (or "artist:" prefix); opens the site's
    own search (AniList staff, MyAnimeList people, pixiv tags, X users; E-Hentai, nhentai, hitomi.la, Danbooru only with adult sources on).
    Search URL formats not checked live.
  - Open a gallery by number or address (`Gallery.cs`, `MainWindow.Gallery.cs`; adult feature): `Settings.GalleryOpen` (off by default,
    Preferences › Tags, shown only while adult sources are on) adds File › "Open a gallery by number or address…". Only hitomi.la, nhentai
    (bare numbers: `GallerySite`) and E-Hentai /g/id/token addresses; anything else is refused. gallery-dl.exe (mikf GitHub latest release)
    is offered for download on first use (beside the exe or `%LOCALAPPDATA%\TierPlayer\tools`), runs with `--directory <dir>
    --write-info-json --no-part`, progress/stop on the activity chip. Read now → `%TEMP%\TierPlayer\galleries` (added to the open list
    without recent/last-opened; cleared at start and close); Save to library → library root (or a picked folder), renamed to
    "<info.json title> [site id]". Tested: board (rate, drag, series cover), series arena + result record, artist menu, gallery option
    show/hide and the other-site refusal. Not tested: volume/page arenas on screen, gallery-dl download and a real gallery fetch.
## UX pass (2026-12-24, branch claude/project-thread-kvngsk)
- Screen check in Korean with a dev build on a test library (`TIERP_DATA_DIR`), windows captured with PrintWindow and driven by UI Automation
  from PowerShell (computer-use only grants the installed exe). Checked: main window at 900 / 1280 / 1700 px, all menu-bar menus, Preferences
  (General, Playback, Tiers, Tags, Shortcuts), the command finder. Not checked: the other Preferences pages, Arena, Trophy Room, reader, dialogs.
- Menu bar: the menu is docked first and the status text gets what is left, so the menus stay on one line.
- Control bar (`LayoutControlBar` in MainWindow.Controls.cs): `ControlLeft` (transport), `ControlRight` (volume, CC, modes, tier segments; a
  WrapPanel) and `ControlEnd` (fullscreen, playlist). When they do not fit in one row, ControlRight moves to a second row and wraps. Before,
  the right group was cut off from the left in the default layout (volume, CC, random and repeat were invisible below ~1500 px).
- `Hotkeys.Display` shows letters as on a keyboard: `t` → T, `T` → Shift+T, `Ctrl+l` → Ctrl+L (stored key names are unchanged).
- Dates: `L.Date` / `L.Month` / `L.Day` (year first in Korean and Japanese). Group counts, "seconds", "unrated", "added" now use the string system.
- New default keys: Ctrl+O open folder, Ctrl+Shift+O open files, Ctrl+Z undo (with u), Ctrl+F search (with /), Ctrl+B playlist panel, Shift+W hold folder.
  Shown in menus; not pressed by hand (the test tools cannot send modified keys).
- Start screen (`MainWindow.Start.cs`): until something is opened the video area shows open buttons with their keys, the drop hint, up to 5 recent
  places (personal mode with recent items on) and links to the guided tour and shortcuts. `HideStart` removes it when a library opens.
- Player basics (`MainWindow.Basics.cs`): subtitle timing Alt+← / Alt+→ (0.1 s, `sub:earlier` / `sub:later` / `sub:intime`), sound timing (menu only,
  `audio:*`), screenshot Ctrl+S (`screenshot`: PNG of the video frame, no subtitles, to Pictures\\Tier Player, else `%APPDATA%\\TierPlayer\\Screenshots` when
  Windows refuses Pictures), A-B loop Shift+L (`abloop`: start, end, off). mpv `reset-on-next-file` clears timing and loop for the next file;
  Ctrl+R resets them too. Tested from the menus: subtitle timing, A-B loop, screenshot (fallback folder; Pictures was refused for the dev build).
- **a / d = previous / next** (Sean, 2026-12-24; left-hand keys). Videos: a and d added to `prev` / `next` (n, p, PgUp/PgDn stay). Reader: a / d turn
  pages, fit moved to s, layout to w, shift pairs to Shift+W, fit-back has no key. Quick tags on a / d keep their place without a key: `-:tag` in
  the quick-tag list (`Config.NoKey`; default list is now `s:scenery,g:music,h:rewatch,j:edit,-:action,-:people`). `Settings.MoveKeysAd` (flag
  `KeysAd`) converts existing settings once: quick-tag keys a/d become `-`, changed key lists get the new keys; other custom keys are untouched.
  Tested: migration of a settings file, a / d on videos, a / d / s in the reader.
- Still open from the 2026-12-24 review: Image menu grouping, info text size, read-progress bar
  per row, README + demo screenshots (ComfyUI can make safe sample covers).

## Viewer speed check (2026-12-24, branch claude/project-thread-pxppyw)
- Compared with HoneyView 5.53 on generated test comics; the report with all numbers and the 12-item list is a Claude Doc
  (https://claude.ai/artifact/TpAxLLh6TMNS1B38VBGupE). Page turns are faster than HoneyView (6 ms vs 35 ms); start-up
  (0.75-1.1 s vs 0.25 s) and memory are worse.
- `TIERP_READER_LOG` also logs `open`, `turn`, `shown` (after the picture is drawn) and `strip` lines.
- Fixed (items 1-3): (1) the first pages of a just-opened volume were decoded at full size and then again at screen size:
  `ShowVolume` calls `_reader.UpdateLayout()` before the first `ShowPage`, the resize timer relayouts only when
  `DeviceSize()` differs from `_laidOut`, and `DecodeBox` falls back to twice the screen when the area has no size.
  (2) `PageDecoder.Scale` caps a decoded page at 100 million pixels (`MaxPixels`); before, a 24000x24000 picture at
  its own size came back as 1x1 and a 280 MP one took 1.3 GB. Zoomed in without Keep zoom, `Prefetch` does nothing.
  (3) EXIF orientation: `PageDecoder.Orientation` / `Upright` turn WIC-decoded pictures (the Magick path already did);
  `Measure` swaps width and height for orientations 5-8. Tested: 8 orientations against the upright original, the cap on
  100 / 280 / 576 MP files, one decode per page on open (JPG, AVIF, giant folder 1.9 GB → 0.6 GB), page turns unchanged.
  Not tested on screen: zooming a giant picture in the app (tiled drawing past 100 MP is still not built).
- Still open from the list: start-up time, base memory, solid 7z (whole volume in memory, last page waits), AVIF/JXL
  decode speed, the page cache dropped on any size change, more formats (PSD, TGA, DDS, JP2, RAW), EXIF info display,
  Image menu grouping, "Unrated (1 video)" for a comic.
- Start-up (item 4): the reader log has `start` lines (ms since the process began; `PageDecoder.Mark`). Where the time goes on
  Sean's PC, comic given on the command line: runtime to `OnStartup` 110 ms, to the window constructor 190, layout file read 420
  (about 145 ms of it is WPF's own first use of any control; the app's XAML is about 90), Loaded 540, opening 575, page on screen 750.
  Done: `Warm.cs` reads and decodes the first page of the given picture / archive on a background thread while the window is
  built (takes 45 ms, nothing kept), `ExplorerMenu.Sync` runs off the UI thread, `PublishReadyToRun` in the .csproj (+8 MB).
  Result: page on screen 750 → 650-665 ms, window 605 → 540-555 ms (HoneyView: 250 ms). The rest is spread thin (WPF start,
  window layout, list build); getting much lower means building the playlist panel and controls lazily.
- More picture types (item 9): `Volumes.ImageExtensions` now also has PSD/PSB, TGA, DDS, JP2/J2K, JXR/WDP/HDP, ICO, PCX,
  PPM/PGM/PNM, QOI and camera raw (`RawExtensions`: DNG CR2 CR3 CRW NEF NRW ARW SR2 ORF RW2 PEF RAF). All through Magick.NET
  except ICO/JXR (WIC). `PageDecoder.Hint` tells Magick the format from the file name for TGA (no signature) and raw files.
  Windows default-apps registration stays on `CommonImageExtensions`; the Explorer menu covers all. Tested in the app with
  generated files of every type except camera raw (no sample files; untested). JPEG 2000 is slow (about 0.65 s a page).
- Group count label (item 12): "(1 comic)" / "(N comics)" for groups of comics, "(N items)" for mixed (`PlaylistView.CountLabel`).
- Resize / fullscreen (item 8): when only the reader size changes, the pages decoded for the old size are kept in
  `_stalePages` and shown at once (WPF scales them) until the page is decoded again. A turn 250 ms after a resize: 6 ms, was
  160-180 ms (AVIF pages). `Relayout` no longer clears the cache itself; `PageTask` does when the decode size changes.
- Image menu (item 11): three headed groups, VIEW (layout, fit, Zoom submenu), PICTURE, THIS PAGE. Not looked at on screen.
- Image information (item 10): `PhotoInfo.cs` reads EXIF with Magick (ping only): camera, lens, date, exposure, flash,
  software, GPS place and altitude. `ShowPageInfo` is now a small window (text can be selected, Copy, "Show on a map" opens
  openstreetmap.org in the browser). Reader tested on a generated JPEG; the window itself was not looked at on screen.
- Slow formats (item 7): Magick-decoded pages are reduced by WPF (`TransformedBitmap`) instead of `image.Resize` (60-80 ms
  saved a page), an sRGB profile is not converted again, and when a page takes over 40 ms (`_decodeMs`) `Prefetch` goes 8 ahead.
  Held-key turning: AVIF 16 → 30 pages/s, JPEG XL 13 → 39; longest stall 240 → about 100 ms.
- Solid 7z (item 6): SharpCompress unpacks LZMA at 29 MB/s (measured alone), so the 9.6 s wait for the last page of a 290 MB
  solid archive cannot be cut in our code. Added: "Unpacking the archive: N%" while a far page is waited for
  (`ArchiveBook.Unpacking`, `ShowUnpacking`). Faster would need a native 7-Zip library shipped with the app: asked Sean.
- Memory (item 5): of about 150 MB with one picture, .NET itself uses under 10; the rest is WPF / Direct3D (about 50 when the
  window shows), codecs, and the video engine (20). Done: a picture-only start no longer starts mpv until a video or address
  is opened (`StartBackgroundWork` still runs after 1.5 s); `PageDecoder.Detachable` lets a decoded BitmapImage drop its
  file bytes (every cached page kept its whole file: giant-picture folder 800 → 410 MB); `PageDecoder.Tidy` collects in the
  background after 300 MB of decoding and thoroughly 2 s after the last page turn. One picture 148 → 128 MB; JPEG XL book
  after fast turning falls back to about 230 MB within 20 s (stayed near 700 before). Peaks while turning slow formats fast
  are still about 1 GB. `start` log lines now also show private / .NET memory.
- Solid archives, native (2026-12-25, Sean approved shipping 7-Zip's library): NuGet SevenZipExtractor 1.0.19 brings
  x64\\7z.dll (7-Zip 24.07). `ArchiveBook.UnpackSolidNative` unpacks the whole archive to
  %TEMP%\\TierPlayer-unpack\\<id> (the wrapper only writes files and keeps them open until the end), reads the pages into
  memory and deletes the folder; SharpCompress runs alongside so the first pages come at once, and stops when the native
  pass is through (or carries on if it fails). 290 MB solid 7z: last page after 1.2 s, was 9.6 s. Folders older than 12 h
  left by a crash are removed on the next unpack. Not tested: solid RAR, password-protected solid archives (they fall
  back to SharpCompress if 7z.dll refuses). A newer 7z.dll can replace the packaged one.
- Measuring tip: keys posted with PostMessage reach the reader only while the test window is the active window.

## Moving pictures (2026-12-26, branch claude/project-thread-d70est, from pxppyw)
- Before, Magick decoded every frame before playback and stopped at 400 MB: a 20 s 1280x720 GIF started after about 10 s and
  looped at 5.7 s, and animated PNG never moved (Magick reads only its first picture).
- Now `AnimatedPages.Open` gives a `FrameReader` that reads one frame at a time: `GifFrames` (own LZW reader), `WebpFrames`
  (each ANMF chunk as a still WebP through Magick), `PngFrames` (each frame as a plain PNG through WIC), `AvifFrames` (ffmpeg.exe
  piping raw frames; the temp copy has its `meta` box renamed, or ffmpeg takes the still picture instead of the animation).
  `AllFrames` is the old way, kept for AVIF with transparency or without ffmpeg.
- `AnimationPlayer` reads 2-6 frames ahead on its own thread and reduces them to the shown size; `ReaderView.Animate` shows them
  against a clock (late frames are dropped, slow reading slows playback) and pauses while hidden or minimized.
- Measured (Release, the app): moving within 0.1 s of the first picture for GIF; 720p GIF about 12% of one core and 245 MB, 1080p 25 fps GIF
  (52 MB) 60-90% and 385-440 MB. Frames compared equal to Magick / ffmpeg for GIF (all disposals, interlaced), WebP, APNG, AVIF.
- Tested: cut-off GIF / PNG, moving pages in a .cbz with page turns, minimized, no ffmpeg or temp file left after closing. Not tested: AVIF with
  transparency, and files from the wild. Unchanged: vertical scroll shows the first frame, a spread animates one page, no pause or stepping.

## Watching a folder of pictures (2026-12-27, branch claude/project-thread-nfi7he)
Sean uses the app as the default image viewer and watches a folder while ComfyUI fills it. The folder stays one item (one rating).
- `PlaylistView.Pages.cs`: a folder volume's row has an arrow (→ / ← too) that lists its pictures under it (`Row.Page`, columns through
  `PageFile.Cell`); double-click / Enter opens that picture (`PageRequested` → `OpenPage`), the shown one is marked (`MarkPage`). A picture
  opened from Explorer opens its folder's list by itself. Del / Shift+Del on picture rows mean those files (Shift+Del asks, Recycle Bin),
  never the folder. The pictures follow the clicked column and direction (#, name, size, modified,
  created, type; reading order for columns a picture has no value in: `PageFile.SortValue`). Turning pages stays in reading order.
  Enter on a picked picture row wins over the reader's fullscreen Enter unless that picture is already shown (`OtherPagePicked`).
- `WrapPages` (MainWindow.ReadEnd.cs): past either end of a picture folder with no other item to go to, the reader goes around, both ways;
  archives only while the list repeats. Fixed with it: `ShowVolume` read `_openAtEnd` after its first await, when the caller had already
  cleared it, so going back to the previous volume always opened page 1 instead of the last page.
- `FolderWatch.cs` + `MainWindow.Live.cs`: FileSystemWatcher on the opened folders. A path is reported once it had no change for 300 ms and
  opens without a writer. New videos/archives/picture folders join the list, deleted and renamed ones leave it, pictures join the volume
  being read (`RefreshPages` keeps the picture shown). `MediaItem.KeySize`: a growing folder keeps its database key until the next opening,
  when `NoteVolumes` moves the rating to the new key by path. Items taken out by hand stay out (`Library.TakenOut`).
- Tested with generated files (dev build): add, half-written, burst of 25, delete, rename, moved-in folder, lone picture that gets company,
  1 page / 2 pages / vertical scroll, rating after growth. The wheel itself was not (keys run the same `ScreenStep`), nor network drives.

## One tier for identical copies (2026-12-28, branch claude/project-thread-aqm5a5)
- **Shared tier** (`Library.Shared.cs`): files with one `v1:` fingerprint have one tier in all libraries (tags stay per copy; picture folders `d1:`
  are left out, their fingerprint changes as they grow). `Rate` calls `ShareTier`: copies here change at once, `CentralDb.SharedTiers`
  keeps the decision (also a clear) and the paths that have it; other libraries follow in `ApplyFingerprints` → `FollowShared`. A path
  already in line that differs again was changed by another program and counts as the newer decision. Undo puts back each copy's own tier.
- Copies that had different tiers before this keep them (nothing is chosen for the user, and opening a library no longer flips the central
  tier); the next rating of any of them goes to all. `TierHistory` notes a replaced one as `copy`.
- Tested: checks on a scratch library (hard links, plain copies, closed libraries, clear, undo/redo, old conflicts, renames) and end to
  end in a dev build with picture albums. Not tested: network drives, very large libraries.

## Release readiness (2027-01-02)
- Keys: tag search keys (TMDB, Rule34 user id + key, StashDB) moved from settings.json to the Credential Manager
  (`SiteKeys.cs`, targets `TierPlayer:tags:*`; AI keys were already there as `TierPlayer:ai:*`). `SiteKeys.MoveOld` runs when settings load:
  a key leaves the file only after it was read back; `.bak` and the old `%APPDATA%\TierViewer` copies are cleaned too. Debug builds with
  `TIERP_DATA_DIR` use `TierPlayer-test:*`.
- `AppInfo.LeaveStartFolder` (first line of OnStartup): file names on the command line are made absolute, then the current folder becomes the
  app's own, so a program planted beside a downloaded video is never started. Use `AppInfo.Args`, not `Environment.GetCommandLineArgs`.
- `MagickSafe.Ready()` before any use of Magick: only the reader's picture types are allowed (no SVG, MVG, MSL, PDF...). A new picture type has to
  be added there as well as in `Volumes`.
- `ArchiveBook.MaxPage` (512 MB): a page that unpacks to more is refused.
- Preferences: a row that hides by itself must be wrapped with `Own(...)`; paging and search reset the visibility of direct children. Adult
  site names, key boxes and the gallery option show only while "sources for adult content" is ticked.
- Licenses: `licenses/` plus texts collected by `tools/build-installer.ps1` go to `<app>\licenses`. Update the versions in
  `THIRD-PARTY-NOTICES.txt` whenever libmpv, ffmpeg or 7z.dll change.
- Before each release: `dotnet list src/TierViewer package --vulnerable --include-transitive`, refresh `lib/` with the get-*.ps1 scripts
  (delete ffmpeg.exe first, or it is kept).
- `README.md` / `README.ko.md` are the public download page; `GUIDE-ko.html` matches the English guide again.
- Installer: until 2027-01-01 the uninstaller deleted all of `%LOCALAPPDATA%\TierPlayer\tools`, Faster-Whisper-XXL included. Now only the
  tools the app fetched go. `UninstallLogMode=overwrite` is needed for updates: by default Inno appends to the old log and the old rule lives on
  (checked with a dummy installer). New subfolders in the package must be added to `[Dirs]`.
- Install test (2027-01-02, silent, into a folder with a space in its name): install, start, play a video, uninstall all fine; library, settings
  and Faster-Whisper stayed. Testing from the Claude app's shell is only half isolated: the registry, settings.json and library.json are private
  copies, but Start menu shortcuts and `%APPDATA%\TierPlayer\backups` are the real ones. Back them up first. Never run an old installer's
  uninstaller on Sean's PC.

## Feedback channels (2027-01-02)
- GitHub issue forms: `.github/ISSUE_TEMPLATE` (bug_report.yml, feature_request.yml, Korean and English in one form). GitHub reads them from main only.
- Google Form in Sean's Google account (made by hand, 2027-01-02): open to anyone with the link, no sign-in, no e-mail collection. Answers are in the form's Responses tab.
- App: Help > Send feedback (`FeedbackWindow.cs`, command `feedback`). It only opens web pages; the app and Windows versions go in the link
  (`version=` is the id of the issue forms' version field, so keep that id). `FormUrl` / `FormVersionField` hold the Google Form's address and its version question; if that question is deleted and made again its number changes.
- Issues are public and the log can hold file names: keep the privacy notes in all three places.

## Untested / known gaps
- Not tested by Claude because the tools can't send these keys: right Ctrl seeks, number pad keys,
  and Num / quick tag. Sean should try them.
- Skip/finish recording and Elo values have not been watched end to end.
- Files with W/L records from before Elo existed show no Elo until their next match.
- Comic reader: slices 1-6 done; RAR page reading untested (see slice 3); slices 7-10 done and installed;
  the plan is a separate thread.

## Backlog / ideas
- Comic reader (image folder = one item, read page by page).
- Per-group column headers under each tier card (from the mockup).
- Info text size setting.
- The "[S] name" prefix stays manual. Sean never answered whether it should follow tier changes.
