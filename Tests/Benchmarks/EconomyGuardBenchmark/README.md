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
