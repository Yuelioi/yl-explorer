
param([string]$ReleaseDir, [switch]$Lite, [string]$ExpectedVersion)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$ExpectedVersion) {
    $ExpectedVersion = ([xml](Get-Content -Raw -LiteralPath "$PSScriptRoot\..\src\YL-Explorer\YL-Explorer.csproj")).Project.PropertyGroup.Version
}
if ($ExpectedVersion -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid expected version' }
if (!$ReleaseDir) {
    $ReleaseDir = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot "..\artifacts\releases\$ExpectedVersion"))
    if ($Lite) { $ReleaseDir = Join-Path $ReleaseDir 'lite' }
}
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class YLExplorerManifestCheck {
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
$suffix = if ($Lite) { '-lite' } else { '' }
$pattern = '^([0-9a-fA-F]{64}) {2}(YL-Explorer-(\d+\.\d+\.\d+)-win-x64' + $suffix + '(?:-setup)?\.exe)$'
$pair = @()
foreach ($row in $rows) {
    if ($row -cnotmatch $pattern) {
        throw "Malformed checksum row: $row"
    }
    $want = $Matches[1]
    $name = $Matches[2]
    if ($Matches[3] -cne $ExpectedVersion) { throw "Expected version $ExpectedVersion, got $name" }
    $stem = "YL-Explorer-$ExpectedVersion-win-x64$suffix"
    $pair += $name
    $path = (Resolve-Path -LiteralPath (Join-Path $ReleaseDir $name)).Path
    $actual = Get-FileHash -LiteralPath $path -Algorithm SHA256
    if ($actual.Hash -ine $want) { throw "SHA-256 mismatch for $name" }
    [YLExplorerManifestCheck]::Validate($path)
    $info = Get-Item -LiteralPath $path
    $v = $info.VersionInfo
    if ($name.EndsWith('-setup.exe')) {
        if (!$v.ProductName.StartsWith('YL-Explorer ', [StringComparison]::Ordinal)) {
            throw "Unexpected installer product name for $name"
        }
    } elseif ($v.ProductName -cne 'YL-Explorer' -or $v.OriginalFilename -cne 'YL-Explorer.dll') {
        throw "Unexpected application identity for $name"
    }
    if ("$($v.FileMajorPart).$($v.FileMinorPart).$($v.FileBuildPart)" -cne $ExpectedVersion) {
        throw "Embedded file version $($v.FileVersion) does not match $name"
    }
    [pscustomobject]@{ Package = $name; Bytes = $info.Length; SizeMiB = [math]::Round($info.Length / 1MB, 3);
        SHA256 = $actual.Hash.ToLowerInvariant(); Signature = (Get-AuthenticodeSignature -LiteralPath $path).Status }
}
if ($pair -cnotcontains "$stem.exe" -or $pair -cnotcontains "$stem-setup.exe") {
    throw 'Expected matching portable and installer versions'
}
