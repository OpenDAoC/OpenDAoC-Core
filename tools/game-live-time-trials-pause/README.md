# Game-live Time Trials pause

On 10 November 2026, game-live paused Time Trials without a server restart.
The live server confirmed that all three guides and both dedicated portals were
removed, no realm offered a trial, and no runs were active. Run history was
preserved.

The files in this directory record the startup override installed on game-live.
The override prevents the guides and dedicated portals from spawning while the
database definitions are disabled.

| File | Installed location |
| --- | --- |
| `TimeTrialsDisabled.cs` | `/etc/blackthorn/TimeTrialsDisabled.cs` |
| `time-trials-disabled.conf` | `/etc/systemd/system/blackthorn-srv.service.d/time-trials-disabled.conf` |

The drop-in copies the startup script to
`/opt/blackthorn-srv/scripts/TimeTrialsDisabled.cs` before starting
`blackthorn-srv.service`.

## Restore Time Trials

1. Remove the two installed files above and the copy under
   `/opt/blackthorn-srv/scripts/`. Run `systemctl daemon-reload`.
2. In the game-live database, restore `Enabled = 1` in
   `TimeTrialDefinition` for these four `DefinitionId` values:
   - `albion_hold_the_camp`
   - `hibernia_hold_the_camp`
   - `midgard_hold_the_camp`
   - `midgard_nisses_lair_clear`
3. Restart the game server during the normal maintenance window to reload the
   definitions and spawn the guides and portals.
4. Verify that the guides are back in all three realms and that the current
   trial is available through a guide and `/timetrial`.
