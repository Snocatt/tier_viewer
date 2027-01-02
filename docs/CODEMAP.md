# Code map

One row per feature: the files it lives in and the names to look for. Written by hand; no line numbers, so nothing here goes stale
when code moves. A new source file needs a row (or a place in an existing one). Details of each feature are in `docs/HANDOFF.md`.

| Feature | Files | Look for | Notes |
|---|---|---|---|
| Start up, command line, one running copy | `src/TierViewer/App.xaml`, `src/TierViewer/App.xaml.cs`, `src/TierViewer/SingleInstance.cs`, `src/TierViewer/AppInfo.cs`, `src/TierViewer/AssemblyInfo.cs` | `App.OnStartup`, `SingleInstance.Claim`, `AppInfo.Args`, `AppInfo.LeaveStartFolder` | `AppInfo` holds the public name and the data folder |
| First start, privacy or personal mode | `src/TierViewer/Welcome.cs`, `src/TierViewer/Modes.cs` | `Welcome.Show`, `Modes.Decide`, `Modes.Private` | decided once per launch |
| Guided tour (speech bubbles) | `src/TierViewer/MainWindow.Tour.cs` | `StartTour`, `ShowTourStep`, `TourSaw` |  |
| Start screen, open recent, drop, open files and folders | `src/TierViewer/MainWindow.Start.cs`, `src/TierViewer/MainWindow.Opening.cs`, `src/TierViewer/MainWindow.Scan.cs`, `src/TierViewer/OpenChoiceDialog.cs` | `InitStart`, `OpenPathsAsync`, `UseLibrary`, `Window_Drop`, `LoadFingerprints`, `LoadDurations` | folders are scanned off the UI thread |
| Main window, info bar, tier segments | `src/TierViewer/MainWindow.xaml`, `src/TierViewer/MainWindow.xaml.cs` | `UpdateInfo`, `UpdateBadges`, `BuildTierSegments` | the rest of `MainWindow` is in the partial files below |
| Commands, hotkeys, key handling | `src/TierViewer/MainWindow.Commands.cs`, `src/TierViewer/Hotkeys.cs`, `src/TierViewer/MainWindow.Keys.cs` | `RunCommand`, `CommandTable`, `ApplyHotkeys`, `Lookup`, `Window_PreviewKeyDown` | a new command is one line in the command table |
| Command finder and keyboard map (Tab, F1) | `src/TierViewer/ShortcutsWindow.cs` | `CommandRow`, `BuildMap` |  |
| Menu bar and right-click menus | `src/TierViewer/MainWindow.MenuBar.cs`, `src/TierViewer/MainWindow.Menu.cs`, `src/TierViewer/Menus.cs` | `MenuLayout`, `VideoMenuLayout`, `FillPart`, `BuildMenuBar`, `Menus.Item` | every menu is rebuilt when it opens |
| Control bar, seek bar hover, mute, emergency key | `src/TierViewer/MainWindow.Controls.cs`, `src/TierViewer/MainWindow.Activity.cs` | `LayoutControlBar`, `SetupSeekHover`, `Panic`, `SetActivity` |  |
| Playback order: next, previous, random, repeat, play only chosen groups | `src/TierViewer/MainWindow.Playback.cs` | `Play`, `Step`, `NextInOrder`, `RandomJump`, `Advance`, `Playable` | scope itself is in the playlist |
| mpv player engine | `src/TierViewer/Mpv.cs`, `src/TierViewer/MainWindow.Player.cs`, `src/TierViewer/MainWindow.Keys.cs` | `Mpv.Command`, `Mpv.EventLoop`, `OnMpvProperty`, `ResetSettings`, `StartMpv` |  |
| Subtitle and sound timing, screenshot, A-B loop | `src/TierViewer/MainWindow.Basics.cs` | `SetDelay`, `Screenshot`, `AbLoop` |  |
| Audio, video and subtitle tracks, aspect, zoom, rotation | `src/TierViewer/MainWindow.Tracks.cs` | `AddPictureItems`, `NextTrack`, `LoadSubtitle`, `NextAspect`, `RotateBy` |  |
| Fullscreen controls and hidden mouse pointer | `src/TierViewer/MainWindow.Fullscreen.cs`, `src/TierViewer/FullscreenOverlay.cs`, `src/TierViewer/VideoCursor.cs` | `CreateOverlay`, `OverlayTick`, `SetVideoCursorHidden` | an own window, because nothing can draw over the video |
| Window place, last state, dragging the window | `src/TierViewer/MainWindow.State.cs`, `src/TierViewer/WindowPlacement.cs`, `src/TierViewer/WindowDrag.cs` | `SaveLastState`, `RestorePanelState`, `ReopenLast`, `WindowPlacement.Apply` |  |
| Playlist panel or separate window | `src/TierViewer/MainWindow.Panel.cs` | `Detach`, `Attach`, `SetPanelVisible` |  |
| Playlist rows, tier, folder and tag views, scope | `src/TierViewer/PlaylistView.xaml`, `src/TierViewer/PlaylistView.xaml.cs` | `RebuildRows`, `MakeGroups`, `SortedItems`, `ShowCurrent` |  |
| Playlist columns, sorting, column chooser | `src/TierViewer/PlaylistColumns.cs`, `src/TierViewer/PlaylistView.Columns.cs`, `src/TierViewer/ColumnsWindow.cs`, `src/TierViewer/ColumnSort.cs`, `src/TierViewer/PlaylistView.SortKey.cs` | `ColumnDef`, `AddColumnItems`, `ToggleColumn`, `SortBy`, `ShowSortMenu` | a new column goes into the registry in `PlaylistColumns` |
| Search words and filter rules | `src/TierViewer/PlaylistView.Search.cs`, `src/TierViewer/PlaylistView.Filters.cs`, `src/TierViewer/PlaylistView.FilterPopups.cs` | `WordMatches`, `BuildFilterChips`, `NumberFilter`, `TickFilter` |  |
| Filters menu, collections, actions on matching files | `src/TierViewer/MainWindow.Filters.cs` | `ShowFilterMenu`, `ShowCollections`, `SaveCollection` |  |
| Playlist grouping by any column, saved views | `src/TierViewer/PlaylistView.Groups.cs` | `AddGroupingItems`, `SaveViewAs`, `SetView`, `Summary` |  |
| Playlist right-click menus | `src/TierViewer/PlaylistView.Menus.cs` | `BuildFileMenu`, `BuildGroupMenu`, `BuildListMenu` |  |
| Playlist selection and drag box | `src/TierViewer/PlaylistView.Selection.cs` | `BeginPress`, `UpdateBox`, `UpdateHeaderText` |  |
| Playlist: series lines, pictures under a folder, cover on hover | `src/TierViewer/PlaylistView.Series.cs`, `src/TierViewer/PlaylistView.Pages.cs`, `src/TierViewer/PlaylistView.Covers.cs` | `AddItemRows`, `BuildSeriesMenu`, `BuildPageMenu`, `ShowCover` |  |
| Rating, tags, undo and redo, library items | `src/TierViewer/Library.cs`, `src/TierViewer/MediaItem.cs` | `Rate`, `AddTags`, `ToggleTag`, `UndoCore`, `RedoCore`, `DoMove` |  |
| Ratings file of a folder (.tags.json) | `src/TierViewer/TagDb.cs` | `TagDb.Load`, `TagDb.Save`, `TagDb.GetOrCreate`, `StoreFile` | a key is file name and size; written as .tmp, .bak, rename |
| Central database: fingerprints, play counts, Elo, tier history | `src/TierViewer/CentralDb.cs`, `src/TierViewer/Fingerprint.cs` | `CentralDb.Load`, `SaveIfChanged`, `AddWatch`, `AddMatch`, `RecordTier`, `Fingerprint.Compute` |  |
| One tier for identical copies, duplicates | `src/TierViewer/Library.Shared.cs`, `src/TierViewer/DuplicatesWindow.cs` | `ShareTier`, `ApplyFingerprints`, `FindGroups`, `RecycleChecked` |  |
| Backups and restore, crash log | `src/TierViewer/Backups.cs`, `src/TierViewer/Crash.cs` | `Backups.Make`, `Backups.Restore`, `Backups.MaybeDaily`, `Crash.Log` |  |
| Settings file, tiers and quick-tag keys, secret keys | `src/TierViewer/Settings.cs`, `src/TierViewer/Config.cs`, `src/TierViewer/SiteKeys.cs` | `Settings.Load`, `Settings.Save`, `BuildTiers`, `SiteKeys.MoveOld` | keys live in the Windows Credential Manager |
| Preferences window | `src/TierViewer/PreferencesWindow.cs`, `src/TierViewer/PreferencesWindow.General.cs`, `src/TierViewer/PreferencesWindow.Subtitles.cs`, `src/TierViewer/PreferencesWindow.Tiers.cs`, `src/TierViewer/PreferencesWindow.Tags.cs`, `src/TierViewer/PreferencesWindow.Ai.cs`, `src/TierViewer/PreferencesWindow.Data.cs` | `AddPage`, `Filter`, `BuildGeneral`, `BuildTiers`, `BuildTags`, `BuildAi`, `BuildData` | one file per page group |
| Translations (English, Korean) | `src/TierViewer/Loc.cs`, `src/TierViewer/Lang/ko.json` | `L.T`, `L.F` | new text: `L.T` in C#, `local:T` in XAML, Korean in ko.json in the same commit |
| Look of the app, shared controls, small dialogs, About | `src/TierViewer/Theme.cs`, `src/TierViewer/Ui.cs`, `src/TierViewer/Dialogs.cs`, `src/TierViewer/AboutWindow.cs` | `Theme.TierBrush`, `Ui.Dress`, `Dialogs.AskText`, `AskPassword` |  |
| Folder reorganizer, renaming with the tier | `src/TierViewer/Library.Folders.cs`, `src/TierViewer/FolderReorganizeWindow.cs`, `src/TierViewer/RenameWindow.cs` | `PlanFolders`, `RunFolders`, `UndoFolders` |  |
| Info area and tag chips | `src/TierViewer/MainWindow.Info.cs` | `UpdateTagChips`, `UpdateFileStats`, `PromptTag` |  |
| Tag box, tag manager, folder names to tags | `src/TierViewer/TagBox.cs`, `src/TierViewer/TagManagerWindow.cs`, `src/TierViewer/FolderTagsWindow.cs` | `SplitTyped`, `TagManagerWindow.Merge` |  |
| Similar tag clean-up | `src/TierViewer/TagCleanup.cs`, `src/TierViewer/TagClusters.cs`, `src/TierViewer/TagCleanupWindow.cs`, `src/TierViewer/TagCleanupAi.cs` | `TagClusters.Find`, `TagCleanupAi.FindAsync` |  |
| Online tag search for videos | `src/TierViewer/TagLookup.cs`, `src/TierViewer/TagSearchWindow.cs`, `src/TierViewer/PoliteHttp.cs` | `ITagProvider`, `SearchAsync`, `TagSearchWindow.Search`, `PoliteHttp.For` |  |
| AI services, AI tag sorting and suggestions | `src/TierViewer/Ai.cs`, `src/TierViewer/TagAiWindow.cs`, `src/TierViewer/TagSuggestWindow.cs` | `ChatAsync`, `Ai.ProviderFor`, `FindFromNames`, `FindSpread` |  |
| Unrated only, skim, group jumps, tier steps, quick tag pick | `src/TierViewer/MainWindow.Modes.cs` | `SetUnratedOnly`, `SkimTick`, `JumpInGroup`, `StepTier`, `StartTagPick` |  |
| Favourite moments on the seek bar | `src/TierViewer/MainWindow.Moments.cs` | `AddMoment`, `DrawMoments`, `ShowMomentPreview` |  |
| Watch statistics, dashboard, tier history, recent changes | `src/TierViewer/MainWindow.Stats.cs`, `src/TierViewer/StatsWindow.cs`, `src/TierViewer/DashboardWindow.cs`, `src/TierViewer/TierHistoryWindow.cs`, `src/TierViewer/HistoryWindow.cs` | `TrackWatching`, `FlushWatch`, `ShowStats` |  |
| Arena (tournaments) | `src/TierViewer/Tournament.cs`, `src/TierViewer/TournamentWindow.cs`, `src/TierViewer/ArenaPickWindow.cs`, `src/TierViewer/ComicArena.cs` | `Tournament.Pick`, `Suggest`, `ShowMatch`, `ShowResult` | never changes tiers by itself |
| Trophy Room, tier list picture, cover board | `src/TierViewer/TrophyRoomWindow.cs`, `src/TierViewer/TierListImage.cs`, `src/TierViewer/CoverBoardWindow.cs` | `FamePage`, `TierListImage.Save`, `SavePicture` |  |
| Insight home screen and cards | `src/TierViewer/Insight.cs`, `src/TierViewer/Insight.Reading.cs`, `src/TierViewer/MainWindow.Insight.cs`, `src/TierViewer/CardPreview.cs` | `Insight.Build`, `ShowHome`, `InsightGroups`, `CardPreview.Start` |  |
| Windows thumbnails and play times | `src/TierViewer/ShellThumb.cs`, `src/TierViewer/ShellDuration.cs` | `ShellThumb.Get`, `ShellDuration.Read` |  |
| AI subtitles: hearing, translation, files | `src/TierViewer/Whisper.cs`, `src/TierViewer/SubtitleJob.cs`, `src/TierViewer/Subtitles.cs`, `src/TierViewer/SubtitleInfo.cs`, `src/TierViewer/GpuStatus.cs` | `TranscribeAsync`, `SubtitleJob.RunAsync`, `TranslateBatchAsync`, `SidecarFiles`, `GpuStatus.Read` |  |
| AI subtitles: queue, background worker, tray, helper window | `src/TierViewer/SubtitleQueue.cs`, `src/TierViewer/SubtitleTray.cs`, `src/TierViewer/SubtitleQueueWindow.cs`, `src/TierViewer/MainWindow.Subtitles.cs` | `RunWorker`, `QueueSubtitles`, `ShowSubtitleHelper` | the worker is a separate process |
| Online videos: addresses, yt-dlp, quality, downloads | `src/TierViewer/OnlineVideo.cs`, `src/TierViewer/OnlineTools.cs`, `src/TierViewer/MainWindow.Online.cs`, `src/TierViewer/MainWindow.Quality.cs`, `src/TierViewer/Downloads.cs` | `OpenAddress`, `YtDlp`, `OnlineTools.Offer`, `SwitchQuality`, `Downloads.Save` |  |
| Streaming Center, accounts, YouTube sign-in | `src/TierViewer/StreamingCenter.cs`, `src/TierViewer/StreamingAccounts.cs`, `src/TierViewer/YouTubeSignIn.cs` | `FillSections`, `FirefoxProfiles`, `AddAccount` |  |
| Comic volumes: folders and archives | `src/TierViewer/Volumes.cs`, `src/TierViewer/ArchiveBook.cs`, `src/TierViewer/FolderUnits.cs`, `src/TierViewer/MainWindow.Units.cs` | `IsVolumeFolder`, `FolderFingerprint`, `ArchiveBook.Open`, `UnpackSolid`, `UnitFollows`, `ChangeUnit` |  |
| Picture and comic reader | `src/TierViewer/ReaderView.cs`, `src/TierViewer/ReaderModes.cs`, `src/TierViewer/MainWindow.Viewer.cs` | `ShowVolume`, `ShowPage`, `TurnPage`, `ShowPaged`, `ShowStrip`, `Prefetch`, `SetZoom` |  |
| Reading picture files, camera raw, EXIF | `src/TierViewer/PageDecoder.cs`, `src/TierViewer/MagickSafe.cs`, `src/TierViewer/PhotoInfo.cs`, `src/TierViewer/Warm.cs` | `PageDecoder.Decode`, `MagickSafe.Ready`, `PhotoInfo.Read` | a new picture type goes into MagickSafe and Volumes |
| Moving pictures (GIF, WebP, APNG, AVIF) | `src/TierViewer/AnimatedPages.cs` | `AnimatedPages.Open`, `LooksAnimated` |  |
| Page grid, page thumbnails, covers | `src/TierViewer/PageGrid.cs`, `src/TierViewer/VolumeThumbs.cs` | `PageGrid.Choose`, `VolumeThumbs.Get`, `VolumeThumbs.Cover` |  |
| Reader: page menu, copy, save, select a part, delete a picture | `src/TierViewer/MainWindow.PageFiles.cs`, `src/TierViewer/MainWindow.Selection.cs` | `ShowReaderMenu`, `CopyPage`, `SaveSelection`, `TrashPage`, `ShowPageInfo` |  |
| Reader: slideshow | `src/TierViewer/MainWindow.Slideshow.cs` | `ToggleSlideshow`, `SlideTick`, `StartAnimation` |  |
| Reader: end of a volume, rate card, favourite pages, reading progress | `src/TierViewer/MainWindow.ReadEnd.cs`, `src/TierViewer/Reading.cs` | `AfterLastPage`, `ShowRateCard`, `ToggleFavouritePage`, `Reading.VolumeNumber` |  |
| Watching a picture folder live | `src/TierViewer/FolderWatch.cs`, `src/TierViewer/MainWindow.Live.cs` | `WatchFolders`, `RefreshPages`, `FilesSettled` |  |
| Comic series | `src/TierViewer/Library.Series.cs`, `src/TierViewer/MainWindow.Series.cs` | `BuildSeries`, `RateSeries`, `SeriesCommand` |  |
| Comic tags from names and info files | `src/TierViewer/ComicTags.cs`, `src/TierViewer/Library.ComicTags.cs`, `src/TierViewer/MainWindow.ComicTags.cs` | `ForVolume`, `FromComicInfo`, `PlanComicTags`, `OfferComicTags` |  |
| Comic tags online, artist search, galleries by number | `src/TierViewer/ComicLookup.cs`, `src/TierViewer/ArtistSearch.cs`, `src/TierViewer/Gallery.cs`, `src/TierViewer/MainWindow.Gallery.cs` | `EHentaiProvider`, `AniListProvider`, `ArtistSearch.Open`, `Gallery.Fetch`, `OpenGallery` |  |
| Explorer right-click menu, default player | `src/TierViewer/ExplorerMenu.cs`, `src/TierViewer/FileAssociations.cs` | `ExplorerMenu.Sync`, `FileAssociations.Register` |  |
| Helper programs end with the app | `src/TierViewer/ChildProcesses.cs` | `ChildProcesses.Tie` |  |
| Send feedback | `src/TierViewer/FeedbackWindow.cs` | `FeedbackWindow.Open` | only opens web pages, sends nothing |
| Build, libraries, install, installer | `src/TierViewer/TierViewer.csproj`, `./tools/get-libmpv.ps1`, `./tools/get-ytdlp.ps1`, `./tools/get-7zip.ps1`, `./tools/install.ps1`, `./tools/reinstall-quiet.ps1`, `./tools/build-installer.ps1`, `./tools/make-brand.ps1`, `./tools/set-ai-ollama.ps1`, `installer/TierPlayer.iss` |  | see "Build and install" and "Release" in `docs/HANDOFF.md` |
| User guide, README, licence texts | `installer/GUIDE.html`, `installer/GUIDE-ko.html`, `README.md`, `README.ko.md`, `THIRD-PARTY-NOTICES.txt` |  | |
