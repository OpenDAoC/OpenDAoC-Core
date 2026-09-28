param(
    [Parameter(Mandatory = $true)][string] $Assembly,
    [Parameter(Mandatory = $true)][string] $OutputFile
)
$ErrorActionPreference = 'Stop'
$assemblyPath = (Resolve-Path -LiteralPath $Assembly).Path
$outputPath = [IO.Path]::GetFullPath($OutputFile)
$mutex = [Threading.Mutex]::new($false, 'Local\BlackthornPerfAuditBenchmarks20260927')
$acquired = $false
try {
    try {
        $acquired = $mutex.WaitOne()
    } catch [Threading.AbandonedMutexException] {
        $acquired = $true
    }
    # A fixed JIT policy avoids different tier transitions across the two revisions.
    $oldTiering = $env:DOTNET_TieredCompilation
    $env:DOTNET_TieredCompilation = '0'
    try {
        & dotnet $assemblyPath > $outputPath
        if ($LASTEXITCODE -ne 0) { throw "Benchmark failed: $LASTEXITCODE" }
    } finally {
        $env:DOTNET_TieredCompilation = $oldTiering
    }
} finally {
    if ($acquired) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
Write-Output "Benchmark completed: $outputPath"
