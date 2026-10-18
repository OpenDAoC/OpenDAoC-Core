# Runtime draw distance (client 1.127)

The launcher installs the extended terrain and fixture patch in the child
process **before its first thread resumes**, alongside the nameplate-table
startup patch. The Windows Electron launcher and the native Windows/Wine
helper consume payloads generated from the same audited x86 builder.

The client menus expose Near 8k, Medium 12k, Far 20k, Very Far 50k and Extreme
100k. This includes terrain/texture pool expansion, a 32,768-entry fixture
pool, a separate 32,768-entry class-1 tree/vegetation pool, near-first
streaming, and camera/fog readiness limits. Fixtures use the selected range
too. The native selector normally wakes once per second; doing
32 synchronous terrain builds in that tick caused a repeating hitch after a
teleport. While work is pending, the runtime patch now wakes the selector at a
16 ms threshold and permits two distant terrain builds and one fixture addition
per slice. Fixture removals are emitted and consumed synchronously while the
old cell's fixture-definition list is still valid; deferring that lookup across
movement or a transition could leave old instances allocated and eventually
exhaust the fixture pool. The cadence remains fast while either the
selector has deferred work or the client's native tile-job queue still contains
work; the final queued fixture job must not fall back to the stock one-second
tick. A fixture tile is now marked resident only after the native `0x496e8e`
consumer runs. A discarded queue entry therefore remains eligible for retry;
if either instance constructor fails part-way through a tile, the next attempt
skips instances already created and resumes the missing definitions. This is
important for class-1 trees: their constructor can return zero while its
resource is not ready, and it uses a separate native 5,000-slot pool at
`0x22fd2f0` rather than the ordinary fixture pool. The old completion check
silently accepted those zero returns. The tree pool is now relocated and
expanded, and the common return from both constructors controls retry. The native
nearby 5-by-5 terrain and fixture safety window is still populated first. Stale
terrain retains the client's native immediate teardown semantics:
deferring it across slices leaves scene pointers alive after a capital unload
and can crash the region-shutdown traversal. The capital-reset object's special
cleanup loop retains its native 50-slot bound: extended entries can contain
small state sentinels rather than object pointers (the diagnosed crash reached
slot 53 with value 2). Other callers of the same helper reject inactive
records, out-of-range indices, and low sentinel values before dereferencing an
object pointer. Because fixture additions use the
same native job path and can consume
the following update, distant fixture additions wait until terrain has caught
up. This lets floor textures become resident without raising the two-mesh
frame-time ceiling. A hard teleport can therefore have one synchronous cleanup
pause, but not the previous sequence of repeated construction spikes. Once the
queues settle, the selector automatically returns to its stock one-second
cadence.
Additions remain nearest-first and camera/fog expansion still follows completed
terrain rings.

The same suspended-process startup patch set also fixes the client instrument
renderer. At `0x422889` the stock client initializes the held-object scale to
`0.9`, while its active-slot path can later select `1.0`. The runtime hook
preserves the original slot and active-mask protocol, checks the loaded object
record's packed equipment word (`Hand=1`, `Stance=0`), and selects `1.0` for
that model in every equipment slot. It saves and restores EFLAGS and uses
absolute `push/ret` trampolines so the remote allocation does not need to be
within rel32 of the client image. Windows Electron and the Wine-side native
launcher both install this hook before resuming the child process.

The remaining partial-fixture report was measured in the live process before
this change: all 444 selected fixture tiles were marked resident, but 3,281 of
9,347 definitions had a zero instance. Every missing definition was class 1;
ordinary fixtures were complete, the ordinary expanded pool held only 6,066
instances, and the native class-1 pool held 4,566 of 4,999 usable entries. This
isolated the failure to the tree/vegetation constructor rather than selection,
visibility culling, or the ordinary fixture pool.

## Installation and failure behavior

- No client files or PE section headers are rewritten by this patch.
- All original write sites are checked before allocation or mutation.
  The old permanently patched DLL is rejected with a restore instruction.
- Allocate code and writable zeroed pool storage separately. Relocate absolute
  pool/label pointers and relative branches to the actual x86 heap addresses.
- Populate code before installing hooks, read back every write, then let the
  original C++ constructors initialize the relocated arrays after resume.
- Any partial-install failure must terminate the still-suspended child. The
  launchers enforce this; do not use this API on an already running client.
- The remote allocations last until process exit. No live uninstall or pool
  migration is supported. Restart to change installation behavior.
- `BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH=1` disables installation for recovery
  or comparison with the stock client. It does not undo an old DLL patch.
- Custom Linux launch commands that bypass the native helper do not install
  this startup patch. There is deliberately no late `/proc` attachment path.
- The instrument-scale hook follows the same startup-only rule. It does not
  rewrite `game1127.dll` and does not require a database or server packet
  change for the renderer fix.

## Rollout

Restore the client distribution to its pre-draw-distance image before releasing
the updated launcher. Do not distribute the old extra-section DLL with this
runtime patch. The local `C:\games\btnew` and `C:\games\btnew - Copy` clients
were restored to their respective verified backups on 2026-09-29. Their old
patched images remain as `game1127.dll.offline-draw-distance-20260929.bak`.
No launcher release or remote client-distribution rollback has been published
as part of this source change.

## Regeneration and checks

From the repository root, with pefile, capstone and keystone-engine available:

```text
python tools/export_game1127_draw_distance.py ORIGINAL_1127_BACKUP
python tools/test_patch_game1127_runtime.py ORIGINAL_1127_BACKUP
```

The exporter accepts only the hash-gated research baseline and independently
assembles at multiple code/data bases to validate every relocation. It emits
`node-src/native/draw-distance-payload.ts` and
`native/btui-ingame/src/draw_distance_payload.generated.h`. No game binary,
Python interpreter, assembler or external payload file is needed at runtime.

Run the launcher native TypeScript tests and typecheck, and build the
`btui_game_launcher` CMake target. The x86 emulator exercises the gameplay
paths at heap addresses. Real Windows suspended-process smoke tests confirmed
installation and unchanged disk hashes for both local baseline variants;
these smoke tests never resume the game and do not establish in-world stability.
