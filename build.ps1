$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Requires Windows x64 with .NET Framework 4.5 or later.' }
Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Path 'artifacts\bin' -Force | Out-Null
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /out:artifacts\bin\MemoryCare.exe /win32manifest:src\app.manifest /win32icon:assets\MemoryCare.ico /resource:assets\MemoryCare.ico,MemoryCare.ico /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Management.dll src\Extreme\ExtremePreferences.cs src\Extreme\ExtremePolicy.cs src\Native.cs src\Safety.cs src\Smart.cs src\SmartUI.cs src\Effects.cs src\EffectsUI.cs src\Simple.cs src\SimpleUI.cs src\Dashboard.cs src\TestMode.cs src\WorkspaceUI.cs src\MemoryCare.cs
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
    & .\scripts\build-preview.ps1 -ForRelease
} finally { Pop-Location }
