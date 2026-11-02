# Server line of sight

Status: server-authoritative implementation with 92 installed static zone exports.
Of 148 production zones containing mobs, 91 exported completely; the previous
Avalon City export is also retained. **Full-world rollout is not complete**:
57 populated zones still lack complete exports. Dynamic keep collision now uses
175 skin/height templates with live damage, upgrade, climb and door states;
the underlying zone export is still required. Exact client parity is not claimed.
Zones without exports, and every zone when the `server_los_enabled` server
property is false, use the client's LoS answers as before; GMs get a staff
message on entering such a zone. To produce the missing files, see
[Generating server LoS zone files](../tools/server-los/GENERATING_ASSETS.md). See the
[zone-by-zone coverage report](research/server-los-1127/populated-zones-20261101/README.md).
The Kiki environment is `server-los-3d`, branch `codex/server-los-authoritative`.

For manual testing on a GM character, select an NPC or player and run
`/serverlos`. Use `/serverlos ground` for the current ground target. The command
uses the same authoritative provider and player eye position as spell casting.
Both command variants display the check duration in microseconds (`us`) and log
the result and duration to the server console. Timing surrounds only the provider
call; message formatting and logging happen afterward.
`BLOCKED OR UNSUPPORTED` includes missing collision coverage (gameplay uses client LoS there). The original parity
samples cover Camelot Hills, Salisbury Plains, Stonehenge Barrows and Avalon City;
new exports have loader validation but have not had client parity testing.
Ground-target spells that require LoS check server geometry at cast start and
completion, as do targeted spells. Normal self/group/pet exemptions remain.

## Authority and gameplay

`ServerLineOfSight` casts a two-sided 3D segment against immutable triangle BVHs.
Validated regular terrain grids traverse crossed cells and test the original
exported triangles directly. Fixtures use a surface-area BVH with compact
precomputed edges and four-child SIMD bounds tests in double precision, with a
scalar fallback. A bounded per-thread cache reuses exact immutable mesh rays;
door state, endpoint grounding and runtime coverage are checked on every provider
query. Low-reuse workloads bypass the cache and periodically resample. The first
optimization's repeated matched
benchmarks measured 2.24–3.54× lower median query times across the four retained
benchmark zones; see the [performance report](research/server-los-1127/performance-20261101/final/README.md).
The [second optimization report](research/server-los-1127/performance-round2-20261101/final/README.md)
compares against that already-optimized provider and separates stationary from
moving endpoints. Cache entries retain mesh IDs and coordinates, never old mesh
objects; geometry reloads use new identities.
There are no database queries, file reads, LINQ pipelines, client requests, or
client-response caches in the server query path. The compatibility listener API completes
synchronously for server answers, including NPC checks without a nearby player. Pending aggro
accounting occurs before the callback.

Spell checks use the actual resolved spell target at start and completion;
ranged attacks use the actual attack target. Cone spells retain their explicit
per-target end-of-cast checks. Server-authored `checkLos: false` exemptions remain
explicit; bots no longer automatically bypass visibility. Ground targets use
server geometry too. Existing game rules deciding which actions require LoS
(for example area-effect propagation) are not universally replaced with new rules.

Where server LoS is authoritative, client `0xD0` replies and visibility flags are
ignored. `ServerLineOfSight.IsAuthoritative` decides this per check: the property
must be on, every crossed zone must have data, and the entire horizontal segment
must be covered by zone bounds. Otherwise the check goes to the client as before
server LoS. Within covered zones, invalid endpoints, different regions, or
inactive objects fail closed. Dynamic doors select their own closed/open meshes
from current server state on every query. Opening a door never suppresses hits
on surrounding static walls. Door IDs from another region/instance do not prove
that the local door is open.

Registered keep components use immutable local meshes selected from the native
frontiers tables. Placement uses the 150-unit signed-byte grid, keep/component
rotation and integer terrain height at the keep center. Region-wide checks cover
pieces protruding across zone boundaries. Unknown assets retain fail-closed zone
coverage. Keep doors use actual endpoint meshes and conservatively block their
swept envelope during a two-second transition. See the
[keep catalog evidence](research/server-los-1127/keeps/README.md).
The exporter also rejects housing regions whose runtime houses are absent.

