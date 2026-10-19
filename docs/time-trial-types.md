# Trial types

The same instance, group exit, audit, and leaderboard infrastructure supports three objectives:

| ObjectiveType | Goal | Ranking |
| --- | --- | --- |
| `kill_all_mobs` | Clear the configured objective population | Shortest completion time |
| `kill_count` | Kill as many objectives as possible before the deadline | Most kills, then shortest duration |
| `wave_survival` | Survive successive, escalating waves | Most cleared waves, then total kills, then shortest duration |

All rankings apply their tie breakers in SQL before the result limit. Completion timestamp and run ID provide deterministic final ties. Keep a separate immutable RulesetKey for each configuration.

Players can use `/timetrial types` to discover modes and `/timetrial` to see scheduled trials for their realm. The current-trial API exposes `supportedTypes`. Start and leaderboard commands continue to accept a definition ID.

Trial availability is configured with `TimeTrialDefinition.StartsAtUtc` and `EndsAtUtc` in UTC. The start instant is included and the end instant is excluded; a bound left at its default value is open-ended. For example, to run Nisse's Lair for two calendar months, set `StartsAtUtc = '2026-10-16 18:00:00'` and `EndsAtUtc = '2026-12-16 18:00:00'`, clear the legacy `WeekKey`, and leave `Enabled = 1`. Definitions are cached at server startup, so restart after changing their database values. Rows retaining a nonempty legacy `WeekKey` are unavailable until migrated. An active date-bounded trial takes precedence over unbounded fallback definitions for its realm.

```sql
UPDATE TimeTrialDefinition
SET StartsAtUtc = '2026-10-16 18:00:00',
    EndsAtUtc = '2026-12-16 18:00:00',
    WeekKey = '',
    Enabled = 1
WHERE DefinitionId = 'midgard_nisses_lair_clear';
```

Leaderboards no longer filter or reset by week. Completed runs stay ranked together by `DefinitionId` and immutable `RulesetKey`, including older runs saved with weekly keys. Use a new definition ID for a separate competition, and a new ruleset key if competitive mechanics change. The current-trial API exposes the UTC start/end times; the leaderboard API no longer accepts or returns `weekKey`.

A Time Trial Guide stands just outside each capital, beside where its city exit lands players: Camelot Hills (Camelot), Vale of Mularn (Jordheim) and Lough Derg (Tir na Nog). The guides are not inside the cities because the game client crashes when moved from a city straight into a dungeon. Speak to the guide for available trials, whisper `[rules <definitionId>]` for its objective and mechanics, or, as the group leader, `[enter <definitionId>]` to start. Nisse's Lair is open to all three realms (one shared leaderboard; each run records its group's realm) and allows one to five nearby eligible players, including on installations with the older seeded definition. It uses half its ordinary monsters (every named monster is kept) at +38 levels; a new ruleset key keeps these runs ranked apart from earlier, harder ones. A definition with realm 0 is open to every realm.

During a run, a temporary trial objective appears first in the BTMap journal and `/questsview` overlay. Clear trials show slain and remaining monsters, updated after every objective kill; chat reports the same counts. Timed-kill and wave trials show their respective kill or wave progress. The objective disappears when the run ends or the player leaves.

For a clear trial, the current group leader can use `/timetrial finish` if the party cannot locate the remaining objective mobs. A confirmation dialog shows the number left and the added time. Accepting completes the run with a penalty of `missingMobPenaltySeconds` per remaining mob (300 seconds by default; configurable from 1 to 3600); the adjusted time is used for medals and leaderboard ranking, and the forfeited count and penalty are shown in the result. This option is unavailable for timed-kill and wave-survival trials.

GM participants inside an active trial can use `/timetrial kill` to kill 20 living objective monsters when more than 30 remain, or `/timetrial jump` to move to the nearest living objective monster. Neither subcommand is available to players. Using either marks the run GM-assisted: it can continue for testing but awards no medal or leaderboard rank. Melee cleave shows a hit reaction on each secondary monster it damages.

## Wave survival

Wave trials load up to 64 matching ordinary GameNPC source templates at instance creation. Every wave copies that in-memory pool, with no source-mob database query between waves. Scripted NPC subclasses are rejected rather than silently losing custom behavior. The original objective population is removed before players arrive; wave copies award no ordinary loot or experience.

Preparation begins after the entering clients have finished loading. The first wave spawns after `wavePreparationSeconds`; every subsequent wave waits for all enemies in the current wave to die and then for `waveBreakSeconds`. Mob count grows by `waveMobsAdded`, and level grows by `waveLevelIncrease` (capped at 65). Enemies are directed toward a living participant so waves do not depend on incidental proximity aggro.

