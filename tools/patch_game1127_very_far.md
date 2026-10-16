# Very Far terrain clipping (DAoC 1.127)

**Superseded by launcher runtime installation (2026-09-29).** The offline DLL
experiment was reported to break things. `apps/launcher` now applies the same
draw-distance hooks to a suspended process using allocated code/pools, without
changing the DLL on disk. See `apps/launcher/docs/runtime-draw-distance.md` for
startup-only constraints, baseline requirements, tests and rollout status.
The local DLLs in both `btnew` and `btnew - Copy` have been restored to their
verified pre-patch backups. Everything below describes the historical offline
experiment; the Python builder is retained as the audited payload generator.

**Current options:** Near 8,000; Medium 12,000; Far 20,000; Very Far 50,000;
Extreme 100,000. Both login and in-game menus contain the five options, and
saved indices 3/4 select Very Far/Extreme respectively. Very Far loads terrain
within seven tiles and retains eight; Extreme loads terrain within thirteen
and retains fourteen. During active streaming, an idle-aware 16 ms scheduler
admits two distant terrain builds and one fixture addition per game-thread
slice. Fixture removals remain synchronous while their old cell definitions
are valid. Fixture-map residency is committed only after the native job
consumer runs; dropped jobs and partial constructor failures remain retryable
without duplicating instances already created. Both the ordinary fixture pool
and the separate class-1 tree/vegetation pool are relocated to 32,768 entries.
The native nearby
5-by-5 terrain and fixture window still loads first. Distant fixture additions
wait for terrain completion because their native jobs consume updates that are
needed to make floor textures resident. Stale terrain is torn down immediately
by the native path; deferring this work lets capital-region scene pointers
survive past their resource lifetime and crash the shutdown traversal at
`0x581a25`. The capital-reset object's cleanup loop keeps its native 50-slot
bound because extended entries can hold state sentinels (the diagnosed crash
reached slot 53 with value 2). Other callers now validate the expanded slot
bound, live-record flag, and reject low sentinel values before dereferencing a
terrain-object pointer. Once streaming
settles, the selector returns to its stock one-second interval. Work remains
nearest-first, and camera/fog easing is capped to completed terrain coverage.
All 23 checks pass, including both fixture-instance pools, active/idle timing,
both new options, persistence, movement, teleportation, capital-transition
teardown, edge clipping, and per-slice work limits.
Built `game1127.extreme-test.dll`, SHA-256
`485a20ce2647a7b599d0e667497ab6f3c35e4eebc560db44617716dbbedf1906`.
After the user closed the client, updated `game1127.fixtures-test.dll`, verified
its hash and reopened it. The earlier working build is preserved as
`game1127.fixtures-test.before-extreme.bak`. The normal `game1127.dll` is unchanged.
Earlier build descriptions below are historical.

**Latest fixture-distance candidate:** `C:\games\btnew\game1127.fixtures-test.dll`,
SHA-256 `eb8eec5ebf6525decc3669c48f325b862059df33bfa69ca652a9f42a4da02d6a`.
The original 5,000-entry fixture-instance pool is relocated and expanded to
32,768 entries, with its allocation bounds, getters, origin-shift traversal,
cleanup, constructors and destructors updated at 36 audited operand sites.
The adjacent 1,000-entry model cache is preserved. Fixture jobs now follow
resident terrain within the selected radius, with additions ordered near-first.
All 18 tests pass, including allocation beyond 5,000, exhaustion, high-index
getters, lifetimes, movement, teleportation, queue bounds and Windows loading.
Raw searches found no unaccounted references to the relocated field addresses.
The previous running build had 8,580 fixture records across 447 resident tiles,
which demonstrates why simply widening the old pool's loading window failed.
The separate fixture candidate was launched after the user closed the game;
visual correctness, memory use and live stability remain to be verified.
All descriptions below refer to earlier builds.

**Latest retry:** Windows SEC_IMAGE validation now passes, and all 16 tests
pass. Built `C:\games\btnew\game1127.smooth-test.dll` (SHA-256
`fa7058ed2020fa09d3c3183ab5e177d999c160731d80ced681f7c185a32298f2`)
and started its separate test launcher. In-game terrain/fixture validation is
still pending; the normal `game1127.dll` remains the original client.
The Application Control failure described below is historical.

**Latest development: smoother loading candidate, separate test build.** The user
identified popping and visible terrain edges as the main issue. Loading now
visits concentric tile rings, ensures the nearby 5-by-5 window first, and limits
new distant terrain to 32 tiles per selector update. Fixtures retain their own
nearby window. The camera/fog range stays inside completed terrain rings (with
a 1,024-unit margin) and increases by at most 256 units per environment update
toward the ready distance, up to 100,000. Shorter coverage takes effect immediately.

