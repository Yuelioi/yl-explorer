
[CmdletBinding()]
param([switch]$TestInstaller, [string]$RuntimeVersion = '10.0.12')

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $repo 'src\YueliExplorer\YueliExplorer.csproj'
$base = 'D:\coding\yueli-explorer'
$nsis = (Get-Command makensis.exe -ErrorAction Stop).Source
[xml]$xml = [IO.File]::ReadAllText($project)
$version = $xml.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $RuntimeVersion -notmatch '^10\.0\.\d+$') { throw 'Invalid version' }
$stage = Join-Path $base "cache\publish-win-x64-$version"
$release = Join-Path $base "releases\$version"
if ($TestInstaller) { $output = Join-Path $base "cache\installer-test-$version" } else { $output = $release }
New-Item $stage,$output -ItemType Directory -Force | Out-Null

dotnet publish $project -c Release -r win-x64 --self-contained "-p:RuntimeFrameworkVersion=$RuntimeVersion" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o $stage
if ($LASTEXITCODE -ne 0) { throw "Publish failed ($LASTEXITCODE)" }
$exe = Join-Path $stage 'YueliExplorer.exe'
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
$installer = Join-Path $output "yueli-explorer-$version-win-x64-$tag.exe"
$argsForNsis = @('/V2',"/DPRODUCT_VERSION=$version","/DPUBLISH_DIR=$stage","/DSETUP_OUTPUT=$installer")
if ($TestInstaller) { $argsForNsis += '/DTEST_BUILD' }
& $nsis @argsForNsis (Join-Path $PSScriptRoot 'setup.nsi')
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $installer)) { throw 'Installer build failed' }
if (!$TestInstaller) {
    $portable = Join-Path $output "yueli-explorer-$version-win-x64.exe"
    Copy-Item -LiteralPath $exe -Destination $portable -Force
    $sums = @($installer,$portable) | ForEach-Object {
        $h = Get-FileHash -LiteralPath $_ -Algorithm SHA256
        "$($h.Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($_))"
    }
    [IO.File]::WriteAllLines((Join-Path $output 'SHA256SUMS.txt'), $sums)
}
Get-Item -LiteralPath $installer | Select-Object FullName,Length
