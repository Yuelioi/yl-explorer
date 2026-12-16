[CmdletBinding()]
param([ValidateSet('Status','Enable','Disable','Test')][string]$Action = 'Status')

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$exe = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\src\YueliExplorer\bin\Release\net10.0-windows\YueliExplorer.exe'))
# Use a unique static verb instead of overwriting Explorer's own "open" verb.
$verb = 'YueliExplorer.OpenFolder'
$label = 'Open in Yueli Explorer'
# Appending \. avoids a trailing backslash escaping a closing quote (e.g. E:\).
$command = '"' + $exe + '" --shell-folder "%1\."'
$hk = [Microsoft.Win32.Registry]::CurrentUser
$root = 'Software\Classes'
$state = 'Software\YueliExplorer\FolderRouting'
$classes = @('Directory','Drive')
$testPrefix = $null
$lock = [Threading.Mutex]::new($false, 'Local\YueliExplorer.FolderRouting')
$owned = $false

function Read-Value([string]$Path, [string]$Name = '') {
    $key = $hk.OpenSubKey($Path)
    if ($null -eq $key) { return @{ Present = $false } }
    try {
        if ($key.GetValueNames() -notcontains $Name) { return @{ Present = $false } }
        return @{ Present = $true; Kind = $key.GetValueKind($Name).ToString()
            Data = $key.GetValue($Name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames) }
    } finally { $key.Dispose() }
}

function Write-Value([string]$Path, [string]$Name, [string]$Kind, [object]$Data) {
    $key = $hk.CreateSubKey($Path)
    try { $key.SetValue($Name, $Data, [Microsoft.Win32.RegistryValueKind]$Kind) }
    finally { $key.Dispose() }
}

function Remove-Value([string]$Path, [string]$Name = '') {
    $key = $hk.OpenSubKey($Path, $true)
    if ($null -eq $key) { return }
    try { $key.DeleteValue($Name, $false) }
    finally { $key.Dispose() }
}

function Key-Exists([string]$Path) {
    $key = $hk.OpenSubKey($Path)
    if ($null -eq $key) { return $false }
    $key.Dispose()
    return $true
}

function Remove-EmptyKey([string]$Path) {
    $key = $hk.OpenSubKey($Path)
    if ($null -eq $key) { return }
    try { $empty = $key.ValueCount -eq 0 -and $key.SubKeyCount -eq 0 }
    finally { $key.Dispose() }
    if ($empty) { $hk.DeleteSubKey($Path, $false) }
}

function Matches($value, [string]$Expected) {
    return $value.Present -and $value.Kind -ceq 'String' -and $value.Data -ceq $Expected
}

function Notify-Shell {
    if ($testPrefix) { return }
    if (-not ('YueliExplorer.RoutingNotice' -as [type])) {
        Add-Type -Namespace YueliExplorer -Name RoutingNotice -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("shell32.dll")]
public static extern void SHChangeNotify(int eventId, uint flags, System.IntPtr first, System.IntPtr second);
'@
    }
    [YueliExplorer.RoutingNotice]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
}

function Get-Journal {
    $stored = Read-Value $state 'Journal'
    if (!$stored.Present) { return $null }
    if ($stored.Kind -cne 'String') { throw 'Invalid rollback journal type. No changes made.' }
    $data = ConvertFrom-Json -InputObject $stored.Data
    if ($data.Version -ne 1 -or @($data.Entries).Count -ne $classes.Count -or
        ($data.Entries.Class -join ',') -cne ($classes -join ',') -or
        $data.Command -notmatch '^"[^"\r\n]+" --shell-folder "%1\\\."$') {
        throw 'Invalid rollback journal. No changes made.'
    }
    foreach ($entry in $data.Entries) {
        if ($entry.Default.Present -and ($entry.Default.Kind -cnotin @('String','ExpandString') -or $entry.Default.Data -isnot [string])) {
            throw 'Invalid rollback default. No changes made.'
        }
    }
    return $data
}

function Get-Status {
    $j = Get-Journal
    foreach ($class in $classes) {
        $shell = "$root\$class\shell"
        $v = Read-Value $shell
        $handler = Read-Value "$shell\$verb\command"
        [pscustomobject]@{
            Entry = $class
            UserDefault = if ($v.Present) { $v.Data } else { '(inherits system)' }
            OwnDefault = Matches $v $verb
            OwnHandler = $null -ne $j -and (Matches $handler $j.Command)
            CurrentBuild = Matches $handler $command
            Recoverable = $null -ne $j
        }
    }
}

function Disable-Routing {
    $j = Get-Journal
    if ($null -eq $j) { return }
    foreach ($entry in $j.Entries) {
        $classKey = "$root\$($entry.Class)"
        $shell = "$classKey\shell"
        $custom = "$shell\$verb"
        # Never revert a newer default set by another app or by the user.
        if (Matches (Read-Value $shell) $verb) {
            if ($entry.Default.Present) {
                Write-Value $shell '' $entry.Default.Kind $entry.Default.Data
            } else {
                Remove-Value $shell
            }
        }
        if (Matches (Read-Value "$custom\command") $j.Command) {
            Remove-Value "$custom\command"
        }
        Remove-EmptyKey "$custom\command"
        if (Matches (Read-Value $custom) $label) { Remove-Value $custom }
        Remove-EmptyKey $custom
        if (!$entry.ShellExisted) { Remove-EmptyKey $shell }
        if (!$entry.ClassExisted) { Remove-EmptyKey $classKey }
    }
    Notify-Shell
    Remove-Value $state 'Journal'
    Remove-EmptyKey $state
}

