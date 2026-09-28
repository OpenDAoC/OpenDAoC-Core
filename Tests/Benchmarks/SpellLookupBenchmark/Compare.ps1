param(
    [Parameter(Mandatory = $true)][string[]]$Before,
    [Parameter(Mandatory = $true)][string[]]$After
)
$ErrorActionPreference = 'Stop'
function Read-Rows([string[]]$Paths) {
    $rows = @{}
    foreach ($path in $Paths) {
        foreach ($line in Get-Content -LiteralPath $path) {
            if (!$line.StartsWith('{"count":')) { continue }
            $row = $line | ConvertFrom-Json
            $key = "$($row.count)/$($row.scenario)"
            if ($rows.ContainsKey($key)) {
                $existing = $rows[$key]
                if ($existing.iterations -ne $row.iterations -or $existing.checksum -ne $row.checksum) { throw "Repeated workload mismatch: $key" }
                $existing.elapsedMs = @($existing.elapsedMs) + @($row.elapsedMs)
                $existing.allocatedBytes = @($existing.allocatedBytes) + @($row.allocatedBytes)
            } else { $rows[$key] = $row }
        }
    }
    return $rows
}
function Median($Values) {
    $sorted = @($Values | Sort-Object)
    $middle = [int][Math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2 -eq 0) { return ($sorted[$middle - 1] + $sorted[$middle]) / 2 }
    return $sorted[$middle]
}
$beforeRows = Read-Rows $Before
$afterRows = Read-Rows $After
if ($beforeRows.Count -eq 0 -or $beforeRows.Count -ne $afterRows.Count) { throw 'Missing or different result rows.' }
'| Line size | Lookup | Before ns/op, median (min-max) | After ns/op, median (min-max) | Speedup | Bytes/op before / after |'
'| ---: | --- | ---: | ---: | ---: | ---: |'
foreach ($b in $beforeRows.Values | Sort-Object count,scenario) {
    $a = $afterRows["$($b.count)/$($b.scenario)"]
    if ($null -eq $a -or $a.iterations -ne $b.iterations -or $a.checksum -ne $b.checksum) { throw "Before/after workload mismatch: $($b.count)/$($b.scenario)" }
    $bm = Median $b.elapsedMs
    $am = Median $a.elapsedMs
    $br = $b.elapsedMs | Measure-Object -Minimum -Maximum
    $ar = $a.elapsedMs | Measure-Object -Minimum -Maximum
    $nsPerMs = 1e6 / $b.iterations
    '| {0} | {1} | {2:F1} ({3:F1}-{4:F1}) | {5:F1} ({6:F1}-{7:F1}) | {8:F2}x | {9:F0} / {10:F0} |' -f `
        $b.count, $b.scenario, ($bm * $nsPerMs), ($br.Minimum * $nsPerMs), ($br.Maximum * $nsPerMs), `
        ($am * $nsPerMs), ($ar.Minimum * $nsPerMs), ($ar.Maximum * $nsPerMs), ($bm / $am), `
        ((Median $b.allocatedBytes) / $b.iterations), ((Median $a.allocatedBytes) / $a.iterations)
}
