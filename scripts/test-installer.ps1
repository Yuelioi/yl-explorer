
[CmdletBinding()]
param([string]$Installer)
$ErrorActionPreference = 'Stop'
if (!$Installer) { $Installer = 'D:\coding\yueli-explorer\cache\installer-test-0.2.0\yueli-explorer-0.2.0-win-x64-test.exe' }
$Installer = (Resolve-Path -LiteralPath $Installer).Path
if ([IO.Path]::GetFileName($Installer) -notlike '*-test.exe') { throw 'Use the -TestInstaller build, not the public installer' }
$root = 'D:\coding\yueli-explorer\task-artifacts'
$case = Join-Path $root ('setup-test-' + [Guid]::NewGuid().ToString('N'))
$install = Join-Path $case 'App With Spaces'
$appKey = 'HKCU:\Software\YueliExplorer.SetupTest\Install'
$removeKey = 'HKCU:\Software\YueliExplorer.SetupTest\Uninstall'
if ((Test-Path -LiteralPath $appKey) -or (Test-Path -LiteralPath $removeKey)) {
    throw 'A previous setup test left registry state. Inspect the previous receipt first.'
}
New-Item -ItemType Directory -Path $case -Force | Out-Null

function Wait-ProcessResult($Process, [string]$Operation) {
    if (!$Process.WaitForExit(60000)) { throw "$Operation timed out" }
    if ($Process.ExitCode -ne 0) { throw "$Operation failed with exit $($Process.ExitCode)" }
}

$ok = $false
try {
    $setup = Start-Process -FilePath $Installer -ArgumentList ('/S /D=' + $install) -WindowStyle Hidden -PassThru
    Wait-ProcessResult $setup 'Install'
    $exe = Join-Path $install 'YueliExplorer.exe'
    $uninstall = Join-Path $install 'Uninstall.exe'
    if (!(Test-Path -LiteralPath $exe) -or !(Test-Path -LiteralPath $uninstall)) { throw 'Installer payload is incomplete' }
    if ((Get-ItemProperty -LiteralPath $appKey).Path -cne $install) { throw 'Install path was not recorded' }
    $registered = (Get-ItemProperty -LiteralPath $removeKey).UninstallString
    if ($registered -cne ('"' + $uninstall + '"')) { throw "Invalid uninstall command: $registered" }

    $report = Join-Path $case 'native smoke.txt'
    $app = Start-Process -FilePath $exe -ArgumentList ('--smoke-test "' + $report + '"') -WindowStyle Hidden -PassThru
    Wait-ProcessResult $app 'Installed application test'
    if (!(Get-Content -LiteralPath $report -Raw).StartsWith('PASS:')) { throw 'Installed application did not pass smoke test' }

    $keep = Join-Path $install 'unrelated-user-file.txt'
    Set-Content -LiteralPath $keep -Value 'keep'
    $upgrade = Start-Process -FilePath $Installer -ArgumentList ('/S /D=' + $install) -WindowStyle Hidden -PassThru
    Wait-ProcessResult $upgrade 'Reinstall'
    $remove = Start-Process -FilePath $uninstall -ArgumentList '/S' -WindowStyle Hidden -PassThru
    Wait-ProcessResult $remove 'Uninstall bootstrap'
    for ($i = 0; $i -lt 200 -and ((Test-Path -LiteralPath $exe) -or (Test-Path -LiteralPath $removeKey)); $i++) {
        Start-Sleep -Milliseconds 100
    }
    if ((Test-Path -LiteralPath $exe) -or (Test-Path -LiteralPath $appKey) -or (Test-Path -LiteralPath $removeKey) -or
        !(Test-Path -LiteralPath $keep) -or (Get-Content -LiteralPath $keep) -cne 'keep') {
        throw 'Uninstall did not remove only its payload and registry entries'
    }
    'PASS: install to a path with spaces, launch, reinstall, uninstall, and preserve unrelated files.'
    $ok = $true
} finally {
    if ($ok) {
        foreach ($item in @($keep,$report)) { if (Test-Path -LiteralPath $item) { Remove-Item -LiteralPath $item } }
        if ((Test-Path -LiteralPath $install) -and @(Get-ChildItem -LiteralPath $install -Force).Count -eq 0) {
            [IO.Directory]::Delete($install)
        }
        if (@(Get-ChildItem -LiteralPath $case -Force).Count -eq 0) { [IO.Directory]::Delete($case) }
    } else {
        Write-Warning "Fixture retained at $case"
    }
}
