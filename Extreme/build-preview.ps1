param([switch]$ForIsolatedVmTest,[switch]$ForRelease)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    if($ForRelease -and $ForIsolatedVmTest){throw 'Choose one execution target.'}
    & .\Extreme\build-recovery.ps1
    $defines = if($ForRelease){'/define:EXTREME_PREVIEW,EXTREME_EXECUTION,EXTREME_RELEASE'} elseif ($ForIsolatedVmTest) { '/define:EXTREME_PREVIEW,EXTREME_EXECUTION,EXTREME_VM_TEST' } else { '/define:EXTREME_PREVIEW' }
    $output = if($ForRelease){'/out:MemoryCare.Extreme.exe'} elseif ($ForIsolatedVmTest) { '/out:MemoryCare.ExtremeVmTest.exe' } else { '/out:MemoryCare.ExtremePreview.exe' }
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ $defines $output /win32manifest:app.manifest /win32icon:assets\MemoryCare.ico /resource:assets\MemoryCare.ico,MemoryCare.ico /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll /reference:Microsoft.CSharp.dll /resource:Extreme\MemoryCare.Recovery.exe,MemoryCare.Recovery.Image Native.cs Safety.cs Smart.cs SmartUI.cs Effects.cs EffectsUI.cs Simple.cs SimpleUI.cs Dashboard.cs TestMode.cs WorkspaceUI.cs MemoryCare.cs Extreme\RecoveryAccess.cs Extreme\ExtremeCore.cs Extreme\ExtremePolicy.cs Extreme\ExtremePreferences.cs Extreme\ExtremeWindows.cs Extreme\ExtremePlan.cs Extreme\RecoverySetup.cs Extreme\ExtremeMaintenance.cs Extreme\ExtremeRuntime.cs Extreme\ExtremeRiskDialog.cs Extreme\ExtremeUI.cs Extreme\ExtremeApplications.cs Extreme\ExtremeVmGate.cs
    if ($LASTEXITCODE -ne 0) { throw 'Extreme preview compilation failed.' }
} finally { Pop-Location }
