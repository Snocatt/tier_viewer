# Turns on AI with the local Ollama server in Tier Player's settings (default model gemma4:12b).
# Run in your own terminal while Tier Player is closed.
$file = Join-Path $env:APPDATA 'TierPlayer\settings.json'
if (Get-Process tierp -ErrorAction SilentlyContinue) { Write-Host 'Close Tier Player first.'; exit 1 }
if (-not (Test-Path $file)) { Write-Host "Not found: $file"; exit 1 }
$text = [IO.File]::ReadAllText($file, [Text.Encoding]::UTF8)
Copy-Item $file "$file.before-ai" -Force
if ($text -match '"AiProvider"\s*:\s*"[^"]*"') {
    $text = $text -replace '"AiProvider"\s*:\s*"[^"]*"', '"AiProvider": "ollama"'
} else {
    $i = $text.IndexOf('{')
    $text = $text.Substring(0, $i + 1) + "`n  `"AiProvider`": `"ollama`"," + $text.Substring($i + 1)
}
[IO.File]::WriteAllText($file, $text, (New-Object Text.UTF8Encoding $false))
Write-Host 'AI provider set to Ollama (gemma4:12b). Backup:' "$file.before-ai"
