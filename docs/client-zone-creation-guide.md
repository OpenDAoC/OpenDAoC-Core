# Creating zones for the Blackthorn 1.127 client

This is an agent implementation guide based on read-only inspection of
`C:\games\btnew\game1127.dll`, installed zone payloads, the local zone editor,
and Blackthorn server source on **2026-09-11**. Start with a complete donor zone
of the same type, establish which files the client resolves, and change one
subsystem at a time. A new directory alone does not register a playable zone.

## Evidence and scope

The inspected DLL is a modified local client, not an assertion about every
retail 1.127 build:

| Property | Value |
| --- | --- |
| File size | 5,910,528 bytes |
| SHA-256 | `91a7c8fc01dfe9174641d8c615fd698bd49e4d7806be988c751a23a36781a0cd` |
| PE machine / preferred image base | x86 (`0x014c`) / `0x00400000` |
| Server checkout inspected | `1ac6f84b5de48732f848ba8af94e1c2234429f8c` |

Evidence labels used below:

- **Client:** decoded x86 instructions and their referenced strings. Addresses
  are preferred virtual addresses, not file offsets or guaranteed runtime
  addresses. Subtract `0x400000` for an RVA.
- **Payload:** actual installed files extracted or listed through canonical
  tiny-mpk, including both classic and Frontiers zone 000, the zone registry,
  and city/dungeon archive inventories.
- **Editor:** behavior of `D:\Projects\blackthorn\zoneeditor\zoneeditor-oss\HMapEdit`.
  Useful implementation evidence, but its preview and exporter are not the client.
- **Server:** source in this repository. No production database was queried or
  changed during this investigation.

The initial read-only investigation did not launch the game, create a playable
zone, modify the DLL, or install client assets. A subsequent Thornscar zone 493
build and in-game troubleshooting session on **2026-09-11** added the practical
findings below. The original inspection manifest still describes the initial
read-only snapshot. Runtime validation remains required; the later archive
casing workaround had not yet been confirmed by a client reload when recorded.

The companion [read-only evidence script](research/inspect-zone-client.py)
reproduces selected disassembly, strings, and a binary fingerprint. It never
loads the DLL as executable code and never opens MPK archives.
The [inspection manifest](research/zone-client-2026-09-11.json) records source
archive hashes and selected payload measurements so later agents can detect
changes to this local installation.

## 1. Zone registration and file resolution

### Region, zone, and sector are different units

A **region** is a server world containing one or more zones. A **zone** has its
own client assets, dimensions, region offset, and type. Outdoor zones are
subdivided into **8,192-unit sectors**. A conventional 8 by 8 zone covers
65,536 by 65,536 world units, with a 256 by 256 heightmap and 256-unit sample
spacing. The client builds 32 by 32 height samples per sector at `0x45643f`.

The client reads `zones.dat` from `zones/zones.mpk`. Zone sections use
`[zoneNNN]`; region sections use `[regionNNN]`. The inspected registry contains:

```ini
[zone000]
enabled=1
entry_music=2
height=8
name=Camelot Hills
region=239
region_offset_x=67
region_offset_y=59
type=0
width=8
```

`[region239]` has `frontiers=1`. Therefore this installation resolves zone 000
under **`frontiers/zones/zone000/`**, despite the existence of
`zones/zone000/`. Do not infer the asset family from the zone's name, realm,
historical expansion, or number. The local terrain pilot README previously
recorded this same wrong-directory failure; the current registry and DLL
independently support the corrected path.

**Client:** region flags are read at `0x4551cc–0x455236`. The path selector at
`0x454c04–0x454c43` tests housing, Frontiers, then tutorial, and otherwise uses
classic paths:

| Selected flag | Zone root relative to client installation |
| --- | --- |
| `phousing` | `phousing/zones/zoneNNN/` |
| `frontiers` | `frontiers/zones/zoneNNN/` |
| `tutorial` | `tutorial/zones/zoneNNN/` |
| none | `zones/zoneNNN/` |

Do not set several family flags on a new region. Preserve the donor's region
configuration for grass, sky, music, and expansion requirements unless changing
it deliberately.

### IDs have client limits

The inspected region-loading scan formats `zone%03d`, starts at zero, and stops
at **500** (`0x45523b`, `0x45625a–0x456264`). For this path, use an available
zone ID in **0–499**. `%03d` is a formatting width, not evidence of support for
arbitrary IDs. A server database accepting a larger number does not establish
client compatibility. Verify candidate IDs across the full registry and server
data before allocating one; this guide does not reserve an ID.

`proxy_zone` is also read and changes asset-related selection
(`0x455295`, `0x455349–0x4553c0`). For a genuinely new asset set, audit/remove
inherited proxy settings. A copied proxy may make the client reuse another
zone's assets even when the new directory is correct. Full proxy behavior and
all type-specific limits were not reconstructed here.

### Outdoor asset families

