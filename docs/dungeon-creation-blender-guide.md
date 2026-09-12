# Building Blackthorn dungeons with Blender

Client 1.127 investigation and implementation guide · 12 September 2026

## 1. What we can build, and what is required

Blender can author the rooms, corridors, collision surfaces, portal apertures, textures, and layout for a new dungeon. The client does **not** load a `.blend` file, FBX, glTF, or an OBJ as a dungeon. The finished product is a set of compatible NIF models, a text layout and connectivity graph, a zone archive, a client registry entry, and matching server world data.

There are three useful levels of work:

| Project | Art work | Other work |
| --- | --- | --- |
| New appearance, existing layout | Private copies of donor NIFs; new textures/materials; cautious decoration | Preserve placement and portal records; give it valid client/server registration; check collision and navigation |
| New layout from existing room modules | Arrange donor modules in Blender; retain their structural NIF nodes | Regenerate placements, reciprocal portal connections, light positions, entrance/exit locations, and server navigation |
| Completely new room geometry | Model and UV new modules, collision, bounds, and portal geometry | Implement or adapt a NIF export bridge that preserves the DAoC node contract; then do everything above |

**Recommended first milestone:** a small, dry dungeon made from proven donor modules, with a working entrance, return route, and one pursuing NPC. Establish a no-change donor round trip first. Then prove a changed layout before investing in a large custom art set.

Three findings particularly affect Blackthorn:

1. This DLL's zone-registration scan stops before ID **500**. Use an available client zone ID in **0–499** for this workflow. Existing local experiments named zone500/zone501 do not establish support for those IDs.
2. The legacy client zone-change request handler in this server immediately returns. Configure the active area-NPC entrance system, or an explicitly implemented alternative. Adding `ZONEJUMP.csv` and a legacy `ZonePoint` row alone does not establish working travel.
3. `Zone.IsDungeon` uses a hardcoded region-ID list, independently of `Region.IsDungeon`. A new region needs correct zone-level classification as well as database registration, because the position packet uses it to decide whether to send dungeon offsets.

This investigation did not launch the game, change production data, modify the DLL, or install a new dungeon. “Verified” below refers to the identified evidence, not a new dungeon passing an in-game acceptance test.

## 2. Evidence and reproducibility

### Inspected binary

| Property | Value |
| --- | --- |
| File | `C:\games\btnew\game1127.dll` |
| Size | 5,910,528 bytes |
| SHA-256 | `91a7c8fc01dfe9174641d8c615fd698bd49e4d7806be988c751a23a36781a0cd` |
| PE machine | x86, `0x014c` |
| Preferred image base | `0x00400000` |
| Local server HEAD during inspection | `52b6b932462c167c7063605ddaf3d57543bb2b53` |

The binary includes local `.btui` and `.btqclr` sections. Treat the hash as the version identifier; the filename alone is insufficient. Server findings describe the local working tree, which also contains pre-existing modifications.

All addresses below are **preferred virtual addresses**. Subtract `0x400000` for the RVA; use the PE section mapping for a file offset. Runtime relocation may change absolute addresses. Function names beginning with a descriptive phrase in this guide are analytical labels, except where a diagnostic string supplies a name.

Evidence levels:

- **Binary:** decoded instructions, caller/argument tracing, and referenced diagnostic strings in this exact DLL.
- **Assets:** freshly extracted installed archives and parsed NIF payloads. All MPK/NPK access used canonical tiny-mpk.
- **Server:** current C# implementation and narrowly scoped read-only production database queries.
- **Workflow:** a proposed implementation process based on those facts; runtime tests remain the acceptance criterion.

The working evidence is in [the investigation folder](research/dungeon-guide). Useful files include `evidence/binary.json`, `evidence/dungeon-disassembly.txt`, `evidence/nif-nodes.json`, `evidence/portal-audit.json`, and `evidence/db-*.json`. The binary scanner does not execute the DLL. Raw pointer matches in `binary.json` are candidate references; the aligned disassembly and caller tracing support the specific conclusions below. Linear disassembly outside the cited function boundaries is exploratory material, not an assertion that every displayed instruction is reachable.

## 3. The dungeon asset system

```text
Blender module library                     Blender layout
  visible surfaces / UVs                     module instances
  collision / bounds                        portal links
  named portal apertures                    spawn / exit markers
           |                                      |
           v                                      v
  private_module.nif                 dungeon.chunk + dungeon.place
           |                          portals.csv + auxiliary files
        tiny-mpk                                  |
           v                                   tiny-mpk
  zones/Dnifs/private_module.npk                   v
                                      zones/zoneNNN/datNNN.mpk
                                                   |
                         zones/zones.mpk : zones.dat
                                                   |
                                           client world load

Server Regions + Zones + entrance NPCs + mobs + zoneNNN.nav
                         |
                 playable server world
```

### Concrete reference: Spindelhalla, zone 125

The installed registry contains:

```ini
[region125]
entry_music=6
expansion=0

[zone125]
enabled=1
height=8
name=Spindelhalla
region=125
region_offset_x=1
region_offset_y=1
type=2
width=8
```

`C:\games\btnew\zones\zone125\dat125.mpk` contains these nine entries:

| Entry | Bytes | Role |
| --- | ---: | --- |
| `dungeon.chunk` | 465 | Ordered NIF template catalog: 24 modules |
| `dungeon.place` | 15,923 | 194 module instances and their transforms |
| `dungeon.prop` | 0 | Optional attached prop records; unused by this donor |
| `dungeon.water` | 0 | Optional legacy water records; unused by this donor |
| `dungeon.water.csv` | 0 | Additional water-plane data; unused by this donor |
| `portals.csv` | 6,029 | 406 directed connections between module apertures |
| `lights.csv` | 1,724 | Positioned light records |
| `SECTOR.DAT` | 299 | Fog, clipping, sector settings, and other configuration |
| `ZONEJUMP.csv` | 106 | Two legacy exit boundary records |

The modules are under `zones\Dnifs`; for example, `cave_entrance.npk` contains `Cave_entrance.NIF`. The `.chunk` catalog names the NIF payload, not the NPK filename. Textures referenced by the inspected entrance include `cavestone.tga`, `B2cavewall.tga`, `Bcavefloor3.tga`, `Bcaveceil2.tga`, and `dungplank1.tga`.

