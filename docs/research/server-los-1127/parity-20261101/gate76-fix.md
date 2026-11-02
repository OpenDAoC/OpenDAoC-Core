# Gate76 collision branch correction

After terrain grounding, gate76 still returned server blocked/client clear.
A fresh client reproduction verified the endpoints again: source feet2551,
target feet2957.65625, both eye offsets60. The only ray hits were triangles
232391,232396,233238 in the old zone000 export. All belonged to visible shapes
Line03:0 and Line03:7 under `visible -> collisionswitch`; none belonged to the
gate's dedicated `collidee` shape.

The exporter classified any ancestor starting with `collision` as collision
geometry. This incorrectly classified the routing container `collisionswitch`
and made every visible descendant qualify alongside the real collider.

Native outdoor preparation0x57e10e invokes recursive node configuration0x482ba7.
The collisionswitch handler disables collision propagation on its direct children;
recursive processing enables the `collidee` branch. NiPick skips disabled mode4.
See `native-collision-branch-evidence.json` for binary identity and disassembly.

The outdoor exporter now excludes `collisionswitch` as a collider qualifier.
No fixture name, ID, coordinate or triangle index is special-cased in production
selection. Indoor export policy is unchanged pending its separate native-state
verification. The gate's entire1586-triangle dedicated collider is retained
byte-for-byte at triangle-coordinate level;1966 render triangles are excluded.

Validation:

- Exporter builds with zero warnings/errors; zones0 and1 export successfully.
- Actual-provider recomputation matches398/400 retained client replies, with no
  new mismatches. The two remaining cases are19/47 and50/76. This is an offline
  recomputation, not a fresh400-case client run.
- `gate-export-regression.json` proves that the dedicated collider is unchanged,
  the corrected endpoint ray is clear, and a control ray through that collider
  still blocks. Reproduce with `python tools/server-los/check_gate_export.py`.
- Door meshes and grounding assets are byte-identical to the prior installation.
  Indoor meshes are unchanged. Zone0 static triangles233360→159046; zone1
  202178→165620, because the general rule removes redundant visible branches
  across outdoor fixtures with dedicated collision geometry.
- Corrected outdoor assets were installed and atomically reloaded in
  `server-los-3d`; no server restart or main-environment changes were needed.
- Two fresh native-client comparisons after reload both returned server clear /
  client clear, following the reproduced server blocked / client clear baseline.
  Each used fresh NPC IDs; the second waited more than30seconds after reset.
  Native endpoints still matched feet2551/2957.65625 with eye offsets60.
  `gate76-live-confirmation.json` retains the three actual replies, endpoint IDs,
  asset hashes and conditions. This is targeted validation, not a fresh400-case run.

The saved native endpoints and exact old hits are in
`native-endpoints-gate76-grounded-server.json`, `gate76-corrected-ray-hits.json`,
and `gate-shape-map.json`. Fresh client confirmations are recorded separately.
