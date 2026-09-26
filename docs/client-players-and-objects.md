# Players and objects in the Blackthorn 1.127 client

See the [DLL documentation map](client-dll-reference.md) and
[runtime/networking](client-runtime-and-networking.md) for the transport-to-dispatch path.

This is the player/object companion to the
[client loading architecture](client-loading-architecture.md). It covers runtime
identity, creation, appearance, movement, visibility, interaction, combat
presentation, inventory, mounts, removal and the relevant packet families.
It includes both client findings and the Blackthorn server contract, labeled
separately so server behavior is not mistaken for decompiled client code.

Inspected on **25 September 2026**:

| Input | Identity |
| --- | --- |
| Client | `C:\games\btnew\game1127.dll`, 5,906,432 bytes |
| SHA-256 | `1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb` |
| Architecture / preferred base | x86 / `0x00400000` |
| Server and asset provenance | [Source and table manifest](research/client-objects-1127/sources.json) |
| Binary evidence and reproduction | [Research notes](research/client-objects-1127/README.md) |

**Binary** means decoded instructions in this file; **Asset** means installed
payload evidence; **Server** means inspected source; **Interpretation** identifies
inferred roles. Addresses are preferred VAs, not file offsets or guaranteed
runtime addresses. Function names used here are descriptive analytical labels.

This is a broad engineering reference, not a claim that every client object
class, packet decoder, animation controller and gameplay rule has been fully
recovered. The final section lists precise gaps. No live client, private account
data or database was needed for this investigation.

## Contents

