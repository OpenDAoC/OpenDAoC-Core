# Blackthorn client loading architecture: game1127.dll

See the [DLL documentation map](client-dll-reference.md) for all chapters and
[runtime/networking](client-runtime-and-networking.md) for startup and packet dispatch.

This guide explains how the installed client finds assets, constructs outdoor
zones and dungeons, loads NIF models and players, reads configuration, and builds
its interface. It is based on **read-only static inspection on 24 September
2026** of `C:\games\btnew\game1127.dll`, sampled installed assets, and the local
Blackthorn server source. It does not claim a complete decompilation or a tested
replacement implementation.

For detailed runtime behavior beyond initial loading, see
[Players and objects in the Blackthorn 1.127 client](client-players-and-objects.md).
That companion covers identity, creation/update packets, visual handles,
equipment, movement, visibility, interaction, combat presentation and cleanup.

## Contents

1. [Build identity and evidence](#1-build-identity-and-evidence)
2. [How the systems fit together](#2-how-the-systems-fit-together)
3. [Zone loading and file selection](#3-zone-loading-and-file-selection)
4. [How outdoor zones are constructed](#4-how-outdoor-zones-are-constructed)
5. [NIF loading](#5-nif-loading)
6. [How dungeons work](#6-how-dungeons-work)
7. [Player loading](#7-player-loading)
8. [INI and configuration loading](#8-ini-and-configuration-loading)
9. [How the UI works](#9-how-the-ui-works)
10. [Troubleshooting and unresolved details](#10-troubleshooting-and-unresolved-details)

## 1. Build identity and evidence

| Property | Inspected value |
| --- | --- |
| File | `C:\games\btnew\game1127.dll` |
| SHA-256 | `1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb` |
| Size | 5,906,432 bytes |
| Architecture / preferred image base | x86 / `0x00400000` |
| PE entry point | `0x0247c000`, in `.btui` |
| Embedded client build text | `Client Version:  [live1407] - 12:09PM on Oct.11.2021` |
| Server HEAD | `7e77a3e63bd5b7dfb578a244ef1e7d77039f8e2f` |

The `.dll` suffix is misleading if treated as a PE classification: file
characteristics `0x012f` do **not** include `IMAGE_FILE_DLL` (`0x2000`). Treat it
as the client executable image supplied under that name. The filename and
embedded build string do not identify its local patches; the hash does.

The entry stub saves registers/flags, loads `btui_game_bridge.dll`, resolves
`_BtuiStartBridge@0`, calls it if found, restores state, and jumps to
`0x007756ad`. Failure to find the DLL/export also reaches that jump. This proves
the extension is attempted; it does not establish what the separate bridge
does after loading.

The earlier [zone creation guide](client-zone-creation-guide.md) and
[dungeon creation guide](dungeon-creation-blender-guide.md) inspected a different
5,910,528-byte image with hash beginning `91a7c8fc`. Their detailed authoring
research remains useful, but their fingerprint must not be attributed to this
file. Selected loader paths were decoded again for this guide.

Evidence labels used below:

- **Binary:** instructions and referenced constants in this exact image.
- **Asset:** actual installed payloads, with MPK/NPK reads exclusively through
  canonical tiny-mpk. A successful extraction establishes container integrity,
  not runtime acceptance.
- **Server:** local source behavior, separate from client internals. The working
  tree already had edits to `GameServer/world/Zone.cs`; it was not changed here.
- **Interpretation:** a synthesis or proposed debugging workflow, not an observed
  execution trace.

Addresses are **preferred virtual addresses**: `RVA = VA - 0x400000`.
Runtime addresses require the actual image base; file offsets require PE section
mapping. Descriptive routine names in this guide are analytical labels unless
explicitly supplied by a diagnostic string.

Reproduction scripts, hashes, archive inventories, and annotated instruction
slices are in [research/client-loading-1127](research/client-loading-1127/README.md).
No game was launched, no private character profile was read, and no database or
client asset was changed for this investigation.

## 2. How the systems fit together

The server supplies world identity, position, appearance IDs, and gameplay
state. The client resolves those IDs into locally installed tables, models,
textures, animation, and interface resources. A server record and a client
asset are different halves of the same feature.

```mermaid
flowchart TD
    Boot[Client startup and local bridge] --> Config[Options and resource paths]
    Config --> Tables[Shared game tables]
    Config --> UI[XML templates and UI resources]
    Server[Server initialization and object packets] --> World[Region and zone selection]
    Registry[zones.mpk: zones.dat] --> World
    World --> Outdoor[Heightfield, materials, fixtures]
    World --> Dungeon[Modules, placements, portals]
    Tables --> Figures[Figure, part, skin and animation lookup]
    Server --> Figures
    Outdoor --> NIF[NIF object loading]
    Dungeon --> NIF
    Figures --> NIF
    NIF --> Scene[Scene objects, transforms and rendering]
    Server --> State[Client gameplay state]
    State --> UI
    INI[Character INI and layout defaults] --> UI
```

This is a dependency diagram, not a complete chronological call graph. Loading
is not one universal function: outdoor fixtures, dungeon templates, figure
parts, animation, and UI images have distinct resolution and caching rules.

Three identities are particularly easy to confuse:

| Identity | Meaning |
| --- | --- |
| Region | Server world/instance and the client region asset identity it uses |
| Zone | Registered portion of a region, with a type, dimensions, offsets, and asset set |
| Model/template versus instance | Reusable geometry/appearance definition versus one placed or network-created object |

An instance can reuse an existing client region skin. It does not need a new
copy of every client file merely because the server created another world.
Conversely, copying a zone folder does not register a new region or its gameplay.

## 3. Zone loading and file selection

### Registry first

**Binary/Asset:** `zones/zones.mpk` contains `zones.dat`. The client uses
`[regionNNN]` and `[zoneNNN]` sections. The sampled installed zone 000 is:

```ini
[zone000]
enabled=1
height=8
name=Camelot Hills
region=239
region_offset_x=67
region_offset_y=59
type=0
width=8

[region239]
frontiers=1
```

This is an abbreviated real example; music, grass, sky, and expansion fields
also exist. Zone 000 resolves under **Frontiers** because of its registered
region flags. Its familiar name and the existence of a classic `zones/zone000`
folder do not change that selection.

The selector at `0x454c04` tests these asset families in order:

| Region flag | Root relative to the installation |
| --- | --- |
| `phousing` | `phousing/zones/zoneNNN/` |
| `frontiers` | `frontiers/zones/zoneNNN/` |
| `tutorial` | `tutorial/zones/zoneNNN/` |
| None of these | `zones/zoneNNN/` |

Region flag parsing is visible around `0x4551cc`. The scan formats `zone%03d`
and its terminating comparison at `0x45625a` is 500, so this registration path
visits **0–499**. This is a limit of the inspected path, not a claim about every
integer field or hypothetical modified client.

`proxy_zone` can redirect asset-related selection. The earlier zone guide
traces that branch; its complete behavior across all zone types is still
unresolved. Check proxy configuration before editing a seemingly unused folder.

### A zone is a collection of resources

| File | Role |
| --- | --- |
| `datNNN.mpk` | Numeric maps and sector configuration for outdoors; module/layout data for dungeons |
| `csvNNN.mpk` | Outdoor configuration/placement overrides where present |
| `texNNN.mpk` | Conventional terrain imagery |
| `terNNN.mpk` | Layered terrain material manifest and patch weight textures |
| `lodNNN.mpk` | Distant terrain imagery |
| Shared/local NIFs and texture resources | Fixtures, modules, their materials and other visuals |
| Sounds, sky, grass, light and water definitions | Other zone environment systems |

These are resource families, not a requirement that every type has every file.
The sampled dungeon is not built from outdoor PCX terrain.

Archive fallback is **caller-specific**. At `0x455946`, `sector.dat` uses the
CSV archive if it can be opened and the entry is present, otherwise DAT. The
outdoor `nifs.csv` path at `0x494044` falls back when opening CSV fails; it does
not expose the same per-entry fallback test. The earlier fixture-parser
inspection shows that same archive-open distinction for `fixtures.csv`.
An incomplete CSV archive can therefore hide working DAT placement data.

Loose development paths such as `terrain/` also exist in the binary. Their
presence does not prove that loose files universally override installed MPKs.
Follow the relevant loader and mode rather than applying a single search-order
rule to all assets.

## 4. How outdoor zones are constructed

### Coordinate system and sector grid

The standard outdoor layout is eight sectors across and eight down. Each
sector spans 8,192 world units, producing a 65,536-square zone. Registry width,
height, and offsets are expressed in sector units in this path:

```text
regionX = region_offset_x * 8192 + localX
regionY = region_offset_y * 8192 + localY
widthInWorldUnits  = width  * 8192
heightInWorldUnits = height * 8192
```

For installed zone 000, the origin is `(548864, 483328)`. A fixture at local
`(25344,47104)` is consequently at region `(574208,530432)`. These are asset
coordinates and arithmetic, not a production spawn query.

The client sector-height builder at `0x45643f` iterates a 32-by-32 sample block;
the standard 256-by-256 heightmap uses 256-unit sample spacing. Outdoor fixture
coordinates, dungeon placement coordinates, and server region coordinates must
not be substituted for one another.

### Heightfield

The map-loading path at `0x455832` names `terrain.pcx`, `offset.pcx`,
`shadow.pcx`, and `water.pcx`. The first two supply numeric height components:

```text
height(x,y) = terrainByte(x,y) * scalefactor
            + offsetByte(x,y) * offsetfactor
```

The arithmetic is visible at `0x4564cd–0x4564f0`. The loader's default factors
are 8 and 128; installed Frontiers zone 000 explicitly uses **8 and 32**.
For that zone, bytes 100 and 50 mean `100*8 + 50*32 = 2400`.

The sample values are data, not image brightness after palette conversion.
Resizing, dithering, palette remapping, or treating the PCX as ordinary artwork
can corrupt ground elevations. The builder stores a 16-bit result, so arbitrary
factor increases are not a safe way to extend height range.

A heightfield supplies one elevation per horizontal position. It cannot itself
represent a hollow cave, an overhang, or several floors at the same X/Y. Those
features require separate geometry, such as fixtures or dungeon modules.

### Appearance and static objects

Terrain appearance is layered on top of geometry. Conventional texture tiles,
layered material data, distant imagery, shadow/water maps, and grass settings
serve different consumers. Changing a painted texture does not move the ground.
Detailed material patch conventions are covered in the earlier zone guide;
the entire material renderer was not retraced here.

`nifs.csv` is a model catalog; `fixtures.csv` places catalog entries. The sampled
fixture header exposes NIF ID, name, X/Y/Z, angle, scale, collision-related
fields, animation/ground/flip/cave flags, and a unique ID. The first fixture
references catalog ID 407 at local `(25344,47104,2880)` with scale 100.

One catalog NIF may support many fixtures. Template loading and per-instance
transform/sector assignment are separate operations. A fixture does not become
a server NPC, quest object, loot container, or interactive door just because its
mesh resembles one.

Construction therefore requires agreement between:

1. Registry identity, asset family, dimensions and offsets.
2. Height encoding and terrain material files.
3. NIF catalog, placements, model dependencies and collision behavior.
4. Environment data such as water, lights and boundaries.
5. Server registration, entities, transitions and navigation.

## 5. NIF loading

### What a NIF contains

A NIF is a serialized object graph, not simply a triangle file. Geometry can
reference scene nodes, transforms, materials, textures, controllers, and skin
data. Preserving a visible mesh while losing its hierarchy or named nodes can
break its use by the game. The primary [Niftools object documentation](https://www.niftools.org/nifxml/niobject_list.html)
describes these object roles; DAoC-specific naming requirements below come from
the inspected client and donor research.

**Asset:** actual sampled headers differ by subsystem:

| Resource | Observed header version |
| --- | --- |
| `zones/Dnifs/cave_entrance.npk:Cave_entrance.NIF` | NetImmerse 4.2.1.0 |
| Sampled figure-part NIFs in `figures/fig3/fig001.mpk` | Gamebryo 10.1.0.0 |
| Sampled skeleton NIFs in `figures/fig3/sfig001.mpk` | Gamebryo 10.1.0.0 |

Thus the engine's embedded Gamebryo 10.1.0.0 text is not a prescription to
convert all dungeon assets to that version. Choose a compatible donor for the
specific consumer; an editor's successful import is not client validation.

### From logical reference to scene object

The reconstructed sequence is:

```text
catalog/model reference
  -> subsystem chooses path, archive and entry
  -> file or archive bytes are acquired
  -> NIF stream loads serialized objects and resolves their links
  -> caller checks load result and available roots
  -> caller finds required nodes / prepares the template
  -> placed or animated instance joins the scene
```

This is an interpretation of several paths, not a claim that each step is the
same routine for every NIF. The figure-part path provides a concrete example:

- Around `0x474799`, it can construct a loose `%s/fig3/%s.nif` path.
- Around `0x4747d3–0x47487f`, it constructs the NIF entry and
  `%s/fig3/fig%03d.mpk`, then checks archive existence, archive open, and entry
  selection separately. Resource directory selector 4 resolves to `Figures`.
- At `0x4748d5`, an archive-entry accessor supplies a byte buffer and size;
  the caller passes them to `0x667f90` at `0x4748e4`.
- The loose-file branch calls `0x667ed0` at `0x474906` with a pathname.
- At `0x47490e–0x474926`, failure or an empty loaded-object collection produces
  a null result instead of using a nonexistent root.

The object-reading code around `0x669f92` includes the diagnostic
`: cannot find create function.` This is evidence of object-type creation
dispatch. It should not be reduced to “any file with a NIF extension works.”
The full supported block/version matrix and object-linking implementation were
not reconstructed.

### Models, textures, animation and caching are separate

Finding a model proves neither that its textures were found nor that its
skeleton and animation are compatible. The installed `gamedata.mpk` supplies
tables including `monnifs.csv`, `monsters.csv`, `animnifs.csv`, `anims.csv`,
`canims.csv`, `fig3parts.csv`, `fig3map.csv`, `skins.csv`, `mskins.csv`, and
`pskins.csv`. They bridge numeric IDs to resource names and appearance data.

The sampled `animnifs.csv` names `.kfa` resources and timing/blend fields;
do not assume this client uses only a generic `.kf` pipeline. Skeleton loading
has both `%s_skeleton.nif` and `%s_skeleton.fxa` branches, and an archive path
`%s/fig3/sfig%03d.mpk` around `0x4757d5–0x4758f4`.

The figure-loading code distinguishes **startup load** and **on-demand load**
failures at `0x475510` and `0x4755b8`. This establishes that some figure work can
occur after startup. Configuration also exposes delayed skin loading and skin
precache choices. Exact cache eviction, lifetime, and worker-thread scheduling
remain unverified; do not infer them from timing messages alone.

## 6. How dungeons work

### Modules instead of a ground heightfield

**Asset:** Spindelhalla is installed as zone 125, region 125, `type=2`, dimensions
8-by-8, offsets `(1,1)`. Its `zones/zone125/dat125.mpk` contains:

| Payload | Function in the sampled dungeon |
| --- | --- |
| `dungeon.chunk` | Ordered list of 24 module NIF templates |
| `dungeon.place` | 194 placements of those templates |
| `portals.csv` | 406 directed aperture connections |
| `dungeon.prop` | Empty optional prop data in this donor |
| `dungeon.water`, `dungeon.water.csv` | Empty water data in this donor |
| `lights.csv` | Light records |
| `SECTOR.DAT` | Environment/sector configuration |
| `ZONEJUMP.csv` | Legacy exit boundary data |

The dungeon loader at `0x54e249` opens these streams. Chunk, placement and portal
input failures have explicit failure paths. Props and water are conditional.
Portal-object construction is additionally gated by a caller argument around
`0x54e6ab`; that does not make missing portal data a proven supported shortcut.

### Template index, placement index, portal index

`dungeon.chunk` starts with `Cave_entrance.NIF`, `Cave_T.NIF`,
`Cave_Lturn.NIF`, `Cave_Rturn.NIF`. Their row positions define template IDs
0, 1, 2, 3. The loader can obtain templates from NPK files; the installed
entrance uses `zones/Dnifs/cave_entrance.npk`.

The classic placement record has eight fields:

```text
templateIndex, x, y, z, angleRadians, axisX, axisY, axisZ
```

An actual row is:

```csv
1, -1679.896729, -128.000000, 0.000000, 1.570796, 0.000000, 0.000000, -1.000000
```

It places template 1 using translation and an **axis-angle** rotation. The
last four values are neither a quaternion nor server heading units. Placement
row number is a separate ID, used by the connectivity graph. Negative local
translations are valid in this donor.

The parser at `0x54d642` also reads optional later columns, whose full meaning
is unresolved. The earlier dungeon guide documents the observed handling;
do not invent their semantics when converting a donor.

`portals.csv` starts with a record count, followed by directed connections:

```text
sourcePlacement, sourcePortalNumber, destinationPlacement, destinationPortalNumber
```

The resolver at `0x54d2c1` formats `portal%02d`. Thus a number in the CSV points
to a named aperture within a module, while the placement ID identifies which
instance of that module is involved. Donor graphs have reciprocal connections;
reordering placements without rewriting these references breaks connectivity.

### Named subtrees are an engine contract

Template preparation at `0x54bbbd` searches names including `dungswitch`,
`Attachpoints`, `Bounding`, `Collidee`, `collisionswitch`, and `pickee`.
The constructor at `0x54c039` creates cloned fixtures and also references
`Fixtures`, `Objects`, and `Climbs`.

The previous donor hierarchy inspection explains their practical roles:
visible room geometry, containment bounds, collision geometry, picking geometry,
attachment locations and portal apertures must retain the expected structure.
The current binary confirms those name lookups, but this investigation did not
reparse every donor subtree or fully determine every switch flag.

Conceptually, the room/portal graph supports visibility between spaces;
collision geometry supports movement constraints. A portal link does not create
a floor or punch a hole in a wall. A doorway mesh does not create a visibility
connection by itself. Generic Niftools documentation also distinguishes room
and portal objects as a cell/portal culling system, but the DAoC CSV/node contract
must be validated separately. [Niftools hierarchy](https://www.niftools.org/nifxml/index.html)

### A portal is not a server teleport

Keep four mechanisms distinct: room visibility links, physical collision,
server navigation, and travel between regions. A dungeon may render correctly
while its entrance or NPC navigation fails.

**Server:** `PacketLib1124.SendPlayerPositionAndObjectID`, inherited through the
1.127 packet-library chain, sends dungeon offsets as `zone.XOffset/8192` and
`zone.YOffset/8192`, and sends `CurrentRegion.Skin` as the client region identity.
This makes server classification and client registry agreement essential.
The current `Zone.IsDungeon` implementation still uses a region-ID switch.
The earlier dungeon guide contains the separate entrance-handler investigation;
its production snapshots are historical, not newly queried here.

## 7. Player loading

The [player/object reference](client-players-and-objects.md) expands this chapter
with the full documented lifecycle and packet/source map.

“Load the player” covers three related operations: selecting a character,
entering a server world, and constructing that character's visual representation.
Loading another nearby player is different again from restoring the local
player's skills, inventory, and interface.

### Character selection and world initialization

**Server evidence**, rather than a reconstructed client packet dispatch table:

1. The 1.127 packet library inherits the character overview implementation from
   earlier version classes. Login-granted and character overview are separate
   from entering a region. The binary also contains realm-specific
   `pregame/charscreen*.nif` references for selection-screen visuals.
2. `WorldInitRequestHandler` prepares the player and calls `AddToWorld` before
   `SendPlayerPositionAndObjectID`. Its comment explicitly calls out the need
   to allocate the object ID first.
3. Position initialization sends X/Y/Z, object ID, heading, dungeon offsets,
   client region skin and environment flags. This identifies where local world
   resources must be used; it does not transfer terrain or NIF files.
4. The handler sends equipped/backpack inventory, skills, crafting data,
   player updates, money, stats, resists, effects and quests.
5. `PlayerInitRequestHandler` handles entry initialization, distinguishes first
   game entry from a region change, updates time/group state and sends
   `SendPlayerInitFinished(0)`.

Relevant local sources:
[WorldInitRequestHandler](../GameServer/packets/Client/168/WorldInitRequestHandler.cs),
[PlayerInitRequestHandler](../GameServer/packets/Client/168/PlayerInitRequestHandler.cs),
[PacketLib1124](../GameServer/packets/Server/PacketLib1124.cs),
[PacketLib1127](../GameServer/packets/Server/PacketLib1127.cs).

The dependency ordering above follows server source. Exact client acknowledgement
timing, all opcode decoders, and which frame first renders the local avatar were
not established with a packet capture or debugger.

### Appearance assembly

**Binary/Asset:** the client uses figure/model tables, part maps, skeletons,
skins, and animation. `monnifs.csv` has fields for NIF name, animation set,
figure type/version, Catacombs index and skeleton archive. `fig3parts.csv`
maps part IDs to filenames and archive numbers; `fig3map.csv` maps figure/part
combinations to part IDs. These are joined resource identities, not independent
filenames supplied for every character over the network.

For example, the sampled map includes Briton male head/body mappings; the part
catalog includes `bri_m_Head01` with an archive field. The loader formats
`fig%03d.mpk` for parts and `sfig%03d.mpk` for skeletons. The selected branch can
also use loose files. This evidence supports an assembly pipeline, but is not a
complete decoded formula from every packet bit to every part-table column.

For remote players, `SendPlayerCreate` writes position, session/object IDs,
heading, model, display level, state flags, face attributes, names, and mount
appearance data. The server explicitly creates a steed before its rider when
applicable, because incorrect creation ordering can leave the rider standing
on the mount. Equipment updates are another part of visible appearance.

**Interpretation:** a missing player may therefore be a missing network object,
an incorrect model/table mapping, a failed part/skeleton load, an incompatible
animation, or a visibility/state issue. Do not diagnose all of these as a
single missing “player NIF.”

## 8. INI and configuration loading

### Several configuration domains

| Domain | Example | What it controls |
| --- | --- | --- |
| Client options | `user.dat`, section `main` | Settings such as figure options and delayed skin loading |
| Character UI state | `%s-%d.ini`, legacy `%s.ini` | Persisted panel/layout state and other character settings |
| Layout defaults | `default.ini`, `default%d.ini` | Baseline panel positions for a display size |
| World configuration | `zones.dat`, `sector.dat` | Region/zone registration and environment/terrain settings |

An INI-like file need not end in `.ini`. Conversely, the presence of a settings
file in the game directory does not prove the current process reads that copy.

### Resource roots and parser behavior

At `0x7310da`, directory IDs `0x1d` and `0x1e` select mutable path buffers;
other supported IDs use a path table. At `0x731107`, the resolver copies a root
and uses `PathAppendA` to append a filename; `0x731141` is a convenience wrapper
using a shared buffer. It is a path helper, **not itself an INI value parser**.

Startup around `0x442055` resolves `user.dat`, then calls `0x730e51` with section
`main` and key `CatacombsFigures`. Nearby code reads `delayskinloading`.
The complete startup initialization of both mutable roots was not traced, so
this guide deliberately does not assert one universal AppData directory.
Launcher configuration or a different process profile can matter.

The panel configuration path uses an internal section reader. The routine at
`0x731a0e` builds `[%s]`, scans for an opening bracket, compares the section,
and saves the position when found. The following key-lookup code starts at
`0x731aba`. A caller's fallback logic is part of the effective configuration;
there is no basis for assuming a universal Win32 profile-API behavior or a
universal “last duplicate wins” rule.

### Character layout fallback

The panel loader around `0x4c66xx–0x4c6axx` establishes two sources: defaults
and the selected character profile.

1. Read display dimensions and choose a width bucket for fallback defaults.
2. Test `default.ini` for `[Panels-WIDTHxHEIGHT]`. If found, use it as the
   default source; otherwise format `default%d.ini` with the selected bucket.
3. Construct a character filename using `%s-%d.ini` at `0x4c68a7`. The suffix
   comes from client state at `0x104a718`; its complete protocol derivation was
   not traced here, so it should not be assumed to equal a server database ID.
4. Resolve/migrate that candidate through `0x4d16de`, then test existence. On
   failure, try the legacy `%s.ini` name. If neither exists, use the default
   source selected above.
5. Open the default and selected profile readers separately. The default reader
   tries the resolution section and falls back to `[Panels]`; a character
   profile uses `[Panels]` in the inspected branch.

The existence helper at `0x772bc7` calls `GetFileAttributesA`; these tests are
not proof that an INI has parsed successfully. The migration helper calls
`CopyFileA` with its fail-if-destination-exists argument set to 1. It can copy
a legacy relative file to the resolved profile path rather than overwrite an
existing destination.

The save-side slice at `0x4c18aa` formats `%s-%d.ini`, then emits `[Panels]`,
`Version=%d`, and `Alpha=%d`. The inspected shipped `default.ini` contains
resolution-specific sections and comma-separated records such as `Quickbar`,
`ChatWindow0`, `MiniGroup`, and `QuestLog`. Record layouts differ by panel;
do not apply one coordinate/flag schema to every line.

**Practical consequence:** editing a default can leave an existing character
layout unchanged. A resolution change can select another section/default.
Before diagnosing a parser failure, identify the resolved character file,
the active resolution, and the panel's actual consumer. Complete per-key
merge behavior, duplicate handling and all save triggers remain unresolved.

## 9. How the UI works

For the expanded current-build trace, see [How the native client UI loads](client-ui-loading.md):
skin selection, separate path roots, recursive fallback, all top-level parsers,
font/texture loading, template-to-control construction, bindings and layout reapplication.

### Native XML interface

The main game UI is described by XML templates and image/font resources.
`ui/uimain.xml` is an include list: styles, chat, stats, quests, inventory,
maps, options and other windows. The sampled `ui/atlantis` directory supplies
window definitions, `styles.xml`, `assets.xml`, and TGA resources.

Startup calls the resource bootstrap at `0x4e3f5f` with `pregame` and
`uimain.xml` at `0x441d63`. The in-game path calls the same bootstrap at
`0x4b9911`, supplying `uimain.xml`, the `ui` root and a skin-specific path.
The skin-selection code starts from `ui/` and chooses a subdirectory.
Selection-screen UI and in-world UI therefore have separate resource contexts.

The bootstrap delegates XML loading to `0x4f7719`. That routine logs the
template filename, tries the selected path, and has a fallback-path branch.
It reports missing includes and already-loaded files. The PE imports
`xmlParseFile`, `xmlDocGetRootElement`, `xmlNodeGetContent`, `xmlFreeDoc` and
other libxml2 APIs; this is not an HTML document rendered by the native client.

### Templates, resources, adapters and native actions

| XML concept | Example and purpose |
| --- | --- |
| `Include` | Pull another XML definition into the resource set |
| `WindowTemplate` | Named window with dimensions, movement/close/resize settings |
| `WindowId` / `ControlId` | Connect a template/control to recognized native UI identities |
| `TemplateName` | Reuse named styles such as a dialog background |
| Image and font declarations | Refer to artwork or fonts by resource name/path |
| `Adapter` | Bind a control to a named client-provided value |
| Control geometry | Position and size within its window |

The installed clock is a small concrete example. Its window ID is `Clock`,
its label uses font `arial11`, and the label contains:

```xml
<Adapter>time_of_day</Adapter>
```

The XML describes the presentation and names the binding; native code supplies
the changing time value. `assets.xml` maps font names to TGA bitmap fonts and
also defines TTF fonts. `styles.xml` provides button styling, including normal,
pressed, highlighted and disabled states.

**Interpretation:** this is a data-driven native widget system. XML can arrange
supported controls and reuse supported bindings. Adding an arbitrary new
adapter name does not implement a new data source; adding a visual button does
not automatically add a new server command. The complete control/action
registration table and frame/input dispatch were not reverse-engineered here.

### How XML and INI cooperate

XML provides a window's structure, resource references and bindings. INI state
provides saved placement/visibility/other panel settings, with defaults when
appropriate. Server updates change client state, which existing adapters and
native window logic expose. These are separate layers of one interface.

For a missing or broken window, inspect the include graph, skin path/fallback,
template identity, referenced assets/fonts, native binding names, and saved
layout state. A window off-screen due to persisted coordinates is a different
failure from an XML file that never loaded.

### Local bridge extension

This exact image additionally starts `btui_game_bridge.dll` from its `.btui`
entry stub. The native XML system remains present in the same binary.
The bridge's own renderer, transport, lifecycle and interception behavior are
outside this DLL inspection; describing the entire interface as a browser/CEF
UI would go beyond the evidence. Inspect the matching bridge binary/source
separately when a symptom belongs to an added Blackthorn interface.

## 10. Troubleshooting and unresolved details

| Symptom | First evidence to inspect |
| --- | --- |
| Editing a zone has no effect | Registry region flags, proxy, selected family root, CSV versus DAT |
| Terrain looks right but height is wrong | Raw PCX indices, factor values, local/region conversion |
| Fixtures vanish after an archive change | CSV archive opens but lacks a required entry; catalog/placement IDs |
| A model exists but fails to load | Correct archive entry, supported NIF version/blocks, nonempty roots |
| A figure loads with missing parts/materials | Part map/archive, skeleton, skin tables and texture resolution |
| Pauses occur when players appear | On-demand figure/skin paths; measure before attributing to disk or parsing |
| Dungeon rooms disappear across a doorway | Placement IDs, reciprocal links, named portal apertures and transforms |
| Dungeon geometry is visible but movement fails | Collision subtree, server offsets/classification and navigation |
| Entering a world never completes | Position/object identity, region skin, asset-load failure, initialization exchange |
| Layout changes do not persist or reset | Resolved profile root, suffixed/legacy INI, selected resolution, save path |
| Native UI window is missing | XML includes/resources, template/native IDs, profile position/visibility |
| Only an added Blackthorn panel fails | Bridge load/export and the separate bridge implementation |

The evidence establishes selected branches and concrete donor formats. It does
not yet establish the complete client packet dispatch/state machine, universal
archive search precedence, every NIF block/version combination, cache eviction,
threading, all INI precedence rules, or the full native UI event/action registry.
No new runtime behavior or frame timing was measured.

For deeper investigation, use the recorded hash and preferred VAs to locate
these paths in a disassembler, then instrument one affected load with a local
test client. Record resolved filenames, return values and the relevant packet
or UI action. A successful container extraction, a valid XML document, and a
successful in-game load are three different validation results.
