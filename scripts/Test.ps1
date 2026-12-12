$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$results = Join-Path $root ('artifacts\tests-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $results -Force | Out-Null
Push-Location $root
try {
    & .\tests\Extreme\build-tests.ps1
    & .\tests\Extreme\ExtremeCoreTests.exe (Join-Path $results 'recovery')
    if ($LASTEXITCODE -ne 0) { throw 'Recovery core tests failed.' }
    & .\tests\Sandbox\Build-Probe.ps1
    & .\tests\Sandbox\SandboxProbe.exe --safe-tests (Join-Path $results 'restricted-process.json')
    if ($LASTEXITCODE -ne 0) { throw 'Restricted-process tests failed.' }
} finally { Pop-Location }