## Asset contract

[The offline exporter](../tools/server-los/EXPORTER.md) reads installed client
assets through canonical tiny-mpk and emits meshes under a declared server
collision policy. After correcting outdoor collision-branch selection, the test
environment has Camelot Hills (159,046 static triangles and nine door meshes),
Salisbury Plains (165,620 static triangles),
Stonehenge Barrows (35,264) and Avalon City (248,311). Zone origins and region IDs
were checked against production zone metadata before installing these assets.
Generated binaries/meshes are local deployment artifacts, not checked-in source.

Outdoor `collisionswitch` containers no longer qualify every visible descendant
as collision geometry when a dedicated collider exists. Gate76 now passes the
corrected endpoint ray while retaining its complete dedicated collider. See the
[gate investigation](research/server-los-1127/parity-20261101/gate76-fix.md).

Install manifests and meshes in `collision` beneath the server executable, or
set `BLACKTHORN_LOS_DIRECTORY` on the server process. Initialization loads all
files before gameplay. An empty/missing directory emits a warning and all
every zone falls back to client LoS. A malformed manifest fails startup.
`ServerLineOfSight.LoadDirectory(path)` is a cold administrative reload API;
it validates a whole snapshot before atomically replacing the current one.
Never call it from an attack, spell, or AI tick.

Example `zone001.json` (illustrative IDs, not supplied world data):

```json
{
  "Complete": true,
  "Version": 1,
  "Coordinates": "recast-world-1/32",
  "ZoneId": 1,
  "StaticMesh": "zone001-static.obj",
  "Doors": [
    { "Id": 1000101, "ClosedMesh": "door1000101-closed.obj", "OpenMesh": null }
  ]
}
```

OBJ vertices are **region/world** coordinates transformed to `(X, Z, Y) / 32`.
`Complete` must explicitly be true; partial exporter diagnostics are not loadable
world geometry. Do not set it merely to silence an export limitation.
They are not zone-local coordinates. Meshes must contain finite vertices and
valid triangular or convex polygon faces; negative OBJ indices are supported.
Manifest mesh references must be direct local `.obj` filenames. Door triangles
must be excluded from the static mesh. `OpenMesh: null` explicitly means an
unobstructed open door; supply an open mesh if the open panel still obstructs.
Runtime zone IDs are explicit: there is no guessed skin/instance translation.

NPC endpoints use the client model table's Tall and Size conversion when
`model-heights.json` is installed; see [model-height assets](../tools/server-los/MODEL_HEIGHTS.md).
Players and unknown NPC models retain the 64-unit fallback; ground targets use
one world unit. Client visual grounding can still change the effective feet
position, so model heights alone do not establish endpoint parity.

Outdoor manifests may also reference `Grounding: "grounding-NNN.json"`.
These immutable assets cache 256x256 terrain samples and native water-cell heights.
NPC endpoints lift to terrain, or water minus40 when not underwater, before adding
eye height. Flying does not suppress upward lifting; elevated positions are not
pulled down. Players and ground targets keep their existing endpoint policy.
Missing referenced/malformed grounding rejects a reload atomically; older
manifests without the optional field retain their previous endpoint behavior.
No gameplay file or database reads are introduced. The native client overwrites
its initial model-bit underwater state on subsequent position updates; the server
currently exempts either an encoded underwater model or `IsUnderwater`. Exact
parity for model-bit/update-flag disagreement remains unverified.

## Evidence and remaining work

Repository observation: `Pathing/Detour/Source/DetourNavMeshQuery.cpp` explicitly
describes its raycast as 2D, ignoring the end height. The movement navmesh is not
a 3D combat visibility surface.

REA opened `C:\games\btnew\game1127.dll`, x86 PE, SHA-256
`1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb`.
Initial analysis timed out, but the subsequent session completed. Retained
[REA evidence](research/server-los-1127/rea-evidence.json) establishes this static call chain:

1. Dispatcher `0x410556`, case `0xd0`, calls `0x4138e6`, which resolves two
   entities, calls `0x43eabc`, and sends an eight-byte reply with opcode `0xd0`.
