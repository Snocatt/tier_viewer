# Downloads yt-dlp.exe (official GitHub release) and deno.exe (official GitHub release) into lib/.
# yt-dlp reads online video pages; YouTube now needs a JavaScript runtime, and Deno is the one
# yt-dlp uses by default. Neither is kept in git.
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
Remove-Item $tmp -Recurse -Force
Write-Host "yt-dlp.exe, deno.exe -> $lib"
