[CmdletBinding()]
param([Parameter(Mandatory)][string[]]$Path)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Check the default icon as Windows sees it. MUI can replace a perfectly valid
# Icon directive with its own icon late in the installer build.
function Get-IconDigest([string]$File, [int]$Size) {
    $icon = [Drawing.Icon]::ExtractIcon($File, 0, $Size)
    if (!$icon) { throw "No application icon in $File" }
    $buffer = [IO.MemoryStream]::new()
    $bitmap = $null
    try {
        $bitmap = $icon.ToBitmap()
        $bitmap.Save($buffer, [Drawing.Imaging.ImageFormat]::Png)
        return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($buffer.ToArray()))
    } finally {
        if ($bitmap) { $bitmap.Dispose() }
        $buffer.Dispose()
        $icon.Dispose()
    }
}

$source = (Resolve-Path -LiteralPath "$PSScriptRoot\..\src\YL-Explorer\app.ico").Path
$ico = [IO.File]::ReadAllBytes($source)
$count = [BitConverter]::ToUInt16($ico, 4)
if (!$count) { throw 'Empty application icon' }
$targets = @($Path | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
for ($i = 0; $i -lt $count; $i++) {
    $size = [int]$ico[6 + $i * 16]
    if (!$size) { $size = 256 }
    $expected = Get-IconDigest $source $size
    foreach ($file in $targets) {
        if ((Get-IconDigest $file $size) -cne $expected) {
            throw "Wrong application icon at $size px in $file"
        }
    }
}
"PASS: Windows extracted matching icons at $count sizes from $($targets.Count) executable(s)."
