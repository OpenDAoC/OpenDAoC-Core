# Additional server LoS optimization, 2026-11-01

Matched Kiki Debug GameServer builds on AMD Ryzen 5 5600X; not production Release measurements.

The before assembly is exactly the provider from the previous optimization (SHA256 verified). Each workload uses three interleaved before/after runs, 200k warmups and 200k measurements per zone per run. 2.4 million measured checks per variant per workload. Runtime collision assets are identical. Historical geometry rays do not certify playable positions. Doors are absent/closed in the offline benchmark; live state transitions have unit coverage.

## Repeated unchanged endpoints

| Zone | Previous median (µs) | New median (µs) | Additional speedup |
|---|---:|---:|---:|
| Camelot Hills | 3.1 | 1.3 | 2.38× |
| Salisbury Plains | 1.8 | 0.8 | 2.25× |
| Stonehenge Barrows | 3.2 | 0.7 | 4.57× |
| Avalon City | 3.7 | 0.7 | 5.29× |

## Moving endpoints

Each base pair shifts through 257 integer X offsets (25,700 endpoint pairs per zone). This largely defeats exact-ray reuse. It is a synthetic geometry workload, not verified movement paths. These timings include identical position updates in both versions. The additional 2× target applies to reused rays; moving rays do not show that gain.

| Zone | Previous median (µs) | New median (µs) | Ratio |
|---|---:|---:|---:|
| Camelot Hills | 3.5 | 2.7 | 1.30× |
| Salisbury Plains | 2.0 | 1.7 | 1.18× |
| Stonehenge Barrows | 3.3 | 3.2 | 1.03× |
| Avalon City | 3.9 | 3.9 | 1.00× |

## Implementation and correctness

Only immutable mesh intersection results are cached, with exact float endpoint keys and unique mesh identities. New geometry misses the old cache, and cache entries do not keep retired snapshots alive. Hash collisions are checked against the full key. Each thread owns its bounded cache; moving workloads adaptively bypass hashing. Geometry calculations and triangle precision are unchanged.

Door state and dynamic coverage are checked on each provider query, outside the mesh cache. Endpoints are validated once across static/door meshes. Fully containing zones avoid a redundant coverage pass after all overlapping zones have been checked. Underwater state is queried only when water can affect grounding.

All 400 stationary ray answers and moving-result digests match. 85 focused tests and 57 scalar-fallback tests passed, including eviction, worker isolation, geometry reloads, stationary-ray door toggles, overlapping-zone failures, and underwater-state transitions. Queries allocate zero measured bytes after thread-cache warmup. Each participating thread initially allocates about 160 KiB. Live 92-zone startup/seed validation is recorded separately.

These measurements do not guarantee 2× for every ray, workload, CPU or production build. Earlier candidate results are preserved in sibling directories.
