# Builds the Tier Player installer: dist\TierPlayer-<version>-Setup.exe
# Needs Inno Setup 6 (winget install JRSoftware.InnoSetup) and lib\ filled by get-libmpv.ps1, get-ytdlp.ps1 and get-7zip.ps1.
# The app is published self-contained, so the person installing needs nothing else.
# Only build output and files from the repo go in: no settings, keys or libraries from this PC.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$app = Join-Path $root 'dist\app'

foreach ($f in 'libmpv-2.dll', 'yt-dlp.exe', 'deno.exe', 'ffmpeg.exe', '7z.dll', '7z-LICENSE.txt') {
    if (-not (Test-Path (Join-Path $root "lib\$f"))) { throw "lib\$f is missing (run tools/get-libmpv.ps1 / get-ytdlp.ps1 / get-7zip.ps1)" }
}

$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
          "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found (winget install JRSoftware.InnoSetup)' }

if (Test-Path $app) { Remove-Item $app -Recurse -Force }
Write-Host 'Publishing (Release, self-contained)...'
dotnet publish (Join-Path $root 'src\TierViewer') -c Release -p:Platform=x64 -r win-x64 --self-contained true -o $app -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

# License texts of everything shipped: the ones kept in the repo plus those each package brings itself.
$licenses = Join-Path $root 'dist\licenses'
if (Test-Path $licenses) { Remove-Item $licenses -Recurse -Force }
New-Item -ItemType Directory $licenses | Out-Null
Copy-Item (Join-Path $root 'licenses\*') $licenses
Copy-Item (Join-Path $root 'lib\7z-LICENSE.txt') (Join-Path $licenses '7-Zip.txt')
$project = Get-Content (Join-Path $root 'src\TierViewer\TierViewer.csproj') -Raw
$nuget = "$env:USERPROFILE\.nuget\packages"
function Get-PackageDir($id) {
    $version = [regex]::Match($project, [regex]::Escape($id) + '" Version="([^"]+)').Groups[1].Value
    Join-Path $nuget "$($id.ToLowerInvariant())\$version"
}
Copy-Item (Join-Path (Get-PackageDir 'Magick.NET-Q8-x64') 'Notice.txt') (Join-Path $licenses 'Magick.NET-NOTICE.txt')
Copy-Item (Join-Path (Get-PackageDir 'Microsoft.Web.WebView2') 'LICENSE.txt') (Join-Path $licenses 'WebView2.txt')
Copy-Item (Join-Path (Get-PackageDir 'Microsoft.Web.WebView2') 'NOTICE.txt') (Join-Path $licenses 'WebView2-NOTICE.txt')
# The .NET version that was just published, and its notices.
$runtime = [regex]::Match((Get-Content (Join-Path $app 'tierp.runtimeconfig.json') -Raw), '"Microsoft\.NETCore\.App",\s*"version": "([^"]+)').Groups[1].Value
Copy-Item (Join-Path $nuget "microsoft.netcore.app.runtime.win-x64\$runtime\THIRD-PARTY-NOTICES.TXT") (Join-Path $licenses 'dotnet-NOTICES.txt')
Write-Host "Bundled .NET $runtime"

# Guard: nothing that looks like user data may be in the package.
$bad = Get-ChildItem $app -Recurse -File | Where-Object {
    $_.Name -match '^(settings|library|\.tags|cookies)\.(json|txt)$' -or $_.Name -like '*.tags.json' }
if ($bad) { throw "User data found in the package: $($bad.FullName -join ', ')" }

Write-Host 'Building the installer...'
& $iscc /Q (Join-Path $root 'installer\TierPlayer.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }
Get-ChildItem (Join-Path $root 'dist\*.exe') | ForEach-Object { Write-Host ("{0}  ({1:N0} MB)" -f $_.FullName, ($_.Length / 1MB)) }
