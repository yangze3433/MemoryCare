param(
    [Parameter(Mandatory=$true)][string]$OutputDirectory,
    [string]$AssemblyPath,
    [ValidateSet('root-first','child-first')][string]$ExpectedOrder='root-first'
)
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if(-not $AssemblyPath){$AssemblyPath=Join-Path $root 'artifacts\bin\MemoryCare.Extreme.exe'}
$AssemblyPath=(Resolve-Path -LiteralPath $AssemblyPath).Path
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $OutputDirectory){throw 'Use a fresh dedicated test directory.'}
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$executable=Join-Path $OutputDirectory 'ApplicationCloseProbe.exe'
& $compiler /nologo /target:exe /platform:x64 /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll ('/out:'+$executable) (Join-Path $PSScriptRoot 'ApplicationCloseProbe.cs')
if($LASTEXITCODE -ne 0){throw 'Application close probe compilation failed.'}
$results=Join-Path $OutputDirectory 'measurement'
& $executable $AssemblyPath $results $ExpectedOrder
$testExit=$LASTEXITCODE
Get-Content -LiteralPath (Join-Path $results 'result.xml')
if($testExit -ne 0){throw 'Application close probe failed.'}