| File or payload | Purpose / evidence |
| --- | --- |
| `zones/zones.mpk:zones.dat` | Registry: enabled state, type, region, dimensions, offsets, family settings |
| `datNNN.mpk` | Height and auxiliary maps; sector configuration; commonly fallback copies of placement CSVs |
| `csvNNN.mpk` | Placement/configuration overrides: `nifs.csv`, `fixtures.csv`, `SECTOR.DAT`, bounds, lights, jumps in sampled zone |
| `terNNN.mpk` | Layered terrain: `textures.csv` and `patchXXYY-LL.dds` weight maps |
| `texNNN.mpk` | Conventional broad terrain tiles, with client strings for BMP and DDS variants |
| `lodNNN.mpk` | Distant terrain imagery; preserve and regenerate/validate when changing broad appearance |
| `sounds.dat` | Zone sound configuration in the sampled zone directory |
| Zone-local/shared NIFs and textures | Fixture geometry and materials; follow actual model dependencies |
| Family `zones/TerrainTex/` | Repeating terrain materials referenced by `textures.csv` |

**Override semantics matter.** For `sector.dat`, the inspected loader prefers
the CSV archive only if it opens **and contains that entry**, otherwise it uses
the DAT archive (`0x455946–0x4559c3`). For `nifs.csv` and `fixtures.csv`, the
inspected code falls back to DAT when the **CSV archive open fails**
(`0x494070–0x4940f3`, `0x494492–0x494515`). It does not show the same per-entry
fallback check there. Do not create a successfully opened but incomplete CSV
archive and assume missing placement entries will come from DAT.

The sampled Frontiers `csv000.mpk` and `dat000.mpk` already differ: NIF 428,
`camwall.nif`, has color `0` in CSV and `16711935` in DAT. Their fixture and
sector payloads match. This is a concrete reason to inspect both copies and
record which is authoritative. Never synchronize copies blindly over an
intentional override.

The DLL also has loose development paths such as `terrain/sector.dat`,
`terrain/textures.csv`, and `textures/textures.csv`. Do not rely on loose-file
precedence without tracing the selected mode. Ship and validate the intended
archive path.

## 2. Coordinates and server registration

Use named coordinate spaces in generators and manifests:

```text
regionX = region_offset_x * 8192 + localX
regionY = region_offset_y * 8192 + localY
zoneWidthInUnits  = width  * 8192
zoneHeightInUnits = height * 8192
heightmap sample (x,y) corresponds to local (x*256, y*256)
```

**Server:** `WorldMgr.RegisterZone` multiplies database offsets and dimensions
by 8192. `DbZone.OffsetX`, `OffsetY`, `Width`, and `Height` therefore hold sector
units in this loading path, not already multiplied world coordinates.
`WorldMgr` casts these values into byte fields before registration; validate
ranges rather than relying on database integer column widths.

For the registry example, the origin is `(548864, 483328)`. A fixture at local
`(25344, 47104)` corresponds to region `(574208, 530432)`. These are arithmetic
examples based on client payloads, not verified production spawn coordinates.

Fixture X/Y are local coordinates. The client clamps them to `0..65535` in the
inspected outdoor parser and adds zone offsets (`0x4946f0–0x494789`), then
assigns fixtures to sectors using division by `0x2000` (`0x49480c`). Do not put
region coordinates directly into `fixtures.csv`, and do not place a fixture
at 65536 expecting it to belong to the neighboring zone. River boundary points
are different: the sampled bank data legitimately includes coordinate 256,
which represents the zone edge after multiplication by 256.

Complete server integration separately from the client package:

1. Create or update the corresponding `Regions` and `Zones` records with
   matching IDs, dimensions, offsets, and realm/configuration values.
2. Register transitions and valid arrival points in server world coordinates.
3. Add gameplay entities through server data; fixtures do not create NPCs,
   loot, quest interactions, or server-controlled doors by themselves.
4. Supply navigation data matching the final terrain and static geometry.
5. Verify the client's region/zone identity and the server's current zone at
   the same positions, including boundaries and instance/skin mappings.

Relevant source: [DbZone](../CoreDatabase/Tables/DbZone.cs),
[DbRegion](../CoreDatabase/Tables/DbRegion.cs),
[WorldMgr](../GameServer/world/WorldMgr.cs), and
[Zone](../GameServer/world/Zone.cs). Use the production read-only database
skill when verifying real world anchors; do not infer production records from
this document or silently perform a production migration.

### A silent `/jump` is not proof that client assets are missing

The GM syntax is `/jump to X Y Z RegionID`, with **region world coordinates**.
`JumpCommandHandler` calls `GamePlayer.MoveTo`; that method returns false when
there is no loaded region or when `region.GetZone(x,y)` finds no containing
zone. The coordinate-jump handler does not report that failure to the player.
Other access checks can also reject a move. Check the server before diagnosing
a silent jump as an archive failure.

During the Thornscar test, the local database already contained zone/region 493
under the name Evershade Vale, although the earlier production check had found
no corresponding record. Its offsets were initially `(64,64)`, then changed to
`(1,1)`. Neither matched the new client registry's `(0,0)`:

