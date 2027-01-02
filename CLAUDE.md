# TierViewer — project instructions

**Start here:** run `dt resume` (one screen: state, next step, what to read). `C:\Tier Viewer\.dt\HANDOFF.md` holds the
details of every feature: grep it and read only the section you need. It is private and not in Git, so use that full path from any
worktree and never copy it into the repository. Without `dt`, read its "Working with Sean" section and the one for your task.

## dev-toolkit (`dt`)
On Sean's PC `dt` is on the PATH (else `C:\AI\DevToolkit\dt.cmd`). Run it from your own worktree.
- Find code: `dt map <words>` (feature to files and lines, from `docs/CODEMAP.md`), `dt find <name>`, `dt ctx <name>`. `dt decisions <words>` before reopening a choice.
- After a verified change, ONE command: `dt finish --title "..." --summary "..." --next "..."`. It builds, writes the status and commits.
  The build is the only automatic check, so try the change in the app first. Add `--trailer "..."` for attribution lines.
- **It does not push.** This repository is public: pushing needs Sean's yes each time. After the yes: the same command with `--push` (branch and PR; it never pushes `main`).
- The title and summary become public with the commit: no personal details. Next steps, status and decisions stay in `C:\Tier Viewer\.dt` (not in Git); add a new decision of Sean's there, in `DECISIONS.md`, as one line.
- A new source file needs a row in `docs/CODEMAP.md`. Update `HANDOFF.md` (in `.dt`) only where a feature's details changed.

## What this is
TierViewer is a standalone Windows video/comic player for **watching and rating at the same time**:
rate each item into a tier (S/A/B/C/D), tag it, play only chosen tiers or tags, and sort files on
disk into tier folders. Planned as free software for public release.
GitHub: https://github.com/Snocatt/tier_viewer · local: `C:\Tier Viewer`

## Reference implementation (read selectively)
The feature set already exists as an mpv Lua script, built and tested first:
- `C:\PC-Tuning\video-sorter\scripts\tier-tagger.lua` (~2,600 lines). This is the behaviour spec.
- `C:\PC-Tuning\video-sorter\script-opts\tier-tagger.conf`: options and user-facing descriptions.
- `C:\PC-Tuning\video-sorter\input.conf`, `install.bat`: mpv setup only.

It's a spec, not code to port line by line. Much of it works around mpv's limits (drawing a
list out of text boxes, fake menus, hit-testing, keep-open tricks). Use real UI controls instead.
**Never read the whole file.** Grep for the function or feature you need and read only that range.

## Features to carry over (the minimum for v1)
- **Library**: open a folder (recursive) or files. Videos are items. A folder of images is a
  *comic*: one item, read page by page.
- **Rating**: keys 1–5 set stars, 0 or ` clears. Tiers are configurable (default
  `5:1_S,4:2_A,3:3_B,2:4_C,1:5_D`; the numeric prefix sorts S first in Explorer and is hidden in
  the UI). An item's tier can also come from the tier folder it sits in.
- **Tags**: quick-tag keys (a s d g h j → action, scenery, people, music, rewatch, edit;
  configurable), `t` adds a free tag, removable tag chips, `u` undo.
- **Playlist panel** with three views: **tiers** (default, S first, then unrated), folders, tags.
  Columns: # | Rating | Name | Time | Size | Modified (user-selectable). Click a title to sort,
  click again to reverse. Playback follows the order shown. Resizable panel or a separate window.
- **Play only selected groups**: double-click a tier/tag header to play only it. Ctrl+click adds
  more groups. Other groups stay visible. n/p, random and end-of-video stay inside the selection.
  Groups can be hidden from the list and shown again.
- **Random mode** (`r`): jump to a random unplayed item, never the current one, with a visible
  indicator. `p` goes back through history.
- **Reorganize** (`R`): move files into tier folders, with a preview, undo, and removal of
  emptied old folders. Optional auto-move after rating (`M`). Folder names → tags (`I`).
- **Right-click menus**, reset player settings (Ctrl+R), filter (`/`), adjustable info text size.
- Playtimes come from Windows (`System.Media.Duration` via the Shell) and are cached.

## Data compatibility (must keep)
The library database is `<library root>/.tags.json`, and existing user data must keep working:
```json
{ "version": 1, "settings": {...},
  "files": { "clip01.mp4|349694": { "tier": "1_S", "tags": ["action"] },
             "dir:<comic folder name lowercased>": { "tier": "...", "tags": [] } },
  "meta":  { "clip01.mp4|349694": 7.96 } }
```
- Keys are `lowercased filename|size in bytes`, so ratings survive moves between folders.
- Write atomically: write `.tmp`, keep a `.bak`, then rename.
- Never write tags or ratings into the media files themselves. That was decided: it changes file
  sizes (breaking keys) and many formats can't store it.

## Tech stack (decide with the user before writing code)
- Recommended: **C# / .NET 8 + WPF + libmpv** (mpv's engine for playback). It starts fast, ships
  small, and gets fewer antivirus false positives than packaged Python. mpv.net is a working
  example of this combination.
- **Licensing is open**: the default libmpv build is GPL, so shipping it makes TierViewer GPL
  (open source). Closed source would need an LGPL libmpv build. Ask the user before choosing.
  Don't present this as legal advice.
- .NET 10 SDK (10.0.405) is installed (the app moved from .NET 8 on 2027-01-02, after its support ended); no Python. Ask before installing anything else, one install at a time.

## How to work (the user cares about token cost)
- Keep context lean. Grep before you read. Read file ranges, not whole files. Don't re-read files
  you just edited. Don't paste large outputs; summarize them.
- Build in small vertical slices: open folder → play → list → rate → save DB → …. Each slice
  must build and run before the next starts.
- For a non-trivial step, propose the plan briefly and wait for approval. For small fixes, just
  do them.
- Verify by actually running the app (screenshots or UI automation where possible) and report
  honestly what was and wasn't tested.
- Git: work on a branch, commit only when the user asks, and never push secrets.
- Code, comments, commit messages and docs are in **English**. Talk to the user in **Korean**:
  concise, plain language, no jargon without a short explanation.

## Environment notes
- Windows 11, PowerShell 5.1, Git Bash. mpv 0.41 is installed at `C:\Program Files\MPV Player\`.
- In the Claude desktop app, writes to `%APPDATA%` / `%LOCALAPPDATA%` go to a private, redirected
  copy that user-launched programs never see. Put anything the user's real apps must read there
  via a script the user runs themselves (as `install.bat` does in the reference project).

## UI text and languages
All new UI text must go through the string system in `src/TierViewer/Loc.cs` (`L.T("area.what", "English")`,
XAML `{local:T key, En=...}`), never a bare string, so the Korean/Japanese translation planned before 1.0 is a
matter of filling `Lang/ko.json` / `Lang/ja.json`. This applies especially to the image/comic viewer.
