# Run from a Windows desktop session. The test build does not write to the live app.
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Kiku.csproj'
$exe = Join-Path $PSScriptRoot 'bin\Debug\net10.0-windows\win-x64\表情快发.exe'
$dest = Join-Path ([IO.Path]::GetTempPath()) ('EmojiHub-' + [Guid]::NewGuid().ToString('N'))
$report = Join-Path $dest '结果.txt'
dotnet build $project -c Debug -p:Verification=true --nologo -v:minimal
if ($LASTEXITCODE -ne 0) { throw 'Verification build failed' }

Write-Output "Report: $report"
$process = Start-Process -FilePath $exe -ArgumentList @('--verify', ('"' + $dest + '"')) -WindowStyle Hidden -Wait -PassThru
if (-not (Test-Path -LiteralPath $report -PathType Leaf)) { throw 'No test report' }
$lines = Get-Content -LiteralPath $report -Encoding UTF8
if ($process.ExitCode -ne 0 -or $lines[-1] -ne 'ALL CHECKS PASSED') {
    $lines | Select-Object -Last 20
    throw "Verification failed (exit code $($process.ExitCode))"
}
Write-Output "$(@($lines | Where-Object { $_ -like 'OK   *' }).Count) checks passed."