Fifteen checks pass, including movement, teleportation, loading convergence,
fixture transitions, and verification that no missing tile lies within the
reported ready distance. The sixteenth check, Windows SEC_IMAGE loading, failed
with error 4551: Application Control blocked the file. Code Integrity events
3033/3077 reported Enterprise signing requirements for policy
`{0283ac0f-fff1-49ae-ada1-8a933130cad6}`. This is not a successful loader test and
has not been bypassed. An approved signing/policy workflow is required before
live validation. The candidate is saved in
`_tmp/very-far/game1127.smooth.candidate.bin`; the installed client is untouched.

**Current installation: original client restored.** After the user reported that
the experiment still worked poorly, `game1127.dll` was restored to the original
SHA-256 `1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb`.
The saved `[performance] item1` was set to `0` (Far). A running client still
uses its already-mapped binary until restarted and may rewrite preferences on
exit. The later fixture-window candidate was not installed as the normal client
or verified in-game. All experimental builds and source are retained for research.
The installation descriptions below are historical.

**ROLLED BACK after an in-game crash, 27 September 2026.** The currently installed
client is the previous camera-only build, SHA-256
`a4241c84e4e3af7f16c497b30c455fd8e3d16ebae8a5bdc07df98e5b3ff16534`.
The terrain-extension implementation below is experimental and is not safe to
reinstall on the strength of its emulator tests.

The 13:52 crash dump reports access violation `0xc0000005` at address `0x1`.
Its stack includes `0x6a257a` (renderer virtual-call return), `0x68d3f5`, and
`0x57faff` in terrain texture binding. The latter path loads a texture pointer
from `0x2459f60 + tileIndex * 4`. This array has a native constructor count of
50 and was omitted from the pool expansion. In the dump, index 308 in that
unexpanded address range contains the bad texture pointer `0x2b350040` passed
to the renderer. This is strong evidence of an out-of-bounds texture lookup;
further runtime validation is required before another installation.
The failed binary is preserved as `C:\games\btnew\game1127.dll.terrain-crash.bak`.

**Corrected candidate:** `game1127.terrain-test.dll`, SHA-256
`a1a29d499dcff5e98e3d45be300a88522b60ffe6ab1d11fcb29dbd63499f218d`.
This includes the thirteenth pool at `0x2459f60`, all texture binding references,
its constructor/destructor counts, and the separate texture reset loop at
`0x57a56f`. The two-element array ending at `0x2459f60` keeps its original bound.
Fifteen tests pass, including the exact crashed binding path with a poisoned old
address at slot 308 and reset coverage through the final slot. A separate client
was launched for in-game validation before replacing the normal client.

That candidate entered the world without the previous crash, with 432 resident
tiles and a verified 100,000 camera plane. However, nearby fixtures failed to
load while 4,920 fixture slots were occupied: the enlarged terrain footprint
also requested fixtures and exhausted the native approximately 5,000-slot pool.

The next candidate, `game1127.terrain-test2.dll`, SHA-256
`44a98af73bb540c4ce313cebffe74d1f3779a10b0df6a634826b8527e8592f0a`, separates the
fixture window from terrain residency. A resettable bitmap emits fixture jobs
only for the native 5-by-5 nearby window and removes fixtures leaving that window.
Movement generates new fixture jobs even when the corresponding terrain tile is
already resident. Distant terrain remains loaded; fixture range is not expanded.
The selector tests now verify these independent create/remove job sets through
movement, teleportation, world edges and clip-mode changes. All 15 checks pass.

`patch_game1127_very_far.py` produces a separate, version-checked client binary.
It adds **Very Far** to both the in-game Terrain Clip Plane combo and the
login-screen clip options. Near (8,000), Medium (12,000), and Far (20,000) retain
their values. Very Far sets the terrain cap to **100,000 game units**.

Very Far now sets eligible outdoor environments to a 100,000-unit camera range,
instead of multiplying their original range (which previously yielded 80,000 in
a 16,000-unit scene). Fog density is unchanged. Dungeon (zone type 2), underwater,
missing-region, zero and negative ranges retain native behavior.
Figure/NPC/player clipping is unchanged.

