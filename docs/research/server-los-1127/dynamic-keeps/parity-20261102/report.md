Actual keep LoS comparisons: 2100 completed; 2100 matches, 0 false clears, 0 false blocks.

21/21 sampled keeps have exactly 100 distinct completed samples. 18 inventory keeps remain unsupported; 0 requested samples are inconclusive and 0 are unattempted.

| Keep | Requested | Completed | Match | False clear | False block | Unknown | Unattempted |
|---|---:|---:|---:|---:|---:|---:|---:|
| 50 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 51 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 52 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 53 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 54 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 55 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 56 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 75 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 76 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 77 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 78 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 79 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 80 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 81 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 100 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 101 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 102 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 103 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 104 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 105 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |
| 106 | 100 | 100 | 100 | 0 | 0 | 0 | 0 |

Unsupported inventory keeps (not counted as matches):

- Keep 201, zone 237: Runtime inventory marks keep unsupported
- Keep 202, zone 237: Runtime inventory marks keep unsupported
- Keep 203, zone 237: Runtime inventory marks keep unsupported
- Keep 381, zone 234: Runtime inventory marks keep unsupported
- Keep 382, zone 235: Runtime inventory marks keep unsupported
- Keep 383, zone 236: Runtime inventory marks keep unsupported
- Keep 388, zone 241: Runtime inventory marks keep unsupported
- Keep 390, zone 254: Runtime inventory marks keep unsupported
- Keep 637, zone 234: Runtime inventory marks keep unsupported
- Keep 638, zone 235: Runtime inventory marks keep unsupported
- Keep 639, zone 236: Runtime inventory marks keep unsupported
- Keep 644, zone 241: Runtime inventory marks keep unsupported
- Keep 646, zone 254: Runtime inventory marks keep unsupported
- Keep 893, zone 234: Runtime inventory marks keep unsupported
- Keep 894, zone 235: Runtime inventory marks keep unsupported
- Keep 895, zone 236: Runtime inventory marks keep unsupported
- Keep 900, zone 241: Runtime inventory marks keep unsupported
- Keep 902, zone 254: Runtime inventory marks keep unsupported

Native readiness verified for 2100 completed comparisons across 21 batches. Maximum absolute endpoint delta XYZ: [0.0, 0.0, 0.84326171875] world units; 1 distinct captured endpoints differ from requested coordinates.
Explicit input-path provenance: 0/21 batches; retained manifest hashes recomputed: 0/21.
One pre-query native snapshot per batch; no guarantee against later scene changes. Nonzero deltas are preserved, not treated as exact endpoint parity.

Limits of this comparison:

- Counts are actual correlated client replies; offline predicted outcomes are not substituted.
- CSV coordinates are requested logical positions. Linked native audits capture actual visual feet once per batch before queries; their measured deltas are reported separately.
- Model920 Size50 has nominal eye offset60 and zero model float; native terrain/water/downward grounding can still alter visual feet.
- Sampler support/headroom validation does not prove gameplay reachability or absence of every client-grounding change.
- Only sampled current keep/door/damage states are covered; unsupported and untested keeps remain explicit.
- Position restoration is not established by result CSV; inspect the tour progress record separately.
- Legacy audit files lack run-input and/or retained-manifest bytes; their native endpoints are verified against result IDs/coordinates and recorded batch hash, but missing provenance was not reconstructed.
