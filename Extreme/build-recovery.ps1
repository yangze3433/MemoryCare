$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location $PSScriptRoot
try {
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /out:MemoryCare.Recovery.exe /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll /reference:Microsoft.CSharp.dll RecoveryAccess.cs ExtremeCore.cs ExtremePolicy.cs ExtremeWindows.cs RecoverySetup.cs RecoveryProgram.cs
    if ($LASTEXITCODE -ne 0) { throw 'Extreme recovery helper compilation failed.' }
} finally { Pop-Location }