The terrain extension increases the load radius from two to thirteen 8,192-unit
tiles in each axis: 27 by 27 tiles instead of 5 by 5. It expands thirteen backing
arrays, the residency records and loading queues to 842 slots, including the
null slot and one-tile retention ring. Tile-map IDs are widened to 16 bits;
queue entries use an explicit presence flag so IDs 256, 512 and 768 cannot
silently become zero. Array construction, cleanup, destruction and origin-shift
paths use the expanded storage. Near, Medium and Far retain the native radii.

**Validation limit:** native selection, movement, cleanup and queue paths have
been executed in an x86 emulator with mesh/file operations substituted. Actual
rendering, frame rate, memory use and zone transitions still need in-game
validation after starting the new binary. The wider footprint can request up
to 729 terrain tiles, versus 25 previously.

## Supported input and build

Input: `C:\games\btnew\game1127.dll`, inspected 27 September 2026.

- Original SHA-256: `1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb`
- Rolled-back terrain-extension SHA-256: `c233545cc94d4292ef70fe83f0a1351e43569d7d199eb9419aef9e8ba2e4b221`
- Previous camera-only SHA-256: `a4241c84e4e3af7f16c497b30c455fd8e3d16ebae8a5bdc07df98e5b3ff16534`
- Python dependencies: `pefile`, `keystone-engine`; tests also need `unicorn`.

```powershell
python tools/patch_game1127_very_far.py C:/games/btnew/game1127.dll.pre-very-far.bak C:/games/btnew/game1127.very-far.dll
python tools/test_patch_game1127_terrain.py C:/games/btnew/game1127.dll.pre-very-far.bak
```

The input is never modified. Output creation refuses to overwrite an existing
file. Different hashes, already-patched inputs, unexpected overlays, relocation
tables or occupied section headers are rejected. The image's entry point and
existing patches (including `.btui` and `.btrot`) are preserved. A new executable,
read-only `.btclip` section contains the additional code, strings and enum table.
A separate writable, non-executable `.btterr` section holds the expanded arrays.

Keep the original binary as `game1127.dll.pre-very-far.bak` when installing the
new file at `game1127.dll`. Restart the client, then choose **Options → Terrain
Clip Plane → Very Far**. The launcher may replace locally modified client files
when updating or repairing the installation. This is a local client change;
no shared client distribution or launcher manifest has been published.
The previous camera-only 100k binary is preserved locally as
`C:\games\btnew\game1127.dll.camera-only-100k.bak`.

To roll back with the client closed, preserve the patched binary separately
and restore the backup to `game1127.dll`. First select Far and save if possible:
an unpatched client does not recognize saved Very Far index 3.

## Inspected native paths

All addresses are preferred VAs, fixed image base `0x400000`.

| Address | Change / evidence |
| --- | --- |
| `0x4516b6` | Terrain setter: UI indices 0/1/2 → 8,000/12,000/20,000; add 3 → 100,000 |
| `0x4516e2` | Terrain getter: add 100,000 → UI index 3 |
| `0x534f9f` | After appending Far to terrain combo `[esi+0xd4]`, append Very Far |
| `0x534030` | Confirms `[object+0xd4]` comes from control 1006 (Terrain Clip Plane) |
| `0x4519f3` | Save index 3 as 3, instead of the old `2 - index` giving -1 |
| `0x997444` | Redirect the persisted option table; append a fourth entry and terminator |
| `0x410065` | Existing config loader resolves stored table index into the terrain UI index |
| `0x55e80b` | Append Very Far to login-screen options vector, preserving temporary string cleanup |
| `0x48e505` | Set eligible outdoor range to 100,000 before native clipping/weather output |
| `0x57d933` | Conditional 13-tile loading / 14-tile retention radius and expanded records |
| `0x5800a8` / `0x5800cc` | 16-bit tile lookup and expanded free-slot search |
| `0x48ff98`–`0x4900c5` | Expanded pending queue and added/removed tile job buffers |

Additional fixture-streaming sites are `0x496fee`, where a zero result from
either instance constructor leaves the tile retryable; `0x4a5ec7`, `0x4a6e5d`,
and `0x4a6f0f`, which allocate and traverse the relocated class-1 tree pool; and
`0x797a0a` / `0x79ac34`, which construct and destroy that expanded array.

Persisted `[performance] item1` values remain 0 = Far, 1 = Medium, 2 = Near;
3 = Very Far is new. In-game UI ordering remains Near, Medium, Far, Very Far.

## Validation

Twenty-three tests cover the patched x86 paths and the Windows image loader:

- Valid PE/checksum, deterministic output, unchanged original section bytes
  outside the reported modifications.
