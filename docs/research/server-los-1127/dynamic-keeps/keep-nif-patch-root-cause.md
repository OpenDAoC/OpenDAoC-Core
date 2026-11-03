# Missing keep NIF patches caused the stationary false clear

The client processes supplemental model patches `_p00` through `_p09` during keep model loading. The original exporter read only the base NIF. This omitted active replacement collision geometry.

A stationary replay captured player/proxy feet (652269,344655,5283.06543), Tall80/eye64, and original fairy feet4696 with float58/Tall44/eye35. The client LoS picker retained blocking hits at distances127.948 and179.969 on `stone04 / !collidee_undamaged / collidee / collisionswitch30103`. `stone04` is absent from the base3smoothconvex NIF but exists in the canonical tiny-mpk-extracted `3smoothconvex_p00.nif` under `__patch_collisionswitch`.

Exporting the patch's replacement collidee produces hits at t0.21340049 and0.30013347 for the measured native endpoint. These agree closely with the captured native hit positions/distances (floating-point transforms differ slightly). Base geometry yields no hits. The canonical server float55 also becomes blocked. The prior measured clear merlon ray remains clear with this replacement for both its nativefloat50 and canonicalfloat55 target.

Native0x460978 calls patch loader0x4867fc. It probes sequential `_p%02d` files up to09 and stops at the first missing archive.0x48670a detects the first `__patch_` node; its suffix selects a comma-delimited target path.0x4864f8 replaces matching named children and adds unmatched children. Explicit patch paths retain patch transforms. Legacy category fallback uses a flag that copies the replaced child's translation and rotation (not scale). Apply these patches to the graph before collision filtering; unioning both base and replacement meshes is incorrect.

`keep-nif-patch-native-evidence.json` retains focused disassembly, hashes and ray results. `falseclear-stationary-endpoints.json` and `falseclear-native-picker-4740.json` contain passive snapshots. No client writes, injected calls, scene edits or restarts were performed. The parent and integration agent own exporter implementation and catalog regeneration.

## Fix and live validation (2026-11-02)

The exporter now applies numbered supplemental patches before selecting collision geometry. All 175 templates / 78 unique pieces from the user's installed `C:\games\btnew - Copy` exported successfully; all 314 referenced mesh files validated, with zero unsupported pieces. Catalog SHA256: `9a11d3b6686e2c7615ba50d4a869d223b386cbdd389d0a2f6674954293fa8935`.

The generated catalog and meshes were installed in the existing collision junction, with a backup at `C:\Temp\blackthorn-los-keeps-before-patch-20261102`. A full immutable snapshot reload completed at 07:15:29 UTC with 92 static zones; the running server and client were not restarted.

Live retained rays: reported wall position blocked; earlier precise merlon ray clear; window clear; solid-wall control blocked. The old rounded merlon ray now also clears because the supplemental patch replaces the old collider rather than unioning it. Its old blocking expectation was removed from the manual seed; the historical minimal triangle test still independently verifies precision handling.

All 129 focused LoS tests pass, including two actual patch triangles reproducing this case. The patch helper's seven synthetic checks pass. Manual scenario: `los-benowyc-wall-patch-regression`.

Fresh stationary proxy comparison after reload completed in 31ms: server=False, client=False. Before reload the same retained endpoints gave server=True, client=False (31ms).
