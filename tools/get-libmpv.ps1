# Downloads libmpv-2.dll (latest shinchiro x86_64 build) into lib/.
# The DLL is ~120 MB, so it is not kept in git.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$lib = Join-Path $root 'lib'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("libmpv-" + [guid]::NewGuid())
New-Item -ItemType Directory -Force $lib, $tmp | Out-Null

$release = Invoke-RestMethod https://api.github.com/repos/shinchiro/mpv-winbuild-cmake/releases/latest
$asset = $release.assets | Where-Object { $_.name -like 'mpv-dev-x86_64-2*.7z' } | Select-Object -First 1
if (-not $asset) { throw "No mpv-dev-x86_64 asset in release $($release.tag_name)" }

Write-Host "Downloading $($asset.name)..."
$archive = Join-Path $tmp $asset.name
Invoke-WebRequest $asset.browser_download_url -OutFile $archive -UseBasicParsing
tar -xf $archive -C $tmp libmpv-2.dll
Copy-Item (Join-Path $tmp 'libmpv-2.dll') $lib -Force
Remove-Item $tmp -Recurse -Force
Write-Host "libmpv-2.dll -> $lib"
