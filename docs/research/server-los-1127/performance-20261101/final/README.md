# Server LoS performance optimization, 2026-11-01

Measured on the local AMD Ryzen 5 5600X. Final results are in this directory; parent-directory runs are intermediate candidates.

| Zone | Before median (µs) | After median (µs) | Speedup | Before P95 (µs) | After P95 (µs) |
|---|---:|---:|---:|---:|---:|
| Camelot Hills | 7.4 | 3.3 | 2.24× | 14.9 | 4.6 |
| Salisbury Plains | 6.5 | 1.9 | 3.42× | 11.2 | 3.1 |
| Stonehenge Barrows | 10.6 | 3.4 | 3.12× | 23.8 | 6.5 |
| Avalon City | 13.8 | 3.9 | 3.54× | 25.7 | 6.6 |

Median of three interleaved before/after runs, same 400 rays and assets, 200k warmups + 200k measurements per zone per run. Actual NPC provider, single thread, local workstation. Historical geometry rays are not all gameplay-valid. Doors absent/closed. Timing overhead and scheduling included. Not a production-load or all-zone performance guarantee.

Each variant executes 2.4 million measured provider checks across three interleaved runs, plus warmups. All400 individual ray answers agree before/after in every run; runtime asset hashes agree; query allocations remain zero. Timings use a fixed historical geometry corpus, not verified playable placements or a production-load simulation. This is not a guarantee that every ray or CPU will be twice as fast.

Implementation: surface-area BVH partitions, four-child SIMD double-precision bounds tests with a scalar fallback, compact precomputed triangle edges, far-mesh rejection, and direct traversal of validated regular terrain cells. Terrain tests use the original exported triangles. Nonconforming terrain groups use the general BVH. No visibility caching or collision-policy changes.

Correctness:81 focused tests passed, including5,000 hierarchy-vs-exhaustive rays and10,000 terrain-vs-general forward/reverse comparisons.53 relevant tests also passed with hardware intrinsics disabled. Both the build and live92-zone startup are checked separately.

Reproduce with tools/server-los/benchmark/LosBenchmark.dll <runtime-lib> <collision-directory> <parity-directory> <new-result.json>, retaining the original provider assembly for before runs. tools/server-los/compare_performance.py checks matched inputs/results, zero allocations and the2× minimum zone-median threshold.