1. [Object categories and identities](#1-object-categories-and-identities)
2. [Lifecycle and world entry](#2-lifecycle-and-world-entry)
3. [Native scene objects and figure handles](#3-native-scene-objects-and-figure-handles)
4. [Appearance and asset resolution](#4-appearance-and-asset-resolution)
5. [Creation and appearance packets](#5-creation-and-appearance-packets)
6. [Movement, heading and teleportation](#6-movement-heading-and-teleportation)
7. [Visibility, detection and caching](#7-visibility-detection-and-caching)
8. [Picking, targeting and interaction](#8-picking-targeting-and-interaction)
9. [Combat, animation, effects and death](#9-combat-animation-effects-and-death)
10. [Inventory and local-player UI state](#10-inventory-and-local-player-ui-state)
11. [Pets, mounts, doors, housing and siege](#11-pets-mounts-doors-housing-and-siege)
12. [Removal, replacement and cleanup](#12-removal-replacement-and-cleanup)
13. [Packet and source reference](#13-packet-and-source-reference)
14. [Diagnosis and remaining reverse engineering](#14-diagnosis-and-remaining-reverse-engineering)

## 1. Object categories and identities

An “object” can mean a gameplay entity, an installed asset, a scene node, an
inventory entry, or a network reference. They are not interchangeable.

| Category | Origin | Representation and behavior |
| --- | --- | --- |
| Local player | Character/world initialization | Full local state, camera/input, inventory, skills, UI and a visible figure |
| Remote player | Player creation and movement messages | Visible figure, names, equipment and selected status; not another complete local-player session |
| NPC/monster/pet | NPC creation | Figure/model, level, size, flags, optional equipment; AI remains server-side |
| Static network object | Object creation | Loot, world items, banners and other server-addressable objects |
| Door | Static creation plus door-specific identity/state | Object ID, distinct door ID, state changes and interaction |
| Moving object | Moving-object creation | Boats and other specialized moving entities, potentially with riders |
| Zone fixture | Zone catalog and placement files | Client geometry; does not automatically have a server object ID |
| Dungeon module | Chunk/placement/portal files | Repeated geometry with bounds, collision and visibility structure |
| Inventory item | Inventory messages | Slot/item state; may independently contribute a worn model or become a world drop |
| Effect or projectile visual | Animation/effect systems | Rendering/animation resources; not necessarily a persistent world entity |
| UI widget | XML/native factory | Presentation and input; not a region object |

### Identity map

| ID or reference | Meaning / scope |
| --- | --- |
| Persistent character/item identifier | Database identity; not automatically serialized as a world object ID |
| Player session ID | Connected client identity; used by the player-creation request and heading updates |
| Server object ID (`ObjectID`) | Runtime region slot; used by equipment, targeting and removal, among others |
| Server region ID | Runtime world/instance containing the entity |
| Client region skin / zone skin | Asset identity used by specific packets; can differ from runtime instance identity |
| Model ID | Lookup key for appearance; its interpretation depends on the consumer/table |
| Figure part / NIF catalog ID | Intermediate asset-table key, not a network object ID |
| Client figure handle | Slot in a client visual-object table; see section 3 |
| Scene pointer | Process-local object address, never a portable network identifier |
| Fixture/placement ID | Index or ID within a zone/dungeon asset set |
| Door ID | Door-specific identity in addition to the region object ID |

**Server:** `Region.GetObject(id)` returns `_objects[id - 1]` after range checks.
Removal clears that slot and sets `obj.ObjectID = 0`. Slots can be reused;
holding an object ID forever is not equivalent to holding a persistent identity.
The safe diagnostic key includes region/instance, object ID and observation time.

The distinction between session ID and object ID is demonstrated by requests:
`PlayerCreationRequestHandler` looks up a **session**, whereas
`CreateObjectRequestHandler` looks up an **object in the requesting player's
current region**. Both use a little-endian 16-bit ID for clients 1.126 and later.

## 2. Lifecycle and world entry

### Server lifecycle

```mermaid
stateDiagram-v2
    [*] --> Inactive
    Inactive --> Active: AddToWorld succeeds
    Active --> Inactive: RemoveFromWorld
    Inactive --> Active: Re-add or respawn
    Active --> Deleted: Delete invokes removal
    Inactive --> Deleted: Delete
```

This describes the server base class, not a recovered client enum. In
`GameObject.AddToWorld`, the region and containing zone must exist, then region
and zone registration must succeed. The object becomes active and records a
spawn tick. Registration alone does not prove that a particular client has
received or rendered it.

`RemoveFromWorld` marks an active object inactive, sends removal to nearby
players, initiates its spatial-index transition out, and removes its region
slot. `Delete` also marks it deleted and removes object event handlers. These
operations do not themselves imply a database record was deleted.

### Local-player entry

The loading guide explains character selection and world loading. The relevant
dependencies for objects are:

1. Character selection establishes which server player is being initialized.
2. `WorldInitRequestHandler` calls `AddToWorld` before sending position/object
   identity, so the player already has an object ID.
3. `PositionAndObjectID` provides position, heading, region skin and dungeon
   offsets. The client loads the corresponding local world assets.
4. Inventory, skills, stats, effects and quest data initialize other local state.
5. The entry-init handler distinguishes first entry from a region change and
   sends `CharacterInitFinished`.
6. Nearby object replication and subsequent updates populate the surroundings.

These are source-backed dependencies, not a packet-capture assertion about
every frame or acknowledgement. The exact client decoder/state machine is still
unmapped. Movement handlers explicitly reject packets when the server player
is not active/playing; a position packet arriving during entry is not sufficient
to make an uninitialized player valid.

### Remote-object recovery

A client may request creation data for an entity it does not have. For a player,
the server responds with player creation and equipment when the requested
session has an active, playing player. For a general object, it checks current
region lookup and visibility distance, then uses `ClientService` to choose
NPC or static-object creation.

The current `ObjectUpdateRequestHandler` intentionally ignores its request.
Do not assume sending it forces a complete world resynchronization.

## 3. Native scene objects and figure handles

### Scene branches

**Binary:** scene construction at `0x57a713` allocates and names nodes including
`gspScene`, `gspSky`, `gspWorld`, `gspTerrain`, `gspLava`, `gspObjects`,
`gspFigureRoot`, `gspItemRoot`, and `gspGlobalEffectRoot`.
The names and construction sites show separate scene organization for figures,
items and effects; they do not mean every node is a server-addressable object.
The complete render-pass traversal was not reconstructed.

### Figure creation: `0x470718`

This routine provides a concrete visual lifecycle:

- Resolve a model/template through `0x47458c`; return zero on failure or the
  observed disabled-mode branch.
- Search the pointer table at `0x020d6f28` for a free entry, starting at index
  1 and stopping before `0x5dc` (1500).
- Allocate `0xf0` bytes and initialize the wrapper via `0x46f7e3`.
- Assign it into the slot and name it `Figure%04d` using the slot index.
- Call `0x4755e3` with template/appearance arguments; verify the resulting
  visual is non-null before continuing.
- Attach it through a virtual call, apply the magnitude of a scale argument,
  and initialize associated state, including a parallel table at `0x020d8698`.

The return handle is used by a higher-level caller. At `0x416ed0` and
`0x416ef4`, that caller invokes the routine; at `0x416eff`, it writes the returned
16-bit value to offset `+0x1764` of its resolved record. A subsequent zero test
handles failure. This directly demonstrates a link between a higher-level
record and a separate visual handle.

**Limits of that observation:** the `1..1499` free-slot scan is a bound in this
figure allocator. It is not proof of a 1499-player server limit, a universal
world-object cap, or a stable public struct layout. The argument/record types
and every field around `+0x1764` have not been fully identified.

### Figure replacement: `0x470921`

The replacement path looks up an existing handle in the same table, resolves
a new template, obtains existing associated state, calls `0x4755e3` again, and
copies the old visual's scale magnitude to the replacement. It also performs
reference-count operations and scene maintenance.

This is evidence that changing appearance can replace visual content while
retaining the higher-level entity/handle. Its direct association with each
network model-change opcode was not traced, so the routine must not be labeled
as a specific packet handler merely from that role.

### Figure removal: `0x470c93`

The removal routine checks the figure slot, clears related state, follows the
parent/scene relationship through virtual calls, and releases associated
references. It conditionally cleans up state at offsets `+0x70`, `+0x6c`, and
`+0x68` of an associated object, then clears the figure-table entry and the
parallel entry.

Interpretation: this is visual teardown, not just hiding a triangle mesh. The
roles of those three associated fields are unresolved. Releasing an instance
does not prove that all shared templates, textures or animations were evicted
from caches, nor that the server entity ceased to exist.

## 4. Appearance and asset resolution

### Player/NPC figures

The figure pipeline joins multiple tables and resources:

```text
network model / appearance / equipment
    -> figure definition and version selection
    -> skeleton and compatible body/face/hair/armor parts
    -> skins, tints and texture resources
    -> animation set and attachment state
    -> client figure instance
```

The dependency sequence is a synthesis; the exact bit-to-column mapping for
all appearance variants is not fully decoded. Proven resource paths include
`figures/fig3/fig%03d.mpk` for parts and `figures/fig3/sfig%03d.mpk` for skeletons.
The earlier evidence samples contain Gamebryo 10.1.0.0 figure parts/skeletons,
while dungeon modules can use NetImmerse 4.2.1.0.

Important tables in `gamedata.mpk` include `monnifs.csv`, `monsters.csv`,
`fig3map.csv`, `fig3parts.csv`, face/hair/eye/skin maps, `skins.csv`, `mskins.csv`,
`pskins.csv`, `animnifs.csv`, `anims.csv`, and `canims.csv`.
The figure loader supports startup and on-demand work. An entity appearing
successfully once does not establish that another equipment/figure variant
has all its dependencies.

### Item/object definitions

**Binary:** `0x492ad4` opens `gamedata.mpk`, selects `objects.csv`, and reports
`*** Could not open objects.csv` on failure. This is a distinct table consumer,
not the same thing as a zone's `fixtures.csv`.

**Asset:** `objects.csv` describes object IDs, NIF/icon references, skin and
equipment variants, stance/hand/sound fields, alternate models, housing/siege
data and Catacombs alternatives. Its headers document intended roles; not
every column has been mapped to its binary consumer.

A concrete two-step lookup in the installed tables:

```text
objects.csv: ID 1, "briton dagger", NIF # 166, icon # 201
items.csv:   ID 166, "briton dagger", resource name b_sl_dagger01
```

Thus “object model 1” need not mean `1.nif`, figure model 1, or icon 1.
The table key and the referenced NIF catalog ID belong to different namespaces.
`items.csv` itself also has expansion and animation-related columns; do not
interpret its textual header “2500 Limit” as a newly verified client bound.

### Worn, held and dropped representations

An inventory item can have a slot, model, color/emblem, extension and effect.
The visible-equipment packet communicates a subset relevant to appearance.
Dropping an item instead creates a world object: `WorldInventoryItem` copies
the item's model and clears inventory ownership in its construction paths.
Its pickup and ownership rules remain server gameplay logic.

A held weapon, backpack icon and ground drop can therefore be three different
representations of related item state. Updating one representation does not
automatically repair the others.

## 5. Creation and appearance packets

The layouts below are **server serializer contracts**, not unverified guesses
from packet names. They describe the current 1.127 inheritance chain. Headers,
transport framing and any processing after serialization are outside each body.

Notation: `u8` = byte; `u16be/u32be` = big-endian integer;
`f32le/u32le` = little-endian float/integer; `PStr` = the serializer's
length-prefixed string. `WriteShort` and `WriteInt` emit big-endian bytes even
though one inherited comment misleadingly says host byte order. Explicit
`LowEndian` methods do the reverse. Unknown fields retain that label.

### Remote player: `PlayerCreate172`, server code `0x4b`

Implemented by `PacketLib1124.SendPlayerCreate`:

| Body offset | Type | Value |
| --- | --- | --- |
| 0, 4, 8 | `f32le` each | X, Y, Z |
| 12 | `u16be` | Session ID |
| 14 | `u16be` | Object ID |
| 16 | `u16be` | Heading |
| 18 | `u16be` | Model |
| 20 | `u8` | Display level |
| 21 | `u8` | State/realm flags |
| 22–28 | Seven bytes | Face attributes in serializer order |
| 29–31 | Three bytes | Zero/unknown fields |
| 32 onward | Five `PStr` | Name, guild, last name, prefix, title |
| Variable | Mount appearance or zero | Horse ID/barding/saddle data when applicable |

Face order is eye size, lip size, mood, eye color, hair color, face type and
hair style. Several attributes encode more than one subvalue; the source's
informal nibble comments are not a complete authoritative face schema.

The state byte encodes dead `0x01`, underwater `0x02`, realm in bits 2–3,
stealthed `0x10`, wireframe `0x20`, and the Vampiir-related bit `0x40` in this
writer. Those values are not interchangeable with movement action flags.

Before creation the writer checks object/region/zone availability and
`IsVisibleTo`. It creates the steed first if present, then sends guild-related
identity/banner updates as appropriate. Equipment is sent separately by the
creation/request paths.

### NPC: `NPCCreate`, server code `0xda`

Implemented by `PacketLib1124.SendNPCCreate`. Normal NPC body:

| Body offset | Type | Value |
| --- | --- | --- |
| 0 / 2 / 4 / 6 | `u16be` each | Object ID, speed, heading, Z |
| 8 / 12 | `u32be` each | X, Y |
| 16 / 18 | `u16be` each | Vertical speed, model |
| 20 / 21 | `u8` each | Size, level/statue flag |
| 22 / 23 | `u8` each | Flags, writer's `0x20` stick-distance field |
| 24 / 25 | `u8` each | Flags 2, flags 3 |
| 26 | `u16be` | Zero/unknown |
| 28 onward | Two `PStr`, byte | Display name, guild name, zero |

Flags at 22 include realm in bits 6–7, ghost `0x01`, equipment `0x02`, torch
`0x04`, peace `0x10` and flying `0x20`. The level byte uses `0x80` for statue.
Flags 2 include controlled-pet `0x80`, untargetable `0x01`, hidden name `0x02`,
stealth `0x04`, and available/finish quest indicators `0x08/0x10`.
Flags 3 include lesson/lore/pending quest indicators `0x01/0x02/0x20`.

Some flags and names differ for staff recipients. An NPC is not guaranteed to
have byte-identical creation data for every observer. Mine visibility and
invisible-to-player checks add further sender-side filtering.

The equipment bit's source comment says presentation waits for equipment;
`ClientService.CreateNpcForPlayerInternal` immediately follows creation with
`SendLivingEquipmentUpdate` when inventory exists. This is a source-backed
ordering contract, not a freshly observed renderer trace.

### Static network object: `ObjectCreate`, server code `0xd9`

Implemented for this chain by `PacketLib176`, not the older base serializer:

```text
u16be objectID, emblem, heading, Z
u32be X, Y
u16be model, flags
u32be extra emblem/flag data
PStr displayName
u8 extensionLength
[u32be doorID when extensionLength is 4]
```

Model is at body offset 16, flags at 18, extra data at 20, and the name begins
at 24. Flags include realm shifted by four, underwater for non-NPCs, a banner
bit and a timed-item ownership bit. The door suffix carries a **door ID**, not
another copy of the object ID. The writer limits the name to 48 characters.

### Visible equipment: `EquipmentUpdate`, server code `0x15`

Implemented by `PacketLib1124.SendLivingEquipmentUpdate`:

```text
u16be objectID
u8 visibleActiveWeaponSlots
u8 currentSpeed
u8 cloak/helm visibility flags
u8 hood/quiver flags
u8 itemCount
repeat itemCount: slot + packed model + conditional fields
```

Each item starts with a slot byte and a big-endian model word. The base model
uses the low 13 bits (`model & 0x1fff`); flags announce following values:

| Model-word bit | Following field |
| --- | --- |
| `0x8000` | Two-byte texture/color/emblem value |
| `0x4000` | One-byte texture/color value |
| `0x2000` | Two-byte effect ID |

An extension byte is present for slots outside the weapon-slot interval used
by the serializer. Emblems for shield/cloak also use a high slot bit. The code
remaps a distance-slot instrument for visible weapon handling. These rules
make a fixed “one item = N bytes” decoder incorrect.

### Appearance updates without recreation

`ModelChange` (`0xdb`) writes object ID, new model (`u16be` each) and size as
**four little-endian bytes**, even though the size argument is a byte.
`PlayerModelTypeChange` (`0x8d`) writes object ID, a type byte and a further
flag byte. Stealth code uses types 3 and 2, but this is not a recovered exhaustive
model-type enum.

`ObjectDataUpdate` (`0xee`, `PacketLib171`) updates object ID, display level and
selected strings. Players use guild/last-name strings; NPC handling has a
`0xff` sentinel when strings are not being updated. Equipment, model, display
text and movement are separate update channels.

## 6. Movement, heading and teleportation

### Player position: `0xa9`

For current 1.127 clients the incoming handler reads five little-endian floats:
X, Y, Z, horizontal speed and vertical speed. It skips session and object IDs,
then reads zone/state/falling/heading/action information. The connection's
`client.Player` determines which server player is updated; the embedded IDs do
not create a new player.

The outgoing 1.127 body built by `CreateOutPak1127` is 40 bytes:

| Offset | Type | Value |
| --- | --- | --- |
| 0–19 | Five `f32le` | X, Y, Z, current speed, fall speed |
| 20 / 22 / 24 | `u16be` each | Session ID, object ID, `CurrentZone.ID` |
| 26 / 27 | `u8` each | State flags, zero |
| 28 | `u16be` | Steed seat position |
| 30 | `u16be` | Heading, or steed object ID in the riding branch |
| 32 / 33 / 34 | `u8` each | Action flags, RP flag, zero |
| 35 / 36 / 37 | `u8` each | Health/attack-state byte, mana %, endurance % |
| 38 | `u16be` | Zero |

At incoming offset 28, the handler interprets **falling-damage information**,
not the outgoing seat field. Several action bits are direction-dependent too.
The same opcode does not imply an identical semantic schema in both directions.

State bits 2–4 form combinations: swimming, jumping and sitting combine into
dead, riding, flying and climbing states. They are not three independent
booleans in every combination. Upper bits represent strafing. `ActionFlags`
defines torch, teleport, target/ground-target visibility and direction-dependent
pet/diving/stealth fields. Its source explicitly warns not to trust the
client's teleport flag as authorization.

Server processing verifies state, zone existence and relevant access rules,
updates accepted position, and broadcasts version-appropriate UDP packets to
nearby observers that can detect the player. It also deals with crowd control,
fall damage and steed consistency. This is not a claim of exhaustive movement
validation or a reconstructed client prediction algorithm.

### Heading-only update: `0xba`

`PlayerHeadingUpdateHandler` broadcasts session ID, current-target field,
heading/steed identity, seat, action/state and health/mana/endurance data for
1.127. The outgoing lookup identity is a **session ID**, not the equipment
packet's object ID. The movement state byte is shifted for this short-state
format; it must not be decoded using the full-position layout.

### NPC/object motion: `ObjectUpdate`, `0xa1`

The inherited `PacketLib168.SendObjectUpdate` body is 24 bytes:

```text
u16be speed, heading
u16be currentLocalX, targetLocalX, currentLocalY, targetLocalY
u16be currentZ, targetZ, objectID, targetObjectID
u8 healthPercent, flags, currentZoneSkinLowByte, targetZoneSkinLowByte
```

The ninth zone-skin bits are packed into the flags. Current and destination
positions can belong to different zones. This is distinct from the 1.127 player
float-coordinate packet, and uses zone skin identities where that player writer
uses `CurrentZone.ID`.

The writer sends NPC destination/speed information; that supports motion
between updates, but the precise client interpolation/extrapolation algorithm
has not been decoded. A source workaround uses target ID 65535 when needed to
avoid unwanted client-side stopping near an attack target. It is a convention
in that writer, not an allocated real target or a universal invalid-ID constant.

The method can use UDP or TCP. Periodic NPC refreshes explicitly request TCP;
other motion updates may use UDP. A timer refresh and a movement update are
therefore not necessarily transported identically.

### Position correction and region entry

`CharacterJump` (`0x04`) sends X/Y as integers, object ID, Z, heading and house
number; the heading-only variant writes zero coordinates. It is not the same
body as `PositionAndObjectID` (`0x20`) or a normal movement update.

Region entry additionally identifies the client region skin and dungeon
offsets. A new region may invalidate previous object IDs and scene state.
Exact client region-transition cleanup ordering is still unresolved; server
instance ID, client skin and packet-specific zone identity must be recorded
separately when diagnosing a misplaced entity.

## 7. Visibility, detection and caching

There are several independent reasons an object might not appear:

| Layer | Question |
| --- | --- |
| Server existence | Is it active in a registered region/zone? |
| Observer interest | Is it within the replication query/range? |
| Gameplay visibility | Does region/housing/realm/special-object logic allow it? |
| Stealth detection | Can this observer detect it? |
| Client residency | Has creation arrived, and does the client still retain it? |
| Asset construction | Did the model, parts, skins and attachments load? |
| Rendering | Is the visual drawn by the current scene/culling/visibility state? |
| Name display/picking | Are labels and targeting independently enabled? |

`GameObject.IsVisibleTo` checks active state, region and housing context. Its
comment explicitly says it does **not** check stealth. `GamePlayer.CanDetect`
handles stealth-related rules, including privileges, alive state, effects and
detection range. Neither method by itself means a triangle is on-screen or
that the client has physical line of sight.

`ClientService.UpdateWorld` deliberately handles NPCs, items, doors and houses,
not player position replication. It maintains per-observer caches:

- NPCs newly in range get creation and optional equipment. Cached NPCs receive
  periodic updates. A selected target/pet has a faster health-change path.
- Static items are resent using creation when uncached or their configured
  interval expires. The source notes that client forgetting distance is not
  predictable enough to rely on a one-time create.
- Doors receive creation plus door state initially, then periodic updates.
- Cache entries outside the current set are dropped from the **server's
  observer cache**. This operation alone is not a client removal packet.

The source's approximate 4500–7500 static-object forgetting range is an older
observation/comment, not a measured constant established for this DLL. Use the
configured visibility/update properties and a runtime trace when tuning.

## 8. Picking, targeting and interaction

### Client geometry classification

**Binary:** `0x466e3b` examines names/tags including `nopick`, `blockpick`,
`Figure`, `Item`, `Door`, `collisionswitch`, `Fixture`, `dungswitch`,
`bounding`, and `climb`. The fixture-processing path at `0x4829f3` references
`collidee`, `pickee`, `ladder`, `door`, `action`, and climbing names.

This confirms that visible geometry, collision geometry and selectable geometry
are distinguished by native processing. It does not establish the exact
ray-casting algorithm or every tag's complete precedence. Removing named
subtrees during a NIF export can affect clicking/collision even if visible
triangles look unchanged.

### Target selection is a message, not interaction

`PlayerTargetHandler` reads target object ID and flags. It resolves the object
in the player's current region and clears an out-of-range/stale target by
sending `ObjectDelete`. Flags distinguish examining and client-reported view
information. Changing target removes observers from the previously active
inventory object; Blackthorn also unregisters relevant web vault/merchant
observers.

This source has special keep-component behavior: a component with a
`FakeTargetNPC` redirects the server target and sends a target correction.
The visible structure and logical interaction target can therefore be different
entities. This is a Blackthorn server feature, not a general NIF rule.

`ObjectInteractRequestHandler` separately reads player X/Y, session ID and
target ID. It resolves the target in the current region, checks existence/range,
then calls `target.Interact(player)`. The client-supplied coordinates are read
but not used there to establish authoritative position. The object's own
interaction implementation supplies additional behavior and restrictions.

### Picking up items

`PlayerPickUpRequestHandler` reads the packet fields but uses the server's
current `TargetObject` for pickup. It checks active state and calls
`PickupObject`. A click, selected target, attempted pickup and successful
inventory transfer are separate events. Rendering a bag does not grant
ownership or create an inventory item by itself.

### Ground target and line of sight

A ground target is an X/Y/Z point with flags, not an object ID. The handler can
validate/snap it through server logic and records client-reported visibility.
Ground-target commands can also direct eligible boats/steeds in this server.
Their point semantics must not be substituted for selected-object semantics.

The `CheckLOSRequest` family is another mechanism. Client view flags, collision
geometry, server navigation, target range and spell legality answer different
questions. This inspection does not certify every line-of-sight path or its
trust boundary.

## 9. Combat, animation, effects and death

The server decides gameplay outcomes; animation messages describe presentation
of those outcomes and state. A playing attack animation is not evidence that
server damage occurred.

| Event | Packet/source role |
| --- | --- |
| Attack request | Requests start/stop through the player's attack component; ranged-weapon handling is separate |
| Combat animation (`0xbc`) | Attacker/defender IDs, weapon/shield IDs, style, stance, result and health |
| Spell cast (`0x72`) | Cast presentation/timing |
| Interrupt (`0x73`) | Interrupt presentation |
| Spell effect (`0x1b`) | Effect presentation tied to caster/target; inherited implementation is in `PacketLib174` |
| Emote (`0xf9`) | Object ID plus emote value |
| Death (`0xae`) | Killed player's object ID, optional killer ID and padding |
| Revive (`0x89`) | Revived player's object ID and a zero field |
| Buff icons/status | Local/group UI representations of effects and resources |

The combat writer uses the high result bit when a style exceeds one byte.
Do not treat a displayed animation ID as a server skill ID without tracing its
lookup. The installed animation catalogs include `.kfa` resources, timing,
blend and alternate-animation data. Skeleton/animation compatibility matters
independently of mesh appearance.

Death changes state and presentation; it is not equivalent to `RemoveObject`,
region-slot release, character deletion or disposal of the mesh. A corpse,
gravestone and loot object can have separate lifecycles. This guide does not
assert that every NPC death uses the player-death packet.

The native scene has a `gspGlobalEffectRoot`; this establishes effect scene
organization, not that every spell effect is global, persistent, or a network
object. Attachment cleanup and duration rules for every effect remain unmapped.

## 10. Inventory and local-player UI state

The local player receives more than its world appearance. World initialization
sends equipment/backpack inventory, skills, crafting, money, stats, resists,
effects, quests and points. Subsequent messages update those domains.

| Domain | Distinction to preserve |
| --- | --- |
| Inventory (`0x02`) | Item/slot data for a window, separate from visible equipment (`0x15`) |
| Money and stats | Local state/UI; not NIF properties |
| Skills and spells | Server-provided capabilities with native UI presentation and local catalogs |
| Buff icons | UI effect state, distinct from a world particle effect |
| Group/pet windows | Other entities' selected status, not full local-player state |
| Target summary | Current target and health/color bindings, not creation of that target |
| Character INI | Saved panel/quickbar/UI configuration, not persistent world position or server inventory |

The native UI has bindings such as `summary_target`, `summary_target_color`,
`summary_player_hits`, `summary_player_end`, `summary_player_power` and
`summary_target_hits` in the binary string-reference report. These names are
evidence of registered presentation concepts; a complete adapter implementation
map was not recovered.

The [INI/UI chapters](client-loading-architecture.md#8-ini-and-configuration-loading)
explain how templates and saved layout cooperate. Added Blackthorn UI features
may also involve the separately loaded bridge. A correct native object state
does not prove a web inventory observer or bridge panel has refreshed.

## 11. Pets, mounts, doors, housing and siege

### Pets

A controlled pet is still an NPC for creation/appearance. The controlled-brain
flag, pet-window data, owner-side commands and server AI add behavior. NPC
creation may also send guild-related updates for PvP targeting conventions.
Do not infer real guild membership or ownership solely from a nameplate color.

### Mounts and boats

The client needs the steed entity before it can associate a rider correctly.
`SendPlayerCreate` creates the steed first; `SendNPCCreate` can re-send riding
state when the requested NPC is the local player's steed. Movement/heading
formats use steed ID and seat information in context-dependent fields.

Player-controlled horse appearance in player creation is another data path.
It should not be confused with the object ID of a server NPC used as a steed.
The source explicitly describes a failure where a rider can stand on its mount
when creation/update ordering is wrong.

`GameMovingObject` takes the `MovingObjectCreate` (`0x12`) branch with its own
type/realm/level flags and emblem fields. The general NPC layout does not apply
to that branch merely because the class also derives from NPC-related types.

### Doors and fixtures

A zone NIF can contain a door-shaped or door-tagged component. A server
`GameDoorBase` has a region object ID and a separate door ID, creation/state
messages and interaction logic. Matching the visual and gameplay identities is
an integration task. A dungeon visibility portal remains a third mechanism.

### Housing and keeps

Houses and keep components have dedicated packet families rather than one
generic ObjectCreate format. Housing visibility also depends on interior/house
context. House decorations, vaults, merchants and garden objects add permissions
and object-specific interactions.

The relevant families include `HouseCreate`, `HouseEnter/Exit`, `HousingItem`,
house garden/decor rotation, keep/component info/update/remove and door state.
Their full variable payloads are not decoded in this guide. Use the recorded
packet constants and the effective serializer source, not the generic item
layout, when implementing one of these systems.

### Siege

Siege presentation involves moving-object/keep-related identity, equipment or
model data, and dedicated interface/animation messages. `PacketLib1124`
overrides siege animation methods. Ammo, ownership, firing rules and damage
remain server behavior; a siege-looking fixture does not implement them.

## 12. Removal, replacement and cleanup

Two server message families must remain distinct:

| Message | Current writer body | Typical source use |
| --- | --- | --- |
| `RemoveObject` (`0xa2`) | Object ID + type (`u16be` each) | World removal; type 2 for player, 1 for living NPC, otherwise 0 |
| `ObjectDelete` (`0xe1`) | Object ID + constant 1 (`u16be` each) | Clearing an invalid/out-of-range client object reference; second field meaning unresolved |

Do not rename the latter as persistent deletion. The source uses it during
target/interaction correction. Nor is the wire type word the same enum as a
client scene-node type or a server C# class.

An entity disappearing can involve any combination of server removal, observer
filtering, stale client residency, scene detachment, hidden state, or failed
appearance replacement. The native figure cleanup in section 3 operates on a
visual handle; the direct dispatch chain from each removal opcode into it still
needs tracing.

When debugging cleanup, track ownership separately for server region slot,
observer cache entry, client logical record, figure handle, scene parent,
equipment/effect attachments and shared resource caches. Releasing one does
not automatically prove all others were released.

## 13. Packet and source reference

Values below are the enum/serializer codes in this checkout. The outgoing
packet builders write that code directly before later transport processing.
Historical XOR comments in incoming enums are not instructions to blindly XOR
every code. Packet direction and client version remain essential.

| Direction | Code | Family |
| --- | --- | --- |
| Server → client | `0x20`, `0x2b` | Initial position/object ID; initialization finished |
| Server → client | `0x4b`, `0xda`, `0xd9`, `0x12` | Player, NPC, static and moving-object creation |
| Server → client | `0x15`, `0xdb`, `0x8d`, `0xee` | Equipment, model, model type and display data |
| Server → client | `0xa9`, `0xba`, `0xa1`, `0x04` | Player position, heading, object update, jump |
| Server → client | `0xa2`, `0xe1` | Removal and delete/correction |
| Server → client | `0xbc`, `0x72`, `0x73`, `0x1b`, `0xf9` | Combat, cast, interrupt, effect and emote |
| Server → client | `0xae`, `0x89` | Player death and revive |
| Server → client | `0xf6`, `0xec`, `0x99` | Target correction, ground target and door state |
| Client → server | `0xd5`, `0xbe`, `0xa5` | Request player creation, object creation, object refresh |
| Client → server | `0xa9`, `0xba` | Position and heading |
| Client → server | `0xb0`, `0x7a`, `0xb5`, `0xec` | Target, interact, pickup and ground target |
| Client → server | `0x74`, `0xc8` | Attack-mode and dismount requests |

The packet body is not the TCP/UDP header. This checkout's TCP builder reserves
two length bytes then writes the code; its UDP builder additionally reserves
two counter bytes before the code. Do not apply body offsets directly to a raw
capture without accounting for framing and transport processing.

### Effective source paths

Version inheritance matters: opening only `PacketLib1127.cs` misses most of the
implementation. The manifest records the complete inheritance chain and a
method-name inventory. Overloads still need to be inspected individually.

| Concern | Main inspected source |
| --- | --- |
| Player/NPC creation, visible equipment, initial position | [PacketLib1124](../GameServer/packets/Server/PacketLib1124.cs) |
| Static object creation | [PacketLib176](../GameServer/packets/Server/PacketLib176.cs) |
| NPC update, remove/delete, model, death/revive, jumps | [PacketLib168](../GameServer/packets/Server/PacketLib168.cs) |
| Object display-data update | [PacketLib171](../GameServer/packets/Server/PacketLib171.cs) |
| Inventory serializer family | [PacketLib189](../GameServer/packets/Server/PacketLib189.cs) |
| Object interest/refresh | [ClientService](../GameServer/ECS-Services/ClientService.cs) |
| Lifecycle and base visibility | [GameObject](../GameServer/gameobjects/GameObject.cs) |
| Region slots and lookup | [Region](../GameServer/world/Region.cs) |
| Detection/player behavior | [GamePlayer](../GameServer/gameobjects/GamePlayer.cs) |
| Full position/short state | [Position handler](../GameServer/packets/Client/168/PlayerPositionUpdateHandler.cs), [heading handler](../GameServer/packets/Client/168/PlayerHeadingUpdateHandler.cs) |
| Selection/interact/pickup | [Target handler](../GameServer/packets/Client/168/PlayerTargetHandler.cs), [interact handler](../GameServer/packets/Client/168/ObjectInteractRequestHandler.cs), [pickup handler](../GameServer/packets/Client/168/PlayerPickUpRequestHandler.cs) |
| Creation recovery | [Player request](../GameServer/packets/Client/168/PlayerCreationRequestHandler.cs), [object request](../GameServer/packets/Client/168/CreateObjectRequestHandler.cs) |
| Constants and byte writers | [IPacketLib](../GameServer/packets/Server/IPacketLib.cs), [PacketOut](../CoreBase/Network/PacketOut.cs) |

## 14. Diagnosis and remaining reverse engineering

| Symptom | Most useful first checks |
| --- | --- |
| Player exists server-side but not visually | Observer creation, session/object IDs, figure allocation/model dependencies, equipment |
| Wrong player changes appearance | Session ID used where object ID is required, reused ID or stale region |
| NPC remains invisible after create | Visibility flags, equipment flag/follow-up, model/part failure |
| Item appears briefly then disappears | Client residency, refresh cache/interval, repeated static creation |
| Click target differs from visible mesh | Picking subtree, target mapping, keep fake-target logic |
| Model visible but not clickable | `nopick`/`pickee`, untargetable flag, missing server identity |
| Door renders but cannot open | Door ID/state/interaction, not merely object model or portal graph |
| Avatar moves incorrectly near a mount | Steed-first creation, riding fields, seat and ID interpretation |
| NPC overshoots or stops early | Destination coordinates, current/target zone skins, target-ID convention |
| Object shifted after instance travel | Region/zone skin versus runtime IDs and offset units |
| Worn appearance differs from inventory | Equipment conditional fields, item/object/NIF mapping, skin variant |
| Ghost visual remains after removal | Correct region/ID/type, native figure cleanup, stale attachments or residency |
| Animation is wrong but geometry is correct | Skeleton, animation set, stance, attachment and version compatibility |
| Native target works but added UI is stale | Native bindings versus bridge state and observer registration |

The most valuable next binary work, with no invented conclusions, is:

1. Map packet dispatch entries to create/update/remove handlers and trace them
   into the logical-record and figure routines documented here.
2. Recover the complete logical object record, including object/session ID
   indexes, generation/reuse behavior and field types; `+0x1764` alone is not
   a struct definition.
3. Trace figure allocator callers by entity type and establish every capacity,
   failure fallback and reset path.
4. Decode exact movement interpolation, prediction, heading conversion,
   collision response and teleport reconciliation.
5. Establish cache lifetimes/refcounts across figures, parts, textures,
   animation, attachments, effects and region teardown.
6. Recover ray picking, culling, line-of-sight behavior and all named-node flags.
7. Map every appearance-table column and controller/attachment convention.
8. Decode specialized house, keep, siege, pet and effect payloads end-to-end,
   and trace native UI adapters back to entity state.

For runtime verification, record both IDs, region/skin, model, figure handle,
resolved assets and message order for one controlled example. Validate ordinary
creation, missing-model failure, equipment change, movement, out-of-range return,
targeting, death/revive, mount order and region transfer separately. This task
provided static evidence and documentation; it did not execute those tests.