- Rejection of unknown and already-patched input binaries.
- All four setters/getters, invalid input behavior, stack and callee-saved registers.
- In-game native combo calls append Far then Very Far to the terrain control.
- Login-screen string construction, append, destruction and exception-cleanup state.
- All four choices round-trip through the native save mapping, config table
  loader and terrain setter; file I/O is substituted in the emulator.
- Eligible outdoor ranges become 100,000 only for Very Far.
- Dungeon, underwater, missing-region, zero and negative ranges retain native behavior.
- 16-bit tile IDs, including 256/512, the final slot and pool exhaustion.
- Native selector loads 729 tiles, reuses stationary tiles, handles movement,
  teleports, world-grid edges and switching between Very Far and legacy modes.
- Native queue enqueues and drains 842 entries without truncating presence flags.
- Expanded constructor/destructor argument thunks pass the right count and base.
- The separate class-1 tree pool allocates beyond 5,000, reports exhaustion at
  its expanded boundary, and preserves both adjacent native arrays.
- Windows accepts the executable through `CreateFileMappingW(SEC_IMAGE)` without
  executing it. The initial terrain build left an unmapped virtual gap between
  `.btclip` and `.btterr`, which caused error 193. The code section's virtual size
  now spans its reserved space, keeping the section layout contiguous.

The operand manifest was also compared against every byte offset in all original
PE sections: no additional candidate references to the relocated pool ranges
were found. Two unrelated one-past-end comparisons are deliberately preserved.

Native UI/string helper calling conventions were checked against disassembly;
these helper calls are substituted in the emulator. This does not constitute
an in-game rendering or performance test. After restarting, verify both menus,
selection persistence, the same outdoor scene, weather transitions and frame
rate. Extra terrain rendering may increase CPU/GPU work; streaming and other
engine limits still apply.

## Historical investigation of the camera-only build (27 September 2026)

Read-only memory inspection of process 13948, running the patched
`C:\games\btnew\game1127.dll`, confirmed the installed SHA-256 above and:

| Observation | Value |
| --- | --- |
| Selected terrain cap, `0x999018` | 100,000 |
| Base environment range, `0xf559d4` | 16,000 |
| Resulting range, `0x99ea74` | 80,000 |
| All four camera wrappers, globals `0x1494614` through `0x1494620`, field `+0x18` | 80,000 |
| Actual NiCamera, global `0x167be5c`, far field `+0x13c` | 80,000 |
| Renderer state near / far / difference | 10 / 80,000 / 79,990 |
| Fog depth factor | approximately 0.6 |

The setting persisted and the restarted process is using it. The environment
scaling makes 100,000 a maximum, not the actual range in every scene.

Native fog setup at `0x6aaa50` computes a fog interval using the renderer state:
`depthDistance = (far - near) * fogDepth`,
`fogStart = far - depthDistance`, and
`fogEnd = far + depthDistance * extra`.
Here `extra` is zero, giving approximately 32,006 to 80,000. This reduces distant
contrast, but does not establish a hard 40,000–50,000 camera clip.

Terrain has an independent fixed tile selector at `0x57d933`:

- Coordinates are divided into 8,192-unit tiles (`0x57d948`).
- Resident records at `0xf8d410` have a 24-byte stride and 49 slots; the loop
  terminates when its coordinate-field pointer reaches `0xf8d8b0`.
- Tile offsets of at most two in each axis keep the primary terrain node
  enabled (`0x57d9bf`, `0x57d9e9`). An offset of three hides that node
  (`0x57da01`); larger offsets enter the record cleanup path (`0x57da1a`).
- Requests for additional tiles iterate only player tile minus two through
  plus two in each axis (`0x57dad4`–`0x57dba3`), a 5-by-5 footprint whose total
  width is 40,960 units. This width is not a radial viewing distance.
- This selection path does not consult the new camera cap. Read-only scene
  inspection also found resident terrain nodes explicitly marked culled.

Thus increasing the camera plane alone cannot deliver the requested terrain
range. The exact reported visual cutoff was not measured: the captured current
view faced the ground, and distant terrain/objects can use other scene nodes.
Do not interpret the tile footprint as proof of an exact 40,000–50,000 radial
cutoff for every geometry type.

A complete implementation must extend terrain loading, residency and selection
together, audit associated fixed-size arrays and update buffers, then validate
in-game across tile/zone boundaries. Merely increasing the tile loop radius can
exceed the existing capacities. The current emulator tests cover the option and
camera/environment hooks, not these terrain paths. No additional binary change
was installed during this investigation.
