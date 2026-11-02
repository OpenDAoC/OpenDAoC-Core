# Keep client/server LoS sweep — 2026-11-02

2,100 actual client comparisons completed: 100 at every supported keep. All 2,100 matched the authoritative server: 1,050 clear and 1,050 blocked, with no timeouts or unresolved samples. Every batch passed passive native visual/model/eye-height verification.

The tour ran from 07:49:36 to 08:03:03 UTC in server-los-3d. The observer returned to region239 (652269,344655,5283), heading1958, with its original target and debug state restored. Keep/component/door inventory was identical before and after. The read-only native watcher was stopped; the server and client remain running.

| Keep | Zone | Comparisons | Matches |
|---|---:|---:|---:|
| Caer Benowyc (50) | 15 | 100 | 100 |
| Caer Berkstead (51) | 14 | 100 | 100 |
| Caer Erasleigh (52) | 14 | 100 | 100 |
| Caer Boldiam (53) | 14 | 100 | 100 |
| Caer Sursbrooke (54) | 14 | 100 | 100 |
| Caer Hurbury (55) | 12 | 100 | 100 |
| Caer Renaris (56) | 11 | 100 | 100 |
| Bledmeer Faste (75) | 115 | 100 | 100 |
| Nottmoor Faste (76) | 113 | 100 | 100 |
| Hlidskialf Faste (77) | 113 | 100 | 100 |
| Blendrake Faste (78) | 113 | 100 | 100 |
| Glenlock Faste (79) | 113 | 100 | 100 |
| Fensalir Faste (80) | 111 | 100 | 100 |
| Arvakr Faste (81) | 112 | 100 | 100 |
| Dun Crauchon (100) | 214 | 100 | 100 |
| Dun Crimthain (101) | 212 | 100 | 100 |
| Dun Bolg (102) | 212 | 100 | 100 |
| Dun nGed (103) | 212 | 100 | 100 |
| Dun da Behnn (104) | 212 | 100 | 100 |
| Dun Scathaig (105) | 210 | 100 | 100 |
| Dun Ailinne (106) | 211 | 100 | 100 |

18 portal keeps remain untested because static collision coverage is missing in zones234,235,236,237,241,254. They are listed in report.md and are not counted as matches.

Samples use stationary model920/size50 NPC endpoints, current keep heights/damage/climb/door states, and deterministic seed20261102. Bounds, surface support, headroom and eye clearance were checked. Normal gameplay reachability and all player/NPC models or other door/damage combinations are not certified. All native XY positions matched the requests; one endpoint had a -0.8433-unit Z adjustment.

Exploratory runs exposed two harness issues: object-ID reuse across diagnostics, and the native client returning clear before NPC visuals exist. The tour now avoids all historical pairs and requires an acknowledgement for the exact batch hash after all200 native visuals exist. The final verified run starts fresh; earlier unguarded replies are retained separately as exploratory evidence.

See [report.md](report.md) for accounting and explicit provenance limits, [results.csv](results.csv) for every completed reply, [sample-metadata.json](sample-metadata.json) for placement checks, and [native-audits](native-audits) for passive snapshots. Reproduction instructions are in tools/server-los/KEEP_PARITY.md.

The full native snapshots are preserved byte-for-byte in native-audits.zip. Extract it into a native-audits subdirectory before rerunning the strict summary command against the committed evidence. The unpacked directory is ignored to keep generated pointer dumps out of code diffs.
