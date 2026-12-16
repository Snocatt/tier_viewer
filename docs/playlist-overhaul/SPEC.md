# Playlist overhaul: columns, sorting, filters, drag selection

Design only (2026-12-16). Implementation is split into the slices at the end; each slice is one small
thread. Read `docs/HANDOFF.md` first. Decisions marked **[D1]..[D8]** wait for Sean; the text describes the
recommended choice.

## 1. What is wrong today (checked in the Debug build, 2026-12-16)

Tested with 8 generated clips in a scratch library, mouse driven by computer-use.

| Area | Code today | What happened in the test |
|---|---|---|
| Header click sort | `PlaylistView.Header_Click` (`GridViewColumnHeader.Click` on the ListView) sets `_sortKey` / `_sortDescending`, `Rebuild()` | Clicking **Time** twice never reversed the rows. The sort code itself (`SortedItems`) is fine: View › Sort by uses the same fields. So the click does not arrive or does not match. Root cause not found by reading; slice 0 starts by logging in `Header_Click`. Suspects: the custom `GridViewColumnHeader` template in `App.xaml` (line ~413), or the ListView's preview mouse handlers. |
| No sort indicator | none | Even when sorted (via the menu) no header shows it. |
| Sort key = header text | `_sortKey` holds the English header ("Win %") and settings store it | Breaks as soon as headers are translated. |
| Column chooser | header right-click → flat checklist (`AddColumnItems`), also View › Columns | Works, but nobody finds it; no order control, no reset, flat list of 16. |
| Column order | `GridView` allows header drag by default | Order is never saved (`SaveState` stores widths + hidden only). |
| Drag selection box | `Marquee.cs` adorner + `List_PreviewMouseMove` (commit eb64bbd) | No box appeared and no range got selected. Selected rows are also nearly invisible: `ItemRowStyle` only changes the border to `#3E4A5E`. |
| Filters | search words (`PlaylistView.Search.cs`), F menu presets, collections (w) | Powerful but hidden in a tooltip; the active filter is only the text in the box; rule words are a fixed regex list separate from the columns. |

## 2. Column model (the base for everything else)

Replace the 17 hand-written `GridViewColumn`s and the three parallel lists (XAML, `SortedItems` switch,
`RuleValue` switch, `SortKeys`) with one registry.

```csharp
// PlaylistColumns.cs
sealed record ColumnDef(
    string Id,                // stable, lowercase, never translated: "time", "winrate"
    string En,                // header text; shown through L.T("col." + Id, En)
    string Group,             // chooser section: file | rating | watching | arena | tags | online
    double Width,
    bool Default,             // visible in a fresh install
    Func<MediaItem, IComparable?> Sort,   // null = no value: always sorted last, both directions
    Func<MediaItem, string> Text,         // cell text ("" for no value)
    bool DescFirst = false,   // first click sorts largest/newest first
    bool Right = false,       // right-aligned (numbers)
    string? Rule = null,      // filter word, e.g. "plays" → plays>=3 (numbers); null = not filterable by rule
    Func<MediaItem, double?>? Number = null, // value for the rule
    string? Template = null); // resource key of a DataTemplate for special cells (number + ▶ marker, tier badge)
```

- `PlaylistColumns.All` lists every definition; `PlaylistColumns.For(library)` adds the dynamic ones
  (section 4, tag categories).
