param([Parameter(Mandatory=$true)][string]$Folder)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$static=[Reflection.BindingFlags]'NonPublic,Static'
$fixture=Join-Path $PSScriptRoot ('..\artifacts\path-test-'+[guid]::NewGuid().ToString('N'))
$real=(New-Item -ItemType Directory -Path (Join-Path $fixture 'real') -Force).FullName
$alias=Join-Path (Split-Path $real -Parent) 'alias'
New-Item -ItemType File -Path (Join-Path $real 'sample.exe') | Out-Null
New-Item -ItemType Junction -Path $alias -Target $real | Out-Null
try {
    foreach ($edition in 'MemoryCare.exe','MemoryCare.Extreme.exe') {
        $path=Join-Path $Folder $edition
        $asm=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($path))
        $resolver=$asm.GetType('MemoryCare.Extreme.PackageImages').GetMethod('Resolve',$static)
        $entry=Join-Path $alias 'sample.exe'
        $resolved=@($resolver.Invoke($null,@([string]$entry)) | ForEach-Object {$_})
        if ($entry -notin $resolved -or (Join-Path $real 'sample.exe') -notin $resolved) {
            throw "$edition did not protect both the junction and the actual image."
        }
        Write-Output "PASS $edition directory junction"
        $ready=$asm.GetType('MemoryCare.MainForm').GetMethod('CleanupReady',$static)
        $last=[DateTime]::UtcNow
        $boundary=$last.AddSeconds(5)
        if ($ready.Invoke($null,@($last,$boundary.AddTicks(-1))) -or !$ready.Invoke($null,@($last,$boundary))) {
            throw "$edition failed the 5-second interval check."
        }
        Write-Output "PASS $edition 5-second boundary"
        # Use the shipped selector so a stale standalone binary cannot silently lose input protection.
        $t=$asm.GetType('MemoryCare.Extreme.ProcessRecord')
        $policy=$asm.GetType('MemoryCare.Extreme.ExtremePolicy')
        $opts=[Activator]::CreateInstance($asm.GetType('MemoryCare.Extreme.ExtremeOptions'))
        $opts.Session=2
        $opts.UserSid='TEST'
        foreach($name in @('ChsIME.exe','ctfmon.exe','TextInputHost.exe','TabTip.exe','SampleEditor.exe')){
            $tree=[Array]::CreateInstance($t,2)
            foreach($j in @(0,1)){
                $r=[Activator]::CreateInstance($t)
                $r.Name=if($j -eq 0){$name}else{'SampleChild.exe'}
                $r.Image=if($j -eq 0 -and $name -ne 'SampleEditor.exe'){Join-Path "$env:windir\System32" $name}else{Join-Path $Folder $r.Name}
                $r.Pid=40+$j
                $r.ParentPid=if($j -eq 0){11}else{40}
                $r.Creation=100+$j
                $r.Verified=$true
                $r.Session=2
                $r.Sid='TEST'
                $tree[$j]=$r
            }
            $argsForCall=[object[]]::new(3)
            $argsForCall[0]=$tree
            $argsForCall[1]=$opts
            $argsForCall[2]=$null
            $closure=$policy.GetMethod('WhiteProcessClosure').Invoke($null,$argsForCall)
            $flags=[Reflection.BindingFlags]'NonPublic,Public,Instance'
            $selector=$asm.GetType('MemoryCare.WorkingSetTargets').GetMethod('Select',[Reflection.BindingFlags]'NonPublic,Static,Public')
            $parameters=$selector.GetParameters()
            $candidates=[Activator]::CreateInstance($parameters[0].ParameterType)
            $records=[Activator]::CreateInstance($parameters[1].ParameterType)
            foreach($x in $tree){$records.Add($x)}
            $tc=$asm.GetType('MemoryCare.Candidate')
            $cand=[Activator]::CreateInstance($tc,$true)
            $tc.GetField('Pid',$flags).SetValue($cand,[int]41)
            $tc.GetField('Name',$flags).SetValue($cand,$tree[1].Name)
            $tc.GetField('Path',$flags).SetValue($cand,$tree[1].Image)
            $tc.GetField('WorkingSet',$flags).SetValue($cand,[long](128MB))
            $tc.GetField('Creation',$flags).SetValue($cand,[DateTime]::UtcNow.AddMinutes(-4).ToFileTimeUtc())
            $candidates.Add($cand)
            $selectionArgs=[object[]]::new(7)
            $selectionArgs[0]=$candidates
            $selectionArgs[1]=$records
            $selectionArgs[2]=[Activator]::CreateInstance($parameters[2].ParameterType)
            $selectionArgs[3]=''
            $selectionArgs[4]=$false
            $selectionArgs[5]=[string[]]@()
            $selectionArgs[6]=$true
            $result=$selector.Invoke($null,$selectionArgs)
            $protect=$name -ne 'SampleEditor.exe'
            if ($closure.Contains(41) -ne $protect -or $result.Length -ne [int](!$protect)) {
                throw "$edition protection mismatch for $name"
            }
            Write-Output "PASS $edition child selection for $name"
        }
    }
} finally {
    [IO.Directory]::Delete($alias,$false)
}
