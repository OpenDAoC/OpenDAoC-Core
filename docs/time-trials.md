# Pausing Time Trials

At startup, the game spawns Time Trial guides and dedicated portals only when
the Time Trial service has an enabled definition. Definitions scheduled for a
future date count as enabled. The service also applies any mode restrictions
from the release, such as whether Hold the Camp is available.

To pause Time Trials, record the enabled definition IDs in the target server's
database, set their `TimeTrialDefinition.Enabled` values to `0`, and restart
during normal maintenance. The server loads definitions at startup. Run history
is stored separately.

## Game-live restoration

The 10 November 2026 pause disabled these four definitions on game-live.

- `albion_hold_the_camp`
- `hibernia_hold_the_camp`
- `midgard_hold_the_camp`
- `midgard_nisses_lair_clear`

To restore Time Trials, set those definitions' `Enabled` values to `1` in
the game-live database and restart during normal maintenance. Verify that the
guides have returned and that `/timetrial` lists the current trial.
