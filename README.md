<p align="center"><img src="assets/brand/logo_wide.png" alt="Tier Player" width="420"></p>

<p align="center"><b>Watch and rate at the same time.</b><br>
A free Windows player that puts your videos and comics into tiers while you watch them.</p>

<p align="center"><a href="https://github.com/Snocatt/tier_viewer/releases"><b>Download</b></a> · <a href="README.ko.md">한국어</a></p>

![Tier Player: the video on the left, the list grouped by tier on the right](docs/images/player.jpg)

## What it does

- **Rate with one key.** Press `5` for S, `4` for A, down to `1` for D while the video plays. Tiers can be renamed, recoloured and extended.
- **Play only what you feel like.** Double-click a tier or a tag, and next, random and autoplay stay inside it.
- **Tag as you go.** Press `T` and type, use quick-tag keys, or look tags up online (movies, TV, anime, manga).
- **Read comics and pictures too.** Folders of images and `.cbz`, `.cbr`, `.cb7`, `.zip`, `.rar` and `.7z` files, with two-page view, vertical scroll and right-to-left reading.
- **Let two videos fight.** Tournaments play two side by side, and you pick the better one.
- **Online videos.** Paste a YouTube or other address and rate it like a file.
- **Your files stay as they are.** Rating and tagging never change or move a media file.

English and Korean. No account, no ads, no usage tracking.

## Install

1. Download the newest `TierPlayer-…-Setup.exe` from [Releases](https://github.com/Snocatt/tier_viewer/releases).
2. Run it. Windows may say "Windows protected your PC", because the installer has no paid signing certificate. Check that the file came from this page, then choose **More info → Run anyway**.
3. Start **Tier Player** and open a folder with `Ctrl`+`O`.

You need 64-bit Windows 10 or 11, and about 1 GB of free disk space. No administrator rights and no other programs are needed. Each release lists the SHA-256 checksum of its installer.

## First keys

| Key | What it does |
|---|---|
| `5` `4` `3` `2` `1` `0` | S, A, B, C, D, clear |
| `A` / `D` | Previous / next |
| `Space` | Play or pause |
| `T` | Add a tag |
| `U` | Undo |
| `R` | Random |
| `/` | Search |
| `Tab` | Find any command |
| `F1` | See and change every shortcut |

The full guide opens from **Help → User guide** in the app.

## Your data and the internet

- Ratings and tags are saved in a small hidden file, `.tags.json`, in the folder you opened. Settings, history and daily backups are in `%APPDATA%\TierPlayer`. Uninstalling leaves both, so nothing is lost if you come back.
- Keys you enter for tag search or AI are stored encrypted in the Windows Credential Manager.
- The app goes online only for what you use: online videos, online tag search, and the AI service you set up (off by default). With online video support installed, the download helper yt-dlp also checks GitHub for its own updates about once a day.

## Problems and ideas

Fill in the [feedback form](https://docs.google.com/forms/d/e/1FAIpQLSf5OKcFi5wzN3RxXZJV4T-GDUMI5Ltz04uHzz1lpvLv0edpzQ/viewform) (no account needed, only the developer reads it) or [open an issue](https://github.com/Snocatt/tier_viewer/issues/new/choose) on GitHub (public). Korean and English are both fine; for a bug, say what you were doing. If the app showed an error, `%APPDATA%\TierPlayer\crash.log` helps. Look through it first, because it can contain file names.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), on Windows.

```powershell
powershell -ExecutionPolicy Bypass -File tools\get-libmpv.ps1
powershell -ExecutionPolicy Bypass -File tools\get-ytdlp.ps1
powershell -ExecutionPolicy Bypass -File tools\get-7zip.ps1
dotnet build src\TierViewer
```

`tools\build-installer.ps1` makes the installer and needs [Inno Setup 6](https://jrsoftware.org/isinfo.php).

## License

[GNU GPL v3](LICENSE.txt). Tier Player stands on [mpv](https://mpv.io), [FFmpeg](https://ffmpeg.org), [yt-dlp](https://github.com/yt-dlp/yt-dlp), [Deno](https://deno.com), [7-Zip](https://www.7-zip.org), [ImageMagick](https://imagemagick.org) and others; see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

This product uses the TMDB API but is not endorsed or certified by TMDB.
