# Eight climbing sections on frontier layouts 1 and 4

Status: local implementation and proposed data change; **not applied to production
and not yet verified in a game client**. The new flag changes the server's climbing
packet flag without changing any wall models. Client support for climbing on
inclined wall skins 1 and 2 remains unverified. A native-client inspection attempt
timed out; server unit tests do not establish client behavior. Do not deploy the
data change until the in-game checks below pass.

Production was inspected read-only on 22 October 2026. Its settings are
`use_new_keeps = 0` and `allow_tower_climb = False`. The loader uses components with
`Skin < 20` and joins them to keeps through `KeepTemplateID`. Each targeted layout
currently has three skin-9 wall sections, the only climbable sections loaded for
these layouts. New-style skin-27 rows are not loaded with the current setting.

| Template | Keeps | Existing IDs | Additional IDs | Projected total per keep |
| --- | --- | --- | --- | --- |
| 1 | Caer Benowyc, Bledmeer Faste, Dun Crauchon | 9, 17, 18 | 1, 2, 6, 11, 12 | 8 |
| 4 | Caer Boldiam, Glenlock Faste, Dun nGed | 2, 7, 8 | 1, 11, 13, 15, 17 | 8 |

The additional sections were selected around the perimeter using production
component coordinates and headings. Their models, coordinates, IDs and headings
are preserved. No doors, corner towers, guard placements or hook points change.

`DbKeepComponent.AllowClimbing` defaults to false, preserving existing behavior.
The runtime component loads and saves it, caches it in memory, and advertises
climbing through the existing component packets. Explicit extra climbing is
excluded from portal keeps. No gameplay database queries are added.

## Validation

- Production SELECT projected five additions and eight total sections on each
  layout. This is a data count, not proof of client functionality.
- GameServer and CoreDatabase compiled during the targeted test run.
- Eight focused tests passed using an isolated temporary test project referencing
  GameServer and the checked-in `KeepComponentClimbingTests.cs`.
- The regular unit-test project could not compile because of an unrelated
  undefined `warrior` variable in `QuestDirectorXmlLoaderTests.cs:3125`.
- No production DDL or data changes were executed.

## In-game gate and deployment

1. Use a managed development instance with a copy of the verified layouts.
   Enable the new flag on the additional sections using the accompanying schema
   and data SQL, adapting row IDs only if the development copy differs.
2. Restart the development server with the new code. With a climbing-capable
   character, test the full ascent and descent of each additional section,
   including transitions to the wall walk. Check that the sloping models have
   usable client climbing geometry. Test skins 1 and 2 before assuming either is
   supported. If unsupported, stop: setting the packet flag is insufficient and
   this approach must be revised.
3. Confirm each target keep has eight usable sections, the original sections
   still work, geometry and doors behave as before, and unrelated keeps and
   towers retain their behavior. Client static analysis alone cannot replace
   these checks.
4. After those checks pass, use a write-capable deployment workflow to run
   `eight-points.sql` interactively against the intended database. It adds the
   column, starts a transaction, and updates only the ten rows matching the
   recorded primary keys, IDs, models, coordinates and headings. Inspect the
   six verification rows: all must show eight total and five added. Then issue
   `COMMIT` in the same session; otherwise issue `ROLLBACK`. DDL commits separately.
5. Deploy the accompanying server code and restart the server to load the flags.
   Applying SQL without the new server code does not enable climbing.

For rollback, run `rollback.sql` interactively, verify three sections per layout,
then commit and restart the server. Keep the new column while the server code is
deployed. The configured production database inspection helper is read-only and
must not be used or bypassed to apply these scripts.

## Kiki environment prepared on 22 October 2026

Environment `keep-climbing` is running from branch `codex/keep-climbing` with an
isolated local database, `blackthorn_kiki_keep_climbing`. Kiki reports a current
build and successful startup. Production is not used by this environment.

Select seed **Eight-point keep climbing tour** (`keep-climbing-tour`) and click
**Seed & play**. The seed creates a geared level 50 GM Infiltrator with Stealth 50
and climbing, outside Benowyc's first additional wall section. It resolves the
location from the loaded keep component and snaps to the nearby ground navmesh.
Its successful test run placed the character in region 239 at (651921,344399,4706).

The seed compiled and executed successfully with `--no-play`; all six loaded
keeps reported eight climbing sections. It saved the ten flags to the isolated
clone. The client was not opened, so ascent/descent remains an interactive check.

Ten GUI actions cover all six keeps, the next additional wall at the current
keep, an original climbable wall as a control, and temporary 3/8-point comparison.
Comparison buttons only alter runtime flags; rerunning the seed restores eight.

The active script is `D:\Projects\blackthorn\.kiki\seeds\keep-climbing-tour.cs`.
`kiki-seed.cs.txt` is a source snapshot stored as a template so it does not count
as an unbuilt server source file in Kiki's freshness check.