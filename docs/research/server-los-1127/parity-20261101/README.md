# Server/client LoS parity, 2026-11-01

**Avalon76 bounds audit:** the original source is supported by a high narrow
wall strip (`rav14/collider e1`); the target by a gate-top collider
(`rav01/collider ext07`). Neither has a verified playable access route. This
case is **unverified**, not a proven in-bounds LoS defect or a definitively
out-of-bounds location. Native endpoint agreement does not establish reachability.
No city collision-policy change was applied. See `avalon76-bounds-audit.json`.
The separate `los-avalon-entrance-control` seed uses production zonepoints 156/157
on passage flooring with approximately 251 units of headroom. It is not a new
client parity observation or a replacement row in the historical 400.

**Placement correction:** user inspection confirmed sample19/47 is outside the
playable dungeon space. It is an invalid gameplay test, not an established LoS
defect. No collision policy was changed to make this rooftop ray pass. The400
rows below mean completed replies; reachability was not validated for the whole
set. Historical filenames containing `valid` do not establish playable placement.
The old sampler now requires explicit unverified-surface opt-in. A separate
`los-barrows-floor-control` seed uses verified production NPC spawn coordinates;
its server check passes, but client placement is pending manual inspection.

Latest outdoor export correction: `collisionswitch` is treated as a routing
container rather than making visible descendants collidable. Actual-provider
recomputation now matches398/400 recorded replies, with no new mismatches;
remaining cases are19/47 and50/76. See `gate76-fix.md` and
`provider-gate-fix-recompute.csv`. Earlier measurements below remain unchanged.

Previous correction: cached native water/terrain floor data now supplies upward NPC
grounding. The live `los-hills-water-58` seed returns server clear at the original
coordinates. Actual-provider NPC recomputation matches397/400 recorded replies,
with no new mismatches; remaining cases are0/76,19/47,50/76. See
`grounding-validation.json`, `provider-grounding-recompute.csv`, and
`native-water-floor-evidence.json`. This validation used the recorded client replies,
not a fresh400-sample client run. The baseline below is retained unchanged.

The baseline contains **400 completed client comparisons: 100 per zone**, with **393 matching recorded server answers**. These are completion counts, not400 validated gameplay locations: user inspection subsequently identified Barrows sample47 as an out-of-bounds rooftop placement. These are actual client replies, not offline predictions. Failed placement/loading attempts were retained in the source run artifacts but excluded from the first100 completed rows; supplemental samples filled each zone's count. Completion does not prove the client rendered every scene node identically at every instant.

| Zone | Region | Recorded matches | Offline eye60 | Offline eye60 + measured endpoints |
|---|---:|---:|---:|---:|
|0 Camelot Hills|239|98/100|98/100|99/100|
|1 Salisbury Plains|239|98/100|100/100|100/100|
|19 Stonehenge Barrows|20|98/100|99/100|99/100|
|50 Avalon City|50|99/100|99/100|99/100|

Each `parity-zoneNNN-first100-valid.csv` retains original coordinates, object IDs, server/client answers, status, timings and observer coordinates. `recorded-summary.json` records provenance. The deterministic sampling tools are under `tools/server-los`; initial seed20261101 and supplemental seed20261102. City samples use a separately preserved topmost-surface selection, minimum height7800. These are geometric samples, not proven navigable destinations. Proxy NPCs use model920, Size50, flying flag; client grounding can still raise them.

## Corrections and unresolved cases

- Native read-only snapshots confirm model920 Tall75 and eye offset60. The baseline server used64. Zone1 samples98/99 and a zone19 supplemental sample change from clear at64 to blocked at60, matching the recorded client result. Server NPC eye-height loading was implemented separately; offline recomputation is not a new client run.
- Zone0 sample58: native client source feet2339 versus requested2300, matching water2379 minus40. Applying that measured endpoint makes the offline ray clear. Flying flag was1; the previous assumption that flying prevented every floor lift was wrong.
- Zone0 sample76: native client target feet2957.65625 versus requested2768. Native source remains2551. The requested target was an exported gate surface below terrain. Geometry still blocks after endpoint correction; this case remains unresolved.
- City sample76: native endpoints exactly match requested feet, eye60. Actual client says clear; exported mesh blocks on triangles858/860 in rav01 guard-tower exterior geometry. Their ancestry includes `exterior -> collisionswitch`, which the exporter's broad collision-name selection includes. No unproven branch-filter fix was applied.
- Dungeon sample47 is **invalid for gameplay parity**: user inspection identified the source on an out-of-bounds roof. Native endpoints match requested feet, eye60; one exported back-facing triangle blocks while client reports clear. No collision-policy change should reproduce this out-of-bounds clear result. A front-only explanation was investigated and **rejected**: LoS initialization0x46563d explicitly sets NiPick's front-only byte to0, confirmed by a live read. Server two-sided intersection remains correct on this evidence.

