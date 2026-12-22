
[CmdletBinding()]
param([string]$Installer, [string]$ArtifactRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\artifacts')), [switch]$Lite,
    [string]$UpgradeFrom)
$ErrorActionPreference = 'Stop'
if (![IO.Path]::IsPathFullyQualified($ArtifactRoot)) { throw 'Use an absolute project artifact path.' }
if (!$Installer) {
    $version = ([xml](Get-Content -Raw -LiteralPath "$PSScriptRoot\..\src\YL-Explorer\YL-Explorer.csproj")).Project.PropertyGroup.Version
    $suffix = if ($Lite) { '-lite' } else { '' }
    $Installer = Join-Path $ArtifactRoot "cache\installer-test-$version$suffix\YL-Explorer-$version-win-x64$suffix-test.exe"
}
$Installer = (Resolve-Path -LiteralPath $Installer).Path
if ([IO.Path]::GetFileName($Installer) -notlike '*-test.exe') { throw 'Use the -TestInstaller build, not the public installer' }
if ($Lite -ne ([IO.Path]::GetFileName($Installer) -like '*-lite-test.exe')) { throw 'Installer and -Lite do not match' }
if ($UpgradeFrom) {
    if (!$Lite) { throw 'Use a previous lite executable with -Lite.' }
    $previous = Get-Item -LiteralPath $UpgradeFrom
    if ($previous.Name -notmatch '^YL-Explorer-\d+\.\d+\.\d+-win-x64-lite\.exe$') { throw 'Expected previous lite executable' }
    $previousHash = (Get-FileHash -LiteralPath $previous.FullName).Hash
    $sums = Get-Content -LiteralPath (Join-Path $previous.DirectoryName 'SHA256SUMS.txt')
    if ($sums -notcontains "$previousHash  $($previous.Name)") { throw 'Previous portable hash mismatch' }
}
$root = Join-Path $ArtifactRoot 'task-artifacts'
$case = Join-Path $root ('setup-test-' + [Guid]::NewGuid().ToString('N'))
$install = Join-Path $case 'App With Spaces'
$appKey = 'HKCU:\Software\YL-Explorer.SetupTest\Install'
$removeKey = 'HKCU:\Software\YL-Explorer.SetupTest\Uninstall'
if ((Test-Path -LiteralPath $appKey) -or (Test-Path -LiteralPath $removeKey)) {
    throw 'A previous setup test left registry state. Inspect the previous receipt first.'
}
New-Item -ItemType Directory -Path $case -Force | Out-Null

function Wait-ProcessResult($Process, [string]$Operation, [int]$ExpectedExit = 0) {
    try {
        if (!$Process.WaitForExit(60000)) { throw "$Operation timed out" }
        if ($Process.ExitCode -ne $ExpectedExit) { throw "$Operation returned $($Process.ExitCode), expected $ExpectedExit" }
    } finally { $Process.Dispose() }
}

function Assert-UnchangedInstallation {
    if ((Get-FileHash -LiteralPath $exe).Hash -ne $appHash -or
        (Get-FileHash -LiteralPath $uninstall).Hash -ne $uninstallHash -or
        (Get-ItemProperty -LiteralPath $appKey).Path -cne $install -or
        (Get-ItemProperty -LiteralPath $removeKey).UninstallString -cne $registered -or
        (Get-Content -LiteralPath $keep) -cne 'keep' -or
        @(Get-ChildItem -LiteralPath $install -Force).Count -ne 3) {
        throw 'A blocked upgrade changed the installation or left a partial file.'
    }
}

