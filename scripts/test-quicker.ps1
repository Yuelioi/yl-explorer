#requires -Version 7.0
param([string]$ArtifactRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../artifacts')))
$ErrorActionPreference = 'Stop'
if (![IO.Path]::IsPathFullyQualified($ArtifactRoot)) { throw 'Use an absolute artifact root.' }
$dir = Join-Path $ArtifactRoot ('task-artifacts/quicker-' + [guid]::NewGuid().ToString('N'))
$exe = [IO.Path]::GetFullPath("$dir/app/YL-Explorer.exe")
$workspace = "$dir/app/test-workspace.json"
$left = [IO.Path]::GetFullPath("$dir/中文 & %TEMP%")
$right = [IO.Path]::GetFullPath("$dir/second")
$one = Join-Path $left 'same.txt'
$two = Join-Path $left '二.txt'
$other = Join-Path $right 'same.txt'
$req = "$dir/request.json"
function Assert-Result($Condition, $Message) { if (!$Condition) { throw $Message } }
function Stop-Fixture {
    Get-Process -Name YL-Explorer -ErrorAction SilentlyContinue | Where-Object Path -eq $exe | ForEach-Object {
        $_.Kill()
        if (!$_.WaitForExit(5000)) { throw 'Test app did not exit.' }
    }
}
function Set-Fixture([bool]$Enabled) {
    @{ Tabs=@(@{Path=$left},@{Path=$right}); Selected=0; Favorites=@(); ShowPreview=$false
        CollapseRibbon=$true; Options=@{QuickerEnabled=$Enabled; ConfirmClose=$false}
        Split=@{Peer=1;RightActive=$false;Percent=50}
    } | ConvertTo-Json -Depth 6 | Set-Content $workspace -Encoding utf8NoBOM
}
function Invoke-Qfm([string]$Op, $Params=@{}, $Target=$null, $ErrorCode='', [string]$Cancel='', $Raw='', [switch]$ReturnMessage) {
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    if ($Op -eq 'describe') { $start.Arguments='--quicker-fm describe' }
    else {
        $message = @{op=$Op;args=$Params;version=1;requestId=[guid]::NewGuid().ToString()}
        if ($Target) { $message.target=$Target }
        if ($Raw) { $bytes=$Raw } else { $bytes=ConvertTo-Json $message -Depth 8 -Compress }
        [IO.File]::WriteAllText($req,$bytes)
        $start.Arguments='--quicker-fm call --request-file "'+$req+'"'
    }
    if ($Cancel) { $start.Environment['YL_TEST_PAUSE_REPLY']='1' }
    $client = [Diagnostics.Process]::Start($start)
    try {
        if ($Cancel) {
            $ready = $client.StandardError.ReadLineAsync()
            Assert-Result ($ready.Wait(12000) -and $ready.Result -eq 'delivered') 'Cold delivery failed'
            if ($Cancel -eq 'timeout') { Assert-Result (!$client.WaitForExit(150)) 'Did not time out' }
            $client.Kill($true)
            Assert-Result ($client.WaitForExit(5000)) 'Client did not stop'
            return
        }
        $stdout=$client.StandardOutput.ReadToEndAsync()
        $stderr=$client.StandardError.ReadToEndAsync()
        Assert-Result ($client.WaitForExit(15000) -and $stdout.Wait(1500) -and $stderr.Wait(1500)) "$Op did not exit with EOF"
        if ($ErrorCode -eq 'transport') {
            Assert-Result ($client.ExitCode -ne 0 -and !$stdout.Result) 'Malformed request accepted'
            return
        }
        Assert-Result ($client.ExitCode -eq 0 -and !$stderr.Result) "$Op transport failure"
        $response=$stdout.Result|ConvertFrom-Json
        if ($Op -eq 'describe') { return $response }
        $expected = if ($Raw) { 'test' } else { $message.requestId }
        Assert-Result ($response.version -eq 1 -and $response.requestId -ceq $expected) 'Wrong response identity'
        if ($ErrorCode) {
            Assert-Result ($response.status -eq 'error' -and $response.error.code -ceq $ErrorCode) "Expected $ErrorCode for $Op, got $($stdout.Result)"
            if ($ReturnMessage) { return $response.error.message }
            return
        }
        Assert-Result ($response.status -eq 'ok') "$Op failed $($stdout.Result)"
        return $response.result
    } finally {
        if (!$client.HasExited) { $client.Kill($true) }
        $client.Dispose()
    }
}
function Get-Context($Window) { Invoke-Qfm context @{fields=@('location','selection')} $Window }
try {
    New-Item -ItemType Directory -Path $left,$right -Force | Out-Null
    New-Item -ItemType File -Path $one,$two,$other | Out-Null
    dotnet build "$PSScriptRoot/../src/YL-Explorer" -c Release -o "$dir/app" -p:DefineConstants=QUICKER_TEST "-p:BaseIntermediateOutputPath=$dir/obj/" -v:q
    Assert-Result ($LASTEXITCODE -eq 0) 'Test build failed'
    $cap = Invoke-Qfm describe
    Assert-Result ($cap.protocol -ceq 'quicker.fileManager' -and $cap.windowExecutables[0] -eq $exe) 'Handshake'
    Assert-Result ((Invoke-Qfm views).items.Count -eq 0) 'Unexpected window'
    Invoke-Qfm bad -Raw '{"requestId":"test","version":7}' -ErrorCode unsupportedVersion
    Invoke-Qfm bad -Raw '{"requestId":"test","version":1,"version":1}' -ErrorCode transport
    Invoke-Qfm bad -Raw ('{"requestId":"test","value":"' + ('a' * 262144) + '"}') -ErrorCode tooLarge
    Invoke-Qfm unknown -ErrorCode unsupported
    Invoke-Qfm views @{unexpected=1} -ErrorCode invalidArgument
    Set-Fixture $false
    $disabled = Invoke-Qfm openFolder @{path=$left} -ErrorCode accessDenied -ReturnMessage
    Set-Fixture $true
    Move-Item -LiteralPath $workspace -Destination "$workspace.bak"
    $recovered = Invoke-Qfm openFolder @{path=$left} -ErrorCode accessDenied -ReturnMessage
    Assert-Result ($disabled -and $recovered -and $disabled -ne $recovered) 'Missing distinct access guidance'
    Assert-Result ((Invoke-Qfm views).items.Count -eq 0) 'Recovered authorization started GUI'
    Set-Fixture $true
    Invoke-Qfm reveal @{paths=@([IO.Path]::GetPathRoot($left))} -ErrorCode invalidArgument
    Invoke-Qfm openFolder @{path='not-absolute'} -ErrorCode invalidArgument
    Invoke-Qfm openFolder @{path=(Join-Path $dir 'absent')} -ErrorCode pathNotFound
    Invoke-Qfm reveal @{paths=@($one,$other)} -ErrorCode unsupported
    Assert-Result ((Invoke-Qfm views).items.Count -eq 0) 'Validation started GUI'
    foreach ($cancel in 'timeout','cancel') {
        Set-Fixture $true
        Invoke-Qfm openFolder @{path=$left;mode='newTab'} -Cancel $cancel
        $views=(Invoke-Qfm views).items
        Assert-Result ($views.Count -eq 3) "GUI lost or request replayed on $cancel"
        Stop-Fixture
    }
    Set-Fixture $true
    Assert-Result ((Invoke-Qfm reveal @{paths=@($one,$two)}).effect -eq 'selected') 'Cold multi-reveal'
    $views=(Invoke-Qfm views).items
    Assert-Result ($views.Count -eq 2 -and ($views | Where-Object focusedPane).paneId -eq 'left') 'Restored split'
    $win=@{hwnd=$views[0].hwnd;pid=$views[0].pid}
    Invoke-Qfm context @{fields=@('location')} @{hwnd=$win.hwnd;pid=1} targetGone
    $c=Get-Context $win
    Assert-Result ($c.location.path -ceq $left -and $c.selection.Count -eq 2) 'Read location and selection'
    Invoke-Qfm setSelection @{expectedDirectory=$left;paths=@($other)} $c.view invalidArgument
    Invoke-Qfm setSelection @{expectedDirectory=$left;paths=@($one,(Join-Path $left 'missing'))} $c.view pathNotFound
    Assert-Result ((Get-Context $win).selection.Count -eq 2) 'Preflight changed selection'
    $clear=@{expectedDirectory=$left;paths=@()}
    Assert-Result ((Invoke-Qfm setSelection $clear $c.view).selectedCount -eq 0) 'Clear'
    Invoke-Qfm setSelection $clear $c.view stateChanged
    Assert-Result ((Invoke-Qfm navigate @{expectedDirectory=$left;path=$right} $c.view).location.path -ceq $right) 'Selection-only change blocked navigation'
    $c=Get-Context $win
    Assert-Result ((Invoke-Qfm setSelection @{expectedDirectory=$right;paths=@($other)} $c.view).selectedCount -eq 1) 'Select'
    Assert-Result ((Get-Context $win).selection[0] -ceq $other) 'Wrong same-name file'
    Assert-Result ((Invoke-Qfm reveal @{paths=@($one);mode='currentTab'} $c.view).effect -eq 'selected') 'Current tab'
    $c=Get-Context $win
    Assert-Result ((Invoke-Qfm reveal @{paths=@($other)}).effect -eq 'selected') 'Reveal in peer'
    Assert-Result ((Get-Context $win).view.paneId -eq 'right') 'Focus did not change'
    $null=Invoke-Qfm openFolder @{path=$left}
    Invoke-Qfm setSelection $clear $c.view stateChanged
    Assert-Result ((Invoke-Qfm openFolder @{path=$right;mode='newWindow'}).effect -eq 'opened') 'New window'
    Assert-Result (((Invoke-Qfm views).items.hwnd|Sort-Object -Unique).Count -eq 2) 'Missing window'
    Assert-Result ((Invoke-Qfm reveal @{paths=@($right);mode='newTab'} $win).effect -eq 'selected') 'Folder reveal'
    Assert-Result ((Get-Context $win).selection[0] -ceq $right) 'Wrong window'
    Assert-Result ((Invoke-Qfm openFolder @{path=[IO.Path]::GetPathRoot($left)}).effect -eq 'opened') 'Root'
    'PASS Quicker v1: CLI, EOF, cancellation, cold and warm GUI, split views, multi-selection, stale targets, modes, validation'
} finally {
    Stop-Fixture
    if (Test-Path -LiteralPath $dir) {
        $root = [IO.Path]::GetFullPath((Join-Path $ArtifactRoot 'task-artifacts'))
        if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($dir)) -eq $root -and
            [IO.Path]::GetFileName($dir) -match '^quicker-[a-f0-9]{32}$' -and !(Get-Item -LiteralPath $dir).LinkType) {
            Remove-Item -LiteralPath $dir -Force -Recurse
        }
    }
}
