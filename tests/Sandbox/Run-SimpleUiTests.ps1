param([Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $OutputDirectory){throw 'Use a fresh dedicated fixture directory.'}
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$appRoot=Join-Path $root 'src'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@('Native.cs','Safety.cs','Smart.cs','SmartUI.cs','Effects.cs','EffectsUI.cs','Extreme\ExtremePolicy.cs','Extreme\ExtremePreferences.cs','Simple.cs','SimpleUI.cs','Dashboard.cs','TestMode.cs','WorkspaceUI.cs','MemoryCare.cs') | ForEach-Object {Join-Path $appRoot $_}
$sources+=Join-Path $PSScriptRoot 'SimpleUiProbe.cs'
$exe=Join-Path $OutputDirectory 'SimpleUiProbe.exe'
$productIcon = Join-Path $root 'assets\MemoryCare.ico'
& $compiler /nologo /target:winexe ('/win32icon:'+$productIcon) ('/resource:'+$productIcon+',MemoryCare.ico') /main:SimpleUiProbe /platform:x64 /optimize+ ('/out:'+$exe) /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Management.dll $sources
if($LASTEXITCODE -ne 0){throw 'Simple UI fixture build failed.'}
$process=Start-Process -WindowStyle Hidden -FilePath $exe -PassThru
if(-not $process.WaitForExit(30000)){throw 'Simple UI fixture still running; inspect it without restarting.'}
Get-Content -LiteralPath (Join-Path $OutputDirectory 'simple-ui-results.txt')
if($process.ExitCode -ne 0){throw 'Simple UI fixture failed.'}
