# Quest indicator completion checks: linear scan

`GameNPC.GetQuestIndicator` calls `GamePlayer.HasQuestToFinishAt` during NPC/world updates. Previously each call allocated a LINQ type-filter iterator and each eligible active reward quest sorted its goals into a new list and searched that list, while holding the player quest lock. This change enumerates dictionary keys directly and scans each goal list once, without sorting, temporary collections, delegates, or a cache requiring invalidation. The existing lock is retained.

The sorted first occurrence of the current goal ID is last **if and only if** that ID occurs exactly once and belongs to the last element of the stable goal-index ordering. The scan counts matching IDs and selects the last list entry with the greatest index. This preserves unsorted inputs, equal indexes, duplicate IDs, detached current-goal objects, empty lists, and absent IDs. The completed-quest/finisher shortcut still runs first. Area quests and null current goals still skip processing. Virtual `CanFinishQuestAtNPC` is called in the same quest order, with the same arguments, only when the old last-goal condition would have called it. Its answer and side effects retain their short-circuit behavior.

## Evidence and scope

The audit's historical July 30 30-second sampled trace attributed 124.64 ms of nearest-GameServer-frame elapsed time (118.56 ms CPU) to this method. The quiet September 27 30-second trace did not identify it as dominant. This is a loaded-world scaling improvement, not an explanation of the 136,864 monitor contentions in the September 27 counter capture. No production traces or player data are included here. These measurements are local method benchmarks, not a deployed server before/after or a measurement of lock contention.

## Measurement method

- Baseline production revision: `bd6484fbbd486bf4575ed31b2405337fc5113aaa`, verified against Blackthorn `master` before editing production code.
- Release builds, .NET 10.0.12 / SDK 10.0.401, Windows 10.0.26200 x64, AMD Ryzen 5 5600X, 12 logical CPUs. Default console runtime GC configuration; tiered compilation disabled identically with `DOTNET_TieredCompilation=0`.
- The unchanged baseline GameServer assembly was saved before editing `GamePlayer.cs`. The final, byte-identical harness was copied into both baseline and fixed output directories. Both subprocesses invoke the real `GamePlayer.HasQuestToFinishAt`, real `CheckGoalsCompleted`, real player-bound `DQRQuestGoal.Current`, and real base `CanFinishQuestAtNPC`. No rewritten legacy implementation or mocked timed override is used.
- Synthetic setup uses reflection to initialize runtime objects without starting the server or database. Reflection, fixture allocation, verification, sorting sample times, console output, and forced collections occur outside timing. The player reference and custom progress properties are populated so the existing goal-progress formatting/parsing cost is included.
- 27 cases: 1/8/20 active reward quests × 1/8/32 goals × three outcomes. Each batch makes 32,768 calls (512 sweeps over 64 different NPCs). Goal input is descending with equal-index ties. The eligible quest is last, exercising every preceding quest.
- `no-match`: incomplete goals, no eligibility triggers. `last-goal-match`: the last quest has a matching advance-step trigger on its last goal; the real base implementation returns true for each NPC. `completed-match`: all goals complete, only NPC 63 matches the last quest's finisher ID; other calls still exercise the old sort path.
- Five warmup batches per case, then eleven measured batches. Report elapsed min/median/nearest-rank p95 nanoseconds per call (with eleven samples p95 is the maximum), and `GC.GetAllocatedBytesForCurrentThread` bytes/call. Setup is excluded; timed GC costs are included. Every NPC's expected answer is checked before timing and every timed batch verifies its checksum. Expected total checksum per case is 0 / 360,448 / 5,632 respectively.
- Final builds, focused tests, and paired benchmark subprocesses were serialized with the other audit chats using Windows mutex `Local\BlackthornPerfAuditBenchmarks20260927`. This comparison holds the mutex across both measured processes. An initial setup failure produced no timing results and is excluded.

Assembly SHA-256 at measurement:

| Artifact | SHA-256 |
| --- | --- |
| Baseline GameServer.dll | `7192F7E21C22E96570A788E93BD8EB48817FDEC926EE43F3FAAFC90C21953E23` |
| Fixed GameServer.dll | `614CFDC0A3A20005C038AB406CEF21AC9505AE86D4508FE762027FA8946ACAD8` |
| Harness DLL, both processes | `0EEE5755DF8D48BC171FA28BF9603FE444C2A4249DA8DCFD16069D2DA3999F4B` |

## Results

All 27 before/after cases produced identical expected checksums. Full distributions (min/median/p95) are in [baseline CSV](quest-indicator-baseline.csv) and [fixed CSV](quest-indicator-fixed.csv).

