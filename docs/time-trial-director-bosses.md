# Time Trial Director bosses

Wave arenas can replace one ordinary mob in each wave with an NPC Director boss. Set `WaveBossDirectorIds` in the trial RulesJson to the IDs below, in order. The list cycles when there are more waves than IDs. Existing trials without this setting retain ordinary waves. Bosses count toward the existing wave population and must die to clear the wave; summoned adds do not score. Missing, passive, non-live, or non-neutral definitions reject arena setup.

```json
"WaveBossDirectorIds": ["tt-cinder-chef", "tt-hollow-bell", "tt-glass-duelist", "tt-storm-conductor", "tt-winter-widow", "tt-rat-king", "tt-hungry-hour", "tt-oathbreaker", "tt-moth-queen", "tt-clockwork-jester"]
```

Arena entry/spawn positions and the source mob filter remain required. No permanent world spawns or database records are created by these definitions. Trial level rules also apply to bosses. Bosses have six times ordinary health scaling; bosses and their summoned actors grant no ordinary loot or XP. These are initial tuning values and need multiplayer playtesting.

| Boss | Mechanic / response |
| --- | --- |
| Cinder Chef Brannik | Back away from the chef before his scalding blast; below half health he serves a second blast. |
| The Hollow Bell | Move within 250 units of the bell to avoid its outer-ring toll; its last toll shrinks that safe pocket. |
| Veyra the Glass Duelist | The current target is marked for a delayed splash. Spread away from that player; Veyra also strikes with a slowing shard. |
| Maestro Thunderclap | Escape three expanding rings. Each ring has a safe inner pocket; avoid chasing the wave outward. |
| Ysra the Winter Widow | A slowing winter kiss precedes a close-range freeze burst. Save movement tools to get clear. |
| His Squeakiness the Rat King | At 70% and 35% health, two finite rat courtiers join the fight. Kill the adds before the next phase. |
| The Hungry Hour | A pulsing outer ring forces close combat. At half health, step away for an inner burst and return for the outer burst. |
| Sir Cadoc the Oathbreaker | A heavy single-target wound pressures the tank; below 40%, an announced arena ring leaves only a close safe pocket. |
| Lume the Lantern Moth | The marked player must carry a moth burst away from allies, then everyone must escape the queen’s own burst. |
| Tick-Tock the Clockwork Jester | Alternate out-in-out across three announced beats. At 25% health, a final short-fuse close burst tests reaction time. |

## Director extensions

`healthMultiplier="1..20"` scales script-spawned Director NPC maximum health. `remember-target as="key"` remembers the current combat target; later actions can address that entity even if threat changes. `area-damage target="self|key" radius="1..4096" innerRadius="0" healthPercent="1..75" delay="3s"` damages living attackable players within the outer radius and outside the optional inner safe radius. Damage is Body damage, computed from each victim's maximum health, and uses TakeDamage. It is an encounter hazard rather than a spell cast. The center follows its selected entity, so a marked player carries the hazard. Text warnings specify distances and deadlines; no ground decals are required. Delayed hazards are cancelled on combat reset/reload/disposal and cannot fire from a dead boss. Ring warnings refer to the boss's current position.

## Effects and animations

All bosses have an aggro effect, an emote and themed wind-up effect for each mechanic, and a defeat effect. Hazard impacts also animate on affected players; marked-player effects follow the remembered recipient. Emotes depend on the client model's supported animations. Effects use IDs verified in `GameServer/blackthorn/client/gamedata/spells.csv`; no client asset changes are needed.

| Boss | Wind-up | Impact |
| --- | --- | --- |
| Cinder Chef | Flame swirl (5920) | Large fiery explosion (6016) |
| Hollow Bell | Blue ground rings (6029) | Battle bellow (6035) |
| Glass Duelist | Dodeca shield (5922), including marked player | Purple star splash (5979) |
| Storm Conductor | Lightning storm (6061), repeated between beats | Lightning hit (6039) |
| Winter Widow | Cold gather (5935) | Cold-ring blast (6099); frost hit for the slowing spell (5990) |
| Rat King | Buzzing flies (5902) | Green summon splash (5956), also on courtiers |
| Hungry Hour | Swirling darkness (6053) | Dark spherical blast (6058) |
| Oathbreaker | Red skull (5911) | Red penta splash (5955) |
| Lantern Moth | Yellow halo (5931), including marked player | Purple sparkle cloud (5944) |
| Clockwork Jester | Musical notes (6008) | Golden fireworks blast (5811) |

`area-damage` accepts optional `effectId`, synchronizing the visual impact with damage. `play-effect` and `emote` accept optional `delay`; delayed actions are cancelled on encounter reset/reload/disposal. Delayed effects and emotes do not play from a dead boss. These client effects are visual cues, not scaled ground decals showing exact safe/damage radii; the text warnings remain authoritative. Appearance and model animation playback still need in-game verification.
