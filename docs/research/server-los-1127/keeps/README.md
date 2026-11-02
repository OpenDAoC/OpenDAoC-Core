# Keep collision asset mapping

Read-only investigation of client game1127.dll and canonical tiny-mpk extracted frontiers tables. No live client, server lifecycle, or production/exporter code was changed.

`keep-asset-mapping.json` contains all35 skin rows and five height columns from the installed client's tables, resolved to117 fr_pieces rows. The tier CSV is indexed by skin+1 internally; each CSV piece value is incremented by1. Clamp component height to4. A tower statusbit2 overrides height to4. Example skin9 wall,height2 resolves piece30 /3wall. Assets reside in `frontiers/nifs/<file>.npk`, containing `<file>.nif`. Raw archives were accessed only with canonical tiny-mpk.

Native0x401544 maps destroyed statusbit0 to state1. Health bands25/50/75 for keeps,35/50/65 for towers yield states2/3/4; these do not select breached collision. Native0x462d88 selects `!collidee_damaged` only for state1 and selects `!collidee_undamaged` otherwise using collision propagation modes1(enabled) and4(excluded). Static collidee geometry remains active. `nopick` ancestry remains excluded. Siege-climb collision also depends on the climbing status flag. Sample3wall loaded successfully with existing NiLib:52 shapes,446 intact-state triangles,702 damaged-state triangles and72 under collidee_static, before a complete collision-policy filter.

Placement is a150-unit lattice rotated by the keep's heading in degrees, with component heading in quarter-turns. Native references0x401d1f/0x46152c/0x461476 establish the castle/piece transform chain. Every component uses the same base ground elevation sampled at the keep center; per-component terrain snapping would be wrong. Keep-model selection is realm independent; realm1..3 (others clamp1) affects textures and realm cake branches. Rendering cake branches are not automatically collision geometry.

0x460b60 discovers doors; it is not the damage-state selector. It finds door001..door009 and stops at the first missing index. IDs are700000000+(keepId&255)*100000+(keepId>>8)*10000+componentId*100+doorNumber. Native door animation progresses from time0 closed to2 seconds open. Removing the entire door when open is an approximation, not exact animated collision.

Retained native loader evidence remains in `../rea-evidence.json` (0x461ad4). `keep-state-disassembly.json` supplies focused state and door discovery disassembly, pinned to the binary SHA256. Existing independently documented source is `play/src/features/game/keep-data.js`, `keeps.js`, `doors.js` and their tests; the mapping JSON distinguishes remaining uncertainties. Remaining full-parity questions include noHpCheck/noDamageCheck flags and exact door animation. The traced .nhd consumers are precipitation visual effects, not proven terrain flattening; see [native NHD evidence](../dynamic-keeps/nhd-follow-up.md). Native 401aea samples and truncates terrain height for the keep base before constructing pieces.

## Reproducible keep export (2026-11-01)

`tools/server-los/KeepExporter.cs` is invoked through the existing offline exporter:

```powershell
dotnet tools/server-los/bin/Release/net10.0/Blackthorn.ServerLos.Export.dll C:/games/btnew --keeps C:/Temp/new-keep-output D:/Projects/blackthorn/zoneeditor/tinympk/bin/Release/net8.0/mpk.dll
python tools/server-los/validate_keep_catalog.py C:/Temp/new-keep-output --report C:/Temp/keep-validation.json
```

All archive extraction uses canonical tiny-mpk. The tested install yielded 175 skin/height templates, 77 distinct decoded pieces and 302 OBJ meshes. Every OBJ passed the actual server mesh loader; all 59 distinct collision doors (116 template entries) have supported closed/open poses. The compact validation and source hashes are retained beside this document. Assets are local client-derived outputs, not committed source files.

The catalog uses local native XYZ transformed to OBJ `(X,Z,Y)/32`. Runtime supplies component placement. Static collider ancestry plus the selected intact/damaged branch is exported separately from doors and optional climbing collision. The `collisionswitch` container and visible realm decorations do not qualify geometry as collision. Actual door names are exactly `door001` through `door009`; short visible-part names such as `door1` are not door IDs. Doors with state-dependent ancestry are explicitly unsupported rather than silently assigned to both states. Current decoded doors have state-independent ancestry and apply to both states.

Door poses use native clamped animation clocks at 0 and 2 seconds. Exact keys and provably constant between-key intervals are supported. Constant tracks on static collision are verified across every key; varying static animation, unknown controllers or unresolved interpolation are rejected. Unsupported templates remain explicitly marked in the complete inventory; they cannot masquerade as empty geometry. This is an asset support contract, not a claim of full live-client parity.

Each door also exports a conservative swept bound: propagate a vertex-enclosing sphere through every ancestor, allowing all rotation angles and bounding translation/scale key values plus Hermite tangent terms. Unknown TBC translation/scale is rejected. The bounds are intentionally broader than the endpoint mesh AABBs; they support conservative handling during transitions. The validator checks every exported endpoint vertex against this bound and records all mesh hashes.

The native follow-up in `../dynamic-keeps/nhd-follow-up.md` identifies the traced `.nhd` consumers as precipitation masking and rain-splash surface queries; the earlier terrain-flattening hypothesis was unsupported. Keep-center base elevation is the integer terrain height sampled by `401aea` before component construction, not database Keep.Z. The runtime uses packet-equivalent climbing and damage rules. No live client test of the complete keep catalog has yet been claimed.

`--keep-self-test` runs nine synthetic checks covering triangle strips (including degenerate entries and winding), invalid indices, unsupported payload rejection, exact/constant animation samples and rejection of varying static tracks. All nine passed after a clean successful exporter build. An actual-source census found 3,652 triangle-bearing NIF nodes across the 77 pieces, all `NiTriShapeData`; the strip branch is covered synthetically and was not exercised by this client keep catalog.