All 24 freshly inspected Spindelhalla module payloads use **NIF 4.2.1.0**, represented as `0x04020100`. Engine strings mentioning Gamebryo 10.1.0.0 do not mean these dungeon models should be exported as NIF 10.1.0.0.

Other sampled installed dungeons reinforce the modular format:

| Zone | Chunk templates | Placements | Portal records |
| --- | ---: | ---: | ---: |
| 019 | 34 | 75 | 168 |
| 125 | 24 | 194 | 406 |
| 127 | 26 | 182 | 384 |
| 249 | 24 | 254 | 518 |

Zone249 has only six archive entries: no prop or water payloads. Therefore the nine-file donor inventory is a useful complete baseline, not a universal mandatory list.

### Loader sequence reconstructed from game1127.dll

The dungeon-loading function at **`0x54e249`** constructs the data paths and opens the streams. It references `%s/DAT%03d.MPK`, `terrain/`, `sector.dat`, `nifproxy.csv`, and `texproxy.csv`, as well as the dungeon filenames. The literal loose paths such as `%s\terrain\dungeon.place` are present, but the full precedence of all loose-file and archive modes has not been established. Use the demonstrated archive layout instead of assuming loose files override it.

| Address | Verified role / observation |
| --- | --- |
| `0x54e3a0` / `0x54e3c5` | Opens `dungeon.chunk` / `dungeon.place` streams |
| `0x54e3ea` / `0x54e40f` | Opens props / legacy water streams |
| `0x54e431` | Opens `portals.csv` |
| `0x54e4bf` | Opens `dungeon.water.csv` |
| `0x54d4d0` | Chunk/template text parser; referenced by caller with chunk stream |
| `0x54d642` | Placement parser; diagnostic calls it `_LoadFixturesFile` |
| `0x54d908` | Prop text parser |
| `0x54db4a` | Legacy water text parser |
| `0x54de72` | Portal text parser |
| `0x54bbbd` | Loads template NIFs; diagnostics mention `_LoadFixtureTemplates` |
| `0x54c039` | Clones and constructs placed fixtures; searches structural nodes |
| `0x54d2c1` | Resolves named portals and creates/connects runtime portal objects |

The main loader checks chunk and placement parser success. It also checks for the portal stream and parser success, branching to failure at `0x54e700` when required inputs fail. Props and water are conditionally parsed. Portal-object construction itself is conditional on a caller argument at `0x54e6ab`; the normal authoring workflow should still supply a valid graph. An absent portal file is not a supported shortcut to “render everything.”

## 4. File formats you need to generate

### dungeon.chunk: template index table

One filename per line, no header:

```text
Cave_entrance.NIF
Cave_T.NIF
Cave_Lturn.NIF
Cave_Rturn.NIF
```

These lines define indices 0, 1, 2, and 3. Every placement's first value refers to this table. Reordering the catalog changes every dependent placement and prop. A model can be placed many times; a placement is not a new model.

Use a private naming prefix for new assets, such as `btcrypt_straight.nif`. Package it as `btcrypt_straight.npk` containing that exact NIF entry. Preserve short, simple filenames and avoid duplicate basenames across search paths. The local BuildNav resource resolver also searches expansion/Newtowns alternatives; its precedence is tool evidence, not proof of every client resolution rule.

### dungeon.place: zero-based instance list

The classic donor uses eight comma-separated values per row:

| Column | Meaning |
| --- | --- |
| 1 | Zero-based index into `dungeon.chunk` |
| 2–4 | X, Y, Z translation in dungeon placement coordinates |
| 5 | Rotation angle in radians |
| 6–8 | Rotation axis X, Y, Z |

Actual first two rows:

```csv
0, 0.000000, 0.000000, 0.000000, 0.000000, 1.000000, 0.000000, 0.000000
1, -1679.896729, -128.000000, 0.000000, 1.570796, 0.000000, 0.000000, -1.000000
```

The first row places chunk 0 without rotation. The second places chunk 1 at the specified translation with a quarter-turn described by an axis-angle pair. The last four values are **not a quaternion**. They are also not Euler angles, a scale field, or server heading units.

The **row position** is the placement ID: row 0, row 1, and so forth. `portals.csv` refers to those IDs. Keep them stable or regenerate every dependent reference. Do not sort placements by model name after generating portals.

The DLL reads the first column through integer conversion and the next seven through floating-point conversion. It additionally attempts to read columns 9–11. Their observed storage is a boolean-like flag, an integer converted to float, and a value with special handling for 4 and 6. Their complete semantics are unresolved. The sampled classic `.place` files use eight columns; emit that proven form for a classic donor and preserve extra fields when working with a different donor.

The parser uses a 256-byte line-read argument and comma tokenization. Avoid very long lines, headers, quoted CSV fields, empty middle fields, comments, and blank lines in generated output. In particular, blank records can disturb record indexing in this style of parser. Use invariant decimal formatting and a terminating newline.

### dungeon.prop: attached instances

The local exporter and binary support a placement-like leading structure:

```text
chunk_index, x, y, z, angle, axis_x, axis_y, axis_z, flag, parent_placement[, extra]
```

The tenth column is treated as a parent placement index by the local dungeon geometry exporter. The binary prop parser stores column 9 as a boolean-like value, column 10 as an integer, and optionally column 11 as a float. The extra field's full meaning has not been established.

Props are distinct from server mobs and interactable objects. A `.prop` row does not create a lootable object, NPC, or server door. Attached transforms must compose with the referenced parent; the exporter explicitly multiplies the prop transform by the saved parent world matrix. This investigation's classic donors do not provide a nonempty prop example, so start with props embedded in a donor-compatible visible subtree or preserve an independently verified donor format before authoring attached prop records.

### portals.csv: directed room visibility links

The Spindelhalla file starts:

```csv
406
0, 1, 1, 1
0, 2, 15, 1
1, 1, 0, 1
1, 2, 2, 1
```

The donor's four-column convention is:

```text
source_placement, source_portal_number, destination_placement, destination_portal_number
```

