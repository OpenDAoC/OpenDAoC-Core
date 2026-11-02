# NPC model eye heights

`export_model_heights.py <evidence-directory> <new-output.json>` converts an already canonical tiny-mpk extracted `monsters.csv`. It verifies the payload SHA-256 against `evidence.json`; it does not open archives. Duplicate source rows are collapsed only when the complete `(Tall, FloatMin, FloatMax)` tuple agrees. Conflicting tuples are fatal. The candidate contains 2246 model IDs, maximum Tall600, model920 Tall75. Source archive and entry hashes are retained.

Install as `model-heights.json` beside zone manifests. Startup/admin loading publishes geometry and heights together only after validation. Missing optional heights log a cold-path warning and use64; malformed assets reject the entire reload and retain the previous snapshot. Positive signed-short Tall values are indexed by `Model & 0x3fff`. NPC eye offset is `(Tall * Size / 50) * 4 / 5` with integer truncation at each stage. Unknown/zero heights, zero sizes and scaled values outside signed-short range use64. Player eye policy remains64 pending native verification.

Evidence: client model920 at Size50 has Tall75 and actual eye offset60, independently read from live figures in the parity run. Native model-height loading is0x411b81; endpoint calculation is in the retained LoS REA evidence. This corrects height offsets only: runtime client grounding and visual positions can differ from server positions and remain separate parity limitations. No client-supplied values are used at runtime.

Generated at `artifacts/model-heights-candidate/model-heights.json` and installed into the task environment's `Debug/collision/model-heights.json` after preserving the original 400 comparisons. Asset SHA-256: `a761d086e5ba8d653299b19f491e0b696685cc12cf7869662a9ce458ac84729a`.

## Model visual float offsets

Version 1 additionally accepts optional `FloatMin` and `FloatMax` integer fields from zero-based monsters.csv columns 32 and 33 (both named `height`). Both absent means zero for backward compatibility; one missing, noninteger values, inverted bounds, or values outside signed-short range reject the asset. Duplicate model IDs in runtime JSON remain invalid. The source includes fixed negative offsets down to -14, positive fixed offsets up to 150, and half-open ranges such as 50..62; fixed values must not be discarded as invalid heights.

Native NPC creation uses zero when the maximum is zero. Otherwise it chooses a private per-spawn integer offset: equal bounds use the fixed value; otherwise the observed ascending range uses `min + rand() % (max - min)`, excluding max. Server `VisualOffset(model)` preserves that zero-maximum rule and precomputes the stable lower midpoint `min + (max - min - 1) / 2` for ascending bounds, or min for equal bounds. This visual translation is not scaled by NPC Size. Lookup is allocation-free and masks model flags as for Tall. Players do not use this NPC offset.

Piper fairy model603 has Tall40, FloatMin50, FloatMax62. At Size55 its eye height is35 and the server's stable visual offset is55. Native observed offset57 is one legitimate randomized value. Exact parity with every client's independently randomized visual position is impossible under this deterministic policy; this change does not claim it.

Candidate exported without archive access from `D:/Projects/blackthorn/artifacts/server-los-model-height-evidence` to `C:/Temp/blackthorn-los-model-float-final-20261101/model-heights.json`. SHA-256: `c763f8e7408661c911ac540e4238a0c814ecdfa4f81c3bdf13375ab0a473b0ee`. The parent installed this candidate in server-los-3d and restarted the environment with the updated endpoint code.
