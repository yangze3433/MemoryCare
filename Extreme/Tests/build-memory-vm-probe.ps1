$ErrorActionPreference='Stop'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location $PSScriptRoot
try{
    & $compiler /nologo /target:exe /platform:x64 /optimize+ /out:MemoryVmProbe.exe /reference:System.Core.dll /reference:System.Xml.Linq.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll /reference:System.Windows.Forms.dll ..\..\Native.cs ..\..\Safety.cs ..\..\Smart.cs ..\ExtremeVmGate.cs MemoryVmProbe.cs
    if($LASTEXITCODE -ne 0){throw 'Memory VM probe compilation failed.'}
}finally{Pop-Location}
