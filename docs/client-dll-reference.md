# game1127.dll documentation map

Entry point for the continuing documentation of `C:\games\btnew\game1127.dll`.
Documented build SHA-256:
`1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb`.
Coverage remains incomplete; this map records both findings and outstanding work.
The installed binary changed during final verification; see the runtime chapter
for the replacement hash and the boundary of these findings.

| System | Chapter | Coverage |
|---|---|---|
| Zones and dungeons | [Loading architecture](client-loading-architecture.md) | Selection, terrain, fixtures, interior construction, scene roots |
| NIF and figure assets | [Loading](client-loading-architecture.md), [players/objects](client-players-and-objects.md) | Templates, models, animation relationships, allocation/replacement/release |
| Players, NPCs, objects | [Players and objects](client-players-and-objects.md) | Identity, lifecycle, packet layouts, logical/visual distinction, equipment, movement, targeting, effects, cleanup |
| INI and UI | [Loading architecture](client-loading-architecture.md) | Configuration sources and interface resource/loading paths |
| Process entry and bridge | [Runtime/networking](client-runtime-and-networking.md) | Patched entry, bridge lookup, application wrapper and message pump |
| Transport | [Runtime/networking](client-runtime-and-networking.md) | TCP rings/partial sends, complete frames, UDP batching, sequence accounting, close state |
| Packet routing | [Runtime/networking](client-runtime-and-networking.md) | Common dispatcher, state gate and extracted opcode tables |
| Renderer/culling | Loading guide gives scene context | Full render loop, device reset, culling and resource ownership unresolved |
| Audio | Runtime evidence has imports/string candidates | Sound selection, spatialization, mixer setup and lifetime need tracing |
| Input, camera, scheduling | Players/objects gives related context | Complete bindings, camera modes and animation scheduling unresolved |
| Collision/prediction | Players/objects gives related context | Picking tags and server data documented; complete client physics unresolved |

The runtime chapter establishes how packets reach game code. The other chapters
explain asset and entity layers. Server-side packet descriptions remain distinct
from proven client handler mappings.

## Evidence and future expansion

- [Loading research](research/client-loading-1127/README.md): binary and sampled assets.
- [Object research](research/client-objects-1127/README.md): lifecycle, source schemas and tables.
- [Runtime research](research/client-runtime-1127/README.md): startup, transport, framing and dispatch.

Use the exact binary hash when following addresses; older zone-creation guides
may describe another snapshot. Preserve the distinction between instructions,
server source, sampled assets and inference. Trace callers and consumers before
assigning semantic names. A string occurrence or library import does not prove
a subsystem's complete implementation.
