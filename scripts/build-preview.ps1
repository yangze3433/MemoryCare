param([switch]$ForIsolatedVmTest,[switch]$ForRelease)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    New-Item -ItemType Directory -Path 'artifacts\bin' -Force | Out-Null
    if($ForRelease -and $ForIsolatedVmTest){throw 'Choose one execution target.'}
    & .\scripts\build-recovery.ps1
    $defines = if($ForRelease){'/define:EXTREME_PREVIEW,EXTREME_EXECUTION,EXTREME_RELEASE'} elseif ($ForIsolatedVmTest) { '/define:EXTREME_PREVIEW,EXTREME_EXECUTION,EXTREME_VM_TEST' } else { '/define:EXTREME_PREVIEW' }
    $output = if($ForRelease){'/out:artifacts\bin\MemoryCare.Extreme.exe'} elseif ($ForIsolatedVmTest) { '/out:artifacts\bin\MemoryCare.ExtremeVmTest.exe' } else { '/out:artifacts\bin\MemoryCare.ExtremePreview.exe' }
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ $defines $output /win32manifest:src\app.manifest /win32icon:assets\MemoryCare.ico /resource:assets\MemoryCare.ico,MemoryCare.ico /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll /reference:Microsoft.CSharp.dll /resource:artifacts\bin\MemoryCare.Recovery.exe,MemoryCare.Recovery.Image src\Native.cs src\Safety.cs src\Smart.cs src\SmartUI.cs src\Effects.cs src\EffectsUI.cs src\Simple.cs src\SimpleUI.cs src\Dashboard.cs src\TestMode.cs src\WorkspaceUI.cs src\MemoryCare.cs src\Extreme\RecoveryAccess.cs src\Extreme\ExtremeCore.cs src\Extreme\ExtremePolicy.cs src\Extreme\ExtremePreferences.cs src\Extreme\ExtremeWindows.cs src\Extreme\ExtremePlan.cs src\Extreme\RecoverySetup.cs src\Extreme\ExtremeMaintenance.cs src\Extreme\ExtremeRuntime.cs src\Extreme\ExtremeRiskDialog.cs src\Extreme\ExtremeUI.cs src\Extreme\ExtremeApplications.cs src\Extreme\ExtremeVmGate.cs
    if ($LASTEXITCODE -ne 0) { throw 'Extreme preview compilation failed.' }
} finally { Pop-Location }
