# Offline server collision extraction

This headless .NET 10 tool reads actual installed client assets. All MPK/NPK access goes through the supplied canonical tiny-mpk CLI. The vendored MNL reader only decodes extracted NIF payloads. No database, graphics context, client execution or server connection is involved.

```powershell
dotnet build tools/server-los/Blackthorn.ServerLos.Export.csproj -c Release
dotnet tools/server-los/bin/Release/net10.0/Blackthorn.ServerLos.Export.dll C:\games\btnew 1 tools/server-los/artifacts/zone001 D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll
```

Choose a new output directory. Source archives are preserved and their SHA256 hashes recorded. Major-version .NET roll-forward is enabled only for the canonical CLI child process, allowing .NET 10 to run the .NET 8 archive utility.

Terrain and water PCXs are read from DAT archives. Sector metadata uses CSV first
and falls back to DAT, matching the client's separate image and metadata loads.
In particular, the CSV terrain scale factors must apply to the DAT PCXs. Duplicate
PCXs in CSV archives cannot override the DAT images. Scene tables retain
CSV-first resolution. `--routing-self-test` checks this split. The independent
`audit_terrain_payloads.py` compares all installed outdoor grounding cells with
canonical tiny-mpk extracted DAT payloads.

Zero-byte `csvNNN.mpk` override placeholders supply no members, so lookup
continues to DAT (Gotar uses this layout). Nonempty corrupt archives and empty
DAT archives remain errors. Run `--empty-csv-self-test <tiny-mpk.dll>` to check
fallback, missing-payload handling and canonical archive rejection.

## Output

- `zoneNNN.obj`: static geometry in region `(X,Z,Y) / 32` coordinates.
- `door-ID.obj`: transformed door-subtree triangles, separate from static geometry.
- `zoneNNN.json`: version 1 server manifest, emitted only after all assets decode and the server's own collision parser validates every resulting mesh.
- `grounding-NNN.json` for outdoor zones: immutable terrain samples and native `water.pcx` cell heights, referenced by the manifest's `Grounding` field. Copy this file with the manifest and meshes.
- `export-diagnostics.json`: coverage, source hashes, counts and errors.
- `extracted/`: canonical tiny-mpk payloads retained for inspection.

Exit **0** means complete under the declared server policy; **2** means incomplete coverage; **1** means invocation or unexpected failure. Failed exports retain `.candidate.obj` names and never produce a provider-loadable `zoneNNN.json`. The server rejects incomplete manifests. Copy only completed manifest/mesh files into the environment's `Debug/collision` directory.

## Server policy

`blackthorn-outdoor-collision-v1` uses actual 256x256 terrain samples, duplicates the last sample at the outer border, and triangulates each cell along its bottom-left/top-right diagonal. Ground-snapped fixtures are placed on those same triangles. Scaling, rotation and translation follow the existing CEM exporter and decoded placement fields. Actual NIF geometry is used even when a fixture has a radius value; no approximate cylinder is substituted.

Collidable fixtures select triangle-bearing collision branches, falling back to actual visible geometry when none exists, then full geometry when neither named branch exists. Empty markers do not suppress real geometry. `nopick` and `bounding` branches are excluded. Disabled static colliders are omitted, but their door subtrees are still extracted. Door IDs follow the existing zone/fixture/door calculation. Closed doors use extracted triangles; open doors have no blocking panel under this policy. No static wall is cut around a door.

For outdoor fixtures, `collisionswitch` is a routing container, not a collision
branch qualifier. The native outdoor loader disables its direct children and
re-enables the dedicated `collidee` branch. Treating the container name as a
collider incorrectly included visible geometry and blocked the gate76 ray.
The exporter now retains the real collision branch without that inherited visible
geometry. This narrow correction does not claim to implement every native
propagation rule; city/dungeon activation has separate rules and remains unchanged.

Deep terrain remains below water. No navigation boundary walls, radius proxies, water surfaces, riverbed flattening or static door-passage suppression are added. No `.doors` SQL is executed.

NPC endpoints independently apply an upward floor lift before adding model eye
height. Terrain uses the same anti-diagonal interpolation as the exported mesh.
Water is a discrete 256-unit cell lookup: `water.pcx` values 0–14 select sector
`river00`–`river14` heights; other IDs mean zero. It is not a river-bank polygon
test. Non-underwater NPCs use `max(terrain, water - 40)`; underwater NPCs use terrain.
Higher origins are preserved, including flying and bridge positions. This does
not implement the client's separate downward collision-surface grounding probe.

