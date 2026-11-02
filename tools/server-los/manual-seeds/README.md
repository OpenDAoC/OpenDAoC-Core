# Manual discrepancy fixtures

**Avalon76 bounds audit:** `los-avalon-tower-76` is quarantined as an unverified
gameplay placement. Its source is on a narrow high wall strip and target on a
gate top; collision support is confirmed, but a playable access route is not.
Do not interpret this fixture as an established server LoS defect.
`los-avalon-entrance-control` is a separate control using verified production
zonepoints 156/157 at the north entrance. Both endpoints have passage floor
support and approximately 251 units of headroom. It does not validate or replace
the original observation in historical parity counts.

After the grounding and outdoor collision-branch fixes, `los-hills-water-58` and
`los-hills-gate-76` are expected to report server clear and client clear.
**`los-barrows-47` is invalid as a gameplay test: the user confirmed its source is
on a roof/out of bounds.** It is retained only as a historical diagnostic.
`los-barrows-floor-control` replaces it for manual inspection, using production
Mob positions: ghoul-viper `(30212,25348,14031)` and barrow-wight
`(30194,25579,14047)`, region20. It compiled and ran with server LoS=True; actual
client placement/reachability still requires inspection. It is not original47
and does not count as a fresh client reply or a certified navigation sample.

Registered with Kiki environment `server-los-3d`. Each seed compiled and executed
successfully with `--no-play`; all four original NPC pairs returned server LoS
`False`. The previously recorded client result is `True`. The new manual action
buttons have been listed/compiled, but have not yet been exercised in a fresh client.

| Seed | Location | Region | Source world XYZ | Target world XYZ |
|---|---|---:|---|---|
| `los-benowyc-merlon-regression` | Fractional merlon graze; observer starts near retained point | 239 | 652335, 344559, 5284 | 652246, 344437, 4696 |
| `los-benowyc-window-regression` | Window fairy floating-height regression | 239 | 651779, 346469, 4696 | 652112, 346386, 5027 |
| `los-benowyc-wall-regression` | User-verified Benowyc rampart wall regression | 239 | 652150, 346402, 5282 | 651329, 346416, 4696 |
| `los-benowyc-keep` | Hadrian's Wall, verified NPC spawn control | 239 | 652307, 345059, 4697 | 651329, 346416, 4696 |
| `los-hills-water-58` | Camelot Hills, sample 58, water lift | 239 | 573243, 499809, 2300 | 573467, 501071, 2570 |
| `los-hills-gate-76` | Camelot Hills, sample 76, gate/terrain | 239 | 556258, 524612, 2551 | 554899, 525426, 2768 |
| `los-barrows-47` | Stonehenge Barrows, sample 47 | 20 | 30432, 25384, 14307 | 31107, 26508, 14306 |
| `los-barrows-floor-control` | Stonehenge Barrows, verified NPC spawn control | 20 | 30212, 25348, 14031 | 30194, 25579, 14047 |
| `los-avalon-tower-76` | Avalon City, sample 76, guard tower | 50 | 34754, 24913, 9430 | 33220, 24261, 9503 |
| `los-avalon-entrance-control` | Avalon City, verified north entrance passage | 50 | 32366, 21177, 8071 | 32147, 21220, 8069 |

In Kiki select the environment and **Seed & play** for the desired seed. Each
creates a level 50 equipped admin Wizard, invulnerable for one hour after login,
facing the target from the source. NPCs reproduce the sampled model 920, size 50,
passive brain and PEACE/FLYING flags. The observer is positioned above the measured
client ground/water surface; NPC coordinates remain the original requested values.

1. Let the scene finish loading, then use **Compare NPC pair with client**.
   It waits another three seconds after explicitly sending the NPCs, then reports
   both answers in game chat and **Last comparison**. A timeout is inconclusive.
2. Use **Go to source** / **Go to target** to inspect either end. Use
   **Server NPC-pair LoS** for a server-only check of the original pair.
3. Use **Reset pair** before repeating the client comparison. Fresh object IDs
   distinguish late client replies; older pairs remain until **Remove test NPCs**
   or server shutdown. The limit is 20 pairs per seeded player.
4. **Remove test NPCs** deletes only this player's fixture NPCs. These NPCs are
   never saved to the database. After cleanup, fresh Seed & play is preferred for
   further comparisons because the protocol does not permit reused ID pairs.

Casting from the Wizard tests a different endpoint than this NPC-to-NPC fixture.
Keep the pair comparison as the exact regression check. Client replies remain
diagnostic only and cannot authorize gameplay.

`generate.py` produces the standalone scripts. Copy generated `.cs` files to
`D:\Projects\blackthorn\.kiki\seeds` after editing, then rerun Kiki seed checks.
Original measurements and native endpoint evidence are in
`docs/research/server-los-1127/parity-20261101`.

- `los-benowyc-wall-patch-regression`: Benowyc wall false-clear at (652269,344655,5283); spells and `/serverlos` must block. The earlier merlon gap and solid-wall controls are checked automatically. Uses supplemental `_p00` collision geometry.

- Automated keep inventory, sampling, client tour and native visual gate: see [KEEP_PARITY.md](../KEEP_PARITY.md).
