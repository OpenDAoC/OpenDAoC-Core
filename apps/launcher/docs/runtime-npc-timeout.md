# NPC update timeout

The supported 1.127 client expires normal NPCs after **10,000 milliseconds** without an update. Launcher runtime patches raise this to **30,000 milliseconds**. The client file on disk is unchanged.

## Evidence

Inspected `C:\games\btnew\game1127.dll`, SHA-256 `1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb`.

Ghidra 12.1.4 / REA evidence `ev_441a93be08e4944495a94f9d26d6d682c231d5004b4057658d3e5b191d0c9a87` decompiles `0x00417cd6`:

- Reads current milliseconds through `GetTickCount`.
- Entity type at `+0xda6`: type 2, or type 0 with nonzero `+0x185c`, selects 10,000 ms at `0x00417e16` (`BA 10 27 00 00`, `mov edx,10000`).
- At `0x00417e31`, subtracts last update timestamp (`entity+0x1724`) and removes through `0x00431a09` when elapsed time is strictly greater than the threshold.
- Player/type-4 and special 5,000-ms branches remain unchanged. The separate distance check can still remove an entity sooner.

Replace only the checked instruction with `BA 30 75 00 00` (`mov edx,30000`) in Windows TypeScript, native Windows/Wine helper, and Linux runtime patch paths. The server's 5-second default update interval is unchanged.

## Validation

- `node --experimental-strip-types --test apps/launcher/node-src/native/native.test.ts`: 30 passed, including idempotence and incompatible-byte rejection.
- `node --experimental-strip-types --test apps/launcher/node-src/services/linux-game-patcher.test.ts`: 7 passed.
- `python tools/test_patch_game1127_npc_timeout.py`: 2 passed. Executes actual client instructions in Unicorn: stock expiry at 10,001 ms, patched expiry at 30,001 ms, special and owned paths preserved.
- Win32 Release `btui_game_launcher` CMake target built successfully.
