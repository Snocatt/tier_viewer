# Downloads yt-dlp.exe, deno.exe and ffmpeg.exe (official GitHub releases; ffmpeg from yt-dlp's own builds) into lib/.
# ffmpeg lets downloads join the best video and audio streams (without it: the best single file).
# yt-dlp reads online video pages; YouTube now needs a JavaScript runtime, and Deno is the one
# yt-dlp uses by default. Neither is kept in git.
param([switch]$SkipFfmpeg)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$lib = Join-Path $root 'lib'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ytdlp-" + [guid]::NewGuid())
New-Item -ItemType Directory -Force $lib, $tmp | Out-Null
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

Write-Host "Downloading yt-dlp.exe..."
Invoke-WebRequest https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe -OutFile (Join-Path $lib 'yt-dlp.exe') -UseBasicParsing

Write-Host "Downloading deno..."
$zip = Join-Path $tmp 'deno.zip'
Invoke-WebRequest https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip -OutFile $zip -UseBasicParsing
Expand-Archive $zip -DestinationPath $tmp -Force
Copy-Item (Join-Path $tmp 'deno.exe') $lib -Force

if (-not $SkipFfmpeg -and -not (Test-Path (Join-Path $lib 'ffmpeg.exe'))) {
    Write-Host "Downloading ffmpeg (yt-dlp's build)..."
    $zip = Join-Path $tmp 'ffmpeg.zip'
    Invoke-WebRequest https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip -OutFile $zip -UseBasicParsing
    Expand-Archive $zip -DestinationPath $tmp -Force
    Get-ChildItem $tmp -Recurse -Include ffmpeg.exe | Copy-Item -Destination $lib -Force
}
Remove-Item $tmp -Recurse -Force
Write-Host "yt-dlp.exe, deno.exe, ffmpeg.exe -> $lib"
