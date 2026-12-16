Get-Process tierp -ErrorAction SilentlyContinue | Where-Object Path -like '*Programs\TierPlayer*' | Stop-Process -Force
Start-Sleep 1
& "$PSScriptRoot\install.ps1"
Start-Process "$env:LOCALAPPDATA\Programs\TierPlayer\tierp.exe"
