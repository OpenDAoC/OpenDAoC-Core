# 1.127 instrument scale patch

The production fix is installed at runtime by the launcher startup patchers in
`apps/launcher`; this file documents the offline research builder and its
emulator test only. It must not be used as the distributed client DLL.

`game1127.dll` stores the held-object model in `+0x176c..+0x1778` and passes
the slot index and active weapon mask to the renderer at `0x422630`. The
renderer initializes the scale to `0.9` at `0x422889`, but its active-object
path replaces that value with `1.0` at `0x422936`. The path is selected from
the slot index and active mask; it never reads `DPS_AF` or the inventory
record's instrument subtype.

The patch replaces only the `0.9` initialization. It checks the loaded
`objects.csv` record's packed equipment word and uses `1.0` when it is
`0x0100` (`Stance=0`, `Hand=1`), the client representation used by instruments. All original
weapon-slot indices, active masks, item metadata, and activation behavior are
left unchanged. Other object models retain the native `0.9` initialization.

The input is SHA-256 gated to the inspected 1.127 DLL and is never overwritten:

```text
python tools/patch_game1127_instrument_scale.py game1127.dll game1127.instrument-scale.dll
```

The runtime patch does not change or depend on the server's equipment packet
slot/mask behavior. The server-side packet files are unchanged by this fix;
the existing compatibility behavior remains isolated there, while this patch
corrects the client renderer's scale decision.

The focused test uses Unicorn to execute the new renderer stub with both an
instrument record and a normal weapon record:

```text
python tools/test_patch_game1127_instrument_scale.py game1127.dll
```
