$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location $PSScriptRoot
try {
    & $compiler /nologo /target:exe /platform:x64 /optimize+ /out:ExtremeCoreTests.exe /reference:System.Core.dll /reference:System.Xml.Linq.dll ..\..\src\Extreme\RecoveryAccess.cs ..\..\src\Extreme\ExtremeCore.cs ..\..\src\Extreme\ExtremePolicy.cs ..\..\src\Extreme\ExtremeMaintenance.cs ExtremeCoreTests.cs
    if ($LASTEXITCODE -ne 0) { throw 'Extreme core test compilation failed.' }
} finally { Pop-Location }
