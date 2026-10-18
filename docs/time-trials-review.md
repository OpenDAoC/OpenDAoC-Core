# Time Trials: PR 527 review and improvements

For the later wave-survival extension, see [trial types](time-trial-types.md). The original review below describes the clear/kill-count implementation before that extension.

## How the original PR works

PR https://github.com/daoc-blackthorn/blackthorn/pull/527 (d127f36132) adds three tables: definitions, runs, and participants. The service lazily loads enabled definitions and abandons interrupted runs after a restart. It chooses one definition for a realm/week, falling back to undated definitions. The seeded Nisse trial downlevels players to 14; it is not the proposed level-50 event.

Starting clones source-region database mobs within the selected zone into a new RegionInstance. Non-merchants become objectives, their respawns are disabled, and the party teleports to the lowest-level objective mob. Death handlers count unique objective mobs. The last kill completes and persists the run. Successful player melee hits copy their damage to nearby objective NPCs. The API and chat command expose start, current trial and leaderboard operations.

The original ObjectiveType and RulesetJson are metadata only: all runs require killing everything. There are no medal payouts, death explosions, group caps, kill-count timer, keep capture, or weekly champion settlement.

## Implemented in this branch

- Parse and validate rules once, before entry. Reject unsupported objectives and invalid limits instead of silently running a clear trial.
- List all scheduled realm trials; dated definitions replace undated fallback trials. Select with `/timetrial start <definitionId>` and `/timetrial leaderboard <definitionId>`. Existing calls still select the first trial. GET current retains `trial` and adds `trials`; POST start accepts the optional `definitionId` query parameter.
- Enforce a solo/group cap, minimum party size and minimum level. Reject partial parties, dead members and combat entry. Keep the starting roster reserved until cleanup and prevent an unregistered entrant from receiving trial membership.
- Support `kill_all_mobs` and `kill_count`. Clear trials finish on the last objective; kill-count trials finish at the configured deadline, including zero-kill runs. Each objective can score once; this is a finite-population challenge, not a wave spawner.
- Use monotonic game-loop time for scores, starting after party transfer. Serialize death score updates through the service queue and retain each death's event time. Late kills cannot increase a timed score. Maintenance checks deadlines every second.
- Add exact gold/silver/bronze thresholds, periodic kill progress and completion feedback. Clear thresholds are seconds; kill-count thresholds are kills.
- Optional name-substring objective filter, NPC level override, and death explosion affecting living roster members within a configured radius of the dead objective. Damage is a fixed amount passed to TakeDamage as Body damage. Non-objective monsters remain present and do not respawn.
- Make melee cleave player-centered PBAE. Ordinary combat no longer takes the global trial lock. JSON stays out of combat paths.
- Remove the database write on every kill. Persist results at completion/abandonment; interrupted runs are abandoned after restart rather than recovered.
- Reuse the active-run maintenance list instead of allocating a LINQ snapshot every sweep. Leaderboards order/limit in SQL and scope to the configured ruleset. Kill-count ranking favors more kills.

## Configuration examples (not production seeds)

Nisse proposal: set ObjectiveType=`kill_all_mobs`, DownlevelTo=0, MeleeCleaveRadius=300, and a new immutable RulesetKey. Set RulesetJson to:

```json
{
  "minPlayers": 1,
  "maxPlayers": 5,
  "minLevel": 50,
  "mobLevel": 50,
  "objectiveNameContains": "tomte",
  "timeLimitSeconds": 3600,
  "deathExplosionDamage": 300,
  "deathExplosionRadius": 300,
  "gold": 1800,
  "silver": 2400,
  "bronze": 3600
}
```

Use minPlayers=5 if exactly five are required. Explosion radius intentionally makes spacing matter; it is not unavoidable damage to every member throughout the dungeon. Changing NPC level is not a replacement for encounter balance testing, class-specific AI or equipment tuning.

For a ten-minute kill challenge, use ObjectiveType=`kill_count` and rules such as:

```json
{
  "maxPlayers": 5,
  "minLevel": 50,
  "timeLimitSeconds": 600,
  "gold": 200,
  "silver": 150,
  "bronze": 100
}
```

The source zone must actually contain enough eligible monsters. These examples do not assert verified production counts, names or Modernagrav coordinates. Set `StartsAtUtc` and `EndsAtUtc` to the desired UTC window, clear the legacy `WeekKey`, and preload future rows before server startup. Definitions remain cached until restart. Keep the definition/ruleset identity stable for fair results; do not edit competitive rules under an existing key. Leaderboards span the full definition/ruleset lifetime rather than resetting weekly.

## Remaining work before the full proposal is production-ready

1. **Safe staging and entry:** the original lowest-level-mob spawn remains. Author verified entry coordinates, add a ready check/countdown, check transfer success with rollback, and restrict escape/entry paths. Timing now excludes transfer, but staging still needs in-game work.
2. **Rewards:** no currency, patterns or titles are paid. Add durable per-character, per-week reward claims and an idempotent grant path. Prefer paying the difference on medal improvement (200g, then +300g, then +500g) so retries encourage mastery without unlimited platinum farming. Weekly winners need a persisted settlement job and rules for ties, disconnects and prize delivery.
3. **Keep capture:** reject this unsupported objective. A real implementation must instantiate keep components, doors, guards and ownership state, then subscribe to the authoritative capture event. Killing a cloned lord is not equivalent to capturing a keep.
4. **Competition integrity:** add fixed party-size brackets where appropriate, objective/party snapshots, deterministic database tie ordering before LIMIT, and explicit disconnect/rejoin policy. Participant names are now included in API results; see [group features](time-trial-group-features.md). Current leaderboards still list runs rather than each team's personal best. Returning players are not yet offered a rejoin command.
5. **Operational performance:** instance creation still queries/clones a region's mobs, and terminal persistence remains synchronous. Measure those costs before adding an immutable source-template cache and a durable persistence worker. Add database composite indexes for actual leaderboard query plans. No production profiling or database migration was performed here.
6. **Encounter polish:** telegraphed explosions, a short delay to reposition, reachable spawn placement, optional objectives/route choices, and remaining-monster guidance would improve readability and avoid tedious final-mob hunting. Keep a small weekly modifier set so players can theorycraft rather than relearn many arbitrary rules. Confirm neutral/scripted NPC eligibility and scaling in a live instance.

## Validation

The original server build passed, with twenty focused tests covering medal boundaries, score direction, invalid configuration and compatibility with the original seed JSON. `Tests/TimeTrials/TimeTrials.Tests.csproj` now references the server project to support service regression tests alongside those rules tests. The existing Blackthorn.UnitTests project has an unrelated EchoCampLifecycleTests reference to a missing EchoCamp.RecordKill method. No live server or gameplay smoke test was run; client movement, damage balance, SQL behavior and prize integration still need live verification.
