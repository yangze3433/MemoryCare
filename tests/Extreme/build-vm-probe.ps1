$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location $PSScriptRoot
try {
    & ..\..\scripts\build-recovery.ps1
    $wpf=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
    & $compiler /nologo /target:exe /platform:x64 /optimize+ /out:ExtremeVmProbe.exe /reference:"$wpf\UIAutomationClient.dll" /reference:"$wpf\UIAutomationTypes.dll" /reference:"$wpf\WindowsBase.dll" /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll /reference:Microsoft.CSharp.dll /resource:..\..\artifacts\bin\MemoryCare.Recovery.exe,MemoryCare.Recovery.Image ..\..\src\Extreme\RecoveryAccess.cs ..\..\src\Extreme\ExtremeCore.cs ..\..\src\Extreme\ExtremePolicy.cs ..\..\src\Extreme\ExtremePreferences.cs ..\..\src\Extreme\ExtremeWindows.cs ..\..\src\Extreme\ExtremePlan.cs ..\..\src\Extreme\RecoverySetup.cs ..\..\src\Extreme\ExtremeMaintenance.cs ..\..\src\Extreme\ExtremeRuntime.cs ..\..\src\Extreme\ExtremeVmGate.cs VmFixtureChecks.cs VmUiDriver.cs VmExplorerCopy.cs VmResources.cs ExtremeVmProbe.cs
    if ($LASTEXITCODE -ne 0) { throw 'Extreme VM probe compilation failed.' }
} finally { Pop-Location }
