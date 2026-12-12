$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location $PSScriptRoot
try {
    & $compiler /nologo /target:exe /platform:x64 /optimize+ /out:ExtremeInspect.exe /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll RecoveryAccess.cs ExtremeCore.cs ExtremePolicy.cs ExtremePreferences.cs ExtremeWindows.cs ExtremePlan.cs ExtremeInspect.cs
    if ($LASTEXITCODE -ne 0) { throw 'Extreme inventory compilation failed.' }
} finally { Pop-Location }
