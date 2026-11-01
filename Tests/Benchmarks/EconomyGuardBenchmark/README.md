# Economy guard performance benchmark

Run from the repository root with .NET 10 and PowerShell:

```powershell
& Tests/Benchmarks/EconomyGuardBenchmark/Compare.ps1 -BaselineRef 2167d51ca7 -Rounds 5
```

The script reads the initial PR's detector with `git show` into a temporary file.
It compiles that source and the current detector in Release using the **same**
harness, runtime, enum definitions, serializer, and workload. It does not check
out/reset files, start the server, query a database, send Discord messages, or
write through the real audit writer. Build logs and four JSON reports go to a
fresh temporary directory, or the supplied `-OutputDirectory`.

The benchmark links the production detector sources directly rather than loading
a possibly Debug-built GameServer DLL. One unreported round warms JIT/serializer
caches, followed by five measured rounds; reports contain medians. Each rate
measurement processes 200,000 rewards across 1,000 or 10,000 accounts. Eight
producers measure contention. There are no alerts in the steady-state workload.
All accounts contribute one source and fill the recent 16-gain history.

Summary serialization uses the same two-stage JSON/envelope structure as
`AuditLogService.Record`, including UTF-8 byte counts, but excludes writer queue
and disk costs. Allocation figures count allocated bytes, not peak live memory.
The separate sweep stress test records 50,000 rewards while another thread
repeatedly sweeps; it intentionally exceeds the real once-per-minute frequency.
Its tail latencies include OS scheduling and GC and do not isolate lock wait time.
Results are synthetic detector measurements, not a live-server capacity guarantee.

## Peer alert policy, 2026-11-01

Three warmed Release rounds against `7a8f5ce84c` at 1,000/10,000 accounts retain
**zero steady-state allocations** for gold, XP and crafting purchase/sale pairs.
At 1,000 accounts single-producer gold measured 358 -> 344 ns/reward and XP
255 -> 268 ns; at 10,000 accounts gold measured 871 -> 816 ns and XP 826 -> 720 ns.
These variations are synthetic timing noise rather than an intended speedup.
Five episode markers add about 40 bytes per account; ordinary summary JSON/audit
sizes are unchanged. New peer policies run on the cold once-per-minute sweep;
policy behavior is covered by `EconomyPeerPolicyTests`. The benchmark checks
reward overhead and allocations, not the accuracy of peer classifications.
Raw reports: [`results/peer-policy-2026-11-01/`](results/peer-policy-2026-11-01/).
Reproduce with `Compare.ps1 -BaselineRef 7a8f5ce84c -Rounds 3`.

## Crafting cost accounting, 2026-10-30

Compared against `1832e7957c79bee07f00b2f312ca5fca5729fde5` using the same
runtime, machine and five warmed rounds. Reproduce with `Compare.ps1 -BaselineRef
1832e7957c -Rounds 5`. Raw reports are in
[`results/crafting-costs-2026-10-30/`](results/crafting-costs-2026-10-30/).

| Metric | 1,000 before | After | 10,000 before | After |
| --- | ---: | ---: | ---: | ---: |
| Gold, one producer | 213 ns | 249 ns | 780 ns | 964 ns |
| Gold, eight producers (aggregate) | 180 ns | 148 ns | 253 ns | 281 ns |
| XP, one producer | 280 ns | 216 ns | 1,020 ns | 681 ns |
| Steady-state gold/XP allocations | 0 bytes | 0 bytes | 0 bytes | 0 bytes |
| Retained detector state | 5.23 MiB | 6.31 MiB | 52.24 MiB | 63.05 MiB |
| Summary JSON allocations/minute | 6.19 MiB | 7.57 MiB | 61.86 MiB | 75.72 MiB |
| Audit output/minute | 0.47 MiB | 0.52 MiB | 4.71 MiB | 5.14 MiB |

The new workload records an ingredient purchase followed by a fully cost-covered
merchant sale. After priming the account/credit ring and both source counters,
200,000 purchase/sale pairs take **1.48 microseconds/pair** at 1,000 accounts and
**1.31 microseconds/pair** at 10,000, with **zero steady-state allocations**.
This includes detector accounting only, excluding item lookup and merchant logic.

Tracking applied costs adds an eight-byte field to each rolling bucket and recent
event, increasing retained state and summary serialization. The 61-entry credit
ring is allocated only for accounts that buy ingredients (about 0.52 KiB/account,
additional to the ordinary-account retained-state numbers above). General reward
paths remain free of per-event allocations and database queries. Timing variance
includes cache/GC/scheduling effects; the measured XP improvement is not an intended
optimization of the XP algorithm.

## Results, 2026-10-28

.NET 10.0.12, 12 logical processors, server GC, eight producer workers. Baseline:
`2167d51ca7bb39e3af35e349538843db23b32ee1`. Raw reports are in [`results/`](results/).

| Metric | 1,000 accounts before | After | 10,000 accounts before | After |
| --- | ---: | ---: | ---: | ---: |
| Gold tracking, one producer | 314 ns/reward | 284 ns | 912 ns | 1,181 ns |
| Gold tracking, eight producers (aggregate) | 328 ns/reward | 148 ns | 817 ns | 397 ns |
| XP tracking, one producer | 315 ns/reward | 206 ns | 804 ns | 1,017 ns |
| XP tracking, eight producers (aggregate) | 323 ns/reward | 89 ns | 940 ns | 431 ns |
| Steady-state producer allocations | 0 bytes | 0 bytes | 0 bytes | 0 bytes |
| Sweep allocations | 2,032 KiB | 173 KiB | 20,413 KiB | 1,819 KiB |
| Summary JSON allocations/minute | 74.02 MiB | 6.11 MiB | 743.84 MiB | 61.09 MiB |
| Audit output/minute | 5.91 MiB | 0.46 MiB | 59.60 MiB | 4.57 MiB |
| Reward p99.9 during repeated sweeps | 6,191.0 µs | 1.1 µs | 8,190.6 µs | 23.6 µs |
| Total background sweep | 1.65 ms | 1.20 ms | 24.44 ms | 19.68 ms |
| Retained detector state | 5.16 MiB | 5.23 MiB | 51.52 MiB | 52.24 MiB |

Compact summaries cut audit output by about **92%** and JSON allocation by about
**92%**. Full histories remain available on anomaly alerts. Account-level locking
removes the whole-population reward lock and substantially reduces sweep-stress
tails in this workload. Global gold counting still uses a short shared lock;
ordinary XP and transfers do not acquire it.

The tradeoff is extra lookup/lock cost at the 10,000-account capacity and a small
increase in retained state. It is visible in the table rather than hidden behind
the better concurrent results. Microsecond timings vary with host load; allocation
and output-size reductions are more stable across runs. The account count remains
capped at 10,000.
Compact logs still need an operational retention budget (about 27.5 MiB/hour for
1,000 continuously active accounts in this workload, excluding other audit types).

Alert publication is covered by `EconomyAlertPipelineTests`: persistence never
runs inline on a reward producer, a blocked webhook does not stall local evidence,
queues remain bounded, and a full evidence queue cannot prevent urgent containment.
The benchmark does not claim to measure live notification or shutdown latency.
