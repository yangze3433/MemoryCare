$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Requires Windows x64 with .NET Framework 4.5 or later.' }
Push-Location $PSScriptRoot
try {
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /out:MemoryCare.exe /win32manifest:app.manifest /win32icon:assets\MemoryCare.ico /resource:assets\MemoryCare.ico,MemoryCare.ico /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Management.dll Extreme\ExtremePreferences.cs Extreme\ExtremePolicy.cs Native.cs Safety.cs Smart.cs SmartUI.cs Effects.cs EffectsUI.cs Simple.cs SimpleUI.cs Dashboard.cs TestMode.cs WorkspaceUI.cs MemoryCare.cs
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
} finally { Pop-Location }