| Quests | Goals | Outcome | Baseline median ns | Fixed median ns | Speedup | Baseline B/call | Fixed B/call |
| ---: | ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 1 | 1 | no-match | 276.91 | 83.87 | 3.30x | 432.00 | 72.00 |
| 1 | 1 | last-goal-match | 327.44 | 83.19 | 3.94x | 432.00 | 72.00 |
| 1 | 1 | completed-match | 346.50 | 104.92 | 3.30x | 428.12 | 72.00 |
| 1 | 8 | no-match | 639.74 | 103.08 | 6.21x | 776.00 | 72.00 |
| 1 | 8 | last-goal-match | 585.68 | 98.57 | 5.94x | 776.00 | 72.00 |
| 1 | 8 | completed-match | 1401.05 | 675.24 | 2.07x | 1270.75 | 576.00 |
| 1 | 32 | no-match | 1358.28 | 135.59 | 10.02x | 1352.00 | 72.00 |
| 1 | 32 | last-goal-match | 1589.21 | 122.90 | 12.93x | 1352.00 | 72.00 |
| 1 | 32 | completed-match | 4365.32 | 2995.31 | 1.46x | 3565.75 | 2304.00 |
| 8 | 1 | no-match | 2867.09 | 626.83 | 4.57x | 2840.00 | 576.00 |
| 8 | 1 | last-goal-match | 3293.06 | 680.08 | 4.84x | 2840.00 | 576.00 |
| 8 | 1 | completed-match | 2289.06 | 644.42 | 3.55x | 2836.12 | 576.00 |
| 8 | 8 | no-match | 4713.30 | 696.36 | 6.77x | 5592.00 | 576.00 |
| 8 | 8 | last-goal-match | 6159.43 | 677.25 | 9.09x | 5592.00 | 576.00 |
| 8 | 8 | completed-match | 11426.84 | 5652.62 | 2.02x | 9614.75 | 4608.00 |
| 8 | 32 | no-match | 10824.01 | 983.50 | 11.01x | 10200.00 | 576.00 |
| 8 | 32 | last-goal-match | 11143.84 | 984.39 | 11.32x | 10200.00 | 576.00 |
| 8 | 32 | completed-match | 36504.05 | 24200.73 | 1.51x | 28037.75 | 18432.00 |
| 20 | 1 | no-match | 5201.01 | 1585.80 | 3.28x | 6968.00 | 1440.00 |
| 20 | 1 | last-goal-match | 5263.85 | 1546.14 | 3.40x | 6968.00 | 1440.00 |
| 20 | 1 | completed-match | 5558.47 | 1718.04 | 3.24x | 6964.12 | 1440.00 |
| 20 | 8 | no-match | 13336.33 | 1979.69 | 6.74x | 13848.00 | 1440.00 |
| 20 | 8 | last-goal-match | 11265.92 | 1866.94 | 6.03x | 13848.00 | 1440.00 |
| 20 | 8 | completed-match | 24619.63 | 14990.01 | 1.64x | 23918.75 | 11520.00 |
| 20 | 32 | no-match | 24961.16 | 2817.10 | 8.86x | 25368.00 | 1440.00 |
| 20 | 32 | last-goal-match | 24234.52 | 3554.97 | 6.82x | 25368.00 | 1440.00 |
| 20 | 32 | completed-match | 81265.22 | 71280.27 | 1.14x | 69989.75 | 46080.00 |

The new enumeration and last-goal determination add no per-call allocation. Whole-method allocations remain because existing player-bound goal-progress getters format keys and parse stored values; this change does not claim the entire method is allocation-free. Completed cases spend more time reading goal progress, so their relative benefit is expected to be smaller. Timing is sensitive to CPU scheduling, GC, quest mix, and runtime settings; do not extrapolate these ratios to total server CPU or player latency. No network packets, DB, multithreaded contention, or live server loop are measured.

## Validation

- Eleven focused regression cases passed against the unchanged baseline, including 2,000 deterministic randomized lists compared with the stable-sort oracle.
- Fixed Release benchmark/GameServer build: succeeded, zero errors (existing project warnings remain).
- Fixed focused quest suite: **50 passed, 0 failed**, including thirteen indicator cases, reward-quest tests, alternative goals, and area completion. Covers completed-finisher precedence, existing InteractFinish behavior, virtual eligibility side effects/order/arguments, ordinary quests, area quests, null current goals, empty lists, absent/duplicate IDs, stable ties, extreme indexes, unsorted real trigger eligibility, and list mutation between calls.
- The coordinator's pre-existing full-suite baseline was 1,784 passed / 61 failed / 1,845 total; the full suite was not repeated for this focused change. This PR does not claim to repair those existing failures.

## Reproduce

Use two isolated checkouts: `$baselineRoot` at the exact baseline SHA above and `$fixedRoot` at this PR. Copy the four harness source/project/script files from `Tests/Benchmarks/QuestIndicatorBenchmark` in the fixed checkout into the same relative directory in the baseline checkout; do not copy `bin` or `obj`. No production file is copied or rewritten. Then run in PowerShell, using absolute checkout paths:

```powershell
$relative = 'Tests/Benchmarks/QuestIndicatorBenchmark'
$mutex = [Threading.Mutex]::new($false, 'Local\BlackthornPerfAuditBenchmarks20260927')
$held = $false
try {
    try { $held = $mutex.WaitOne() }
    catch [Threading.AbandonedMutexException] { $held = $true }
    foreach ($root in @($baselineRoot, $fixedRoot)) {
        dotnet build "$root/$relative/QuestIndicatorBenchmark.csproj" -c Release
        if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    }
    dotnet test "$fixedRoot/Tests/UnitTests/blackthorn/Blackthorn.UnitTests.csproj" -c Release --filter 'FullyQualifiedName~QuestIndicatorTests|FullyQualifiedName~RewardQuest|FullyQualifiedName~AlternativeGoalTests|FullyQualifiedName~AreaQuestCompletionTests'
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
    & "$fixedRoot/$relative/Measure.ps1" `
        -Assembly "$baselineRoot/$relative/bin/Release/net10.0/QuestIndicatorBenchmark.dll" `
        -OutputFile "$baselineRoot/baseline.csv"
    & "$fixedRoot/$relative/Measure.ps1" `
        -Assembly "$fixedRoot/$relative/bin/Release/net10.0/QuestIndicatorBenchmark.dll" `
        -OutputFile "$fixedRoot/fixed.csv"
} finally {
    if ($held) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
```

`Measure.ps1` also acquires the same mutex, reentrantly when called as above, and restores the caller's tiering setting. Keep builds/tests in this mutex while coordinating with other audit benchmarks. Match runtime version and machine for comparisons. The CSV includes a runtime metadata comment followed by the header and all measurements; skip its first line when importing.
