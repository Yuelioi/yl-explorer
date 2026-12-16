
# Query Windows itself in a child PowerShell process. The HKCR redirect is process-local.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($MyInvocation.InvocationName -eq '.') { throw 'Run this script normally, not by dot-sourcing.' }
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class YueliAssocProbe {
    public static readonly IntPtr Hkcr = new IntPtr(unchecked((int)0x80000000));
    [DllImport("advapi32.dll")] public static extern int RegOverridePredefKey(IntPtr predefined, IntPtr replacement);
    [DllImport("shlwapi.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int AssocQueryStringW(uint flags, uint kind, string assoc, string verb, StringBuilder output, ref uint count);
    public static string Query(string association) {
        var text = new StringBuilder(8192);
        uint length = (uint)text.Capacity;
        int hr = AssocQueryStringW(0, 1, association, null, text, ref length); // ASSOCSTR_COMMAND, default verb
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        return text.ToString();
    }
}
'@
$classes = 'Software\YueliExplorer.AssocProbe.' + [Guid]::NewGuid().ToString('N')
$root = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($classes)
$redirected = $false
try {
    $exe = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\src\YueliExplorer\bin\Release\net10.0-windows\YueliExplorer.exe'))
    $command = '"' + $exe + '" --shell-folder "%1\."'
    foreach ($class in 'Directory','Drive') {
        $shell = $root.CreateSubKey("$class\shell")
        try {
            $shell.SetValue('', 'YueliExplorer.OpenFolder', [Microsoft.Win32.RegistryValueKind]::String)
            $key = $shell.CreateSubKey('YueliExplorer.OpenFolder\command')
            try { $key.SetValue('', $command, [Microsoft.Win32.RegistryValueKind]::String) }
            finally { $key.Dispose() }
        } finally { $shell.Dispose() }
    }
    $result = [YueliAssocProbe]::RegOverridePredefKey([YueliAssocProbe]::Hkcr, $root.Handle.DangerousGetHandle())
    if ($result -ne 0) { throw "Process-local HKCR redirect failed: $result" }
    $redirected = $true
    foreach ($class in 'Directory','Drive') {
        $actual = [YueliAssocProbe]::Query($class)
        if ($actual -cne $command) { throw "Windows resolved a different default command for $class" }
    }
    'PASS: Windows resolved the default Directory and Drive verbs through an isolated HKCR view.'
} finally {
    if ($redirected) { [void][YueliAssocProbe]::RegOverridePredefKey([YueliAssocProbe]::Hkcr, [IntPtr]::Zero) }
    $root.Dispose()
    if ($classes -match '^Software\\YueliExplorer\.AssocProbe\.[0-9a-f]{32}$') {
        [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($classes, $false)
    }
}
