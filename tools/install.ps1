# Builds TierViewer (Release) and installs it for the current user:
#   %LOCALAPPDATA%\Programs\TierViewer  +  a Start menu shortcut.
# Run it yourself from a normal PowerShell window (not from inside an app sandbox):
#   powershell -ExecutionPolicy Bypass -File "C:\Tier Viewer\tools\install.ps1"
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\TierViewer\TierViewer.csproj'
$target = Join-Path $env:LOCALAPPDATA 'Programs\TierViewer'

if (-not (Test-Path (Join-Path $root 'lib\libmpv-2.dll'))) {
    & (Join-Path $PSScriptRoot 'get-libmpv.ps1')
}

Get-Process TierViewer -ErrorAction SilentlyContinue | Stop-Process -Force

Write-Host "Building and installing to $target ..."
dotnet publish $project -c Release -p:Platform=x64 -r win-x64 --self-contained false -o $target -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

$exe = Join-Path $target 'TierViewer.exe'
$startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'TierViewer.lnk'
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($startMenu)
$link.TargetPath = $exe
$link.WorkingDirectory = $target
$link.Description = 'TierViewer - watch and rate videos'
$link.Save()

Write-Host "Installed: $exe"
Write-Host "Start menu: $startMenu"
