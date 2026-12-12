$ErrorActionPreference='Stop'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location $PSScriptRoot
try{
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /out:MemoryCareLabFixture.exe /reference:System.Core.dll /reference:System.Management.dll /reference:System.ServiceProcess.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll ..\..\src\Extreme\ExtremeVmGate.cs MemoryCareLabFixture.cs
    if($LASTEXITCODE -ne 0){throw 'VM fixture compilation failed.'}
}finally{Pop-Location}
