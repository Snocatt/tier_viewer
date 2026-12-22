# Builds the Tier Player installer: dist\TierPlayer-<version>-Setup.exe
# Needs Inno Setup 6 (winget install JRSoftware.InnoSetup) and lib\ filled by get-libmpv.ps1 and get-ytdlp.ps1.
# The app is published self-contained, so the person installing needs nothing else.
# Only build output and files from the repo go in: no settings, keys or libraries from this PC.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$app = Join-Path $root 'dist\app'

foreach ($f in 'libmpv-2.dll', 'yt-dlp.exe', 'deno.exe', 'ffmpeg.exe') {
    if (-not (Test-Path (Join-Path $root "lib\$f"))) { throw "lib\$f is missing (run tools/get-libmpv.ps1 / get-ytdlp.ps1)" }
}

$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
          "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found (winget install JRSoftware.InnoSetup)' }

if (Test-Path $app) { Remove-Item $app -Recurse -Force }
Write-Host 'Publishing (Release, self-contained)...'
dotnet publish (Join-Path $root 'src\TierViewer') -c Release -p:Platform=x64 -r win-x64 --self-contained true -o $app -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

# Magick.NET ships the notices of the image libraries it bundles; pass them on.
$magick = ([regex]::Match((Get-Content (Join-Path $root "src\TierViewer\TierViewer.csproj") -Raw), "Magick\.NET-Q8-x64`" Version=`"([^`"]+)")).Groups[1].Value
Copy-Item "$env:USERPROFILE\.nuget\packages\magick.net-q8-x64\$magick\Notice.txt" (Join-Path $app "Magick.NET-NOTICE.txt")

# Guard: nothing that looks like user data may be in the package.
$bad = Get-ChildItem $app -Recurse -File | Where-Object {
    $_.Name -match '^(settings|library|\.tags|cookies)\.(json|txt)$' -or $_.Name -like '*.tags.json' }
if ($bad) { throw "User data found in the package: $($bad.FullName -join ', ')" }

Write-Host 'Building the installer...'
& $iscc /Q (Join-Path $root 'installer\TierPlayer.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }
Get-ChildItem (Join-Path $root 'dist\*.exe') | ForEach-Object { Write-Host ("{0}  ({1:N0} MB)" -f $_.FullName, ($_.Length / 1MB)) }
