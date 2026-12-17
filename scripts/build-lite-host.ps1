[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (![IO.Path]::IsPathFullyQualified($OutputDirectory)) { throw 'Expected an absolute host build directory.' }
$locator = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $locator -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Visual Studio C++ x64 build tools are required for the lite host.' }
$vcVersion = (Get-Content -LiteralPath "$vs\VC\Auxiliary\Build\Microsoft.VCToolsVersion.default.txt" -Raw).Trim()
$vc = "$vs\VC\Tools\MSVC\$vcVersion"
$kits = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots' -Name KitsRoot10).KitsRoot10
$kit = Get-ChildItem -LiteralPath "$kits\Include" -Directory | Where-Object {
    $_.Name -match '^10\.0\.\d+\.\d+$' -and (Test-Path -LiteralPath "$($_.FullName)\um\Windows.h")
} | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 -ExpandProperty Name
$dotnet = Split-Path -Parent (Get-Command dotnet.exe).Source
$pack = Get-ChildItem -LiteralPath "$dotnet\packs\Microsoft.NETCore.App.Host.win-x64" -Directory |
    Where-Object { $_.Name -match '^10\.0\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 -ExpandProperty FullName
if (!$kit -or !$pack) { throw 'Windows SDK and .NET 10 x64 apphost pack are required.' }
$native = "$pack\runtimes\win-x64\native"
$inc = "$kits\Include\$kit"
$lib = "$kits\Lib\$kit"
$source = (Resolve-Path -LiteralPath "$PSScriptRoot\..\src\LiteHost\Launcher.cpp").Path
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$output = Join-Path $OutputDirectory 'apphost.exe'
# Statically link the .NET SDK resolver and CRT so the guide works on a clean Windows machine.
& "$vc\bin\Hostx64\x64\cl.exe" /nologo /utf-8 /std:c++17 /O1 /MT /W4 /WX /GS /guard:cf /Gy /Gw /DUNICODE /D_UNICODE `
    "/I$vc\include" "/I$inc\shared" "/I$inc\ucrt" "/I$inc\um" "/I$native" "/Fo$OutputDirectory\host.obj" $source `
    /link /NOLOGO /Brepro /INCREMENTAL:NO /OPT:REF /OPT:ICF /CETCOMPAT /DYNAMICBASE /NXCOMPAT /MANIFEST:NO `
    "/OUT:$output" "/LIBPATH:$vc\lib\x64" "/LIBPATH:$lib\um\x64" "/LIBPATH:$lib\ucrt\x64" `
    "$native\libnethost.lib" user32.lib shell32.lib comctl32.lib advapi32.lib ole32.lib
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $output)) { throw 'Building the native lite host failed.' }
