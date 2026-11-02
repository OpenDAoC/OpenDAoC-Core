# Client zone-wall evidence

Read-only inspection on 30 October 2026 of `C:/games/btnew/game1127.dll`
(5,906,432 bytes), SHA-256
`1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb`.
Addresses below are preferred x86 virtual addresses with image base `0x400000`.
The client was not executed or modified.

The REA `open_binary` operation established the artifact identity. Ghidra's
`trace_feature("Loading Boundaries for Zone")` timed out after 300 seconds and
returned no Evidence ID. The session was closed. The conclusions below come
from fingerprinted instruction decoding with the existing repository
`docs/research/client-loading-1127/inspect_client.py` (pefile/Capstone), not a
successful Ghidra decompilation or observed client execution.

## Observed loader contract

`boundary-loader-disassembly.txt` contains the loader at `0x495880` through its
return at `0x495cf3`.

- It first opens `csvNNN.mpk` (`0x495aaf`), falling back to `datNNN.mpk` only
  when opening the CSV archive fails (`0x495ad5`–`0x495af7`). The payload is
  `bound.csv` (`0x495b4b`).
- Each numeric row supplies a leading flag, point count, and zone-local X/Y
  coordinate pairs. Counts must be greater than zero and less than 99
  (`0x495bb8`–`0x495bc3`). Coordinates are read exactly `count` times; trailing
  empty CSV fields are not additional points.
- A zero leading flag leaves the point chain open. A nonzero flag copies the
  first X/Y pair after the final point and increments the count
  (`0x495c11`–`0x495c2f`). Do not close flag-zero chains.

`boundary-geometry-disassembly.txt` shows the consumer at `0x58028f`. It reads
the same boundary list, iterates `count - 1` consecutive point pairs
(`0x58030b`–`0x58031c`), builds geometry for each pair, names the object
`boundary` (`0x5804e7`), and attaches it to the scene (`0x5804f3`–`0x5804fb`).
This establishes authored segment geometry, rather than a map-outline-only
interpretation. The excerpt does not establish every collision flag, sidedness,
vertical transform, or runtime player response.

`zone-proxy-disassembly.txt` shows `0x4983a5` returning a nonzero `proxy_zone`
value, otherwise the original zone ID. The boundary loader calls that resolver
before constructing archive filenames. This is one-hop selection, not recursive.

## Extracted data and asset families

All archive access used the canonical `TinyMpk.MpkArchive.Load/Get` from
`D:/Projects/blackthorn/zoneeditor/tinympk/bin/Release/net8.0/mpk.dll`.
No alternate MPK reader or writer was used. Raw nonempty boundary payloads are
under `GameServer/world/Pathfinding/ZoneBoundaries`, with original archive/member
and SHA-256 provenance in `manifest.json`.

There are 188 boundary payloads: 90 classic, 68 Frontiers, 27 housing, and three
tutorial variants. Empty/header-only payloads and absent entries are recorded;
all selected archive reads and numeric records validated. The installed source
contains three zero-byte CSV archives, for which DAT fallback was used.

`regions.csv` records 359 actual registry region/family mappings from the
installed `zones/zones.mpk:zones.dat`. Selection priority is housing (`phousing`),
Frontiers, tutorial, then classic, as established in the existing
`docs/client-loading-architecture.md`. `proxies.csv` records the 36 nonzero
proxy entries. `client-zones.csv` records resolved registry zone, region, family,
and boundary archive skin for review.

Zone 105 is registered in region 240, whose family is Frontiers. Its selected
`frontiers/zones/zone105/csv105.mpk:bound.csv` has two open chains containing 29
and six points, 465 bytes total, payload SHA-256
`d51f08e140abc27cb6fd98f1027d3fc6ed259c93a5fdb96ecc8b69b660c02222`.
Classic and Frontiers payloads are identical for this zone. The authored chains
leave actual gaps; inventing a closing edge would block valid travel.

Server movement and path-query tests must establish that the implementation
respects these walls. Static client inspection does not prove server behavior.

## Live crossing regression

The `autobot-crossing-jam` Kiki seed tracks the original 79-bot pile-up at
region 240 `(753664,921632)` without relocating those bots. It also verifies a
short eroded mesh seam in ten individual steps and replays movement through the
native polygon corner at `(751955.56,921891.6,5172.222)`.

Two independent problems caused the pile-up: party members on opposite sides
replaced a shared pending route request, and a validated seam could not be
traversed in individual ticks. Route plans are now independent per source zone,
with cancellation for superseded goals. A short seam passage is reusable only
on its verified segment while both navigation revisions remain unchanged.

A second pile-up inside Skona exposed `moveAlongSurface` returning a distant
wall when its endpoint was exactly a polygon vertex. The native wrapper now
uses the requested endpoint only when a separate filtered mesh raycast reaches
the entire segment (`t >= 1`). Obstructed segments retain the original surface
result; bot movement still requires the surface, LOS, zone, and height checks.
Rebuild and install `Debug/lib/Detour.dll` as well as the managed server when
deploying this correction.

The follow-up `autobot-tree-route` seed tracks the 39 bots stopped near
`(736864,959555,5212)` and replays the remaining movement legs to the active
rally in the background. At this corner, Detour returned a valid surface step
but its forward ray immediately hit the selected polygon edge; the reverse
ray traversed the complete same segment. Bot surface checks now allow that
complete reverse mesh ray while retaining endpoint, height, and collision
requirements. This is scoped to bot surface movement, not general spell LOS.

