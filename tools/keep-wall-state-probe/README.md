# Intact/breached keep navigation regression

The old bake kept only damaged wall collision. Blocking its breach polygons could
not restore an intact ledge that was absent from the mesh. At Emain Macha local
8991,33135,4417 (world 426783,319855,4417), the unrestricted old mesh returned
4331.6855; enabling the wall flag then returned no floor.

The updated tools repository exports authored `!collidee_static` plus either
`!collidee_undamaged` or `!collidee_damaged`, separately. It bakes combinations for
every affected tile, including independently damaged neighboring components. It
uses the existing Recast executable and validates the base grid and agent settings.
It does not merge intact ledges into a breached bake or invent bridge nodes.

## Runtime and deployment

Deploy the rebuilt managed server, rebuilt native Detour library, and regenerated
`.nav` files together. Keep `enable_keep_wall_pathfinding` enabled. Restart the
server after replacing its installed assets; copying a NAV does not replace an
already loaded native mesh.

New `.nav` files contain their compressed wall-state data. Neither `.keepwalls`
nor `.keepstates.json` is required beside these self-contained files. Those files
are still emitted for diagnostics/legacy tooling. Older NAVs without embedded
states retain the previous wall-flag implementation.

The loader initially selects intact tiles, then component registration applies
persisted health states. Zero-health and repair transitions select the matching
tile combinations. A replacement is constructed before it is published. Native
queries are synchronized with publication, cached queries refresh, door polygon
claims are rebuilt before commit, and navigation revision changes trigger normal
NPC replots. Failed door refresh rolls back the mesh and its state selection.

State changes are cold operations: the native implementation clones the zone mesh
to provide atomic commit/rollback while preserving untouched refs and flags.
Ordinary path queries do not clone meshes or allocate a synchronization lease.

### Embedded format v1

Normal Detour MSET v1 tile stream, followed by gzip-compressed UTF-8 catalog JSON,
then ASCII `BTKWST01` and a little-endian Int64 compressed payload length.
Native Detour/Recast readers consume exactly `numTiles` and ignore the trailer.
The catalog SHA256 covers only the original Detour stream. Tile masks use one bit
per listed wall: zero=intact, one=breached. All combinations must be present.
An empty tile payload means there is no navigable tile in that state. Unknown,
truncated, mismatched, or incomplete catalogs are rejected.

## Build and regenerate

In the tools repository, build `mapgenerator/OpenDAoC-BuildNav` (net10.0) and
`pathingkeepmanager/PathingKeepManager` (net8.0). BuildNav requires the canonical
tiny-mpk project; pass `-p:TinyMpkProject=<path-to-TinyMpk.csproj>` on other machines.
The local canonical path is detected automatically.

Run PathingKeepManager `bakekeepsandgenerate C:\games\btnew 214` (or zone 115).
Its default baker is the built DLL in the same tools checkout; `--buildnav=` can
explicitly select a DLL or executable. Use the correct btnew client, not bt1.
The normal bake now generates and embeds the states automatically. Generation
errors return nonzero instead of being reported as successful output.

## Tests

Build this probe and `tools/keep-wall-gameplay-probe`. Set `OPENDAOC_DETOUR_PATH`
to the newly built native library and run from a scratch directory without an
older `lib/Detour.dll` taking precedence.

```
keep-wall-state-probe <generated-zone214.nav> 100 6 426783 319855 4417
keep-wall-state-probe <generated-zone115.nav> 75 12 647567 582064 7008 --crossing-only
```

These assert restored ledge height, breached corridor and all-crossings straight
nodes, segment LOS, repair blocking, neighboring wall independence, unrelated
polygon refs/flags, failed-update rollback, and concurrent query safety.

For the server-level probe, put only the self-contained `zone214.nav` into a
scratch `navmesh/` directory and run `keep-wall-gameplay-probe` there. It starts no
server listener and connects to no database. It exercises the actual component
health setter, LocalPathfindingMgr, cached Pathfinder replot/node consumption,
NpcMovementComponent, and registered postern-door claims.

Verified September 5, 2026: zone214 intact/repaired floor=4419.2, breached
floor=4331.8066; breach route has 6 nodes. Zone115 component12 breach has 5 nodes.
This is executable local server-code validation, not a claim of observation in a
connected game client or deployment to game-live.