$ok = $false
try {
    # An existing filename, even by itself, is not proof this is our directory.
    New-Item -ItemType Directory -Path $install | Out-Null
    foreach ($name in 'Uninstall.exe','YL-Explorer.exe') {
        $foreign = Join-Path $install $name
        [IO.File]::WriteAllText($foreign, 'unrelated software')
        $blocked = Start-Process -FilePath $Installer -ArgumentList ('/S /D=' + $install) -WindowStyle Hidden -PassThru
        Wait-ProcessResult $blocked "Directory with foreign $name" 1
        if ([IO.File]::ReadAllText($foreign) -cne 'unrelated software' -or
            @(Get-ChildItem -LiteralPath $install -Force).Count -ne 1 -or
            (Test-Path -LiteralPath $appKey) -or (Test-Path -LiteralPath $removeKey)) {
            throw 'Conflicting files were overwritten or an unwanted installation was registered.'
        }
        Remove-Item -LiteralPath $foreign
    }
    'PASS: refused unrelated app and uninstaller filenames before writing anything.'
    $setup = Start-Process -FilePath $Installer -ArgumentList ('/S /D=' + $install) -WindowStyle Hidden -PassThru
    Wait-ProcessResult $setup 'Install'
    $exe = Join-Path $install 'YL-Explorer.exe'
    $uninstall = Join-Path $install 'Uninstall.exe'
    if (!(Test-Path -LiteralPath $exe) -or !(Test-Path -LiteralPath $uninstall)) { throw 'Installer payload is incomplete' }
    & "$PSScriptRoot\test-icons.ps1" -Path $exe,$uninstall
    if ((Get-ItemProperty -LiteralPath $appKey).Path -cne $install) { throw 'Install path was not recorded' }
    $registered = (Get-ItemProperty -LiteralPath $removeKey).UninstallString
    if ($registered -cne ('"' + $uninstall + '"')) { throw "Invalid uninstall command: $registered" }
    $entry = Get-ItemProperty -LiteralPath $removeKey
    if ($entry.DisplayName -cnotlike 'YL-Explorer *' -or $entry.DisplayIcon -cne $exe -or
        $entry.InstallLocation -cne $install -or (Get-Item -LiteralPath $exe).VersionInfo.ProductName -cne 'YL-Explorer') {
        throw 'Installed executable and Windows application registration do not match.'
    }

    $report = Join-Path $case 'native smoke.txt'
    $app = Start-Process -FilePath $exe -ArgumentList ('--smoke-test "' + $report + '"') -WindowStyle Hidden -PassThru
    Wait-ProcessResult $app 'Installed application test'
    if (!(Get-Content -LiteralPath $report -Raw).StartsWith('PASS:')) { throw 'Installed application did not pass smoke test' }

    $keep = Join-Path $install 'unrelated-user-file.txt'
    Set-Content -LiteralPath $keep -Value 'keep'
    $appHash = (Get-FileHash -LiteralPath $exe).Hash
    $uninstallHash = (Get-FileHash -LiteralPath $uninstall).Hash
    $session = [Threading.Mutex]::new($false, 'Local\YL-Explorer.SetupTest')
    try {
        if (!$session.WaitOne(0)) { throw 'Test session is already busy' }
        try {
            $blocked = Start-Process -FilePath $Installer -ArgumentList ('/S /D=' + $install) -WindowStyle Hidden -PassThru
            Wait-ProcessResult $blocked 'Install while a portable session is active' 1
            Assert-UnchangedInstallation
        } finally { $session.ReleaseMutex() }
    } finally { $session.Dispose() }
    'PASS: an active session blocked the upgrade without changing the installation.'
    if ($Lite) {
        # Only this test process sees an empty .NET root. Never change the machine.
        $emptyRoot = New-Item -ItemType Directory -Path (Join-Path $case 'Empty dotnet root')
        $start = [Diagnostics.ProcessStartInfo]::new($Installer, '/S /D=' + $install)
        $start.UseShellExecute = $false
        $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
        $start.Environment['DOTNET_ROOT_X64'] = $emptyRoot.FullName
        Wait-ProcessResult ([Diagnostics.Process]::Start($start)) 'Upgrade without .NET' 2
        [IO.Directory]::Delete($emptyRoot.FullName)
        Assert-UnchangedInstallation
        'PASS: missing runtime stopped the upgrade before replacing anything.'
    }
    # A failed upgrade must leave the working installation and unrelated data intact.
    $busy = [IO.File]::Open($exe, 'Open', 'Read', 'Read')
    try {
        $blocked = Start-Process -FilePath $Installer -ArgumentList ('/S /D=' + $install) -WindowStyle Hidden -PassThru
        Wait-ProcessResult $blocked 'Install while in use' 1
    } finally { $busy.Dispose() }
    Assert-UnchangedInstallation
    # The installer stages the previous application first. Verify it is put
    # back when the second executable cannot be acquired.
    $originalWrite = [IO.File]::GetLastWriteTimeUtc($exe)
    $busy = [IO.File]::Open($uninstall, 'Open', 'Read', 'Read')
    try {
        $blocked = Start-Process -FilePath $Installer -ArgumentList ('/S /D=' + $install) -WindowStyle Hidden -PassThru
        Wait-ProcessResult $blocked 'Upgrade while uninstaller is locked' 1
    } finally { $busy.Dispose() }
    Assert-UnchangedInstallation
    if ([IO.File]::GetLastWriteTimeUtc($exe) -ne $originalWrite) { throw 'Original app was replaced.' }
    'PASS: both originals and registration survived a locked uninstaller.'
    $upgrade = Start-Process -FilePath $Installer -ArgumentList ('/S /D=' + $install) -WindowStyle Hidden -PassThru
    Wait-ProcessResult $upgrade 'Reinstall'
    if ((Get-FileHash -LiteralPath $exe).Hash -ne $appHash -or
        (Get-FileHash -LiteralPath $uninstall).Hash -ne $uninstallHash -or
        @(Get-ChildItem -LiteralPath $install -Force).Count -ne 3) {
        throw 'Reinstall left the wrong application files or temporary files.'
    }
    if ($UpgradeFrom) {
        $expected = $appHash
        if ($expected -eq $previousHash) { throw 'Upgrade fixture is identical to the target.' }
        # Replace only the disposable test copy. Never start the previous release.
        Copy-Item -LiteralPath $previous.FullName -Destination $exe -Force
        $appHash = $previousHash
        Assert-UnchangedInstallation
        $emptyRoot = New-Item -ItemType Directory -Path (Join-Path $case 'Empty upgrade root')
        $start.Environment['DOTNET_ROOT_X64'] = $emptyRoot.FullName
        Wait-ProcessResult ([Diagnostics.Process]::Start($start)) 'Previous version without .NET' 2
        Assert-UnchangedInstallation
        [IO.Directory]::Delete($emptyRoot.FullName)
        $upgrade = Start-Process -FilePath $Installer -ArgumentList ('/S /D=' + $install) -WindowStyle Hidden -PassThru
        Wait-ProcessResult $upgrade 'Previous version upgrade'
        $appHash = $expected
        Assert-UnchangedInstallation
        if ((Get-FileHash -LiteralPath $previous.FullName).Hash -ne $previousHash) { throw 'Previous delivery changed.' }
        'PASS: upgrading a previous lite EXE preserved it when blocked and installed the expected release when ready.'
    }
    $remove = Start-Process -FilePath $uninstall -ArgumentList '/S' -WindowStyle Hidden -PassThru
    Wait-ProcessResult $remove 'Uninstall bootstrap'
    for ($i = 0; $i -lt 200 -and ((Test-Path -LiteralPath $exe) -or (Test-Path -LiteralPath $removeKey)); $i++) {
        Start-Sleep -Milliseconds 100
    }
    if ((Test-Path -LiteralPath $exe) -or (Test-Path -LiteralPath $appKey) -or (Test-Path -LiteralPath $removeKey) -or
        !(Test-Path -LiteralPath $keep) -or (Get-Content -LiteralPath $keep) -cne 'keep') {
        throw 'Uninstall did not remove only its payload and registry entries'
    }
    'PASS: install to a path with spaces, launch, preserve a locked installation, reinstall, uninstall, and keep unrelated files.'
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