| Database offsets | Region origin in world units |
| --- | --- |
| `64,64` | `524288,524288` |
| `1,1` | `8192,8192` |
| `0,0` | `0,0` |

The proposed jump `(30344,6344,2096)` was outside the first two server layouts.
With matching zero offsets, its command is `/jump to 30344 6344 2096 493`.
These coordinates belong to this specific generated build, not other zones.
The old display name did not cause the coordinate containment failure.

Read the configuration used by the **running server executable**, then query
that database in read-only mode. In this session the running executable was
`Debug/CoreServer.exe`, with `Debug/config/serverconfig.xml` pointing to local
MariaDB; other checkout configurations did not all point to the same host.
Inspect connection targets without printing passwords. Production ID checks,
a draft registration JSON, and local runtime registration are separate facts.
After a database edit, reload through supported server behavior or restart the
test server; do not assume its in-memory `Region` and `Zone` objects refreshed.
Also inspect any focused region-loading profile. Missing NPCs, transitions or
navigation remain integration work, but do not themselves explain why an
otherwise valid GM coordinate jump cannot find a zone.

## 3. Terrain geometry

### Height encoding is numeric data

**Client and Editor:**

```text
H(x,y) = terrainByte(x,y) * scalefactor
       + offsetByte(x,y)  * offsetfactor
```

The actual multiplication/addition is at `0x4564cd–0x4564f0`, after factors are
loaded from per-zone state. Both maps in the sampled DAT archives are 256 by
256, 8-bit images. The PCX byte values carry heights; RGB brightness after
palette conversion is not a replacement for these values. Avoid image tools
that normalize, dither, resize, or silently palette-remap numeric maps.

The sampled sector explicitly sets `scalefactor=8`, `offsetfactor=32`. The
client parser defaults are **8 and 128**, respectively
(`0x4559fc–0x455a37`), so omitting the second factor changes these assets.
Example: terrain 100 and offset 50 produce height `2400` with factors 8/32.

The height builder stores the sum in a 16-bit field. Do not assume arbitrarily
large factor values extend safe terrain height; validate the encoded range
and signedness of downstream consumers before exceeding a donor's range.
With positive factors S/O, the mathematical encoding range is
`0..255*(S+O)`, with representable increments constrained by `gcd(S,O)`.

For a reliable encoder, search offset values `0..255`, find a valid terrain
byte for each candidate, and select the pair with minimum reconstruction error.
Require an explicit error tolerance; reject heights outside the allowed range.
Do not simply cast overflowing/negative results to bytes. Preserve existing
byte pairs wherever no height edit was requested.

The editor's `Zone.cs` exporter first fills the offset byte, then computes the
terrain remainder and clamps each at 255. It can lose precision; a save is not
proof that the requested heights survived. Decode the exported maps and compare
them against the requested heights.

### Mesh shape, edges, and holes

A heightfield gives one ground elevation per X/Y sample. Use fixture geometry
or the dungeon/city systems for overhangs, roofs, bridge decks, and stacked
walkable surfaces. Raising a heightmap cannot create an empty tunnel beneath it.

The 32 by 32 sector builder and 8 by 8 layout explain why sample/sector seams
matter. Preserve orientation and sample spacing. An image has sample indices
0–255, not a stored sample at 256. Match neighboring zone edges and test the
final strip in the client; exact edge extension and triangle interpolation
were not fully reconstructed. The editor uses rounded sample lookups for some
operations, which do not prove the client's precise ground interpolation.

`SECTOR.DAT` in zone 000 contains `[holes]`, `num=1`, and
`hole00=54272,39680,1`. This confirms a separate hole mechanism, but the third
field's complete semantics were not decoded. Preserve donor holes only when
the matching geometry requires them. Do not invent a hole schema or advertise
a tunnel entrance as complete before collision and navigation tests.

Auxiliary maps observed include `shadow.pcx`, `shademap.pcx`, `grassmap.pcx`,
and `densemap.pcx`. The client additionally references `borders.csv` and an
optional `toosteep.pcx` loading path. Preserve unexplained maps, sizes, palettes,
and flags. Lighting, vegetation, steepness, and water masks are not interchangeable
with height data; their complete generation algorithms remain separate work.

## 4. Terrain appearance and texture layers

Geometry and color are independent. A road painted into textures is not a
flattened or traversable road until the geometry and navigation agree.

**Payload:** Frontiers zone 000's `ter000.mpk` has 144 entries: `textures.csv`
plus 143 patch DDS files. The inspected `patch0000-00.dds` is **128 by 128,
DXT3, 16,512 bytes**. This is evidence for this donor, not a universal requirement
for every material or image in the game.

The CSV schema is:

```csv
patch x,patch y,base texture filename,rotate,u translate,v translate,u scale,v scale,visible,num tiles,tileable
0,0,LightGrass2,0.00,0.00,0.00,1.00,1.00,1,256,1
```

