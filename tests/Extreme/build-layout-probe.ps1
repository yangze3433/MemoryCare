$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$app=Join-Path $root 'src'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem -LiteralPath $app -Filter '*.cs'|Select-Object -ExpandProperty FullName)
$sources+=@(Get-ChildItem -LiteralPath (Join-Path $app 'Extreme') -Filter '*.cs'|Where-Object Name -ne 'RecoveryProgram.cs'|Select-Object -ExpandProperty FullName)
$sources+=Join-Path $PSScriptRoot 'LayoutDpiProbe.cs'
$productIcon = Join-Path $root 'assets\MemoryCare.ico'
& $compiler /nologo /target:winexe ('/win32icon:'+$productIcon) ('/resource:'+$productIcon+',MemoryCare.ico') /main:LayoutDpiProbe /platform:x64 /define:EXTREME_PREVIEW ('/win32manifest:'+(Join-Path $app 'app.manifest')) ('/out:'+(Join-Path $PSScriptRoot 'LayoutDpiProbe.exe')) /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll /reference:Microsoft.CSharp.dll $sources
if($LASTEXITCODE -ne 0){throw 'DPI probe compilation failed.'}