2. `0x43eabc` uses visual handles at entity offset `+0x1764` and computes each
   offset as signed field `+0x171c * 4 / 5`, substituting 64 when the result is
   zero. Subsequent native endpoint captures verified model 920, size 50 uses
   Tall 75 and eye offset 60; the model-height asset preserves both integer
   truncation stages of model/size conversion.
3. `0x465c0d` reads visual coordinates and subtracts the offsets in the client's
   coordinate convention. `0x465b4b` calls scene picker `0x46564f` and rejects
   hits before the endpoint whose classification is 2 through 7, 18, or 20.
4. Classifier `0x466e3b` walks parent nodes. Its categories include Item (2),
   Door (3), Fixture (4), climb/sclimb (5/6), terrainmesh (7), blockpick (18),
   and dungswitch (20). Figure (1) and bounding (0) do not block this path.
   collisionswitch is context-sensitive: type 19 in world modes 3/4 does not
   block this test. Merely exporting all `collidee` nodes is insufficient.
5. Keep loader `0x461ad4` locates damaged and undamaged collision branches
   separately. Runtime state is part of collision selection.

The initial call-chain findings are decompiler observations. The subsequent
[400-sample parity evidence](research/server-los-1127/parity-20261101/)
contains actual client replies and selected native endpoint captures. Missing client
visual handles can return true; the server intentionally does not reproduce that
client-loading-dependent bypass. Complete scene-node, transform and model-height
parity is not yet established.

The older sibling prototype in `blackthorn-core-los-pr` informed the triangle
query design. Its passage-box wall suppression and lazy gameplay file loading
were not carried forward. The existing BuildNav exporter is unsuitable as-is:
outdoor exports omit doors, filter underwater triangles and add artificial map
boundary walls; dungeon exports have different filtering. Its legacy archive
reader is not the required canonical tiny-mpk implementation. The new exporter
uses canonical tiny-mpk and a headless, source-included NIF payload reader. The old
BuildNav `.doors` files contain SQL, not exact door meshes; do not execute them
as part of export.

Remaining deployment gates:

- Finish verifying scene-node activation, endpoint height provenance, transforms
  and dynamic model handling against the recovered client path.
- Extend supported scene formats and export/install coverage for every active
  zone using the declared server policy; retain source hashes and reject
  unsupported data instead of silently leaving geometry out.
- Add geometry/state bindings for other movable collision objects.
  Instance-specific door registration also needs extending
  beyond the current global DoorMgr ID map for exact positive visibility.
- Install coverage for all active zones, calibrate coordinates against actual
  client landmarks, and test walls, hills, doors, water, bridges, floors and
  cross-zone attacks in the client. Do not label navmesh OBJ as validated LoS data.

## Validation

Focused tests: `LosCollisionMeshTests`, `ServerLineOfSightTests`, and
`ServerLosAdapterTests`, `ServerLosDynamicCoverageTests` and `ServerLosKeepCatalogTests` in
`Blackthorn.UnitTests`. They cover geometry, cross-zone
coverage, manifest errors/atomic replacement, live door state, forged client
replies and cone-spell completion. Synthetic fixtures prove the server machinery,
not correspondence to installed client world assets.

Kiki seed `server-los-smoke` creates a Wizard and a test target at West Downs,
reports loaded coverage, and offers a client-flag rejection action. With no
collision assets, denial is expected; it is not a successful real-world LoS test.
The live seed passed with installed assets: an overhead ray at West Downs was
clear and a vertical ray through the actual exported terrain was blocked.

The seed location was verified read-only against production world data:
`area.Description = West Downs`, region 239, `(577635, 556980, 2191)`.
Zone 1 is Salisbury Plains, offset `(67,67) * 8192`, size `(8,8) * 8192`.
The seed resolves the location against its own environment at execution time.

The focused suite passes 128 tests, including the retained Benowyc window, merlon and rampart rays, fractional player coordinates, model floating offsets, dynamic keep states/placement, outdoor grounding, diagnostic reply isolation,
exact-ray cache eviction/thread isolation, and model-height asset loading/atomic replacement.
The scalar-fallback subset passes 57 tests with hardware intrinsics disabled.
A prior broader unit run had 2,427 passes and 215
failures; sampled failures were unchanged quest-data and relic-bonus assertions.
The full suite is not green and those unrelated failures were not repaired here.