Multiple rows with the same patch X/Y define an ordered material list. The local
editor assigns successive rows to **R, G, B**, then advances to the next patch
image: rows 0/1/2 use channels R/G/B in `patchXXYY-00.dds`, rows 3/4/5 use
`-01`, and so on. This channel mapping is **Editor** evidence from
`Engine/PatchMap.cs`; the DLL independently confirms the archive patch naming
at `0x58480a`, but its entire blend/shader equation was not reconstructed.

Treat the patch DDS as weights, not ground artwork. Reordering CSV rows changes
which material a channel paints. Preserve row order, channel assignment,
compression/alpha, patch count, and UV fields for edits that only replace a
material. The editor supports five patch layers in its own `COUNT` constant;
do not mistake that editor limit for a verified client limit.

The DLL opens `ter%03d.mpk` and `textures.csv` around `0x57a3dc–0x57a4e7`.
Material lookup routines reference classic, Frontiers, housing, and tutorial
`TerrainTex` paths (`0x584342` and neighboring branches). Follow the selected
family and the actual referenced basename/extensions. Include all required
textures and mip levels using donor-compatible DDS formats; copying a modern
DX10-header DDS or PNG under a `.dds` name does not establish compatibility.

For material-only edits, give new textures unique names and change only their
CSV references. For new paths/biomes, edit the weight maps as well. For large
color/layout changes, update the broad `texNNN` and distant `lodNNN` imagery
and inspect transitions at distance. The inspected client has strings for
`tex%02d-%02d.bmp` and `.dds`; the editor assembles an 8 by 8 bitmap overview.
The sampled Frontiers TEX archive contains 64 BMP/DDS pairs (128 entries),
and its LOD archive contains 64 `lodXX-YY.dds` entries.
The complete client near/far selection and LOD generation algorithm are not
specified here.

## 5. Water: surface geometry and per-cell classification

Water has at least two linked representations:

1. `SECTOR.DAT` river sections describe the surface, elevation, material, and
   paired banks.
2. `water.pcx` assigns terrain samples to a river index (or no river), allowing
   the client to build per-cell water height/type data.

Changing only one representation can leave visible water and water behavior
disagreeing. Lower the terrain to create the basin, author the surface, then
regenerate the classification map from the final terrain and banks.

### River sections

The sampled river contains:

```ini
[river00]
texture=watery
multitexture=ripl
flow=-50
bankpoints=33
height=1916
left00=174,256,0
right00=192,256,0
; ... paired banks through left32/right32 ...
type=RIVER
```

This is an excerpt, not a complete copy-paste river. Bank coordinates are
coarse X/Y values; the editor multiplies them by 256. Consecutive paired banks
form a strip: `L0,R0,L1` and `R0,R1,L1`, then the next pair. Maintain consistent
bank ordering, avoid crossing banks and zero-area spans, and join shoreline
elevations deliberately. Preserve donor material/type fields; the editor also
supports the historically spelled key `Tesselation`.

**Client:** both the per-cell setup and river-definition scan iterate
`river00` through `river14`, stopping at `0x0f`
(`0x455bbc–0x455bc3`, `0x4956b2–0x4956b9`). Use at most **15 river slots**, with
indices **0–14**, for this path. `[waterdefs] num` is used by the editor but
does not enlarge these fixed client loops. Author it consistently anyway.

Bank parsing at `0x49556d–0x49566d` writes 16-bit coordinates into arrays spaced
`0x80` bytes apart. This suggests 64 entries per coordinate array. Treat
**64 paired bank points as a conservative ceiling inferred from the layout**,
not a proven validator: the inspected loop uses `bankpoints` without an obvious
clamp there. Stay within a verified donor count or trace the full structure
before pushing limits.

### Water map values

**Client:** `0x456555–0x456598` reads each water byte and accepts indices below
15, then fetches the corresponding river height/type. Out-of-range indices
take the default path. **Payload:** zone 000 uses 255 for no river, 0 for
river00, and 1 for river01. Use the donor sentinel **255**, not black/zero for
dry ground. Zero means the first river.

The editor tests each map sample against the bank-strip triangles and compares
terrain height with the river height. It then dilates the mask twice before
writing `water.pcx`. This is an **editor authoring policy**, not proof that
every production map must use two dilation passes. Check shorelines and narrow
channels in the client; anti-aliased or blended indices are invalid categorical
data. When deleting/reordering rivers, remap every affected index.

The local donor has an inconsistency worth catching: `[waterdefs] num=2` and
101 water-map samples with value 1, but its sampled DAT/CSV sector file defines
only `river00`. The remaining counts are 3,141 samples of 0 and 62,294 of 255.
Do not copy this inconsistency into a new zone. Resolve whether a second river
was intended or those samples should be dry; do not guess a height from the
missing section. These files were left unchanged by the investigation.

### Server water is separate

`DbZone.WaterLevel` is a single zone setting; `WorldMgr.RegisterZone` substitutes
the region's water level when it is zero. `DivingFlag` uses 0 = region setting,
1 = force enabled, 2 = force disabled. `IsLava` is also separate server data.
These fields are not an import of all client river sections. Do not promise
multi-height water gameplay solely because several surfaces render. Test
swimming, diving, breathing/damage behavior, shoreline transitions, and boats
where applicable against the server implementation.