The same full replay exposed integer truncation at a later Malmohus corner
near `(720969,988406,2959)`: both rays rejected the next step after rounding,
whereas retaining the last packet's exact position completed the route. Bot
movement, replots, seam proofs, stop packets, and idle heartbeats now use the
movement component's existing floating-point position. `ForceUpdatePosition`
still resets it on teleport. A world test exercises a narrow mesh corridor
through repeated actual brain steps, stopping, a heartbeat, and teleport.

The full 503-bot census identified two further causes of denied routes.
The zone search collapsed every entrance into one zone visit, discarding
entrances into other connected components. It now retains each entrance as a
search state; a cheap dead-end entrance cannot bound or suppress alternatives.
Equivalent entrances are grouped only after native paths verify reachability
in both directions, avoiding quadratic expansion across long shared borders.
Source positions inside polygons conservatively masked around a wall use a
short walking recovery only when the underlying unmasked terrain exists, a
complete native path and ray verify the straight exit, and the actual client
wall segments are never crossed. It does not relocate bots or relax keep walls,
disabled terrain, missing mesh, or disconnected floors.

For large objective cohorts, native connectivity is cached from the actual
filtered polygon links. Only reciprocal ground links are joined; directed or
off-mesh links retain full-search fallback. Wall revisions and filter changes
rebuild the cache, and mesh release removes it. This lets route planning share
static connectivity instead of repeating long native searches for every bot
and border sample. Per-step surface checks and authored boundary segments
continue to enforce movement collision.

Native regressions can be built with `DETOUR_BUILD_CONNECTIVITY_TESTS=ON` and
run via `DetourConnectivityTests` (or CTest). The fixture checks adjacency,
islands, wall revision/filter invalidation, directed links, and mesh lifetime.

The live census also found 194 legacy saves outside the playable wall outline
(153 in Mularn, 40 in Myrkwood, one in Yggdra at that snapshot). For simple outer
wall chains, a planar subdivision with the zone rectangle identifies an
unambiguous dominant interior face. Unsupported or ambiguous geometry is not
classified. Initial autobot creation/restore now repairs a classified exterior
save to nearby valid mesh terrain inside that face, with wall clearance. This
is performed before world entry and saved; it is not a teleport-on-no-route
fallback during travel. Position checkpoints preserve actual travel progress
before deployment instead of relying on the periodic character save.

Exterior town/bind coordinates are repaired on restore as well, so death
recovery cannot reintroduce the invalid starting point. A save too far from
nearby connected terrain uses a validated friendly trainer/teleporter town
spawn in the same zone. This recovery is limited to initial world entry.

After raid quorum, late arrivals continue zone-aware travel to the rally before
selecting the raid target. Per-bot readiness latches on arrival and resets on
death/teleport; visit history remains available for verification until the
objective changes. This avoids switching a distant bot into local combat
pathing while it is still several zones away.

The 128-unit gap at the end of the zone 103 west wall is a real passage, but
whole-polygon masking can close it. Verified local passages now connect the
remaining default-mesh components through such gaps or around wall corners.
Every passage preserves literal wall clearance, samples ground along the
entire line, retains keep-wall/door filters, and expires on navigation changes.
They are built/cached off the game loop only when the ordinary zone search
fails. Party plans are keyed by both zone and mesh component so members on
opposite sides do not share an unusable first hop.

Passages retain their sampled ground profile, including slopes, rather than
interpolating height between endpoints. Walking resumes at the remaining
profile corners after a support spell or stop, and the proof is discarded on
death, teleport, objective replacement, or navigation revision changes.

The dominant playable face also excludes disjoint closed wall loops. A legacy
save inside one of those enclosures is repaired before world entry; normal
spawn, rest, and revive searches reject those interiors. Intersecting, nested,
or ambiguous geometry remains unclassified rather than guessing a playable
side. Height correction at a valid seam remains bounded independently of the
horizontal movement budget, since native surface height and straight-path
height can differ slightly at polygon edges.

Short native rays at large world coordinates can also reject fractional steps
along polygon edges. A bounded fallback clips a complete filtered, ground-only
native corridor in double precision, with at most 0.125 game units of edge
tolerance. It rejects curved obstacle detours, disconnected surfaces, filtered
walls, and off-mesh jumps. The native regression reproduces the reported Skona
polygon and checks that the ordinary float ray fails while the corrected query
passes. Exact live stalled coordinates also pass the candidate-library replay.

Group recovery uses the checked safe point without adding unchecked formation
offsets. Town floor searches use the destination region, including when the
fallen member is in another region. Legacy saves with no default walkable
surface can be repaired before entry only when nearby valid terrain is in the
same verified playable face and connected on the unmasked original ground.

Nearby recovery/detour searches also retain the fallen bot's ground-link
component within a zone. Walkable-but-disconnected roofs or mesh islands are
not valid recovery points, even on meshes that have off-mesh links elsewhere.
Explicit town arrival remains a separately checked destination.

Detour's `moveAlongSurface` does not project height onto the detailed ground.
The native wrapper now samples the visited ground polygon's height after each
step, and ground funnel waypoints use detailed height too. Off-mesh endpoints
keep their authored heights. This prevents accumulated vertical error from
changing nearest-polygon selection on steep terrain. Initial restores can
correct a saved height mismatch on verified connected ground before entry.

During a realm objective, death recovery is independent per member, as travel
is. Only combat within 5,000 units delays local recovery; a far-away raid must
not keep a dead straggler waiting forever. A split party is not released at one
member's location. Clearing the objective restores the ordinary party policy.

Objective travel also checks aggressive camps ahead, as ordinary autonomous
travel does. Each member retains its own detour, with a reused nearby-NPC
buffer and a one-second scan interval. Candidate waypoints must stay in the
current zone, on connected walkable ground, and clear of nearby aggro ranges.
Death, teleport, zone changes, and objective replacement invalidate the detour.
