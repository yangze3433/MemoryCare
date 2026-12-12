param([string]$WixPath='wix.exe')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$output = Join-Path $root 'artifacts'
$bin = Join-Path $output 'bin'
$inputs = Get-ChildItem -LiteralPath $root,$PSScriptRoot,(Join-Path $root 'src'),(Join-Path $root 'src\Extreme'),(Join-Path $root 'assets') -File |
    Where-Object { $_.Extension -in '.cs','.manifest','.ico' -or $_.Name -like 'build*.ps1' }
$latest = $inputs | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
foreach ($name in 'MemoryCare.exe','MemoryCare.Extreme.exe') {
    if ((Get-Item -LiteralPath (Join-Path $bin $name)).LastWriteTimeUtc -lt $latest.LastWriteTimeUtc) {
        throw "$name predates $($latest.Name). Build both editions before packaging."
    }
}
$stage = Join-Path $output ('package-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
# Explicit inputs keep user settings and test environment data out of archives.
foreach ($name in 'MemoryCare.exe','MemoryCare.Extreme.exe') {
    Copy-Item -LiteralPath (Join-Path $bin $name) -Destination $stage
}
Copy-Item -LiteralPath (Join-Path $root 'docs\usage.md') -Destination (Join-Path $stage 'README.md')
Copy-Item -LiteralPath (Join-Path $root 'docs\TESTING.md') -Destination $stage
& (Join-Path $PSScriptRoot 'Test-Release.ps1') -Folder $stage
$msi = Join-Path $stage 'MemoryCare-x64.msi'
& $WixPath build -arch x64 -pdbtype none -b $stage -o $msi (Join-Path $PSScriptRoot 'MemoryCare.wxs')
if ($LASTEXITCODE -ne 0) { throw 'Windows Installer build failed.' }
Copy-Item -LiteralPath $msi -Destination $output -Force
$manifest = @(Get-ChildItem -LiteralPath $stage -File | ForEach-Object {
    [pscustomobject]@{ Path = $_.Name; SHA256 = (Get-FileHash -LiteralPath $_.FullName).Hash }
})
$manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $stage 'SHA256.json') -Encoding UTF8
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath (Join-Path $output 'MemoryCare-Windows-x64.zip') -Force
Write-Output (Join-Path $output 'MemoryCare-Windows-x64.zip')