## 6. Static objects, transforms, and collision

`nifs.csv` is the local model catalog. `fixtures.csv` places instances referring
to that catalog. Preserve the two heading rows; the client passes 2 to its CSV
reader for both files (`0x494107`, `0x494529`). Do not confuse the local NIF ID
with a server NPC model ID or fixture ID.

The common fixture columns are zero-based below:

| Index | Field | Handling |
| --- | --- | --- |
| 0 | ID | Keep unique; preserve existing IDs when editing |
| 1 | NIF # | Must resolve to the local catalog |
| 2 | Textual Name | Label; use the donor's simple CSV conventions |
| 3–5 | X, Y, Z | Numeric placement; X/Y local to zone |
| 6 | A | Heading in degrees in the classic format |
| 7 | Scale | Percentage; 100 is normal size |
| 8–9 | Collide, Radius | Preserve verified model/fixture collision configuration |
| 10–13 | Animate, Ground, Flip, Cave | Preserve individual meanings; do not reduce to a generic visibility flag |
| 14 | Unique ID | Preserve identity; client substitutes row ID when this is zero |
| 15–18 | 3D Angle, Axis X, Axis Y, Axis Z | Optional extended transform fields, read as floats by this client |

**Client:** the fixture parser at `0x494547–0x4946ed` reads the common columns,
then four additional floating-point values with zero defaults. Therefore the
extra fields are not merely an editor export invention. The full rendering
precedence between the classic angle and the extended axis-angle was not
decoded; preserve the donor convention and validate rotation in game.

The angle/scale consumer at `0x4985cd` converts A using `4096/360` with a
coordinate-system adjustment, and at `0x498632` multiplies Scale by the float
`0.01`. Do not paste a server 0–4095 heading into A. The editor negates degrees
when constructing its preview rotation because its renderer flips an axis;
that negation is not a universal client-space conversion rule.

For the sampled classic fixture format:

```csv
1,407,Keep,25344,47104,2880,0,100,5120,0,0,1,0,0,1
```

This references NIF catalog ID 407. It is an existing payload example, not a
recommended new keep, spawn, or collision preset.

Catalog columns include filename, ambient/shadow/color flags, animation,
collision, ground behavior, angle/scale ranges, radius, and additional metadata.
Headers and trailing fields vary between donors; some sampled headers name
fewer fields than the rows actually contain. Preserve full row arity and unknown
values. Collision values such as 2048, 5120, and 5500 show why treating Collide
as a Boolean loses information; their complete encoding is not decoded here.

Resolve model and material dependencies recursively. The DLL references shared
classic and expansion NIF locations as well as zone-local assets. An existing
model in a different search family is not proof it will resolve for the new
zone. For a new NIF, validate file/version compatibility, materials, pivots,
scale, collision structures, and any LOD/animation dependencies independently.

The editor's `Objects.Fixture.Z` returns a rounded heightmap sample when
`OnGround` is true, and its saver serializes that returned value. Thus editing
an elevated bridge with Ground enabled can change its authored Z. Use explicit
elevation where required and inspect the exported value. Exact client
ground-snapping and collision-flag precedence remain runtime verification items.

Keep these systems distinct during testing:

- **Client fixture collision:** can the player walk through the wall, use the
  bridge deck, or fall through the floor?
- **Server navigation:** can NPCs find and follow paths around the same object?
- **Server gameplay entities:** do doors, interactions, NPCs, and quest objects
  exist with the intended identity and behavior?

Do not renumber door-related fixtures casually. The editor explicitly tries to
retain door fixture IDs while renumbering other fixtures; this is evidence that
identity can matter, not a complete specification of the server door-ID formula.

## 7. Bounds, lights, transitions, cities, and dungeons

`bound.csv` describes polygon coordinates. The editor reads a leading value,
point count, and X/Y pairs, and writes `0,count,x1,y1,...`. Preserve a donor's
leading field until its client semantics are established. A map outline or
painted cliff does not enforce playable bounds.

The editor interprets `lights.csv` as `X,Y,Z,encodedColorIntensity`. It decodes
the fourth value as `intensity=value/10+1`, `color=value%10`. This is Editor
evidence; preserve donor values until validating client lighting. Changes to
light fixtures may also require regenerating baked appearance maps.

The editor reads `zonejump.csv` as
`ID,Name,X,Y,X2,Y2,Z1,Z2,JID`. These are trigger volumes/identifiers, not a
complete server destination. Match server transition handling, IDs, arrival
elevation, and reciprocal exits. Sector `[jumpNN]` entries are another separate
configuration: sampled Z values are negative even though fixture/terrain
heights are positive. Do not reuse them as server teleport coordinates without
tracing their coordinate convention.

