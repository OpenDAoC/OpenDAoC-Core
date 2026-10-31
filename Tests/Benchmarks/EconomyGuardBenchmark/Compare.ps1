param(
    [string]$BaselineRef = '2167d51ca7',
    [string]$OutputDirectory = (Join-Path $env:TEMP ('economy-guard-benchmark-' + [Guid]::NewGuid().ToString('N'))),
    [int]$Rounds = 5
)
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$project = Join-Path $PSScriptRoot 'EconomyGuardBenchmark.csproj'
$output = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $output -Force | Out-Null
$revision = (& git -C $workspace rev-parse --verify "$BaselineRef^{commit}").Trim()
if ($LASTEXITCODE -ne 0) { throw 'Baseline revision did not resolve' }
$baselineSource = & git -C $workspace show "${revision}:GameServer/blackthorn/services/EconomyExploitDetector.cs"
if ($LASTEXITCODE -ne 0) { throw 'Baseline detector source could not be read' }
$baselinePath = Join-Path $output 'EconomyExploitDetector.baseline.cs'
[IO.File]::WriteAllLines($baselinePath, $baselineSource, [Text.UTF8Encoding]::new($false))

foreach ($variant in @('before', 'after')) {
    $buildArgs = @('build', $project, '-c', 'Release', '--verbosity', 'quiet')
    if ($variant -eq 'before') { $buildArgs += "-p:EconomyDetectorSource=$baselinePath" }
    & dotnet @buildArgs *> (Join-Path $output "$variant-build.log")
    if ($LASTEXITCODE -ne 0) { throw "Benchmark $variant build failed; see $output" }
    $assembly = Join-Path $PSScriptRoot 'bin/Release/net10.0/EconomyGuardBenchmark.dll'
    foreach ($accounts in @(1000, 10000)) {
        $result = & dotnet $assembly $accounts $Rounds
        if ($LASTEXITCODE -ne 0) { throw "Benchmark $variant/$accounts failed" }
        $report = ($result -join "`n") | ConvertFrom-Json
        $report | Add-Member -NotePropertyName Variant -NotePropertyValue $variant
        $report | Add-Member -NotePropertyName BaselineRevision -NotePropertyValue $revision
        $report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $output "$variant-$accounts.json") -Encoding utf8
        Write-Output "$variant/${accounts}: gold=$([Math]::Round($report.SingleThreadNsPerReward)) ns, XP=$([Math]::Round($report.XpSingleThreadNsPerReward)) ns; summary allocation=$([Math]::Round($report.JsonAllocatedBytes / 1MB, 2)) MiB; audit=$([Math]::Round($report.NdjsonBytesPerMinute / 1MB, 2)) MiB/min"
    }
}
Write-Output "Reports and build logs: $output"
