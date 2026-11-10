$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$output = Join-Path $root 'artifacts'
$stage = Join-Path $output ('package-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
# Explicit inputs keep user settings and test environment data out of archives.
foreach ($name in @('MemoryCare.exe', 'MemoryCare.Extreme.exe', 'README.md', 'TESTING.md')) {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $stage
}
$manifest = @(Get-ChildItem -LiteralPath $stage -File | ForEach-Object {
    [pscustomobject]@{ Path = $_.Name; SHA256 = (Get-FileHash -LiteralPath $_.FullName).Hash }
})
$manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $stage 'SHA256.json') -Encoding UTF8
Compress-Archive -LiteralPath $stage -DestinationPath (Join-Path $output 'MemoryCare-Windows-x64.zip') -Force
Write-Output (Join-Path $output 'MemoryCare-Windows-x64.zip')