`native-endpoint-overrides.json` lists exactly two measured endpoint corrections. Other endpoints are not silently normalized. Native snapshots are unsynchronized read-only observations, not client memory writes. Client binary SHA256 is retained in those files.

## Recompute

The completed actual-provider offline run matches **396/400** recorded client answers with eye60 at requested endpoints, and **397/400** after the two specifically measured native endpoint corrections. Remaining mismatches are zone0/sample76, zone19/sample47 and zone50/sample76. Measured-endpoint recomputation is a hypothetical endpoint-adjusted comparison, not an implemented runtime grounding fix. These numbers are separate from the **393/400 actually recorded baseline** and are not fresh client observations. Results are in `provider-eye60-recompute.csv`; its adjacent `.csv.json` pins the built provider assembly and mesh hashes.


`tools/server-los/provider-recompute` references the built GameServer assembly and invokes its actual public Vector3 LoS provider in a separate offline process. It loads the same exported meshes, constructs verified region/zone coordinate bounds and reports both requested-eye60 and measured-native-adjusted-eye60 results while preserving original answers. It does not start the server. Absent runtime door objects make exported doors closed under the provider policy; historical door states were not captured, so this limitation is explicit.

Build the helper after GameServer, then invoke with runtime directory, collision directory, new output CSV path, and the four input CSV paths. The adjacent metadata records assembly/input/mesh hashes and match counts. The separate Python `recompute_parity.py` is an optional independent implementation and must not be described as the C# provider.

Fresh corrected-height client replay confirmed **3/3 matches** after restarting the server with the model-height asset and reconnecting a fresh native client. Zone1 original samples98/99 and zone19 supplemental seed20261102 sample1 all returned server blocked/client blocked. See `height-corrected-live-results.csv` and `height-corrected-live-summary.json`; the latter pins model-height asset SHA256. These are actual new replies, distinct from the original400 baseline and offline recomputation. The full400 was not rerun after the correction. No result here establishes universal client parity, dynamic keep/housing coverage, or support for unexported zones.

Reproduce from the checkout after a GameServer build:

```powershell
dotnet build tools/server-los/provider-recompute/ProviderRecompute.csproj -c Release
$report = 'docs/research/server-los-1127/parity-20261101'
dotnet tools/server-los/provider-recompute/bin/Release/net10.0/ProviderRecompute.dll Debug/lib Debug/collision "$report/new-recompute.csv" "$report/parity-zone000-first100-valid.csv" "$report/parity-zone001-first100-valid.csv" "$report/parity-zone019-first100-valid.csv" "$report/parity-zone050-first100-valid.csv"
```

The output must be a new path. Helper build and run passed with zero compiler warnings/errors. No runtime baseline mesh was replaced during this investigation.

The `raw/` directory preserves the original baseline including placement/loading failures, pilot, city run, city supplements, outdoor diagnostic replays and dungeon remainders. `raw/sha256.json` pins these copied files. Focused server tests passed59/59 after the model-height correction; the managed Kiki build passed. The three fresh corrected-height client replays are recorded separately above.

## Sampling correction: Barrows47

Historical filenames containing `first100-valid` mean completed protocol replies, not proven walkable placements. Barrows47 remains preserved as invalid-placement evidence and must be excluded from valid-gameplay parity claims. Offline bounding picks associate source XY with room52 (BDung1Hall22) at bounding-floor14032.0097 and target XY with room47 (BDung1Room20) at13504. Bounding picks identify rooms, not walkable floors.

Replacement acceptance should require a known walkable/navmesh polygon, a complete path from a verified reachable dungeon anchor, suitable collider clearance, and client placement confirmation. Do not use the navmesh as LoS geometry. The current checkout lacks `Debug/navmesh/zone019.nav`; collider-only resampling cannot establish reachability. A deterministic replacement can be generated after that validation source is available; the original invalid case must remain intact.

## Sampling quarantine: Avalon76

The original Avalon76 endpoints are now quarantined as **unverified wall/gate-top placements**, not definitively out of bounds. Both have actual collidee support, but the topmost sampler did not prove a playable route to either. Source stands on a narrow elevated strip; target stands on the nearly flat top of the south-gate collider. Do not infer a gameplay LoS defect from that comparison alone. `avalon76-bounds-audit.json` records exact supporting triangles, NIF ancestry, dimensions and uncertainty.

A stronger control uses DB-verified north entry(32366,21177,8071) and exit(32147,21220,8069). Both lie on rav01 collider int03 passage-floor triangle569 (heights8071.250455 and8067.282554), beneath ceilings about251units above. The offline eye60 ray is clear. This remains an offline control candidate until separately queried in a fresh client; no live client was touched for this audit.
