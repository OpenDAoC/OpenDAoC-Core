# Director performance changes

The directors now avoid static item reads during gameplay, redundant writes for completed objectives, waypoint construction during path-existence checks, and several repeated scans and allocations.

## Runtime changes

- Quest item actions and rewards use `StartDbCache.GetItemTemplate`. Authored-item synchronization publishes updated cache indexes, including newly created templates. Empty action batches no longer allocate item-ID sets and template dictionaries.
- `MovementMgr.HasUsablePath` checks cached waypoints without constructing a path. A single atomically published snapshot handles empty path tables and keeps headers and waypoint lists in one generation. Warm existence checks and path construction take no cache lock; administrative updates copy and publish replacement dictionaries.
- Quest progress results are value types and distinguish a handled event from changed state. Repeated events for an already-completed objective retain handling semantics without another save, journal packet, or completion notification. Counter updates cannot overflow before clamping.
- Definition generations share step, objective-type, progress-key, and embedded NPC-behavior indexes. NPC events are indexed by type, whisper phrase, and item ID while preserving authored order. Quest lookups by ID and published runtime snapshots are cached. Ordinary NPC interactions with no quest offers avoid allocating offer collections.
- NPC cue deadlines/completion flags use indexed arrays. Delayed NPC actions skip scanning until the earliest deadline. Due actions retain the existing reverse insertion order. Duplicate authored cue IDs are rejected instead of sharing ambiguous cooldown state.
- Delayed quest action batches save their schedule once before callbacks are armed. Failed saves are surfaced and cached persistence fields are restored; scheduled-action removal failures restore the pending action in memory. Named quest timers use durable scheduled actions so disconnect cancellation does not discard them.
- Player-owned callbacks are serialized with quest progression and canceled on disconnect. Old callbacks cannot execute after reconnect. Embedded NPC delayed actions have an explicit scheduler, and old step runtimes dispose their pending actions and summons. Completed runtimes remain available until durable cleanup actions finish; a repeat cannot overwrite that pending state.
- Dead weak-reference registrations are pruned incrementally without requiring a reload. Reload captures live registrations under the registry gate, then releases it before entering any player gate.
- Area entry uses one global handler, routing by `AreaEventArgs.GameObject`. Registering an area event on a player was invalid and prevented normal quest attachment.

## Game-loop ownership

Services run sequentially with a worker barrier between them. Each service can run objects and posted actions in parallel; a service synchronization context is not an actor or a single thread.

- Production quest runtimes, progression, registration, journal entries and persisted rows share one gate per player. Nested helpers use the monitor's reentrant path; avoiding a recursive entry with `Monitor.IsEntered` proved slower in GameLab's NPC dispatch workload. Acceptance holds that ownership across eligibility, attachment and initial actions; reload uses the same gate and cannot split a transition. Standalone state-machine runtimes retain their own gate for parser/tests.
- Kill, item-use and area notifications capture immutable signals into a per-player inbox. One job per player drains a bounded batch in `QuestDirectorEventService`; different players run in parallel. The service drains after movement. An interaction, quest acceptance or logout flushes earlier notifications first. Events produced during a drain wait for its next batch. Disconnect generations discard stale notifications after reconnect.
- Timer callbacks attempt player ownership without waiting. A busy owner retries at the next game-loop opportunity, retaining cancellation checks and its scheduled action. There is no worker pile-up on one player's callback; relative ordering between equally due independent timers remains unspecified, as before.
- Every NPC runtime for one world NPC shares its NPC gate, including player-scoped runtimes, delayed callbacks and the standalone brain. This protects shared target/path mutations as well as runtime state. Quest path actions use that gate too. NPC brain lifecycle replacement/reload retains a cold lifecycle gate. Regular handlers no longer wrap runtime calls in a second monitor. The runtime's tick retains the common NPC boundary for world mutation rather than claiming ordinary client and think phases overlap.
- Lock ordering is player before NPC. World notifications enqueue without taking player ownership, so they do not invert that ordering. These gates cover director execution, not every legacy world-object operation.
- Path cache readers are lock-free after initialization. Writers publish a replacement generation; failed loads leave the prior generation usable.

Persistence remains synchronous under player ownership. This preserves the existing save-before-world-action contract and avoids stale snapshot writes overtaking newer progress. Removing that boundary or using fire-and-forget writes would require an ordered persistence/acknowledgement state machine with recovery for rewards and delayed actions. Database latency can still hold up a game-loop phase; this PR does not claim to eliminate it.

## Verification

On .NET 10 (the original baseline comparison used master `280a55f7e5`):

- Director-focused suite: **137 passed**, including allocation, lifecycle, persistence and multithreaded ownership/inbox tests.
- Full unit suite with test collections serialized: **911 passed**.
- Fast GameLab gameplay suite: **26 passed**, including the two Release performance workloads.
- Default parallel full-suite run: five existing spell/pattern failures, reproduced on a separate master checkout. The affected test classes pass together in isolation (90 tests). Master also needed the same one-line repair to a stale `LivingMakeAttack` call in `DownlevelBerserkerDamagePercentageTests` to compile; that repair is included.
- Warmed-up unmatched quest signals and path-existence checks each allocate **zero bytes over 10,000 iterations** in the regression tests. Tests also verify batch-save ordering, failed-save handling, cue action ordering, cache publication, reconnect cancellation, and terminal cleanup retention.

GameLab Release measurements on an AMD Ryzen 5 5600X use 8 game-loop workers and the median of five isolated runs. The workload sends 3,200 concurrent kill notifications across 32 real players, drains them through the production tick sequence, persists progress to GameLab's in-memory database, and verifies every counter. Compared with PR commit `b4e2fa44fd`, producer time fell from **14.793 ms to 1.295 ms** (91.2%), end-to-end time fell from **15.116 ms to 8.406 ms** (44.4%), and allocation fell from **1,876.7 to 159.6 bytes per signal** (91.5%). The improvement comes from one persistence snapshot and journal refresh per player batch while retaining immediate saves at objective-completion boundaries.

The companion NPC workload dispatches 320,000 state-mutating whispers across 32 real NPC brains. Both revisions allocate approximately **0.04 bytes per whisper**. Timings overlap across runs (prior: 13.3–14.9 ms; current: 13.5–17.6 ms), so GameLab establishes parity rather than a defensible speedup for this path.

Commands:

```powershell
dotnet test Tests/UnitTests/blackthorn/Blackthorn.UnitTests.csproj --filter 'FullyQualifiedName~Director'
dotnet test Tests/UnitTests/blackthorn/Blackthorn.UnitTests.csproj --no-build --no-restore
```

For the serialized full-suite verification, a temporary `xunit.runner.json` containing `{"parallelizeTestCollections":false}` was placed alongside the built test assembly and removed afterward. The PR does not change the default test runner configuration.

These are local regression and allocation measurements, not production latency measurements. Persistence remains synchronous and serialized per player to preserve write/world-action ordering; no asynchronous write-behind or progress-loss window was introduced. NPC combat cues still evaluate at the configured think interval, and the normal mob brain still runs. A heap scheduler, wider event subscription routing, or asynchronous persistence should require workload measurements and a separate durability design rather than an assumed improvement.
