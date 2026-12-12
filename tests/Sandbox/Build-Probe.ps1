$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location $PSScriptRoot
try {
    & $compiler /nologo /target:exe /platform:x64 /optimize+ /out:SandboxProbe.exe /reference:System.Core.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.Xml.Linq.dll ..\..\src\Native.cs ..\..\src\Safety.cs ..\..\src\Smart.cs ..\..\src\Effects.cs SandboxProbe.cs
    if ($LASTEXITCODE -ne 0) { throw 'Test probe compilation failed.' }
} finally { Pop-Location }
