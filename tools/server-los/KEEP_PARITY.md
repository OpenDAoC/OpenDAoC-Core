# Automated keep LoS comparisons

The administrative Kiki tour compares real client replies with authoritative server LoS. It does not change keep ownership, health, upgrades or doors. Runtime inventory and results retain unsupported keeps rather than counting them as successful coverage.

The currently authorized observer is the online admin character `Empty`. The seed temporarily teleports that observer between keeps, enables debug protection, and restores the original region, location, heading, target and debug state on completion/cancellation. Do not move the observer while a tour is running. The server and client must remain open.

1. Run `kiki seed server-los-3d los-keep-parity-inventory --no-play` to write `C:/Temp/keep-parity-inventory.json`.
2. Generate a fresh input CSV with `python tools/server-los/sample_keep_los_positions.py --inventory C:/Temp/keep-parity-inventory.json --mesh-directory Debug/collision --output C:/Temp/keep-parity-samples.csv`. The deterministic default is 100 distinct source positions per supported keep. Exit 2 explicitly reports unsupported inventory entries; inspect the metadata JSON.
3. Start `python tools/server-los/watch_keep_proxy_readiness.py --collision Debug/collision` in a separate terminal. It requires the installed, binary-verified `game1127.dll` client and the endpoint reader's dependencies. This only reads client memory and writes local evidence.
4. Create `C:/Temp/keep-parity-native-required.flag`. Write the chosen CSV's full path to `C:/Temp/keep-parity-input-path.txt`. Choose a new CSV filename for a new run; existing result files are never overwritten.
5. Run `kiki seed server-los-3d los-keep-parity-tour --no-play`. The seed uses the authorized open observer; it does not launch its otherwise required Kiki character record. Read `C:/Temp/keep-parity-progress.txt` for progress and the result path. To cancel, create `C:/Temp/keep-parity-cancel.flag`, then wait for `restored=True` and remove that flag before another run.
6. Summarize results with `python tools/server-los/summarize_keep_parity.py --input <results.csv> --samples <samples.csv> --metadata <sampler.json> --native-audit-directory C:/Temp/keep-parity-native-audit --output <report.json>`. It emits Markdown and reproducible mismatch coordinates too.

Each batch contains 200 stationary model920/size50 NPCs (native eye height60, no randomized floating offset). Both endpoints have geometric support, headroom and eye clearance; this does not certify gameplay reachability. The native guard must observe all endpoint visuals with the expected model/height before acknowledging the exact batch hash. It also retains actual native feet and eye positions. Missing native visuals are important: the old client returns clear for a missing visual, producing false comparison discrepancies.

The harness retains earlier diagnostic object-ID pairs and avoids them when allocating fresh endpoints, so a late packet cannot be mistaken for a new result. Timeouts, cancellation and restoration failures remain explicit. Unguarded runs are available without the required flag, but settling delays alone do not prove client visual readiness.

The sweep covers current runtime heights, damage/climb flags and door states. It does not establish parity for every character model, randomized floating NPC offset, animated door transition, destroyed state or inaccessible surface. Missing collision coverage must be resolved before those keeps can be compared meaningfully.