A group wipe or the configured deadline records the number of fully cleared waves and kills achieved. Clearing the final wave records a successful full clear. All three endings are eligible for the survival leaderboard, including zero-wave attempts; manually leaving, a server restart, or a spawn failure abandons the run and excludes it. Living roster members can resurrect fallen members during combat or recovery; once no active participant is alive in the arena, the next service maintenance check ends the run. Remaining wave enemies are removed when a run ends.

## Configuration

`mobLevelBonus` raises every cloned monster's source level by that amount (0-65, default 0), capped at level 65. For Nisse's Lair it is 38. Players are not downleveled. If `mobLevel` is also configured, that absolute level replaces the source level before the bonus is added. `mobKeepPercent` (1-100, default 100) clones only that share of a clear or timed trial's ordinary monsters, spread evenly through them; named monsters are always kept. Nisse's Lair uses 50. Wave monsters receive the bonus once, then `waveLevelIncrease` on subsequent waves. Existing Nisse definitions are normalized to +38 and half the monsters when loaded; the legacy database `DownlevelTo` column is ignored.

For clear and kill-count trials, optional `entryPosition` (`x`, `y`, `z`, `heading`) sets the arrival point inside the source zone. Nisse's Lair uses the normal entrance destination from zonepoint 40 (34,693 / 33,173 / 16,447; heading 1039), including for existing saved definitions. If omitted, the trial retains the previous lowest-level-objective-mob entry behavior. Wave trials continue to use `waveEntry`.

Set `ObjectiveType` to `wave_survival`, then supply the existing source region/zone, realm, scheduling and group limits. Required wave rules:

| Rule | Meaning / limits |
| --- | --- |
| `objectiveNameContains` | Required source-mob filter; a fins encounter should use its verified database name |
| `timeLimitSeconds` | Required, 1-86400; includes loading and preparation |
| `waveCount` | 1-100, default 10 |
| `waveInitialMobs` | Default 3 |
| `waveMobsAdded` | Default 1; final wave cannot exceed 64 mobs |
| `waveLevelIncrease` | 0-10, default 1; uses `mobLevel` or source level plus `mobLevelBonus` as its base |
| `wavePreparationSeconds` | 5-300, default 30; less than the time limit |
| `waveBreakSeconds` | 1-300, default 15 |
| `waveEntry` | `{ "x": ..., "y": ..., "z": ..., "heading": ... }`, verified player staging point |
| `waveSpawn` | Same shape, verified enemy spawn point |

Entry and spawn positions must resolve to the configured source zone and be 256-4096 horizontal units apart. This checks zone membership, not collision, terrain height or pathfinding; choose and smoke-test reachable positions before enabling an encounter. No guessed fins location or production definition is seeded by this change.

Gold, silver, and bronze thresholds represent **cleared waves**, in descending order. For a ten-wave encounter, thresholds of 10, 7, and 4 award gold/silver/bronze at those milestones. These are result tiers; actual special items/currency and their grant policy still need to be specified. No automatic reward payout is enabled.

## Persistence and verification

`TimeTrialRun` gains `ObjectiveType`, `WavesCompleted`, and `EndReason` through the existing database mapping. New leaderboard responses include these fields; existing runs retain zero waves and use the definition's type if the persisted type is empty. Existing clear and kill-count definitions remain compatible.

Automated coverage includes preparation and recovery boundaries, increasing populations and level caps, final-wave termination, invalid rules, medal thresholds, duplicate/stale death callbacks, and SQL tie ordering. Live staging, mob AI, wipes/rezzes, client movement, and database schema updates still require a server smoke test.

## Hold the Camp

**Currently disabled** (`HoldTheCampEnabled` in `TimeTrialService` is `false`): Hold the Camp is neither seeded nor loaded until it has been playtested, so it does not appear anywhere in game. When enabled, every server seeds one **Hold the Camp** wave trial per realm (1–2 players, level 45+): 15 waves of two raiders, from level 46 rising one level per wave to 60, with 30 seconds to prepare and 15 seconds between waves, inside a 20-minute limit. Medals are 15 / 11 / 7 cleared waves. The trials are open-ended (no schedule).

| Definition | Zone (region) | Waves copy |
| --- | --- | --- |
| `albion_hold_the_camp` | Hadrian's Wall (239, zone 15) | pictish warrior |
| `midgard_hold_the_camp` | Malmohus (240, zone 116) | drakulv axehand |
| `hibernia_hold_the_camp` | Breifine (241, zone 212) | fomorian gehk |

The camp and enemy points are real spawn points of each wave monster, about 2,000 units apart on level ground, chosen from the mob table. They have not yet been walked in game; check that enemies can reach the camp before enabling them widely.
