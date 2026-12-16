
param([string]$ReleaseDir = 'D:\coding\yueli-explorer\releases\0.2.0')
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class YueliManifestCheck {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct ACTCTX {
        public int Size;
        public uint Flags;
        public string Source;
        public ushort ProcessorArchitecture, LanguageId;
        public string AssemblyDirectory;
        public IntPtr ResourceName;
        public string ApplicationName;
        public IntPtr Module;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern IntPtr CreateActCtx(ref ACTCTX context);
    [DllImport("kernel32.dll")] private static extern void ReleaseActCtx(IntPtr handle);
    public static void Validate(string path) {
        var act = new ACTCTX { Size=Marshal.SizeOf(typeof(ACTCTX)), Flags=8, Source=path, ResourceName=new IntPtr(1) };
        var handle = CreateActCtx(ref act);
        if (handle == new IntPtr(-1))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        ReleaseActCtx(handle);
    }
}
'@
$rows = @(Get-Content -LiteralPath (Join-Path $ReleaseDir 'SHA256SUMS.txt'))
if ($rows.Count -ne 2) { throw 'Expected an installer and a portable executable' }
foreach ($row in $rows) {
    if ($row -notmatch '^([0-9a-fA-F]{64}) {2}(yueli-explorer-[0-9.]+-win-x64(?:-setup)?\.exe)$') {
        throw "Malformed checksum row: $row"
    }
    $want = $Matches[1]
    $name = $Matches[2]
    $path = (Resolve-Path -LiteralPath (Join-Path $ReleaseDir $name)).Path
    $actual = Get-FileHash -LiteralPath $path -Algorithm SHA256
    if ($actual.Hash -ine $want) { throw "SHA-256 mismatch for $name" }
    [YueliManifestCheck]::Validate($path)
    $info = Get-Item -LiteralPath $path
    [pscustomobject]@{ Package = $name; SizeMiB = [math]::Round($info.Length / 1MB, 1);
        SHA256 = $actual.Hash.ToLowerInvariant(); Signature = (Get-AuthenticodeSignature -LiteralPath $path).Status }
}