`blackthorn-interior-collision-v1` supports city (type 1), dungeon (type 2) and
skycity (type 4) assets. City pieces use the CEM transform `flip X`, then translate
to `(32000,32000,8000)`. Dungeon/skycity `.place` rows apply their recorded axis-angle
rotation and translation, then `flip X` and `(32000,32000,16000)`; `.prop` rows
compose their local transform with the referenced parent placement. Registry
offsets describe the containing zone rectangle and are not added again indoors.
`nifproxy.csv` replacements and chunk order are preserved. Every listed model must
decode; no piece is skipped for low elevation. Source behavior is adapted from
the existing CEM `ZoneExporter/Dungeon.cs` and `ZoneExporter/City.cs` alongside the
reader identified in `Vendor/NOTICE.md`.

## Compatibility and unsupported scenes

REA shows that client LoS classifies hit nodes and their ancestors. This policy does not claim exact parity with every client scene root, active collision-switch child or rendering flag. This is a server collision policy based on real assets.

The following are errors, and prevent a complete manifest:

- Proxy-zone and nonstandard-size outdoor registration, or unknown zone types.
- Flipped fixtures; the existing source exporter also leaves this unimplemented.
- Damaged/undamaged keep collision branches requiring runtime state binding.
- Regions with `phousing` metadata: runtime house geometry is not present in
  static client assets. Export stops before writing a complete manifest.
- Missing assets, unknown NIF block types or malformed geometry.

There is no asset ignore list. Dynamic frontier keeps use the separate keep catalog described below. Housing and other moving world geometry still require separate export/state support.

## Dynamic keeps

Run the same exporter with `--keeps` in place of the zone ID to produce
`keep-catalog.json` and its `keep-piece-*.obj` meshes. Copy the catalog and all
referenced meshes alongside the zone manifests in the server collision directory.
The terrain/fixture export is still required for each zone. See
`docs/research/server-los-1127/keeps/README.md` for the reproducible command,
source hashes, animation policy and current limitations. `--keep-self-test`
runs the focused exporter checks; `validate_keep_catalog.py` validates the output.

Keep scene loading also applies native supplemental `_p00` through `_p09` NIFs,
stopping at the first missing number. Assets are extracted by canonical tiny-mpk
and their archive hashes are retained. The first `__patch_` marker selects a
comma-separated target path. Its named children replace matching base children
or append when absent, retaining patch transforms. Legacy pickee/collidee/
bounding/visible patches preserve the replaced child's translation and rotation,
but retain patch scale. Collision selection traverses only the resulting scene;
replaced base geometry is not combined with the replacement. A deeper descendant
replacement with unproven native detach behavior fails closed.

`--patch-self-test` checks replacement, append, parent links, explicit and legacy
transforms, sequential patches, comma paths and unsupported descendant matches.
The full 2026-11-02 export at `C:/Temp/blackthorn-los-keeps-patched-20261102`
completed with 175 supported templates, 78 unique pieces and no unsupported
entries. The `3smoothconvex_p00.nif` replacement contains the actual stone04
blocker missing from the base model. Two retained triangles test the reported
Benowyc blocked ray and the previous clear merlon control in
`ServerLosKeepCatalogTests`. Native evidence is retained in
`docs/research/server-los-1127/dynamic-keeps/keep-nif-patch-native-evidence.json`.

The runtime follows registered components, native grid placement and terrain at
the keep center. It reads live damage, height and climb flags and binds numbered
door meshes to their live keep doors. Unknown assets retain fail-closed coverage.
During the two-second door transition, rays through the conservative swept
envelope are blocked; settled doors use their actual closed/open mesh.

Local exports from `C:\games\btnew`:

| Zone | Region-space origin | Static triangles | Door meshes |
| --- | --- | ---: | ---: |
| 000 Camelot Hills | 548864, 483328 | 233360 | 9 |
| 001 Salisbury Plains | 548864, 548864 | 202178 | 0 |
| 019 Stonehenge Barrows | 8192, 8192 | 35264 | 0 |
| 050 Avalon City | 8192, 8192 | 248311 | 0 |

The two interior exports have passed decoding and server mesh validation; publish
them only after checking their zone/region mapping against the target server DB.

These exercise archive validation, terrain and NIF decoding, transforms and the server collision parser. See `docs/research/server-los-1127/rea-evidence.json` for client evidence and `Vendor/NOTICE.md` for reader provenance and its unresolved redistribution license.
