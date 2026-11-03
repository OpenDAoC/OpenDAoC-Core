# Old Thidranki central keep false clear — 2026-11-03

The screenshot discrepancy is reproduced against game-live's installed zone299 mesh. The exporter put the static central keep 1,104 world units below its actual client placement.

## Evidence

- Production release observed: 0.31.59, commit 4e28bc62066077eee877e4a0c924b992458c12f8.
- Screenshot source: region238 (549470,621209,4468); target (551059,618995,4405). Explicit eye ray: source Z4532, target Z4469.
- Read-only client PID17900 snapshot after the user returned: player feet (549470,621209,4468.25); scene origin (524288,589824).
- Static model: fixture414, nfrontkeep2.nif. Native root Fixture0206-00038 is at local (25344,30107,-4432), i.e. world (549632,619931,4432). The loaded model rotation corresponds to the CSV's 100-radian axis-angle; rotation was investigated and is not the cause.
- Exporter DAT-only sector settings: scalefactor8, offsetfactor48. CSV sector settings: scalefactor8, offsetfactor64.
- At terrain pixel (99,117), DAT image values are terrain2 and offset69: old 2*8+69*48=3328; native 2*8+69*64=4432.
- Four native height samples (global terrain grid): (2147,2421)=4432; (2147,2422)=4432; (2146,2426)=4480; (2147,2426)=4448. All match the corrected grounding asset exactly.
- DAT archive differences between the running installation and original generation were investigated. Regenerating from the current client with the old routing still misses; the archive difference does not explain this ray.

## Native loading rule

Client SHA256: 1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb.
REA/Ghidra function455093 loads terrain images from DAT, then checks CSV for sector.dat and uses that metadata when present. Its offsetfactor read references string9419e0 at455a24. CSV settings apply to DAT images.

REA evidence: ev_5457cdf4e6106ea9ea14bbfbb5abd8b59621c37115e7b2ff1d7ce1db52b617c8 (fixture string); ev_4b466fedbabbf1dc4a39f72ef6ff15d9fffbe354cd21ddf174c90d6b6285a5e7 (fixture construction). Full terrain-loading evidence is retained with the investigation artifacts.

Fix: only terrain.pcx, offset.pcx and water.pcx are DAT-only. sector.dat uses CSV-first/DAT fallback. The independent terrain auditor now uses the same native loading rule.

## Validation and limits

- Release exporter build: zero warnings/errors.
- Routing self-test: 10 checks passed. Asset path self-test passed.
- Zone299 export: complete; 177,821 static triangles; 12 door meshes; zero diagnostics.
- Actual server LosCollisionMesh/ServerLosGrounding code: seven checks passed (screenshot blocked, reverse blocked, vertical clear control, four native terrain samples).
- Independent triangle traversal also hits fixture414 near world (549513.2,621148.8,Z4530.3) after correction; old mesh has zero hits.
- Metadata audit across installed outdoor exports found zone299 is the only terrain-scale mismatch. Water metadata also differs in zones8,52,56,153; some absent/zero records can be semantically equivalent and need cell comparisons before claiming an impact.
- The earlier 2,100-pair keep tour covered 21 frontier keeps, not this static battleground keep.
- A manual Kiki seed is provided in tools/server-los/manual-seeds/los-old-thidranki-wall-regression.cs. It has not been executed in a running environment in this investigation.
- Production was inspected read-only apart from isolated scratch builds under /opt/blackthorn-los/los299-audit. No active collision files, service settings, database data or running process were changed.
