
[CmdletBinding(DefaultParameterSetName = 'Standalone')]
param([switch]$TestInstaller,
    [Parameter(ParameterSetName = 'Standalone')][string]$RuntimeVersion = '10.0.12',
    [Parameter(ParameterSetName = 'Lite', Mandatory)][switch]$Lite,
    [string]$ArtifactRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\artifacts')))

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $repo 'src\YL-Explorer\YL-Explorer.csproj'
if (![IO.Path]::IsPathFullyQualified($ArtifactRoot)) { throw 'Use an absolute project artifact path.' }
$base = [IO.Path]::GetFullPath($ArtifactRoot)
$nsis = (Get-Command makensis.exe -ErrorAction Stop).Source
[xml]$xml = [IO.File]::ReadAllText($project)
$version = $xml.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $RuntimeVersion -notmatch '^10\.0\.\d+$') { throw 'Invalid version' }
$suffix = if ($Lite) { '-lite' } else { '' }
$name = "YL-Explorer-$version-win-x64$suffix"
$stage = Join-Path $base "cache\publish-win-x64-$version$suffix"
$build = Join-Path $base "cache\build-win-x64-$version$suffix"
$release = Join-Path $base "releases\$version"
if ($Lite) { $release = Join-Path $release 'lite' }
if ($TestInstaller) { $output = Join-Path $base "cache\installer-test-$version$suffix" } else { $output = $release }
New-Item $stage,$output -ItemType Directory -Force | Out-Null

# Keep the two hosts and their incremental compiler inputs in separate directories.
if ($Lite) { & "$PSScriptRoot\build-lite-host.ps1" -OutputDirectory "$build\native" }
[string[]]$deployment = if ($Lite) {
    '--no-self-contained', "-p:YLExplorerLiteHost=$build\native\apphost.exe"
} else {
    '--self-contained', "-p:RuntimeFrameworkVersion=$RuntimeVersion", '-p:IncludeNativeLibrariesForSelfExtract=true'
}
dotnet publish $project -c Release -r win-x64 @deployment -p:PublishSingleFile=true -p:DebugType=None `
    "-p:BaseIntermediateOutputPath=$build\obj/" "-p:BaseOutputPath=$build\bin/" -o $stage
if ($LASTEXITCODE -ne 0) { throw "Publish failed ($LASTEXITCODE)" }
$exe = Join-Path $stage 'YL-Explorer.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Missing single-file application' }

$report = Join-Path $output ("smoke-" + [Guid]::NewGuid().ToString('N') + ".txt")
try {
    $p = Start-Process -FilePath $exe -ArgumentList '--smoke-test', ('"' + $report + '"') -WindowStyle Hidden -PassThru
    if (!$p.WaitForExit(45000)) { Stop-Process -InputObject $p; throw 'Packaged smoke test timed out' }
    if (!(Test-Path -LiteralPath $report)) { throw "No packaged test receipt (exit $($p.ExitCode))" }
    $result = Get-Content -LiteralPath $report -Raw
    $result
    if ($p.ExitCode -ne 0 -or !$result.StartsWith('PASS:')) { throw 'Packaged smoke test failed' }
} finally {
    if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report }
}

$tag = if ($TestInstaller) { 'test' } else { 'setup' }
$installer = Join-Path $output "$name-$tag.exe"
$argsForNsis = @('/V2','/INPUTCHARSET','UTF8',"/DPRODUCT_VERSION=$version","/DPUBLISH_DIR=$stage","/DSETUP_OUTPUT=$installer")
if ($TestInstaller) { $argsForNsis += '/DTEST_BUILD' }
if ($Lite) { $argsForNsis += '/DLITE' }
& $nsis @argsForNsis (Join-Path $PSScriptRoot 'setup.nsi')
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $installer)) { throw 'Installer build failed' }
& "$PSScriptRoot\test-icons.ps1" -Path $exe,$installer
if (!$TestInstaller) {
    $portable = Join-Path $output "$name.exe"
    Copy-Item -LiteralPath $exe -Destination $portable -Force
    $sums = @($installer,$portable) | ForEach-Object {
        $h = Get-FileHash -LiteralPath $_ -Algorithm SHA256
        "$($h.Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($_))"
    }
    [IO.File]::WriteAllLines((Join-Path $output 'SHA256SUMS.txt'), $sums)
}
Get-Item -LiteralPath $installer | Select-Object FullName,Length
