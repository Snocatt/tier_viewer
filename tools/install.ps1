# Builds Tier Player (Release) and installs it for the current user:
#   %LOCALAPPDATA%\Programs\TierPlayer\tierp.exe  +  a Start menu shortcut  +  "tierp" in Win+R.
# Run it yourself from a normal PowerShell window (not from inside an app sandbox):
#   powershell -ExecutionPolicy Bypass -File "C:\Tier Viewer\tools\install.ps1"
# The app was called TierViewer before; its old install folder and shortcut are removed here.
# Settings and library.json are copied by the app itself (%APPDATA%\TierViewer -> %APPDATA%\TierPlayer).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\TierViewer\TierViewer.csproj'
$target = Join-Path $env:LOCALAPPDATA 'Programs\TierPlayer'
$programs = [Environment]::GetFolderPath('Programs')

if (-not (Test-Path (Join-Path $root 'lib\libmpv-2.dll'))) {
    & (Join-Path $PSScriptRoot 'get-libmpv.ps1')
}
if (-not (Test-Path (Join-Path $root 'lib\yt-dlp.exe')) -or -not (Test-Path (Join-Path $root 'lib\deno.exe')) -or -not (Test-Path (Join-Path $root 'lib\ffmpeg.exe'))) {
    & (Join-Path $PSScriptRoot 'get-ytdlp.ps1')
}

if (-not (Test-Path (Join-Path $root 'lib\7z.dll'))) {
    & (Join-Path $PSScriptRoot 'get-7zip.ps1')
}

Get-Process tierp, TierViewer -ErrorAction SilentlyContinue | Where-Object Path -like '*\Programs\Tier*' | Stop-Process -Force
Start-Sleep -Milliseconds 500

# Self-contained, like the v1.0 Setup that installs to the same folder: a framework-dependent build on top of
# its files (hostfxr.dll etc.) fails to start with ".NET runtime required".
Write-Host "Building and installing to $target ..."
dotnet publish $project -c Release -p:Platform=x64 -r win-x64 --self-contained true -o $target -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

# Left by older versions: a 32-bit 7z.dll that was never used.
$x86 = Join-Path $target 'x86'
if (Test-Path $x86) { Remove-Item $x86 -Recurse -Force }

$exe = Join-Path $target 'tierp.exe'
$startMenu = Join-Path $programs 'Tier Player.lnk'
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($startMenu)
$link.TargetPath = $exe
$link.WorkingDirectory = $target
$link.Description = 'Tier Player - watch and rate videos'
$link.Save()

# Win+R "tierp" (and Start search) finds the exe.
$appPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\tierp.exe'
New-Item -Path $appPath -Force | Out-Null
Set-ItemProperty -Path $appPath -Name '(default)' -Value $exe
Set-ItemProperty -Path $appPath -Name 'Path' -Value $target

# Old name: remove the TierViewer install and shortcut.
$oldLink = Join-Path $programs 'TierViewer.lnk'
if (Test-Path $oldLink) { Remove-Item $oldLink -Force }
$old = Join-Path $env:LOCALAPPDATA 'Programs\TierViewer'
if (Test-Path $old) { Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue }

# Explorer right-click menu (skipped when Preferences turned it off).
Start-Process -FilePath $exe -ArgumentList '--register-menu' -Wait

Write-Host "Installed: $exe"
Write-Host "Start menu: $startMenu"
