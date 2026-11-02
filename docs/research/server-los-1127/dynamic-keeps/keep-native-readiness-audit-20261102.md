# Keep parity native readiness audit — 2026-11-02

The completed guarded tour recorded **2,100/2,100 matching client/server replies**, zero unknowns, across 100 pairs at each of 21 supported keeps. Eighteen inventory keeps remained unsupported and untested. This is sampled current-state evidence, not proof of universal parity or walkable reachability.

The passive watcher independently inspected 21 batches comprising 4,200 endpoint occurrences in client PID 4740. Every endpoint had model 920, Tall 75, eye offset 60, a positive visual handle and nonzero readable visual root. All batches passed with no audit errors. This addresses the earlier client shortcut that returns clear when an endpoint has no visual handle/root; it does not prove every scene object remains loaded throughout every later request.

Native feet matched requested XYZ exactly for 4,199 endpoints. The sole difference was keep 77, object 18730: requested `(680414,656754,4995)`, measured `(680414,656754,4994.15673828125)`, Z delta `-0.84326171875`. Maximum absolute XY delta was zero. The watcher accepted XY deltas up to 8 and Z up to 128 to retain genuine native grounding behavior for analysis.

## Evidence and method

- Full batch snapshots: `C:/Temp/keep-parity-native-audit/keepNNN-HASH.json` (21 files).
- Correlated result validation: `C:/Temp/keep-parity-final-summary.json`; native verification covers all 2,100 comparisons.
- Watcher: `tools/server-los/watch_keep_proxy_readiness.py`; endpoint reader: `read_client_los_endpoints.py`.
- The reader verifies client binary SHA256 `1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb`, opens only query/read access and executes pointer decoding in a local emulator. It performs no client memory writes, injected calls, movement, or LoS execution.
- Entity fields: object ID `+0x1a48`, model `+0x17f0`, Tall `+0x171c`, visual handle `+0x1764`; root table `0x20d6f28`; root XYZ `+0x90`. Native XY is converted with the manifest zone's installed grounding origin; native Z is negated.
- Each atomic manifest contains 100 rows and 200 distinct IDs. After a complete successful read, the watcher verifies unchanged manifest bytes and writes their SHA256 as the acknowledgment. The harness waits for the matching hash before its first probe.

These historical audit files retain the manifest hash, batch ID, endpoint IDs, coordinates and snapshot time, but not the raw manifest bytes or input path. Their original manifest hashes cannot independently be recomputed from the audit files alone. No provenance was reconstructed. The watcher now retains base64 manifest bytes and input path for future runs; this enhancement was applied only after the tour finished.

The watcher was stopped by terminating its own execution session after completion. No client or server process was stopped. Current tests cover the sampled door/damage states; they do not establish open-door or damaged-state parity.