Thus `0, 2, 15, 1` describes placement 0's `portal02` connecting to placement 15's `portal01`. The reverse record is `15, 1, 0, 2`. All 406 Spindelhalla records have their reciprocal record, representing 203 paired connections. Portal numbers are local to a module, while placement IDs refer to `.place` rows. They are unrelated to region IDs, zone IDs, or teleport IDs.

**Important binary detail:** the parser at `0x54de72` consumes the first line, then reads three integers per record. It stores the first and third as fixture indices and the second as a portal number. In this path the fourth donor field is not parsed. The binding code at `0x54d2c1` formats `portal%02d` using the source portal number, searches the source fixture, and connects the result to the destination fixture. The reciprocal record provides the reverse direction. Preserve all four fields for donor fidelity, tooling, and graph validation; do not rely on the fourth field alone to establish reverse visibility.

The header matches the donor record count. This loader appears to skip rather than enforce it, but exporters should calculate it correctly. The graph must describe physically aligned apertures. A numerically valid link between distant rooms can still produce wrong culling. A missing link can make the room ahead disappear as the camera crosses a doorway.

### sector.dat, lights, water, and zonejump

For this donor, `SECTOR.DAT` contains `[sectorsize] sizex=8,sizey=8`, fog RGB `85,140,166`, `amount=15`, and `clip=16000`. It also carries terrain/sky/start sections. Retain a complete baseline and change one group at a time. The dungeon loader explicitly reads a `[dungeonfix]` section and keys including `applyfix`, `catacombs_material_emittance`, `catacombs_usevertex_emittance`, `gb11alpha`, and a sky NIF setting. These are compatibility controls, not knobs to enable without a relevant donor.

`lights.csv` contains four-number records such as `24059,24108,16220,5`. Position plus a light reference/type is a useful working interpretation, but the fourth field's complete lookup contract was not reconstructed. Preserve light identifiers and relocate verified lights when changing the layout. Blender area lights and Cycles lighting do not automatically become these client lights.

The dry donors have empty or absent water files. The binary has separate parsers and a diagnostic for too many water planes attached to a room, so water is a separate subsystem with attachment constraints. A water plane modeled in Blender does not configure swimming, diving, water height, or damage on the server. For a first dungeon, keep it dry. For a water dungeon, first extract and understand a nonempty donor, trace its fields, and test water rendering and server behavior together; this guide does not supply a verified water schema.

The actual donor exit data is:

```csv
1,ExittoMyrk,23786,23773,23793,23584,16370,16626,28
2,ExittoMyrk,23793,23584,23786,23773,16370,16626,28
```

These are legacy client boundary records, not a declaration that region 28 is the destination. Their XY values are consistent with zone-local coordinates: adding the 8192 offsets places them near the real server exit around X=32000. Do not copy their coordinates directly into new server NPC rows, or assume preserving them provisions travel. Section 10 explains the active server route.

## 5. NIF structure: the part a generic mesh export loses

The freshly parsed `Cave_entrance.NIF` contains this structural hierarchy, simplified to the meaningful branches:

```text
Scene Root
  dungswitch
    Attachpoints
      Attachpoint01
      Attachpoint02
    bounding
      portal02
        Editable Mesh       [4 vertices, 2 triangles]
      portal01
        Editable Mesh       [4 vertices, 2 triangles]
      br01
        Editable Mesh       [bounding geometry]
    collidee
      coll1 ... coll5
        Editable Mesh       [collision surfaces]
    visible
      room / rocks / barrel / planks / other rendered geometry
```

The root also contains authoring-era camera/light-named nodes. Do not equate those with a complete modern Blender lighting export.

The client template/fixture functions explicitly search for `dungswitch`, `Attachpoints`, `Bounding`, `Collidee`, `Visible`, `pickee`, `Climbs`, and numbered door/climb names. The installed donor uses lowercase `bounding`, `collidee`, and `visible`, while several DLL literals are capitalized. Preserve the donor spelling and hierarchy; do not infer universal case sensitivity or insensitivity for every subsystem.

The source portal objects are **NiNode containers with child triangle geometry**. They are not merely empty attachment points, and are not pre-authored `NiPortal` blocks in this donor. The client creates runtime portal objects from the named geometry. Therefore adding Blender empties named `portal01` without aperture geometry is not sufficient.

Treat the branches as separate deliverables:

- **Visible:** the player sees these meshes. UVs, material properties, texture references, vertex colors, alpha state, and normals matter.
- **Collidee:** physical collision surfaces. Keep walkable floors continuous and doorway openings unobstructed. New visible walls need corresponding collision; decorative ceiling crystals need an explicit collision decision.
- **Bounding:** room/bounding geometry used by the fixture construction path. Preserve it on unchanged modules; update it when room shape changes and test culling.
- **Portals:** planar doorway/aperture geometry and directed graph links. Preserve polygon winding and orientation from a proven donor.
- **Attachpoints:** alignment helpers carried by the model. Useful for module sockets; their existence does not replace portal links.
- **Doors/climbs:** special named structures recognized by the client. An animated door also needs matching server behavior and navigation treatment. Prove those separately after basic rooms work.

Do not flatten the whole hierarchy into one NiTriShape. Do not export bounding and collision helper geometry as ordinary visible decoration. A correct-looking Blender render does not validate any of these behaviors.

## 6. Coordinates, scale, rotation, and headings

There are at least four coordinate contexts:

1. Vertex coordinates relative to a NIF node, including every ancestor transform.
2. Module-root coordinates after composing the NIF hierarchy.
3. Dungeon placement coordinates after applying a `.place` transform.
4. Server region coordinates; packets and some auxiliary files also use zone-local coordinates.

### Server offsets and dimensions

Blackthorn's `WorldMgr.RegisterZone` multiplies database offsets and dimensions by **8192**. Production Spindelhalla has `OffsetX=1, OffsetY=1, Width=8, Height=8`, so runtime offsets are `8192,8192`, and runtime width/height are `65536,65536`.

```text
region_x = zone_local_x + 8192
region_y = zone_local_y + 8192
zone_local_x = region_x - 8192
zone_local_y = region_y - 8192
```

