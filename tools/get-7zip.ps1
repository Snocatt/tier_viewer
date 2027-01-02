# Downloads 7-Zip's library (7z.dll, x64) and its license into lib/. It unpacks solid 7z / RAR comics.
# The SevenZipExtractor package carries an old copy, which the project leaves out on purpose: 7-Zip fixes
# security holes in its unpackers often. Look at https://www.7-zip.org/history.txt before a release, then
# raise $version and $sha256 (GitHub shows the digest next to the file).
$ErrorActionPreference = 'Stop'
$version = '26.07'
$sha256 = '8e060d5a418d7f546bfe731676c8eccf7955f529f17b15a33bf4059200c37e49'
$root = Split-Path $PSScriptRoot -Parent
$lib = Join-Path $root 'lib'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("7zip-" + [guid]::NewGuid())
New-Item -ItemType Directory -Force $lib, $tmp | Out-Null
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$name = "7z$($version.Replace('.', ''))-x64.exe"
$setup = Join-Path $tmp $name
Write-Host "Downloading $name..."
Invoke-WebRequest "https://github.com/ip7z/7zip/releases/download/$version/$name" -OutFile $setup -UseBasicParsing
if ((Get-FileHash $setup -Algorithm SHA256).Hash -ne $sha256) { throw "$name does not have the expected checksum" }
# The setup file is a 7z archive; Windows' own tar reads it, so nothing is run or installed.
& "$env:SystemRoot\System32\tar.exe" -xf $setup -C $tmp 7z.dll License.txt
if ($LASTEXITCODE -ne 0) { throw 'Could not unpack the 7-Zip setup file' }
Copy-Item (Join-Path $tmp '7z.dll') $lib -Force
Copy-Item (Join-Path $tmp 'License.txt') (Join-Path $lib '7z-LICENSE.txt') -Force
Remove-Item $tmp -Recurse -Force
Write-Host "7z.dll $version -> $lib"