**Payload:** the registry identifies type 0 for outdoor Camelot Hills, type 1
for City of Camelot, and type 2 for Stonehenge Barrows. The DLL also has checks
for type 3; its complete contract is not established here. Do not replace an
unknown type with type 0 as a convenience.

The two non-outdoor archive inventories establish different construction paths:

| Donor | `datNNN.mpk` payloads |
| --- | --- |
| City, zone 026 | `city.csv`, `adjacency.csv`, `lights.csv`, `SECTOR.DAT`, `ZONEJUMP.csv` |
| Dungeon, zone 019 | `dungeon.chunk`, `dungeon.place`, `dungeon.prop`, `dungeon.water`, `dungeon.water.csv`, `portals.csv`, `lights.csv`, `SECTOR.DAT`, `ZONEJUMP.csv` |

The DLL corroborates these names, including room-attached water planes and
portal paths. Their complete record formats, chunk transforms, visibility
graphs, and room/water limits were not reconstructed. This guide's outdoor
heightmap procedure is not a dungeon generator. For a new dungeon or city,
start from a working matching donor and investigate those schemas before
changing topology or chunk connectivity. Empty files in zone 019 are real
payloads and should not be dropped merely because they are empty.

## 8. Agent workflow for producing a new outdoor zone

### Prepare an explicit manifest

Record the following before generation:

- Target client path/hash; donor ID/type; proposed unused zone and region IDs.
- Registry family flags and resolved directory; any proxy settings.
- Zone dimensions, offsets, and a named coordinate convention.
- Each source archive's hash, internal name, entry list, and authoritative
  configuration/placement source.
- Planned changed entries, new shared assets, server changes, and navigation
  output; untouched/unknown entries to preserve.
- Height range/error tolerance, river indices, material/channel order, fixture
  IDs, and intended entry/exit points.

### Extract and preserve with tiny-mpk

All archive reads and writes must use the canonical project
`D:\Projects\blackthorn\zoneeditor\tinympk`. Confirm `TinyMpk.csproj`,
`Program.cs`, and `MpkArchive.cs` exist, and build if the DLL is absent or stale.
Use `help` to confirm current CLI syntax. Example read-only preparation:

```powershell
$TinyMpkDll = 'D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll'
$ZoneSource = 'C:\games\btnew\frontiers\zones\zone000\dat000.mpk'
$ZoneWork = 'D:\zone-work\donor000\dat'
dotnet $TinyMpkDll verify $ZoneSource
dotnet $TinyMpkDll info $ZoneSource
dotnet $TinyMpkDll list $ZoneSource -v
dotnet $TinyMpkDll extract $ZoneSource -o $ZoneWork
```

Extract each DAT/CSV/TER/TEX/LOD archive into its own clean directory, retaining
empty payloads and unknown files. Never merge their extracted directories:
duplicate basenames are intentional. Archive loading validates CRCs and sizes
through tiny-mpk. Decode PCX/DDS/CSV only after extraction with format-aware tools.

For output, substitute an actually reserved new ID for `NNN`:

```powershell
dotnet $TinyMpkDll pack 'D:\zone-work\new-zone\dat' -o 'D:\zone-work\package\datNNN.mpk'
dotnet $TinyMpkDll verify 'D:\zone-work\package\datNNN.mpk'
dotnet $TinyMpkDll info 'D:\zone-work\package\datNNN.mpk'
dotnet $TinyMpkDll list 'D:\zone-work\package\datNNN.mpk' -v
```

`NNN` here is a placeholder, not a runnable zone filename. Pack includes only
direct child files, non-recursively. Keep manifests, backups, and previews out
of the payload folder. Let the internal archive name follow the new filename;
do not just rename a donor MPK on disk and leave its old internal name.
Reopen every output in a fresh process and extract it to compare payload sets,
sizes, and hashes against the intended changes. Apply the same process to the
registry archive. Never use another MPK library or hand-built container writer.

### Generate and integrate in dependency order

1. Clone the full matching donor into staging and register the proposed new
   zone in a staged registry. Preserve working family/type settings and remove
   unintended asset proxies.
2. Generate the heightfield; encode/decode it and measure error. Establish
   routes, slopes, shoreline basins, boundary joins, and entry/exit elevations.
3. Author water sections and categorical masks together. Validate every
   non-255 index against an actual river section and verify paired-bank counts.
4. Author terrain materials and blend maps; keep row/channel order explicit.
   Update broad/distant imagery when required by the design.
5. Place fixtures against the final terrain. Resolve every NIF/material,
   preserve identity/flags, validate local coordinates and elevations, and
   check model clearance around paths and transitions.
6. Update bounds, lighting, vegetation, sound, and transition data deliberately.
   Review every inherited donor feature for misplaced holes, water, or jumps.
7. Package/reload all archives. Stage corresponding server records and generate
   navigation from the final geometry and supported collision inputs.
8. Install into an isolated test client, enter the managed development server,
   complete the runtime matrix below, and retain a rollback package.