function Enable-Routing {
    if (!$testPrefix -and !(Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw 'Build the Release executable first. No changes made.'
    }
    $existing = Get-Journal
    if ($null -ne $existing) {
        $current = @(Get-Status)
        if ($current.Where({$_.OwnDefault -and $_.OwnHandler -and $_.CurrentBuild}).Count -eq $classes.Count) { return }
        throw 'Routing is already configured or partially applied. Run Disable before Enable.'
    }

    $entries = foreach ($class in $classes) {
        $classKey = "$root\$class"
        $shell = "$classKey\shell"
        $previous = Read-Value $shell
        if ($previous.Present -and ($previous.Kind -cnotin @('String','ExpandString') -or ($previous.Data -ieq $verb))) {
            throw "Unsupported or orphaned default for $class. No changes made."
        }
        if (Key-Exists "$shell\$verb") { throw "Existing $verb on $class. No changes made." }
        @{ Class = $class; ClassExisted = Key-Exists $classKey; ShellExisted = Key-Exists $shell; Default = $previous }
    }
    # Persist the undo record BEFORE touching folder associations.
    $journal = @{ Version = 1; Command = $command; Entries = @($entries) } | ConvertTo-Json -Depth 6 -Compress
    Write-Value $state 'Journal' 'String' $journal
    try {
        foreach ($class in $classes) {
            $shell = "$root\$class\shell"
            Write-Value "$shell\$verb" '' 'String' $label
            Write-Value "$shell\$verb\command" '' 'String' $command
            Write-Value $shell '' 'String' $verb
        }
        $current = @(Get-Status)
        if ($current.Where({$_.OwnDefault -and $_.OwnHandler -and $_.CurrentBuild}).Count -ne $classes.Count) {
            throw 'Written values did not match.'
        }
        Notify-Shell
    } catch {
        Disable-Routing
        throw
    }
}

function Assert([bool]$Ok, [string]$Message) {
    if (!$Ok) { throw "Test failed: $Message" }
}

function Test-Routing {
    # This does not write HKCU\Software\Classes or broadcast to Windows.
    $script:testPrefix = 'Software\YueliExplorer.RoutingTest.' + [Guid]::NewGuid().ToString('N')
    $script:root = "$testPrefix\Classes"
    $script:state = "$testPrefix\State"
    $directory = "$root\Directory\shell"
    $drive = "$root\Drive\shell"
    try {
        Write-Value $directory '' 'ExpandString' '%YUELI_TEST_UNEXPANDED%'
        Write-Value $directory 'Unrelated' 'String' 'untouched'
        Enable-Routing
        $before = (Read-Value $state 'Journal').Data
        Enable-Routing
        Assert ((Read-Value $state 'Journal').Data -ceq $before) 'second enable must not replace backup'
        Assert ((@(Get-Status).Where({$_.OwnDefault -and $_.OwnHandler})).Count -eq 2) 'both handlers installed'
        Disable-Routing
        $old = Read-Value $directory
        Assert ($old.Kind -ceq 'ExpandString' -and $old.Data -ceq '%YUELI_TEST_UNEXPANDED%') 'restore exact unexpanded value and kind'
        Assert (!(Key-Exists "$root\Drive")) 'remove only the newly created drive keys'
        Assert ((Read-Value $directory 'Unrelated').Data -ceq 'untouched') 'preserve unrelated values'
        Assert (!(Key-Exists "$directory\$verb")) 'remove own verb'
        Assert (!(Read-Value $state 'Journal').Present) 'remove completed backup'
        Disable-Routing
        Write-Value $drive '' 'String' ''
        Enable-Routing
        # Emulate a crash before writing the Directory default and a later independent Drive edit.
        Write-Value $directory '' 'String' 'later-directory-default'
        Write-Value $drive '' 'String' 'later-drive-default'
        Disable-Routing
        Assert (Matches (Read-Value $directory) 'later-directory-default') 'preserve later directory default'
        Assert (Matches (Read-Value $drive) 'later-drive-default') 'preserve later drive default'
        Assert (!(Key-Exists "$drive\$verb")) 'clean drive verb after another app changed the default'
        Write-Value $drive '' 'String' ''
        Enable-Routing
        Disable-Routing
        Assert (Matches (Read-Value $drive) '') 'restore an explicitly empty default value'
        Write-Value "$drive\$verb\command" '' 'String' 'pre-existing'
        $refused = $false
        try { Enable-Routing } catch { $refused = $_.Exception.Message -like 'Existing *' }
        Assert $refused 'refuse to clobber a pre-existing verb'
        Assert (Matches (Read-Value "$drive\$verb\command") 'pre-existing') 'preserve pre-existing verb'
        Assert (!(Key-Exists "$directory\$verb")) 'conflict preflight must write neither handler'
        'PASS: scratch HKCU only; enable, idempotence, rollback, exact value types, conflict checks and later defaults.'
    } finally {
        if ($testPrefix -match '^Software\\YueliExplorer\.RoutingTest\.[0-9a-f]{32}$') {
            $hk.DeleteSubKeyTree($testPrefix, $false)
        }
    }
}

try {
    try { $owned = $lock.WaitOne([TimeSpan]::FromSeconds(10)) }
    catch [Threading.AbandonedMutexException] { $owned = $true }
    if (!$owned) { throw 'Another folder routing command is still running.' }
    switch ($Action) {
        'Enable' { Enable-Routing; Get-Status }
        'Disable' { Disable-Routing; Get-Status }
        'Status' { Get-Status }
        'Test' { Test-Routing }
    }
} finally {
    if ($owned) { $lock.ReleaseMutex() }
    $lock.Dispose()
}
