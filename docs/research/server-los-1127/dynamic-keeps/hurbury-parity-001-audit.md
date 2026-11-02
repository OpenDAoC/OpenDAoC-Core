# Hurbury sample001: first-row mismatch audit

The original completed result was serverFalse/clientTrue at source(546362,335916,4410), target(546991,337288,3903), model920/size50 and eye60. The offline ray intersects ten triangles: two in component20 skin13 (`3wall_postern`, piece051), followed by eight in component25 mainkeep (`3mainkeep`, piece044). The first hit is t0.14617926 at(546453.947,336116.558,4395.887). Exact world triangles and component states are retained in `hurbury-parity-001-geometry.json`.

The source has support at4407.991 on component11's sidetower; the target has support at3900.302 on the mainkeep. These are geometrically supported positions, not demonstrated reachable positions. No evidence currently justifies removing the colliders.

The first100 Hurbury results in the subsequent full tour show six mismatches confined to its first1.20seconds, across all three surface categories and a broad range of observer distances. Keep51 similarly shows five mismatches confined to its first0.79seconds, followed by94matching rows. Later matching blocked rays include endpoints beyond2048units. Thus neither a single surface category nor a simple2048visibility threshold explains the pattern.

Crucially, Hurbury pairs4,6,7 were serverFalse/clientFalse in the aborted first tour and serverFalse/clientTrue in the subsequent full tour, at identical requested coordinates. These paired raw rows are preserved in `hurbury-parity-cross-run-rows.json`. A persistent static-geometry defect cannot alone explain the changing client response.

The current harness sends a burst of200 NPC creates and waits2seconds before its first query. Native0x43eabc returns clear if either entity has visualhandle0;0x465c0d also returns clear if either handle's root is null. Delayed visual creation is therefore a concrete explanation worth testing, although native handles were not captured during these first replies. Eight seconds of observer teleport settling occurs before the proxy burst and does not establish proxy visual readiness. Longer settled replays and passive native snapshots are required before calling these geometry mismatches.

Reproducer: `tools/server-los/manual-seeds/los-hurbury-parity-001.cs`, registered as Kiki seed `los-hurbury-parity-001`. It creates the exact flying source/target proxies, places a fresh observer at(547656,337253,3810), and offers a30second settled comparison plus result display. Kiki compilation check passed. The seed was not executed, no client launched, and the running tour was not controlled.
