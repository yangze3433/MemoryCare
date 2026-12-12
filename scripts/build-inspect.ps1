$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    New-Item -ItemType Directory -Path 'artifacts\bin' -Force | Out-Null
    & $compiler /nologo /target:exe /platform:x64 /optimize+ /out:artifacts\bin\ExtremeInspect.exe /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll src\Extreme\RecoveryAccess.cs src\Extreme\ExtremeCore.cs src\Extreme\ExtremePolicy.cs src\Extreme\ExtremePreferences.cs src\Extreme\ExtremeWindows.cs src\Extreme\ExtremePlan.cs src\Extreme\ExtremeInspect.cs
    if ($LASTEXITCODE -ne 0) { throw 'Extreme inventory compilation failed.' }
} finally { Pop-Location }
