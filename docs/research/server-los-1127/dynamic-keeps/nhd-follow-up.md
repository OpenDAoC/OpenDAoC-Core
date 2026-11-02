# Native NHD follow-up (read-only)

Binary: `C:/games/btnew/game1127.dll`, analyzed with the existing local `play/scripts/real-client/re/dll.py` helper. Disassembly excerpts beside this note retain exact instruction addresses; some excerpts begin within the preceding instruction, so only the explicitly identified instruction ranges below are evidence.

- `4609aa..4609c1`: template loader calls `485bce` with global manager `*C92EF4`; successful index is stored at template `+48`, otherwise -1.
- `485bce..485d58`: file signature is NHD, version ushort 1, ushort name length/name, ushort spacing at record+4, four **integer** bounds at +8/+C/+10/+14, and a short sample array at +18. Allocation/read size is `(endX-startX)*(endY-startY)*2`. Earlier float-field speculation is incorrect.
- `48598f..485aa4`: sampling applies spacing and scale, checks local XY bounds, converts XY/spacing to integer cell indices, and reads **signed** short sample (`movsx`, 485a77). Out-of-bounds sentinel is 0xC51C4000. This is nearest-cell sampling, not bilinear interpolation.
- `46317e..4631fb`: validates keep/component indices, gets selected template+48 and invokes that sampler with scale 1.
- `589d1a..589d73`: inverse-transforms a world point using the component scene transform, samples local XY, compares local Z to NHD and clears a byte mask when applicable. It does not modify point Z in this block. The downstream mask consumer has not been identified, so this alone does not establish a terrain-collision modification.
- `58ac8c..58ace2`: another caller inverse-transforms a point, samples NHD, then when the local-Z predicate passes updates a returned height candidate using component-world-Z minus sample. Thus NHD participates in ground/surface queries as well as the byte-mask path.

Unresolved: direct LoS picker dependence, whether any generated static terrain collision triangles are suppressed by the byte mask, and the complete lifecycle ordering between keep-center base-height sampling and NHD component registration. Do not claim exact native NHD terrain parity from the implemented static terrain plus keep meshes. No runtime/source changes were made during this investigation.

## Consumer classification resolved

A direct E8 call-target scan identifies only two callers of byte-mask helper `58999b`: `58c7e6` and `597fc8`. Their consumers copy or zero 16-byte per-point colour values (`58c832..58c87f`, `598038..59808c`) and animate/recycle falling particles. This supports precipitation visibility, not terrain triangle deletion.

The other sampler caller is inside `58aab1`. Its only direct caller is `58a2fd`, which creates three-vertex splash geometry and updates alpha/age slots. Existing independently annotated source `D:/Projects/blackthorn/play/src/features/game/waterfx.js` lines 3-13 identifies these exact addresses as rain splashes: ground from `57b866` is adjusted to roofs by `58aab1`.

Conclusion: the traced NHD paths support precipitation masking and rain-splash surface placement. There is **no evidence here of terrain flattening, physical terrain triangle removal, or direct LoS dependence**. Treat the earlier terrain-flattening hypothesis as unsupported. The scan establishes direct-call users; it is not a proof against every possible indirect caller. Parent independently confirmed keep-center floor sampling in `401aea` precedes component construction.