For this reference zone, the server's rectangular zone check accepts X and Y in `[8192,73728)`. This is the zone rectangle, not a guarantee that every point contains a floor. Vertical floors must come from geometry.

**Store 1 and 8 in the database, not 8192 and 65536.** Besides double conversion, the startup code casts dimensions/offsets to bytes. Large mistaken values can truncate before conversion.

### Dungeon geometry conversion is separate

The local `OpenDAoC-BuildNav/Client/ZoneExporter/Dungeon.cs` uses this row-matrix sequence for a room:

```text
axis-angle rotation using (axis_x, axis_y, -axis_z), angle
then translation (place_x, place_y, place_z)
then reflection Scale(-1, 1, 1)
then translation (32000, 32000, 16000)
```

Here `32000 = 8192 * 4 - 768`. This is an exporter convention, not the zone offset multiplied again. For an unrotated module-root point at zero with placement zero, that convention maps to `(32000,32000,16000)`, near the reference entrance region coordinates. Full NIF ancestor transforms still apply.

**Do not copy this sequence mechanically into Blender mathutils.** OpenTK row-vector matrix composition and Blender column-vector composition differ; a reflection changes handedness and triangle winding. The client itself has additional nested transforms around the fixture. The decoded code at `0x54c864–0x54c8e7` installs a fixed transform, then applies the stored placement translation and an axis-angle matrix via `0x463698`. The complete end-to-end equivalence of all coordinate paths has not been proven here.

### Measured rotation-sign check

The included `audit_portals.py` composes NIF transforms with PyFFI, then compares linked portal centroids across all 406 Spindelhalla links using standard column-vector Rodrigues rotation:

| Rotation applied to raw NIF-root vertices | Median gap | 95th percentile | Maximum |
| --- | ---: | ---: | ---: |
| Positive stored angle about stored axis | 349.28 | 817.34 | 1342.22 |
| Negative stored angle about stored axis | 9.07 | 27.53 | 42.19 |

Every referenced portal node was present, and every graph edge had a reciprocal edge. This strongly supports **negative stored angle** for a Blender assembly that directly imports the inspected raw NIF-root coordinates. Residual gaps mean it is not an exact geometric certification; aperture centers in the donor are not all perfectly coincident.

For that explicitly defined raw coordinate convention, the Blender operation is:

```python
from mathutils import Quaternion, Vector
instance.location = (x, y, z)
instance.rotation_mode = 'QUATERNION'
instance.rotation_quaternion = Quaternion(Vector((ax, ay, az)), -angle)
```

A Niftools import that has already changed axes or scale may need a different conversion. Establish the convention once with a donor and store it in the exporter. The existing Rimevault `build_blender.py` uses the positive angle, so its preview should not be used as a geometry-registration authority without correction and checking.

Use three non-collinear reference points to calibrate the final Blender-to-server mapping: the entrance, a corridor endpoint in another direction, and preferably a point at a different height. Check them in a development client before placing encounters. Preserve source Z offsets; “floor at zero” in a module does not mean server Z=0.

Server `Heading` is another unit system: the usual full turn is 4096 heading units. It is not the `.place` radian angle. Derive direction from the calibrated coordinate convention and verify the character faces into the room after teleportation; copying a mesh yaw number into Heading is wrong.

## 7. Blender production workflow

### Step 1: preserve a donor and select the smallest proof

Extract the full zone archive and the referenced NPKs into a clean work directory. Keep originals immutable and record hashes. Start with Spindelhalla's entrance, straight corridor, turn, and cap. Inspect the model catalog rather than assuming every cave filename is interchangeable.

First produce an unchanged private clone that loads with the intended registration. A new layout adds two major variables: transforms and connectivity. New geometry adds collision, bounding, materials, and export compatibility on top.

### Step 2: choose and pin the toolchain

The installed work already has a Blender 3.5 Niftools/PyFFI dependency path:

```text
C:\Users\joshg\AppData\Roaming\Blender Foundation\Blender\3.5\scripts\addons\io_scene_niftools\dependencies
```

