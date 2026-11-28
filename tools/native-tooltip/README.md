# Native item tooltip runtime patch

The supported integration is now the launcher startup patch. Both the Windows
Node adapter and the native Windows/Wine helper install it before ResumeThread.
No client file or PE header is changed by either runtime implementation.

`payload.cpp`, `item.h`, and `price_protocol.h` are the canonical payload
sources. Run `tools\native-tooltip\build-runtime.cmd` from a Windows checkout
with Python/pefile and Visual Studio 2022 Build Tools installed. This builds the
payload, regenerates both launcher payload files, and builds a native launcher
helper and the suspended-client integration test in `_tmp/native-tooltip-build`.
Normal launcher builds consume the checked-in generated files and need no Python.
After regeneration, run `npx prettier --write node-src/native/tooltip-payload.ts`
from `apps/launcher` to apply the launcher's required TypeScript formatting.

The x86 payload is linked at the fixed address `0x04000000`. The original
`0x02480000` address is immediately after the client image: Wine 9.0 in a 64-bit
prefix commits a `PAGE_NOACCESS` page there, causing `VirtualAllocEx` error 487.
Rebuilding at the separate address avoids that reproduced startup failure; the
native integration test also occupies the old address on Windows as a regression
check. All payload references and hook jumps are regenerated together.
Allocation failure,
unexpected original hook bytes, or failed write verification abort startup. The
launcher terminates the suspended child on failure. Code is RX, constants R, and
mutable data RW after installation. This patch does not attach to running games.

Validation:

- `python -m unittest discover -s tools -p test_patch_game1127_tooltips.py -v`
- Run `_tmp/native-tooltip-build/runtime_test.exe` with the absolute path to a
  compatible original client. It creates and terminates suspended processes;
  no game code executes.
- Run `_tmp/native-tooltip-build/diagnostics_test.exe` to inject failures at
  every installation stage, including preservation of the original Win32 error.
- In `apps/launcher`, run Node tests `node-src/native/tooltip-patch.test.ts`,
  `draw-distance-patch.test.ts`, and `native.test.ts`, and the Node TypeScript check.

The `Launcher native bridge` workflow also runs the suspended-process test under
Wine with 32-bit support in both 32-bit and 64-bit prefixes. `startup_fixture.py`
builds an import-free synthetic PE
containing only the hook signatures and matching the client's image reservation
size. This checks injection and rejection paths without a client download or game
execution; it does not validate gameplay or every Wine/prefix configuration.

## Linux startup diagnostics

The native helper writes `Native tooltip patch:` diagnostics to stderr, which
the Linux launcher records in `launcher.log` and includes in early-exit errors.
The first line records the Wine version (or Windows) and helper bitness.
Failures record the stage, address, requested size, Win32 error, transferred byte
count, and `VirtualQueryEx` region/allocation base, size, state, protection, and
type. Win32 errors are captured before diagnostic calls can overwrite them.

- `validate-hook` with expected/actual bytes means the loaded client differs
  from the required baseline. A read failure instead reports its Win32 error.
- `VirtualAllocEx-fixed-base` identifies a reservation failure at `0x04000000`;
  the region state and allocation base distinguish occupied memory from a free
  region. The payload cannot safely be moved without rebuilding its references,
  so the launcher skips the patch (stock tooltips) and still starts the game.
  Windows on ARM x86 emulation (Parallels on Apple Silicon) can hold this
  address and fails with Win32 error 487.
- `WriteProcessMemory` / `verify-write`, `protect-section`, `unprotect-hook`,
  `restore-hook`, and `flush-payload` / `flush-hook` identify the specific failed
  installation operation. Byte mismatches show at most 16 bytes starting at the
  first difference, including its offset.

Startup still terminates the suspended child on any failure. Do not infer an
incompatible DLL from a memory API failure, or bypass these checks to resume a
partially installed patch. These diagnostics contain no launch credentials.

## Transition from the development DLL patch

Ship/rebuild the updated launcher before reverting the development tooltip DLL.
The old on-disk tooltip patch is deliberately rejected rather than patched twice.
For this development machine, the original tooltip baseline is
`C:\games\btnew\game1127.pre-native-tooltips.3dd78dbb8be0.dll`, SHA256
`3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833`.
Keep a backup of the currently installed DLL before restoring that exact baseline.
The baseline preserves the pre-existing client modifications; unrelated DLL
patches must not be removed using another game's or version's binary.

The old `patch_game1127_tooltips.py` installer remains a development/test tool,
not a launcher dependency. The server's existing BTItemInfo3 companion is still
required for prices, descriptions, and magical stats. No server protocol change
is introduced by this migration. Linux custom commands that bypass the native
suspended-process helper do not gain this startup patch.

Item comparison panels and Shift-hover pinning are not included. Native item
colours, descriptions, stats, prices, and the compact tooltip layout remain.
