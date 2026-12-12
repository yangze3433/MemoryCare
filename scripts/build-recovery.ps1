$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    New-Item -ItemType Directory -Path 'artifacts\bin' -Force | Out-Null
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /out:artifacts\bin\MemoryCare.Recovery.exe /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll /reference:Microsoft.CSharp.dll src\Extreme\RecoveryAccess.cs src\Extreme\ExtremeCore.cs src\Extreme\ExtremePolicy.cs src\Extreme\ExtremeWindows.cs src\Extreme\RecoverySetup.cs src\Extreme\RecoveryProgram.cs
    if ($LASTEXITCODE -ne 0) { throw 'Extreme recovery helper compilation failed.' }
} finally { Pop-Location }