It successfully parsed all 24 donor payloads during this investigation. This verifies payload reading, not a complete stock-addon DAoC export workflow. The public Niftools v0.1.1 release declares Blender 2.8–3.6 compatibility and explicitly excludes Blender 4.0. Keep a separate compatible export environment if using newer Blender for modeling. [Niftools release notes](https://github.com/niftools/blender_niftools_addon/releases/tag/v0.1.1)

Niftools documents an automatic scale correction, with a default of 10, and notes that some documented settings are not implemented. Record actual numeric import/export scale and verify a known module dimension through a round trip. Do not rely on viewport size or assume one Blender unit equals one meter in DAoC. [Niftools export settings](https://blender-niftools-addon.readthedocs.io/en/master/user/features/iosettings/export.html)

### Step 3: separate the module library from the layout

Suggested Blender organization:

```text
DUNGEON
  MODULE_LIBRARY
    btcrypt_entrance
    btcrypt_straight
    btcrypt_turn
    btcrypt_chamber
    btcrypt_cap
  LAYOUT
    placement_0000 -> instance of entrance
    placement_0001 -> instance of straight
    ...
  PORTAL_LINKS
  SERVER_MARKERS
    entry_spawn / exit_trigger / return_spawn / encounter markers
```

Each module retains a root and separate visible/collision/bounds/portal branches. Each layout object holds custom properties such as `placement_id` and `chunk_index`. Portal links hold both placement IDs and both portal numbers. Server markers hold semantic names and region-space export values after calibration.

Use linked mesh data or collection instances so editing a module updates all copies. Keep module origins stable. Do not apply layout transforms to the module library, or export the entire assembled world into every module NIF.

### Step 4: design module sockets first

Pick a corridor cross-section and socket convention from the donor: floor height, doorway width/height, origin, and facing direction. Build straight pieces, bends, T-junctions, room connectors, and caps around it. Align portal polygons, not merely object origins or rough bounding boxes.

For an unchanged donor socket, preserve its portal geometry and attachment transform exactly. For a new socket, author a planar aperture polygon under the appropriate `portalNN` node, with donor-compatible hierarchy and winding. Export its triangles as geometry; an empty is only an editing handle.

A useful geometric connection solver is:

```text
choose the new room orientation R
translation = existing_socket_world_center - R * new_socket_local_center
```

Also require aperture planes to coincide, normals to oppose as appropriate, and the floor edges to meet. Center matching alone cannot detect a twisted doorway or a height mismatch. Compare polygon extents and edge vertices as well.

### Step 5: model visible and collision geometry

Create rooms and corridors with explicit triangulation and controlled mesh sizes. Give interiors correctly oriented faces and consistent normals. Split hard edges and UV seams deliberately; avoid extreme skinny or degenerate triangles. Apply non-uniform scale into new module geometry before NIF export, then recompute normals and bounds. Do not apply a reflection without correcting winding.

Use simplified collision geometry where appropriate, but preserve ramps, stairs, floor continuity, and doorway openings. Avoid thin slivers at module seams and invisible faces across doors. Include ceilings/camera blockers where required. Keep render-only props from accidentally becoming walkable navigation surfaces.

No measured client-wide triangle or room-count maximum is established by this guide. Use the donor as a performance baseline, split large geometry into manageable shapes, and measure client behavior as complexity grows. Raising a guessed fixed limit in a file is not a substitute for profiling.

### Step 6: UVs, textures, and lighting

Use a private texture namespace. Bake procedural materials to supported image textures and export ordinary legacy NIF material/texture properties. Inspect the saved `NiSourceTexture.file_name` values. Blender Principled BSDF, procedural noise, normal-node graphs, volumetrics, and Cycles lighting do not transfer automatically.

Start with donor-compatible texture encoding and alpha behavior, then test changes. Preserve vertex colors if they carry baked lighting. Recompute UVs and normals for new shapes. Check transparency, backface visibility, and brightness in the client, not just Blender.

For moved rooms, regenerate auxiliary lights instead of preserving the donor's old positions. Keep server markers in their own export layer so they cannot accidentally become visible helper objects.

### Step 7: export NIF payloads through a bridge

Two approaches are practical:

**Donor-preserving bridge:** read the source NIF with PyFFI, preserve its structural graph, replace or append selected visible meshes, update textures/materials, and write NIF 4.2.1.0. This is the approach already attempted locally for Rimevault. It reduces the risk of losing specialized data, but appended shapes still need placement under the appropriate subtree and runtime testing.

**Custom module exporter:** export evaluated triangulated Blender meshes plus hierarchy/transform metadata to an intermediate file, then construct or update the NIF using a compatible payload library. Export visible, collision, bounding, and portal data separately. Map custom Blender properties to the donor node contract and keep a module manifest.

For every saved NIF, reopen it and validate version, roots, child links, mesh counts, triangle indices, UVs, normals, bounds, texture references, portal names, and collision branches. Compare an unchanged round trip semantically; matching file extension or successful writing is not enough. Stock Niftools has not been demonstrated here to recreate a complete DAoC dungeon module automatically.

The existing `C:\games\btnew\mod-work\spindelhalla-ice\package_nifs.py` is a useful payload-library example. It preserves original geometry, rewrites texture/material properties, appends new NiTriShape decoration, and rereads the result. It is not a general dungeon exporter: it does not solve new room topology, regenerate portals, or establish collision for new decoration.

### Step 8: export the layout and portal graph together

Create the chunk catalog deterministically. Write one placement per stable instance ID, converting Blender transforms to the chosen file convention. For a raw-root scene using negative-angle import, the inverse conversion must negate the Blender axis-angle angle when writing the stored pair. Normalize axes; use `(1,0,0)` when angle is zero. Bake scale into module geometry because the classic eight-column placement format has no explicit scale field.

Generate both directed portal records for every connection. Calculate the header count. Validate each referenced placement and portal node. Check reachability from the entrance, and ensure all intentional exterior openings are capped or terminate in a deliberately designed entrance/exit. Do not retain old portal records after changing the layout.

A two-room graph looks like this, assuming those exact named apertures exist and are physically aligned:

```csv
2
0, 1, 1, 1
1, 1, 0, 1
```

This is a graph example, not a complete playable package. The actual placement transforms come from socket alignment, and any unused openings still need caps.

The included [text validator](research/dungeon-guide/validate_dungeon.py) checks chunk references, numeric transforms, prop parent IDs, portal counts, placement references, and reciprocal records. It passed the four sampled donor datasets. It does not certify NIF geometry or client compatibility.

## 8. Packaging and client registration

### Use tiny-mpk for both MPK and NPK containers

Canonical CLI:

```powershell
$TinyMpkDll = 'D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll'
dotnet $TinyMpkDll verify 'C:\games\btnew\zones\zone125\dat125.mpk'
dotnet $TinyMpkDll extract 'C:\games\btnew\zones\zone125\dat125.mpk' -o 'D:\DungeonWork\donor\dat125'
dotnet $TinyMpkDll extract 'C:\games\btnew\zones\Dnifs\cave_entrance.npk' -o 'D:\DungeonWork\donor\models'
```

Build in a new staging directory. A template distribution tree is:

```text
zones/
  zones.mpk                  [complete registry with new sections]
  zoneNNN/
    datNNN.mpk               [flat dungeon text payload set]
    sounds.dat               [donor-compatible sound settings, if used]
  Dnifs/
    btcrypt_entrance.npk     [contains btcrypt_entrance.nif]
    btcrypt_straight.npk
    btcrypt_cap.npk
    btcrypt_wall.tga
    ...
```

`NNN` is a placeholder for a validated ID, not a literal filename. For the demonstrated classic setup, use the base `zones` family. Audit inherited `frontiers`, expansion, and proxy settings before assuming the same path for other donors.

`pack` is flat and non-recursive. Give each NPK a staging folder containing only its intended payload. Keep reports, JSON intermediates, and Blender files out of those folders. The internal archive name must match the output filename; let tiny-mpk derive it. Reopen each output with `verify`, `info`, and `list -v`. Verify extraction and payload hashes as a separate check.

Retain archive entry spelling for a donor round trip. The loader references lowercase names while the stock donor includes uppercase `SECTOR.DAT` and `ZONEJUMP.csv`; a successful tiny-mpk CRC check alone does not prove client filename resolution. If loading fails, compare names and the actual file-open path before changing content. Use one spelling per entry, not duplicate case variants.

### Allocate identifiers deliberately

For a new static dungeon, the simplest arrangement uses the same available numeric ID for client zone, client region, server zone, and server region. That is a convention, not a requirement. Model chunk indices and portal numbers remain independent.

This exact binary's registration loop increments its zone counter at `0x45625a`, compares with `0x1f4` at `0x45625b`, and loops while less at `0x456264`. The associated scan initializes at zero. Therefore choose a client **zone** ID below 500. This does not establish the full range of client region IDs or prove every packet path supports arbitrary higher IDs.

Check candidate occupancy in the freshly extracted full registry, server `zones`, server `regions`, scripts, current custom packages, and reservations. Absence from one database query is not a reservation. Do not overwrite an existing zone that appears unused without checking its role.

The installed registry already contains custom zones 500 and 501. Production queries returned no matching region/zone rows for those IDs at inspection time. Region230 exists in production even though a zone230 row was not returned by the targeted query. These illustrate why client and server inventories must both be checked, and why local experimental IDs should not be copied blindly.

Build the new `zones.mpk` from a fresh complete registry, adding `[regionNNN]` and `[zoneNNN]` as appropriate. Preserve unrelated custom entries. Set `enabled=1`, `type=2`, the chosen region association, and the donor's dimensions/offsets. Inspect/remove unintended `proxy_zone` and `proxy_region` settings that would redirect assets. Keep the region's expansion/path family compatible with the staged location.

## 9. Server region, zone, and instance identity

### Static dungeon database model

The relevant tables are `regions` and `zones` in production, mapped by `DbRegion` and `DbZone`. Their principal fields are:

| Table / field | Meaning for a new static dungeon |
| --- | --- |
| `regions.RegionID` | Server world identity used by `MoveTo` and mob Region |
| `regions.Name`, `Description` | Internal and descriptive names |
| `regions.Expansion` | Client expansion compatibility value; donor125 uses 0 |
| `regions.ClassType` | Optional specialized Region implementation; donor125 is empty |
| `regions.DivingEnabled`, `WaterLevel` | Region water behavior; dry donor uses false/0 |
| `regions.HousingEnabled`, `IsFrontier` | Gameplay classification; choose intentionally |
| `regions.IP`, `Port` | Server region connection configuration; use deployment values |
| `zones.ZoneID` | Zone identity; ordinarily client zone skin for a static zone |
| `zones.RegionID` | Owning server region |
| `zones.OffsetX`, `OffsetY` | 8192-unit sector offsets; donor125 uses 1,1 |
| `zones.Width`, `Height` | 8192-unit sector counts; donor125 uses 8,8 |
| `zones.InGame` | Active-content flag; donor125 uses 1; gates navmesh loading |
| `zones.Realm`, bonuses | Zone gameplay policy and rewards, separate from geometry |
| `zones.DivingFlag`, `WaterLevel`, `IsLava` | Per-zone water/diving overrides and damage semantics |

There is **no database `type=2` field in DbZone corresponding to the client registry key**. There are two different server classifiers:

- `Region.IsDungeon` recognizes a region with exactly one zone whose runtime offsets are 8192,8192.
- `Zone.IsDungeon` independently switches on `ZoneRegion.ID` against a hardcoded list, including region125, and returns false for an unlisted ID. It does **not** delegate to `Region.IsDungeon`.

Consequently, a correctly registered new region can have `Region.IsDungeon == true` and `Zone.IsDungeon == false`. The position packet uses `zone.IsDungeon`, so it would send zero dungeon offsets in that case. A complete implementation must either add the selected region to the existing classification or deliberately refactor classification to a shared definition, with regression coverage for special regions and instances. Do not assume a custom Region override alone changes this non-virtual Zone property. This investigation documents the required change; it does not modify gameplay code.

`WorldMgr` loads region and zone rows at initialization. For database-driven changes, use a controlled development-server restart unless an explicitly verified reload mechanism is used. Do not assume inserting rows makes them live immediately. Audit both dungeon classifiers, custom Region classes, and region-specific game rules before considering server registration complete.

Use a schema-aware migration or the project's established world-data tools. Clone the donor's relevant configuration after inspecting all required fields, replacing identifiers and names deliberately. The field table above is a mapping guide, not an executable production migration; no candidate ID is reserved by this document.

### What the client receives

The 1.127 packet implementation inherits through 1126 and 1125 to `PacketLib1124.SendPlayerPositionAndObjectID`. That method sends player X/Y/Z, object ID, heading, dungeon offsets divided by `0x2000`, and **`CurrentRegion.Skin`**. `Zone.ZoneSkinID` is separately documented and used for client-side object positioning.

For ordinary regions, `Region.Skin` returns `ID`. For an instance, runtime server identity and client appearance can differ. The server can create multiple isolated regions using a shared client skin and source zone assets. Creating an instance does not create a new client layout, and renaming a region does not change its geometry.

Keep these identities in a manifest:

| Identity | Example purpose |
| --- | --- |
| Server region ID | Which isolated world owns mobs and players |
| Region skin | Which client region appearance is sent |
| Runtime zone ID | Server zone lookup and current navmesh load key |
| Zone skin ID | Client-facing zone identity for positioning |
| Asset zone / proxy | Which installed archive is resolved |

A first static dungeon should keep these aligned. For instances, use the existing `BaseInstance`/`RegionInstance` lifecycle, explicit return locations, cleanup rules, and verified navmesh mapping. Do not invent extra client zones for every party copy.

## 10. Entrances and exits on this Blackthorn server

### The active route

`GameServer/packets/Client/168/RegionChangeRequestHandler.cs` starts its handler with an unconditional `return;`. The remaining legacy `DbZonePoint` lookup and teleport logic is unreachable in this working tree. A guide written for generic Dawn of Light would miss this difference.

`Blackthorn.GS.NPCArea_ZonePoint` is active in the production reference data. It resolves destination NPCs by the name **`target:` + its own Name**, requires those objects to be `ZonePointTarget`, chooses a destination, applies access checks, and calls `player.MoveTo(destination.Region, X, Y, Z, Heading)`.

Production Spindelhalla records verified on 12 September:

| Name | Class role | Region | X | Y | Z | Heading |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| `SpindelhallaEntrance` | Area trigger | 240 | 757759 | 883979 | 5397 | 2069 |
| `target:SpindelhallaEntrance` | Arrival target | 125 | 32432 | 31922 | 16313 | 41 |
| `SpindelhallaExit` | One of three exit triggers | 125 | 31996 | 31850 | 16371 | 1001 |
| `target:SpindelhallaExit` | Return target | 240 | 757764 | 884329 | 5343 | 25 |

The triggers use class `Blackthorn.GS.NPCArea_ZonePoint`, brain `Blackthorn.GS.NPCAreaBrain`, and `AggroRange=100`. Destination markers use class `Blackthorn.GS.ZonePointTarget`. Both hide themselves and use peaceful flags in their implementation. There are additional legacy-named destination markers in the reference data; they are not templates for a new naming scheme.

### New dungeon route recipe

1. Create a uniquely named exterior trigger, for example `BtCryptEntrance`, with the area class and brain above. Set its region-space location and a measured trigger radius.
2. Create `target:BtCryptEntrance` inside the new dungeon using `ZonePointTarget`. Put it safely on a floor and face it into the room.
3. Create a separate `BtCryptExit` trigger inside the dungeon and `target:BtCryptExit` in the exterior region.
4. Keep arrival targets outside the opposite trigger radius to avoid immediate bounce-back loops. Test both walking and running across the boundary.
5. Relink/reload through the supported lifecycle. The class exposes a GM `relink` interaction and otherwise caches its destination list after resolution.
6. Test as a normal player. Access checks include homeland protection and, for RvR destinations, client-version and realm-switching policy.

Names must be unique across the relevant world because the implementation uses a global NPC-name lookup. It shuffles multiple destinations and has a fallback when it does not find a realm match. Do not assume the destination Realm field alone provides strict access control.

For an instance entrance, add a deliberate instance-aware route that creates/selects the right runtime region and records the return destination. The simple name-linked target recipe describes a static dungeon.

## 11. Navigation, collision, NPCs, and gameplay

These are separate systems:

| System | Source | Failure if omitted or wrong |
| --- | --- | --- |
| Visible client geometry | NIF visible branches | Missing rooms or incorrect appearance |
| Client collision | NIF collision and related fixture data | Walking through walls, falling, camera clipping |
| Portal visibility | NIF apertures + `portals.csv` | Rooms disappear/pop incorrectly |
| Server NPC navigation | Generated `.nav` data | NPCs fail to follow or use incorrect routes |
| Encounters / interaction | Server mobs, brains, loot, doors, scripts | Empty environment or incorrect mechanics |

The current `LocalPathfindingMgr.LoadNavMesh` loads **`navmesh/zoneNNN.nav`**, falling back to **`pathing/zoneNNN.nav`**, keyed by `zone.ID`. It returns early for `!zone.InGame`, missing files, or failed loads. `IsPathfindingEnabled` is set only after successful loading. A copied client layout does not automatically create server navigation.

Regenerate navigation from the final assembled geometry when room positions, collision, stairs, floors, or traversal blockers change. Reusing a donor `.nav` is only a candidate for unchanged traversable geometry and an explicitly verified coordinate/ID mapping. Never use the donor navmesh for a new layout merely because the modules are the same.

There is a local exporter at `D:\Projects\blackthorn\blackthorntools\mapgenerator\OpenDAoC-BuildNav`. Its CLI source defines `config`, `daoc`, `zones`, `regions`, and `obj` options; check the built executable's help and configuration before running it. **Its current Dungeon.cs has a map-render modification that passes an empty node filter and exports complete geometry.** Audit the navigation export path before using that checkout to bake walkability: helper and decorative geometry must not create false walkable surfaces. Also audit its resource container access; this workflow requires tiny-mpk for every archive read/write, including any conversion pipeline. Do not run an older embedded MPK parser as a shortcut.

NPC locations use server region-space X/Y/Z. Set a floor-correct Z for each level; a two-dimensional projection can place a mob on the wrong stacked floor. Configure brain, faction, aggression, respawn, roaming/path behavior, loot, and encounter triggers independently of Blender art. Give interactive scenery a server representation if players must use it.

Test an NPC pursuing a player around bends, through each doorway, up/down ramps, and between stacked sections. Test pets and return-to-spawn behavior. Client movement succeeding is not evidence that server navigation succeeds.

## 12. Existing local work: what can be reused

`C:\games\btnew\mod-work\spindelhalla-ice` contains an assembled `.blend`, donor extraction, texture mapping, geometry-export intermediates, a payload writer, and tiny-mpk packaging scripts. Its README describes 24 modules and 194 retained placements, matching the independently inspected donor counts. It states runtime validation was pending.

Reuse its source-preserving NIF payload operations and organization as examples. Before reuse, address:

- The zone500 assignment conflicts with the inspected 0–499 registration scan.
- The Blender positive-angle placement assembly does not pass the portal alignment check as well as the negative-angle raw-root convention.
- Added geometry was appended beneath the source root; its visibility, collision, and culling behavior still need a client test.
- Preserved donor exits, lights, and portals are appropriate only while the corresponding layout remains unchanged.
- A complete old registry snapshot must not overwrite newer unrelated custom zones.

The sibling fire variant and prior custom-zone experiments are research material, not a validated deployment baseline. This guide intentionally does not modify those files.

## 13. Acceptance tests and troubleshooting

### Ordered acceptance gates

1. **Archive and payload gate:** every archive reopens in tiny-mpk; names match; each NIF rereads with the intended version; all referenced textures exist; no helper files are packed accidentally.
2. **Layout gate:** valid chunk/placement references; stable IDs; finite axis-angle values; reciprocal portals; connected entrance graph; physically aligned apertures; no unintended openings; collision/floor continuity.
3. **Registration gate:** selected zone below 500 and collision-free in client/server inventories; region association and asset family agree; offsets/dimensions use sector units in database; server region/zone exists after startup; both `Region.IsDungeon` and `Zone.IsDungeon` classify it correctly and the packet carries the intended offsets.
4. **Entry gate:** a patched development client enters, receives the correct appearance, stands on a floor, and faces inward. Record the actual file hash/version used for the test.
5. **Visibility/collision gate:** traverse every connection in both directions, rotate the camera through doorways, inspect ceilings and distant rooms, and test each floor, corner, and ramp.
6. **Server gate:** normal-player entry/exit, relog in dungeon, death/release/bind behavior, group entry, NPC pursuit, pet movement, respawn, loot, and access checks.
7. **Distribution gate:** publish the complete client package and matching server/navmesh changes through the actual launcher workflow; verify from a clean client install so loose work files cannot mask omissions.

Keep an escape command or known safe development teleport available during testing. For executable Blackthorn testing, use the managed development-instance workflow so server ports and lifecycle are controlled. This guide's inspection did not create a test instance.

| Symptom | First checks |
| --- | --- |
| New dungeon never loads | Zone ID scan limit; registry enabled/region/type; region skin sent; wrong asset family; missing DAT archive |
| New dungeon is mispositioned despite correct database offsets | `Zone.IsDungeon` hardcoded region list; inspect the position packet's dungeon offset fields |
| “Failed to Load Dungeon” | Required chunk/place/portal streams, malformed records, NPK payload names, unsupported NIF output |
| Correct name but old geometry | Proxy settings, duplicate model basenames, stale registry, expansion-path shadowing, launcher replacement |
| Corridor rotations are wrong | Axis-angle mistaken for quaternion; sign convention; already-converted import axes; double transforms |
| Rooms vanish through doors | Missing portal mesh child, wrong placement ID, missing reciprocal record, wrong aperture orientation or bounds |
| Character falls or crosses walls | Collision subtree missing or moved differently from visible geometry; flipped winding; incorrect spawn Z |
| Entrance does nothing | Area NPC brain/radius, destination name/class, cached links; legacy handler is disabled |
| Immediate teleport loop | Arrival marker lies inside return trigger radius |
| Mobs refuse to follow | Missing/failed `.nav`, wrong zone ID, `InGame` false, wrong geometry filter, coordinate mismatch |
| Textures look wrong | Unbaked Blender shader, missing external texture, alpha/property mismatch, dropped vertex colors |
| CRC validation passes but game fails | Container validity does not validate NIF semantics, filename resolution, portal graph, or registry compatibility |

For rollback, restore only files owned by the dungeon package and preserve later unrelated registry changes. Keep hashes, a file manifest, the pre-install registry, and corresponding server migration reversal. A rollback of a months-old whole registry can erase other dungeons.

## 14. Tooling needed for a repeatable dungeon pipeline

A practical dedicated Blender exporter should deliver these capabilities:

| Component | Required behavior |
| --- | --- |
| Module importer | Preserve hierarchy and coordinate convention; distinguish visual/collision/bounds/portals; record source version |
| Socket editor | Named apertures, floor/facing constraints, parent transforms, portal polygon preview |
| Layout exporter | Stable chunk and placement IDs; correct axis-angle conversion; reject unsupported instance scale |
| Portal compiler | Generate reciprocal links; validate nodes, alignment, graph reachability, and open sockets |
| NIF bridge | Preserve/construct compatible structural nodes; export triangulated mesh/UV/normal/material data; reread validation |
| World marker exporter | Calibrated server X/Y/Z/heading, unique route names, encounter markers; separate from art |
| Packager | Exclusively tiny-mpk; flat staging folders; names/hashes/manifests; fresh reopen validation |
| Navigation integration | Correct collision-only extraction and runtime ID mapping; `.nav` output validation |
| Deployment checks | Client scan limit, ID occupancy, registry merge, server fields, clean-install test |

The scripts accompanying this investigation cover inspection, portal sign auditing, and text structure validation. They do **not** constitute this complete exporter. The next implementation should first automate a no-change donor round trip and a three-room layout with verified portals and collision. That establishes the foundation for entirely new Blender-authored rooms.

## 15. Source index

### Reproducible local evidence

- [Binary fingerprint and string scan](research/dungeon-guide/evidence/binary.json)
- [Selected dungeon loader disassembly](research/dungeon-guide/evidence/dungeon-disassembly.txt)
- [Parsed donor NIF nodes](research/dungeon-guide/evidence/nif-nodes.json)
- [Portal alignment measurements](research/dungeon-guide/evidence/portal-audit.json)
- [Production zone rows](research/dungeon-guide/evidence/db-zones.json)
- [Production region rows](research/dungeon-guide/evidence/db-regions.json)
- [Interior entrance/exit rows](research/dungeon-guide/evidence/db-entrances.json)
- [Exterior entrance/exit rows](research/dungeon-guide/evidence/db-exterior-entrances.json)

### Server and tool implementation

- [WorldMgr: database loading and zone conversion](../GameServer/world/WorldMgr.cs)
- [WorldMgr: 8192-unit conversion](../GameServer/world/WorldMgr.cs)
- [Region: dungeon classification](../GameServer/world/Region.cs)
- [Zone: skin and coordinates](../GameServer/world/Zone.cs)
- [DbZone schema mapping](../CoreDatabase/Tables/DbZone.cs)
- [DbRegion schema mapping](../CoreDatabase/Tables/DbRegion.cs)
- [Position/region-skin packet](../GameServer/packets/Server/PacketLib1124.cs)
- [Disabled legacy region-change handler](../GameServer/packets/Client/168/RegionChangeRequestHandler.cs)
- [Active area-based zone points](../GameServer/blackthorn/npcs/areas/NPCArea_ZonePoint.cs)
- [Area brain and entry detection](../GameServer/blackthorn/npcs/areas/NPCArea.cs)
- [Navmesh loading](../GameServer/world/Pathfinding/LocalPathfindingMgr.cs)
- [Dungeon geometry exporter and transforms](D:/Projects/blackthorn/blackthorntools/mapgenerator/OpenDAoC-BuildNav/Client/ZoneExporter/Dungeon.cs)
- [Existing general client zone guide](client-zone-creation-guide.md)

External Niftools documentation supports tool compatibility and settings guidance only. The DAoC format and Blackthorn-specific conclusions above come from the local binary, assets, source, and database evidence.
