param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
if(-not $OutputDirectory){$OutputDirectory=Join-Path $PSScriptRoot ('UiResults-'+[guid]::NewGuid().ToString('N'))}
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath (Join-Path $OutputDirectory 'preferences.xml')){throw 'Use a new dedicated test directory.'}
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$appRoot=Join-Path $root 'src'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@('Native.cs','Safety.cs','Smart.cs','SmartUI.cs','Effects.cs','EffectsUI.cs','Extreme\ExtremePolicy.cs','Extreme\ExtremePreferences.cs','Simple.cs','SimpleUI.cs','Dashboard.cs','TestMode.cs','WorkspaceUI.cs','MemoryCare.cs') | ForEach-Object {Join-Path $appRoot $_}
$sources+=Join-Path $PSScriptRoot 'AutomationUiProbe.cs'
$executable=Join-Path $OutputDirectory 'AutomationUiProbe.exe'
$productIcon = Join-Path $root 'assets\MemoryCare.ico'
& $compiler /nologo /target:winexe ('/win32icon:'+$productIcon) ('/resource:'+$productIcon+',MemoryCare.ico') /main:AutomationUiProbe /platform:x64 /optimize+ ('/out:'+$executable) /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Management.dll $sources
if($LASTEXITCODE -ne 0){throw 'UI probe build failed.'}
$probe=Start-Process -WindowStyle Hidden -FilePath $executable -PassThru
if(-not $probe.WaitForExit(90000)){throw 'Dedicated UI probe exceeded observation time. Inspect its window and report; it was not restarted.'}
Get-Content -LiteralPath (Join-Path $OutputDirectory 'automation-ui-results.txt')
if($probe.ExitCode -ne 0){throw 'UI probe failed.'}