For an executable Blackthorn test environment, use the `blackthorn-dev-instance`
skill/manager. The server's
[LocalPathfindingMgr](../GameServer/world/Pathfinding/LocalPathfindingMgr.cs)
loads `navmesh/zoneNNN.nav`, falling back to `pathing/zoneNNN.nav`, keyed by
`zone.ID` in the inspected loader. Missing files do not become navigation data
automatically. If keep-wall states apply, their compatibility must match too.
The complete navmesh generation pipeline was not audited in this investigation;
locate the project's current builder and its coordinate conversion rather than
copying an unrelated donor `.nav` after geometry changes.

### Blender source and client package are separate deliverables

Blender background scripting was usable even when the Blender MCP add-on was
not connected. Save the editable `.blend` alongside the generator, numeric
heightfield, fixture manifest, package and validation report. For large scatter
sets, direct mesh/object creation avoids the repeated scene-update cost of
thousands of `bpy.ops` primitive calls.

Use the exported heightfield and albedo for preview terrain. If the Blender
fixtures are simplified stand-ins for original DAoC NIFs, label them as proxies;
their appearance, dimensions and collision are not evidence for the client NIFs.
Do not generate server navigation from those proxies. Set the preview camera's
far clip beyond the whole zone: the default clipped most of the initial
Thornscar overview, making valid geometry appear absent from the render.

Sample intended routes against the final encoded/decoded heightfield, including
branch junctions and flattened landmark clearings. A route's drawn centerline
or specified endpoint grades do not prove its final surface is smooth. The
Thornscar generator needed a second grading pass at intersecting routes.
Bilinear samples approximately every 64 world units helped locate those joins;
this is an authoring check, not proof of exact client interpolation or movement.

For a deliberately dry replacement, remove all river sections, set
`[waterdefs] num=0`, and make every water-map byte `255`. No visible water is
then expected. Keep the proposed server region/zone water configuration dry as
well. Avoid retaining a previous lake build's arrival, river metadata or test
instructions after replacing its terrain design.

### Editor export hazards

Before adopting the editor as an automated exporter, audit its current source.
The inspected `Engine/Zone.cs` / `Engine/Objects.cs` can:

- Re-encode/clamp heightmaps and snap Ground fixtures to rounded terrain samples.
- Renumber the NIF catalog and many fixtures.
- Rewrite NIF metadata and fixture flags with constants, losing unknown fields.
- Quantize river bank coordinates to multiples of 256 and dilate water masks.
- Write extended rotations while setting the classic A column to zero.
- Copy NIF and fixture payloads into the CSV output family.

For a focused edit, prefer a payload-preserving transformation with explicit
field changes. An editor preview and a successful Save are insufficient to
prove lossless output or client compatibility.

## 9. Acceptance matrix and failure diagnosis

| Check | Required evidence |
| --- | --- |
| Container | All output MPKs freshly verify; names and flat entry sets match the manifest |
| Numeric maps | PCX dimensions/bytes preserved; decoded heights meet tolerance; water indices resolve |
| Textures | All references resolve; masks/channels/UVs agree; DDS headers and mip chains decode |
| Placement | Unique IDs; every NIF resolves; local coordinates, Z, rotations, scales, flags retained |
| Registry/server | IDs, type, family, offsets, dimensions, and arrivals agree; no accidental proxy |
| Client load | Fresh launch and enter/leave/re-enter succeed without missing-asset errors |
| Ground | Walk slopes, sector seams, zone borders, holes, and terrain/fixture transitions |
| Objects | Check raised bridges, doors, ramps, roofs, walls, rotated/scaled instances, and collision |
| Water | Dry ground stays dry; banks, surface/subsurface, multiple heights and diving behave correctly |
| Appearance | Near/far transitions, classic/Atlantis terrain settings, water settings, grass, fog, lights |
| Server navigation | NPC route around obstacles, cross bridges/zone edges, and use intended entrances |
| Performance | Load time, traversal/frame behavior, dense fixture views, water/reflection cost |
| Rollback | Original registry, archives, shared assets, server data, and navigation can be restored |

Useful symptom-to-cause checks:

- **Edits have no effect:** wrong family directory, active CSV override, proxy,
  wrong client installation, cached data, or launcher replacement of staged files.
- **No fixtures:** incomplete CSV archive, unresolved local NIF IDs, missing
  model dependencies, or a type/path mismatch.
- **Wrong elevations:** omitted offsetfactor, palette-remapped maps, exporter
  quantization, region/local coordinate confusion, or Ground snapping.
- **Incorrect textures:** changed CSV order without remapping channels, missing
  TerrainTex assets, wrong DDS encoding, or stale broad/distant imagery.
- **Phantom swimming or missing water:** water index 0 used for dry pixels,
  stale mask, missing river definition, inconsistent height/banks, or server
  water/diving configuration mismatch.
- **Players fit but NPCs do not:** stale/missing navigation or mismatched collision
  extraction. Client rendering is not server path validation.

Report container, payload, and runtime validation separately. If no client run
was performed, say so; do not mark a generated zone playable based on archive
verification alone.

