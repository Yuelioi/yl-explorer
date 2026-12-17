$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\src\YL-Explorer'
dotnet build $project -c Release
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
$targetDir = dotnet msbuild $project -nologo -p:Configuration=Release -getProperty:TargetDir
if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the Release output directory' }
$exe = Join-Path $targetDir 'YL-Explorer.exe'
$report = Join-Path ([IO.Path]::GetTempPath()) ("YL-Explorer-" + [Guid]::NewGuid().ToString('N') + ".txt")
try {
    $p = Start-Process -FilePath $exe -ArgumentList '--smoke-test', ('"' + $report + '"') -WindowStyle Hidden -PassThru
    if (-not $p.WaitForExit(40000)) {
        Stop-Process -InputObject $p -ErrorAction SilentlyContinue
        throw 'Smoke test timed out'
    }
    if (-not (Test-Path -LiteralPath $report)) { throw "No smoke result (exit $($p.ExitCode))" }
    $result = Get-Content -LiteralPath $report -Raw
    Write-Output $result
    if ($p.ExitCode -ne 0 -or -not $result.StartsWith('PASS:')) { throw 'Smoke test failed' }
} finally {
    if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report }
}
