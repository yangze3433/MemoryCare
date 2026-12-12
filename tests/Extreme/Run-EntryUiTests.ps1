param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
if(-not $OutputDirectory){$OutputDirectory=Join-Path $PSScriptRoot ('UiResults-'+[guid]::NewGuid().ToString('N'))}
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath (Join-Path $OutputDirectory 'preferences.xml')){throw 'Use a dedicated test directory.'}
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$appRoot=Join-Path $root 'src'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@('Native.cs','Safety.cs','Smart.cs','SmartUI.cs','Effects.cs','EffectsUI.cs','Simple.cs','SimpleUI.cs','Dashboard.cs','TestMode.cs','WorkspaceUI.cs','MemoryCare.cs','Extreme\RecoveryAccess.cs','Extreme\ExtremeCore.cs','Extreme\ExtremePolicy.cs','Extreme\ExtremePreferences.cs','Extreme\ExtremeWindows.cs','Extreme\ExtremePlan.cs','Extreme\RecoverySetup.cs','Extreme\ExtremeMaintenance.cs','Extreme\ExtremeRuntime.cs','Extreme\ExtremeRiskDialog.cs','Extreme\ExtremeUI.cs','Extreme\ExtremeApplications.cs','Extreme\ExtremeVmGate.cs') | ForEach-Object {Join-Path $appRoot $_}
$sources+=Join-Path $PSScriptRoot 'ExtremeEntryUiProbe.cs'
$executable=Join-Path $OutputDirectory 'ExtremeEntryUiProbe.exe'
$productIcon = Join-Path $root 'assets\MemoryCare.ico'
& $compiler /nologo /target:winexe ('/win32icon:'+$productIcon) ('/resource:'+$productIcon+',MemoryCare.ico') /main:ExtremeEntryUiProbe /define:EXTREME_PREVIEW /platform:x64 ('/out:'+$executable) /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll /reference:Microsoft.CSharp.dll $sources
if($LASTEXITCODE -ne 0){throw 'Entry UI probe build failed.'}
$probe=Start-Process -WindowStyle Hidden -FilePath $executable -PassThru
if(-not $probe.WaitForExit(30000)){throw 'Entry UI probe observation timed out; inspect its window without restarting it.'}
Get-Content -LiteralPath (Join-Path $OutputDirectory 'extreme-entry-ui-results.txt')
if($probe.ExitCode -ne 0){throw 'Entry UI probe failed.'}