- `PlaylistView` builds `GridViewColumn`s from the registry in code. `Row` no longer needs one `...Text`
  property per column: a cell binds to `Row[colId]` (indexer calling `def.Text(Item)`); `Row.Refresh()`
  raises `Item[]`. Keep the two special templates (# with the ▶ marker, Rating badge) as XAML resources.
- Empty values sort last in both directions (generalises today's special cases for Win %, Finish %, Elo).
  Ties fall back to `Number`.
- **Settings** (`Settings.PlaylistState`): `Columns` = ordered list of visible ids; `ColumnWidths` keyed by
  id; `SortKey` = id. **Migration** in `LoadState`: if `Columns` is empty, build it from the default order
  minus `HiddenColumns`; map old header strings to ids for widths and `SortKey` (table: "#"→number,
  "Rating"→tier, "Name"→name, "Tags"→tags, "Subs"→subs, "Time"→time, "Size"→size, "Modified"→modified,
  "Plays"→plays, "Watched"→watched, "Marks"→marks, "W"→wins, "L"→losses, "Win %"→winrate, "Elo"→elo,
  "Skips"→skips, "Finish %"→finish). Keep reading `HiddenColumns`; stop writing it.
- All header text, menu text and tooltips go through `L.T("col.<id>", En)` / `L.T("list.<what>", En)`.

## 3. Sorting

- Click a header: sort by it. Text columns start A→Z; number and date columns start largest/newest first
  (`DescFirst`), like Explorer **[D1]**. Click the same header again: reverse.
- The sorted header shows ▲ or ▼ after its text and uses the normal text colour instead of muted.
- Sorting stays **inside groups**: tier/folder/tag group order does not change. Playback keeps following the
  order shown (already true: `Playback` reads the built groups).
- The `#` column means list order; clicking it returns to the default.
- View › Sort by and the list's empty-area menu are generated from the registry (visible columns first, then
  "More…" with the rest), with the current one ticked and "Reverse order".
- **One-hand key [D2]**: command `sort` on `o` opens a small numbered list of the visible columns at the
  list (same pattern as collections `w`): digit = sort by it, same digit again = reverse, 0 = list order.
  Rebindable like every command (`CommandTable`).
- Not planned: multi-column sort (Shift+click). Ties already fall back to list order.

## 4. Columns the user can choose

Existing (17): #, Tier, Name, Tags, Subs, Time, Size, Modified, Plays, Watched, Marks, W, L, Win %, Elo,
Skips, Finish %.

New, from data the app already has (no scanning):

| Id | Header | Source | Rule word |
|---|---|---|---|
| lastplayed | Last played | `Usage.LastPlayed` (shown as "3 d ago" / date) | `days` (exists) |
| opens | Opens | `Usage.Opens` | `opens` |
| matches | Matches | Wins + Losses | `matches` |
| tiersince | In tier since | last entry of `TierHistoryOf` | `tierdays` (exists) |
| tiermove | Last move | ↑ / ↓ + days, from the tier history | `up` / `down` (exist) |
| tagcount | Tag count | `Tags.Count` | `tags` |
| folder | Folder | `Library.RelativeFolder` | `folder:<text>` |
| ext | Type | file extension | `ext:<mkv>` |
| created | Created | file creation time | `created` (days) |
| bitrate | Bitrate | size ÷ duration (Mbps) | `mbps` |
| channel | Channel | `Online.Channel` (online items) | plain text search already hits title; add `channel:<text>` |
| path | Path | full path, mainly for a tooltip/copy | none |

New, needing new data:

- **added — Date added [D3]**: local files have no added date today (Insight shows Modified as "added").
  Add `CentralDb` first-seen time per fingerprint/key, written when a file first appears in any library.
  Files already known get their file creation time as a one-time fill. Online items use `OnlineRecord.Added`.
  Rule word `added` (days ago), so "added<7" works and Insight can use it later.
- **resolution — Resolution [D4]**: width × height read through the Windows Shell
  (`System.Video.FrameWidth/FrameHeight`) in the same background pass that reads play times, cached per
  fingerprint in `CentralDb` (not in `.tags.json`; its `meta` stays a plain duration number for
  compatibility). Shown as "1080p" with the exact size in the tooltip; sorts by height. Rule word `res`
  (`res>=1080`). Same pass can store frame rate for a later `fps` column at no extra cost; not shown in v1.
- **Tag category columns [D5]**: one optional column per tag category that exists (`Settings.TagCategories`:
  Actor, Studio, Series, …), id `cat:<name>`, text = that file's tags in the category joined by ", ", sorts by
  the first. Listed in the chooser under "Tags". This is the column type that makes the list read like a
  catalogue (Actor | Studio | Series next to the name).

Not planned: codec/audio columns (need mpv or ffprobe per file), thumbnails in rows.

### Chooser UI

- **Header right-click** (and View › Columns): sections File / Rating / Watching / Arena / Tags / Online with
  ticks; then "Size this column to fit", "Size all columns to fit", "Reset columns", "More columns…".
- **"+" button [D6]** at the right end of the header row (small, muted, tooltip "Add or remove columns")
  opens the same menu, because nobody discovers a header right-click.
- **More columns…** (`ColumnsWindow`, `Ui.Dress`): every column with a tick, in display order; Move up / Move
  down (Alt+↑/↓), Space ticks, width box, Reset, OK/Cancel. Explorer's "Choose details" dialog is the model.
- **Drag a header** to reorder (GridView does this already); the new order is saved. Name can move but not
  be hidden.
- Per-view layouts (different columns for Tiers / Folders / Tags views): not in v1; one layout.
- Streaming list ("Show the streaming videos in the list") uses the same layout; Channel is simply empty for
  local files.

## 5. Filters

Keep the search language and the F menu; make them visible and tie them to the columns.

1. **Rule words come from the registry.** `RuleRx` and `RuleValue` are generated from `ColumnDef.Rule/Number`,
   so every number/date column is filterable the day it is added. Existing words keep working unchanged
   (plays, watched, marks, w, l, win, elo, skips, finish, days, len, size, up, down, tierdays). New text
   rules: `folder:`, `ext:`, `channel:`.
2. **Filter chips** under the search box: each active word becomes a chip ("plays ≥ 3 ✕", "#action ✕",
   "not held ✕"); click ✕ removes that word; the row ends with "Clear" and "Save as collection…". The count
   "23 of 400" stays in the header. The box and chips are two views of the same text, so collections, F
   presets and the Insight cards keep working as they do.
3. **Filter from a column header**: header menu gets "Filter by <column>…": for number/date columns a tiny
   popup (≥ / ≤ / between + value, Enter applies); for Tier, Type and tag-category columns a tick list of the
   values present. The result is written as words into the search box (one source of truth).
4. **Typing help** in the search box: after `#` suggest tags (reuse `TagBox` suggestions); a "?" button at
   the right of the box opens a short cheat-sheet popup built from the registry (replaces the long tooltip).
5. **F menu clean-up**: presets and "do with the N matching files" stay. Add "Edit presets…" only if Sean
   asks; collections (w) already cover saved filters.
6. Not planned: a separate query-builder window **[D7]**. Chips + header filters cover it with less UI.

## 6. Selection and the drag box

Rewrite the mouse selection as one small state machine in `PlaylistView.Selection.cs`; delete `Marquee.cs`.

- **Visible selection first**: selected rows get a clear fill (accent at ~22 % on the panel colour) and a
  2 px accent bar at the left, different from hover (`HoverBrush`) and from the scope tint. The playing row
  keeps its ▶ marker. This alone fixes most of "I can't see what I'm selecting".
- **The box**: drawn on a `Canvas` overlay inside `PlaylistView` (a sibling above the ListView in the same
  Grid cell, `IsHitTestVisible="False"`, clipped to the rows area below the header), not in the adorner
  layer. Fill = accent ~20 %, 1 px accent border, like Explorer.
- **Start**: a left press anywhere in the rows area (on a row or in the empty space below the last row),
  moved past the system drag distance. A plain click still selects one row; double-click still plays.
  Rows cannot be dragged out as files today, so the whole row may start a box **[D8]**.
- **While dragging**: the mouse is captured; every item row whose vertical span touches the box is selected,
  live. Group header rows inside the box are skipped. Works across folded groups (they have no rows).
- **Modifiers**: plain drag replaces the selection; **Ctrl+drag** adds to (toggles against) the selection
  held at the start; **Shift+drag** extends from the anchor row.
- **Auto-scroll**: a 30 ms timer while the pointer is above/below the rows area, speed grows with distance;
  the box's start point is stored in content coordinates (row index + offset) so it stays attached to its
  row while scrolling. Today scrolling only happens on mouse move.
- **Esc** during a drag restores the selection from before the drag. Releasing ends it.
- **Feedback**: the header text shows "5 selected · 34 min · 1.2 GB" while more than one row is selected.
- Virtualization: compute the hit rows from row index and the fixed row height (measure one container),
  not from realized containers, so fast drags over recycled rows stay correct.
- Keyboard (one hand) is unchanged: Shift+↑/↓, Ctrl+A, ←/→ fold with several rows selected.

## 7. Slices for implementation

Each slice builds, runs, is checked in the real app, then committed (HANDOFF rule: commit + reinstall
verified work without asking). All new text through `Loc.cs`. Another thread works on subtitle code:
do not touch `Subtitle*.cs` / `Whisper.cs`; the Subs column only moves into the registry.

| # | Slice | Main files | Done when |
|---|---|---|---|
| 0 | **Sort click fix + indicator.** Find why `Header_Click` has no effect, fix, add ▲/▼ on the sorted header. | PlaylistView.xaml(.cs), App.xaml | Clicking Time twice reverses rows in the app; arrow shown; sort survives restart. |
| 1 | **Visible selection + new drag box** (section 6). | new PlaylistView.Selection.cs, PlaylistView.xaml, remove Marquee.cs | Box visible on drag, live selection, Ctrl/Shift drag, auto-scroll, Esc, "N selected" text; click / double-click / header fold / Ctrl+click scope still work. |
| 2 | **Column registry** (section 2), no visible change. Ids, `Row[col]`, settings migration. | new PlaylistColumns.cs, PlaylistView.*, Settings.cs | Same list as before with an old settings.json; widths, hidden columns and sort carried over; Sort by menu generated. |
| 3 | **Column order + chooser menu.** Save order after header drag; sectioned menu; size to fit; reset; "+" button. | PlaylistView.*, PlaylistView.Menus.cs | Order survives restart; "+" and right-click show the same menu. |
| 4 | **More columns… dialog.** | new ColumnsWindow.cs | Tick, move, reset work by keyboard and mouse. |
| 5 | **New columns from existing data** (first table in section 4) + their rule words. | PlaylistColumns.cs, PlaylistView.Search.cs | Each column shows, sorts, and its rule filters. |
| 6 | **Tag category columns.** | PlaylistColumns.cs | Actor/Studio/… columns appear in the chooser for existing categories; update after a category rename. |
| 7 | **Date added** (CentralDb first-seen + one-time fill). | CentralDb.cs, Library.cs, PlaylistColumns.cs | New files get today; `added<7` works. |
| 8 | **Resolution** (Shell read in the play-time pass, CentralDb cache). | MainWindow.Opening.cs, CentralDb.cs | Column fills in the background; `res>=1080` works; no re-read on next open. |
| 9 | **Rules from the registry + filter chips.** | PlaylistView.Search.cs, PlaylistView.xaml(.cs) | Old words unchanged (test each); chips mirror the box; ✕ removes a word. |
| 10 | **Header filter popup + search help.** | PlaylistView.Menus.cs, small popup class | "Filter by Elo…" writes `elo>=1550`; tier/tag tick lists; `#` suggests tags. |
| 11 | **Sort key `o`** + GUIDE.html / HANDOFF update. | MainWindow.Commands.cs, PlaylistView | `o`, digit sorts; shown in F1 list. |

Order: 0 and 1 first (the two things that are broken). 2 must come before 3–10. 5–8 and 9–10 are
independent of each other after 2. Slices 0–1 fit one thread; 2–4 one thread; 5–8 one; 9–11 one.

## 7b. Database features added by Sean (2026-12-16)

All four sit on the column registry (slice 2) and use data the app already records.

### Group by any column (slice 12)
- Today `_view` is tiers / folders / tags. Generalise: a `ColumnDef` may carry
  `Func<MediaItem, IEnumerable<(string id, string label, IComparable order)>>? Groups`. Tiers, folders and tags
  become three such groupings (tags and tag-category columns yield several groups per item, as tags do now).
- Groupable in v1: tier, folder, tags, each tag category, resolution (2160p / 1080p / 720p / lower / unknown),
  type, channel, added (month), last played (this week / this month / 3 months / older / never), tier since (month).
- UI: the three tabs stay as they are (v still cycles them); a fourth "More ▾" tab lists the other groupings and
  shows the chosen one's name. Header menu gets "Group by this column" where the column is groupable.
- Group ids must stay unique and stable (`<colId>:<value>`) because scope (play only these groups), hidden
  groups and folded groups are keyed by id. Changing the grouping clears scope, as changing the view does now.
- Double-click / Ctrl+click on a group header, tier chips, n/p and random inside the scope work unchanged.

### Group summaries (slice 13)
- The group header row shows, after the count, muted: total time · total size, and when present in the group:
  average Elo, average finish %. Example: `S (42 videos) · 31 h · 212 GB · Elo 1584 · finish 71 %`.
- Computed in `Rebuild` from the items shown (after the filter). Which numbers appear is fixed in v1 (no
  per-user choice); narrow panels drop from the right.
- The list header text shows the same totals for the whole filtered list in its tooltip.

### Computed columns (slice 14)
| Id | Header | Meaning | Rule word |
|---|---|---|---|
| eloedge | Elo vs tier | file's Elo minus the average Elo of its tier (needs 3+ matches; else empty). Positive = better than its tier (promotion candidate), negative = overrated. | `edge` |
| value | Watch / GB | hours watched per GB on disk. Low + large size = clean-up candidate. | `value` |
| trend | Trend | seconds watched in the last 30 days vs the 30 before (`CentralDb.Daily`): ↑ / ↓ / – and the last-30 minutes. | `trend` (last-30 minutes) |
- Tier averages are computed once per `Rebuild` burst (cache beside `_groupCache`), not per cell.
- Hidden by default; listed under "Watching" / "Arena" in the chooser.

### Saved views (slice 15)
- A view = name + visible columns with order and widths + sort + grouping + filter text.
  `Settings.Views` (list). Collections (`Settings.Filters`) stay as they are: a collection is filter-only, a
  view is the whole layout; the collections list (w) shows views in a second section so one key reaches both.
- "Save this view…" in the "+" column menu and in View; applying a view replaces columns, sort, grouping and
  filter in one step; "Back to my default view" restores the layout from before the first view was applied.
- Three starter views offered once (not forced): Clean-up (size, last played, finish %, watch / GB),
  Arena (Elo, W, L, win %, Elo vs tier), Catalogue (tag-category columns, resolution, added).
- Keys: in the w list, digits pick; views continue the numbering after the collections.

Slices added to the table in section 7:

| # | Slice | Main files | Done when |
|---|---|---|---|
| 12 | **Group by any column.** | PlaylistView.xaml(.cs), PlaylistColumns.cs | Group by resolution / actor / added month works; scope, hide, fold, n/p stay inside groups; tabs + v unchanged. |
| 13 | **Group summaries.** | PlaylistView.xaml(.cs) | Header rows show totals and averages for the rows shown; follow the filter. |
| 14 | **Computed columns.** | PlaylistColumns.cs, PlaylistView.Search.cs | Three columns show, sort, and filter by rule. |
| 15 | **Saved views.** | Settings.cs, PlaylistView.*, MainWindow.Filters.cs | Save, apply by key, restore default; survives restart. |

12 needs slices 5–8 for its groupings (resolution, added) but can start with the existing columns. 15 comes last
(it stores everything the other slices add).

## 8. Decisions for Sean

Sean (2026-12-16): go ahead with the recommended design, plus section 7b. D1–D8 are taken as recommended.

- **D1** Number/date columns sort largest/newest first on the first click (text A→Z). Recommended: yes.
- **D2** One-hand sort key `o` (numbered list). Recommended: yes.
- **D3** Real "Date added" (remembered from now on; older files use their creation date). Recommended: yes.
- **D4** Resolution column, read once per file in the background and cached. Recommended: yes.
- **D5** Tag category columns (Actor, Studio, Series…). Recommended: yes.
- **D6** Visible "+" button at the end of the header row for add/remove columns. Recommended: yes.
- **D7** No separate filter-builder window; chips + header filters instead. Recommended: as written.
- **D8** A drag anywhere on the rows draws the selection box (no dragging files out of the list for now).
  Recommended: yes.
