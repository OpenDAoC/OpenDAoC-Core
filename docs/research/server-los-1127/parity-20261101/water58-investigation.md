# Why los-hills-water-58 disagrees

Update: server-side upward grounding is now implemented. Native follow-up evidence
(`native-water-floor-evidence.json`) establishes that water comes from `water.pcx`
cell IDs, not rendered bank polygons. Cell(95,64) has ID1, selecting river01 height2379.
Both outdoor zones have these grounding assets installed. The new actual-provider
NPC recomputation (`provider-grounding-recompute.csv`) matches397/400 retained client
answers, including water58, with no new mismatches. This is offline verification,
not a new400-sample client run. The historical analysis below describes the failure
before that fix.

The source NPC has different effective feet heights on server and client. This
fully explains this specific recorded discrepancy without changing triangles.

| Quantity | Server endpoint | Measured client endpoint |
|---|---:|---:|
| Source feet Z | 2300 | 2339 |
| Model 920 / size 50 eye offset | 60 | 60 |
| Source eye Z | 2360 | 2399 |
| Target feet Z | 2570 | 2570 |
| Target eye Z | 2630 | 2630 |
| Same server collision geometry | blocked | clear |

Source world coordinates are `(573243,499809,2300)`, region239, zone0. Its local
XY `(24379,16481)` lies inside the `river01` bank polygon in zone000 SECTOR.DAT,
named `faerie pool`, type SWAMP, surface height2379. Canonical tiny-mpk extraction
provenance is retained in the original exporter diagnostics. Terrain height at
the source is2297. The client-observed feet height2339 equals2379−40 and is above
both the terrain and requested server feet. The native capture also records
flying=1 and underwater=0: FLYING did not prevent this adjustment.

## Evidence

- `native-endpoints-zone0-sample58.json`: read-only live native visual coordinates,
  Tall75/eye60, flags and client binary hash; source Z-down coordinate is−2339.
- `raw/parity-outdoor-single-results-20261101-114027.csv`: prolonged-settling
  actual client replay, server blocked/client clear.
- `provider-eye60-recompute.csv`: actual built C# provider returns blocked at
  requested feet and clear when only source feet are replaced by measured2339.
  This is offline recomputation, not another live client query.
- `water58-ray-analysis.json`: independent triangle analysis at corrected eye60
  shows terrain hits33983 and34495 at approximately `(573354.374,500436.474,2494.246)`
  and `(573401.610,500702.600,2551.182)`. Raising source feet39 units removes all
  static hits. Includes water polygon membership, terrain height and source hashes.
  Reproduce with `python tools/server-los/investigate_water58.py`.

The recovered client grounding path is documented in the sibling play repository
at `src/features/game/npcground.js`: floor0x43880f combines terrain with
water surface minus40 for non-underwater creatures; lift0x43f78c adjusts objects
below that floor. The actual native capture establishes the adjustment for this
flying NPC regardless of assumptions about general flying behavior.

## Server cause and required correction

`GameServer/world/Los/ServerLineOfSight.cs`, `EyePosition`, uses stored object
coordinates plus model eye height. It has no water polygon or grounding lookup.
The existing `Zone.IsUnderwater` ultimately compares against a zone-wide water
level (with unrelated region163 exceptions); it cannot supply this pool's exact
surface height and footprint.

Implement an authoritative effective NPC endpoint using cached terrain/water
assets and verified native eligibility rules before adding eye height. Export
water footprints and levels as data, load them with the immutable LoS asset
snapshot, and query without gameplay file/database access. Avoid adding39 to all
NPCs, trusting client coordinates, removing the hit triangles, or treating water
as an opaque LoS surface. Those would not reproduce the underlying rule.

The original investigation changed no gameplay behavior. The subsequent fix has
79 passing focused tests, including dry land, underwater flags/models, flying NPCs,
preserved elevated origins, discrete water-cell boundaries, and atomic asset loading.
Downward collision probing and exact model-bit/update-flag transition parity remain
outside this upward-lift implementation.
