# game1127.dll documentation map

Entry point for the continuing documentation of `C:\games\btnew\game1127.dll`.
Documented build SHA-256:
`1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb`.
Coverage remains incomplete; this map records both findings and outstanding work.
The installed binary changed during final verification; see the runtime chapter
for the replacement hash and the boundary of these findings.
The [UI loading chapter](client-ui-loading.md) subsequently revalidated UI paths
against replacement hash `3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833`.
The [weather and lighting chapter](client-weather-and-lighting.md) uses that
same replacement build for its native traces.

| System | Chapter | Coverage |
|---|---|---|
| Zones and dungeons | [Loading architecture](client-loading-architecture.md) | Selection, terrain, fixtures, interior construction, scene roots |
| NIF and figure assets | [Loading](client-loading-architecture.md), [players/objects](client-players-and-objects.md) | Templates, models, animation relationships, allocation/replacement/release |
| Players, NPCs, objects | [Players and objects](client-players-and-objects.md) | Identity, lifecycle, packet layouts, logical/visual distinction, equipment, movement, targeting, effects, cleanup |
| INI and UI | [UI loading](client-ui-loading.md), [loading architecture](client-loading-architecture.md) | Pregame/game roots, skin selection, includes/fallback, full top-level parser map, fonts/textures, templates, live controls, adapters, profiles and reapplication |
| Process entry and bridge | [Runtime/networking](client-runtime-and-networking.md) | Patched entry, bridge lookup, application wrapper and message pump |
| Transport | [Runtime/networking](client-runtime-and-networking.md) | TCP rings/partial sends, complete frames, UDP batching, sequence accounting, close state |
| Packet routing | [Runtime/networking](client-runtime-and-networking.md) | Common dispatcher, state gate and extracted opcode tables |
| Weather, sky and lighting | [Weather/lighting](client-weather-and-lighting.md) | Native packet handlers, moving storm equations, rain/snow density, time sync, sky selection/transitions, clear/storm light tables, fog-color output and local-light loading |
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
- [UI research](research/client-ui-1127/README.md): current-build UI paths and complete loose XML inventory.
- [Weather research](research/client-weather-1127/README.md): current-build weather/lighting traces and all 25 installed sky DAT inventories.

Use the exact binary hash when following addresses; older zone-creation guides
may describe another snapshot. Preserve the distinction between instructions,
server source, sampled assets and inference. Trace callers and consumers before
assigning semantic names. A string occurrence or library import does not prove
a subsystem's complete implementation.
