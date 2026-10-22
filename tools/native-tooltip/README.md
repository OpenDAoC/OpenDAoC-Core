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

The x86 payload retains its tested fixed address, 0x02480000. Allocation failure,
unexpected original hook bytes, or failed write verification abort startup. The
launcher terminates the suspended child on failure. Code is RX, constants R, and
mutable data RW after installation. This patch does not attach to running games.

Validation:

- `python -m unittest discover -s tools -p test_patch_game1127_tooltips.py -v`
- Run `_tmp/native-tooltip-build/runtime_test.exe` with the absolute path to a
  compatible original client. It creates and terminates suspended processes;
  no game code executes.
- In `apps/launcher`, run Node tests `node-src/native/tooltip-patch.test.ts`,
  `draw-distance-patch.test.ts`, and `native.test.ts`, and the Node TypeScript check.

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
