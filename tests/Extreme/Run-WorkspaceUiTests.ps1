param([Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $OutputDirectory){throw 'Use a fresh dedicated test directory.'}
New-Item -ItemType Directory -Path $OutputDirectory|Out-Null
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$app=Join-Path $root 'src'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@('Native.cs','Safety.cs','Smart.cs','SmartUI.cs','Effects.cs','EffectsUI.cs','Simple.cs','SimpleUI.cs','Dashboard.cs','TestMode.cs','WorkspaceUI.cs','MemoryCare.cs')|ForEach-Object {Join-Path $app $_}
$sources+=@(Get-ChildItem (Join-Path $app 'Extreme') -Filter '*.cs'|Where-Object Name -ne 'RecoveryProgram.cs'|Select-Object -ExpandProperty FullName)
$sources+=Join-Path $PSScriptRoot 'WorkspaceUiProbe.cs'
$exe=Join-Path $OutputDirectory 'WorkspaceUiProbe.exe'
$productIcon = Join-Path $root 'assets\MemoryCare.ico'
& $csc /nologo /target:winexe ('/win32icon:'+$productIcon) ('/resource:'+$productIcon+',MemoryCare.ico') /main:WorkspaceUiProbe /platform:x64 /define:EXTREME_PREVIEW ('/out:'+$exe) /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll /reference:Microsoft.CSharp.dll $sources
if($LASTEXITCODE -ne 0){throw 'Workspace probe build failed.'}
$process=Start-Process -WindowStyle Hidden -FilePath $exe -PassThru
if(-not $process.WaitForExit(60000)){throw 'Workspace probe still running; inspect without restarting.'}
Get-Content (Join-Path $OutputDirectory 'workspace-ui-results.txt')
if($process.ExitCode -ne 0){throw 'Workspace probe failed.'}