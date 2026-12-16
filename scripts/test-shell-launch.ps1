
# Exercise a real ShellExecuteEx without changing the Explorer default or launching any visible window.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class YueliShellDispatch {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct ExecuteInfo {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public string lpVerb;
        public string lpFile;
        public string lpParameters;
        public string lpDirectory;
        public int nShow;
        public IntPtr hInstApp, lpIDList;
        public string lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr iconOrMonitor, hProcess;
    }
    [DllImport("shell32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)] private static extern bool ShellExecuteEx(ref ExecuteInfo info);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr process, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    public static void Invoke(string target, IntPtr isolatedClass) {
        var info = new ExecuteInfo { cbSize=Marshal.SizeOf(typeof(ExecuteInfo)), fMask=0x543,
            lpFile=target, hkeyClass=isolatedClass, nShow=0 };
        if (!ShellExecuteEx(ref info))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        if (info.hProcess==IntPtr.Zero) throw new InvalidOperationException("Static test command did not start a process");
        try {
            uint code;
            if (WaitForSingleObject(info.hProcess, 10000)!=0 || !GetExitCodeProcess(info.hProcess, out code) || code!=0)
                throw new InvalidOperationException("Static test command did not complete successfully");
        } finally { CloseHandle(info.hProcess); }
    }
}
'@
$base = 'D:\coding\yueli-explorer\task-artifacts'
$tag = [Guid]::NewGuid().ToString('N')
$test = Join-Path $base ("shell-" + $tag)
$space = Join-Path $test '目录 with spaces'
$script = Join-Path $test 'receipt.ps1'
$receipt = Join-Path $test 'result.txt'
$reg = 'Software\YueliExplorer.ShellLaunchTest.' + $tag
$root = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($reg)
try {
    New-Item -ItemType Directory -Path $space -Force | Out-Null
    @'
param([string]$Receipt,[string]$Folder)
$ErrorActionPreference='Stop'
[IO.File]::WriteAllText($Receipt,[IO.Path]::GetFullPath($Folder))
'@ | Set-Content -LiteralPath $script -Encoding UTF8
    $hostPath = (Get-Process -Id $PID).Path
    $shell = $root.CreateSubKey('shell')
    try {
        $shell.SetValue('', 'YueliExplorer.OpenFolder')
        $cmd = $shell.CreateSubKey('YueliExplorer.OpenFolder\command')
        try { $cmd.SetValue('', ('"' + $hostPath + '" -NoLogo -NoProfile -NonInteractive -File "' + $script + '" "' + $receipt + '" "%1\."')) }
        finally { $cmd.Dispose() }
    } finally { $shell.Dispose() }
    [YueliShellDispatch]::Invoke($space, $root.Handle.DangerousGetHandle())
    if (!(Test-Path -LiteralPath $receipt) -or [IO.File]::ReadAllText($receipt) -cne $space) {
        throw 'Shell dispatch did not preserve the full Unicode, space-containing folder path.'
    }
    'PASS: ShellExecuteEx ran the isolated default verb without changing the real Explorer defaults.'
} finally {
    $root.Dispose()
    if ($reg -match '^Software\\YueliExplorer\.ShellLaunchTest\.[0-9a-f]{32}$') {
        [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($reg,$false)
    }
    foreach ($p in @($script,$receipt)) { if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p } }
    if (Test-Path -LiteralPath $space) { [IO.Directory]::Delete($space) }
    if (Test-Path -LiteralPath $test) { [IO.Directory]::Delete($test) }
}
