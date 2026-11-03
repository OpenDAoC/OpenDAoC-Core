# Dynamic keep collision validation

The server loads an immutable catalog of 175 skin/height combinations (77 actual
pieces, 302 mesh files) exported from the installed client's frontiers tables.
Queries use live component damage, upgrade and climbing flags and live keep-door
state. Placement follows signed packet bytes, the 150-unit grid, rotation and
integer terrain at the keep center. No DB, file I/O, LINQ or allocation occurs in
the query path. Unknown geometry remains fail closed.

`runtime-validation.json` records the final Kiki build/start and audit. All 480
active components in zones 11, 12, 14, 15, 111, 112, 113, 115, 210, 211, 212 and
214 have represented placement/templates. Benowyc in zone 15 has 21 components;
the short exterior control returns clear, while the retained interior-to-exterior
NPC control returns blocked. The focused suite passes 103 tests; the exporter
passes nine synthetic checks. These are not completed live-client parity tests.

The remaining 306 components are in zones 234, 235, 236, 237, 241 and 254, which
still lack complete static zone exports. Their coverage remains denied; the
dynamic catalog does not substitute for missing terrain/fixture assets. Five
zones lack client registry definitions; Leirvik's export has missing NIF payloads.

Door transitions conservatively block the swept envelope for two seconds, then
use actual endpoint meshes. This can deny a ray the client currently sees during
animation; it never assumes the open door disappears. The final repeated exterior
control averaged about 90 microseconds with zero query allocation in the loaded
Kiki Debug environment. This is not a production performance distribution.

For manual testing, select `server-los-3d` in Kiki and **Seed & play**
`los-benowyc-keep`. Let the scene load, inspect both verified NPC spawn anchors,
and use **Compare NPC pair with client**. `/serverlos` checks the selected target
from the player and uses the same provider as spells. The seed does not mutate
keep health, upgrades, ownership or doors. `los-keep-coverage` performs a read-only
runtime coverage audit. Both seeds compiled and ran with `--no-play`.

The earlier `.nhd` terrain-flattening hypothesis was not supported by the native
follow-up: the traced consumers handle precipitation visibility and rain splash
placement. See `nhd-follow-up.md` and the retained instruction excerpts.

The later user rampart test exposed stale terrain selected from CSV archives.
DAT-only terrain routing corrected zone 15's keep base from 4480 to the native
4696. An audit of all 92 installed zones identified zone 299 as the only other
affected dataset. Both were regenerated and reloaded; the actual player's ray
now blocks, and the retained wall/control seed passes. See
`terrain-payload-fix.md` for the 104-test result and live replay evidence.

After merging master `2518dc9868`, the server build and 103 focused LoS tests
passed again, as did all 109 time-trial tests. An existing damage test was
updated to the current weapon-action constructor and its single test passed.
The merged server reached readiness in 154.46 seconds; the coverage audit and
manual seed passed again. The authoritative NPC path has no client-pending
spell dictionary, so the master memory fix for that removed dictionary is
unnecessary here. Master now publishes the built tick sequence directly; its
new API is retained along with initializing the pacer before starting the loop.