### Case study: non-flat PCX files but flat terrain in game

Thornscar's freshly extracted heightmaps decoded to `1848..7272` with zero
encoding error, and installed archive hashes matched the intended package.
Nevertheless, an in-game screenshot showed trees over flat ground and
`loc=21330,27793,301`. The nearest authored height sample at that X/Y was `4776`.
This ruled out treating the screenshot as merely a flat section of the route;
fixture visibility and successful container verification did not prove terrain
settings had loaded.

**Runtime observation:** read-only inspection of the running client while zone
493 was loaded found both terrain scale fields at zero, instead of the sector
file's `8` and `32`. The build-specific loader stores those fields at
`esi + 0xabbe34` and `esi + 0xabbe38` after reading the sector configuration.
These are instruction-derived addresses for the fingerprint above; identify the
actual loaded zone slot and module mapping before interpreting memory. Process
IDs can change on restart: one intermediate inspection found the user had moved
to zone 490, so it was not evidence about Thornscar. Do not patch process memory
to conceal an asset-loading failure.

**Archive lookup evidence:** `0x731ff1` checks an entry through `0x731f67`, which
calls a binary search at `0x731fae` using comparator `0x731f3d`. The inspected
tiny-mpk `Add` implementation sorts names with `string.CompareOrdinal`.
Generated DAT/CSV archives put uppercase `SECTOR.DAT` before the lowercase
entries. A successful tiny-mpk lookup uses its own dictionary and is not a test
of the client's binary-search lookup or its name comparison conventions.

**Workaround installed, runtime confirmation pending:** both generated DAT and
CSV archives were rebuilt through tiny-mpk with consistently lowercase entry
names, including `sector.dat`. File payload bytes were unchanged, and fresh
extract/hash checks passed. The generators were updated to normalize names
before packing. The client had not yet been reloaded and inspected after this
change when these notes were written, so filename casing/order remained a
suspected cause, not a proven resolution. Do not report the zone as fixed until
the client loads factors `8/32` and terrain elevations agree in game.

For new generated archives, use consistent lowercase payload names and verify
the entry list; investigate the target client's comparison/order rules before
preserving mixed-case names through a writer that reorders them. When changing
case on Windows, use a temporary filename so the directory entry actually
changes case. Back up installed archives first, retain intentional DAT/CSV
payload differences, and never replace tiny-mpk with an ad hoc archive writer.

A useful flat-terrain checklist is:

1. Capture a screenshot and `/loc`; establish the actual region/zone and compare
   its elevation with nearby decoded height samples.
2. Confirm the active client executable path, registry family/proxy settings,
   installed hashes, and the server's current offsets.
3. Verify both the numeric maps and the **loaded** sector factors. Values
   present in an extracted `sector.dat` are not evidence the client read them.
4. Check archive entry lookup/casing/order and CSV overrides before changing
   the terrain shape, palette or scale formula speculatively.
5. Restart/re-enter after installing a fix and record container, payload and
   runtime results separately. Correct the generator as well as installed files.

## 10. Reproduction and further investigation

The following instruction sites anchor the findings to the fingerprint above:

| Address/range | Observation |
| --- | --- |
| `0x4551cc–0x455236` | Region family/expansion/grass flags |
| `0x454c04–0x454c43` | Family directory selection |
| `0x45523b`, `0x45625a–0x456264` | 0–499 zone scan |
| `0x455349–0x4553c0` | Proxy-zone selection |
| `0x455832–0x4558ae` | Terrain, offset, shadow, water image load calls |
| `0x455946–0x455a37` | CSV sector override and height factors |
| `0x45643f–0x4564fc` | 32-square sector height construction |
| `0x45654d–0x456598` | Water-byte to river height/type lookup |
| `0x495366–0x4956b9` | River/bank parsing and 15-slot scan |
| `0x494070–0x494117` | NIF CSV archive fallback and two-row header handling |
| `0x494492–0x4946ed` | Fixture archive fallback, fields, extended floats, identity fallback |
| `0x4946f0–0x494862` | Coordinate clamping, zone offset addition, sector assignment |
| `0x4985cd–0x49863b` | Degree heading conversion and percentage scale |
| `0x57a3dc–0x57a4e7` | TER archive / texture manifest opening |
| `0x58480a`, string `0x9591cc` | Archive patch DDS naming |

To reproduce the static slices:

```powershell
python -m pip install pefile capstone
python docs/research/inspect-zone-client.py C:\games\btnew\game1127.dll --output D:\zone-work\client-evidence.txt
```

The script refuses fixed-address disassembly on a different hash unless
`--allow-other-build` is explicitly supplied. That override only enables
exploration; it does not make the recorded addresses valid for a different build.

For deeper work, prioritize the exact ground interpolation/edge behavior,
fixture transform/collision flag semantics, complete material blend equations,
asset lookup precedence in alternate modes, hole generation, and city/dungeon
record layouts. Retain instruction-level evidence and test one feature in an
isolated client before expanding a generator's supported contract.
