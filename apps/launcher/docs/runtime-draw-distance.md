# Runtime draw distance (client 1.127)

The launcher installs the extended terrain and fixture patch in the child
process **before its first thread resumes**, alongside the nameplate-table
startup patch. The Windows Electron launcher and the native Windows/Wine
helper consume payloads generated from the same audited x86 builder.

The client menus expose Near 8k, Medium 12k, Far 20k, Very Far 50k and Extreme
100k. This includes terrain/texture pool expansion, a 32,768-entry fixture
pool, near-first streaming, and camera/fog readiness limits. Fixtures use the
selected range too, but each update emits at most 32 additions and 32 removals,
with additions nearest-first. A teleport therefore loads the full
nearby-to-distant fixture set progressively instead of enqueueing the whole
extended footprint in one burst. This gameplay behavior is the same
experimental logic as the previous DLL build: moving
installation into memory does not establish that every reported gameplay
problem has been fixed.

## Installation and failure behavior

- No client files or PE section headers are rewritten by this patch.
- All 285 original write sites are checked before allocation or mutation.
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
