$ErrorActionPreference='Stop'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:winexe /platform:x64 /optimize+ ('/out:'+(Join-Path $PSScriptRoot 'HostVmProxyBridge.exe')) /reference:System.Core.dll /reference:System.Xml.Linq.dll (Join-Path $PSScriptRoot 'HostVmProxyBridge.cs')
if($LASTEXITCODE -ne 0){throw 'Temporary VM proxy bridge compilation failed.'}
