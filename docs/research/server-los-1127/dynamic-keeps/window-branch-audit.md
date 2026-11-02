# Window probe: verified branches and floating endpoint mismatch

For source feet (651779,346469,4696) and target feet (652112,346386,5027), the two reported server hits map to the 427-triangle `Editable Mesh` under `collidee01 / !collidee_undamaged / collidee / collisionswitch` in `3-15degree-left.nif`. Both intact and damaged meshes share some vertices; the first also appears in the separate `nopick05` mesh. This is not evidence that the valid intact triangle should be removed.

A passive read of PID36624 establishes that native component2 is actually this NIF. The intact root and blocking shape, including every collision ancestor, have collision mode1 (enabled); the damaged root has mode4 (disabled). The blocking native shape is at0x3d47ee04. The component's world transform agrees with the server placement after adding zone origin598016,286720 and reversing native Z. The retained JSON files contain exact pointers, paths and matrices.

Native0x465b4b scans all returned pick records and blocks keep classification4 before the target. Classifier0x466e3b treats nopick ancestry as0; this does not establish that an overlapping nopick triangle cancels a later valid collidee hit. No collision-policy change is justified by these observations alone. Actual client LoS reply and measured player/NPC endpoint positions and eye heights remain necessary to identify the reported discrepancy.

## Native endpoint cause established

The actual client replied clear while the server blocked. Passive snapshot of piper21966 reveals model603 (Pixie) has logical Z5027.853 but visual-root Z5084.853. Entity+0x17e8 is exactly57, matching the difference. Its native Tall44 gives eye35, so the client casts to5119.853 instead of the server5062.

This is the model table's floating offset, not a missing collidee rule or terrain lift. monsters.csv columns32/33 give minimum50, maximum62. NPCCreate0x414300..414344 chooses `minimum + rand() % (maximum-minimum)` and stores the result at entity+0x17e8 (maximum exclusive). Native0x465c0d uses the visual-root coordinates, so this offset participates in LoS. The private client RNG differs between observers; a fully authoritative server needs an explicit deterministic policy for this range rather than pretending it can reproduce every client's private selection. Parent task owns policy and regression replay.

`window-model603-float-evidence.json` retains the formula, addresses, measured values and focused disassembly. Player15571 also reports Tall89/eye71; the previous fixed64 player policy is separately inaccurate for this character. His later moved position should not be substituted into the earlier screenshot ray.

The server now adds the model-table visual offset, using the documented stable
lower midpoint for ascending ranges. The live window fixture clears while the
solid-wall control still blocks. The following merlon case independently exposed
integer player-coordinate truncation; see `merlon-precision-fix.md`. Both fixes
pass the final 128 focused tests and 109 time-trial tests. A fresh manual client
comparison is available in `los-benowyc-window-regression`; the original
completed client reply was clear.
