# Autonomous bot questing

Autonomous solos, duos, groups and wanderers compare quests with hunting by default and quest when they estimate it gives the best XP per minute. They use the same authenticated launcher routes as BTMap:

- `GET /quests/catalog`: available quests, with the normal realm, level, prerequisite and daily-rotation filters.
- `GET /quests/get`: each bot's journal, active step IDs and map markers.
- `POST /quests/finish`: button turn-ins, including optional reward selection (`newSystem: true`). NPC turn-ins use the native reward-dialog event.

Each bot has its own persisted player account and signed `BT` token. HTTP requests go through Kestrel, the regular handlers, rate limiting and API profiling. Bot code does not call quest-read handlers directly or issue world-data database queries from its tick. Quest-giver and turn-in markers now include `objectId`, matching objective markers.

The client polls the catalog about once a minute and its journal about every 10 seconds while questing, or once a minute while hunting. Polls have jitter. Each bot has one outstanding request; all bots share an eight-request concurrency limit and a ten-second HTTP timeout. Failures, including rate limiting, cause a one-minute backoff. Pausing or disabling quests stops new requests; despawning cancels pending requests and removes the token-to-player cache entry.

## Gameplay

Parties rank both saved quests and new offers by remaining XP per minute. Estimates include each member's advertised reward, expected kill XP, remaining counts, all mapped travel legs, return to the finisher, journal delays and individual interactions. Hunting uses the party's actual recent NPC XP awards, including time spent resting between pulls; a conservative level-based estimate is used until thirty seconds of hunting have been observed. Zero-XP camps do not keep winning after observation. Equal positive rates favor questing. Selected quests are followed through rather than switching activities on every small estimate change.

Camp selection ranks fallback tiers only when the preceding tier has no free, safe camp nearby. Full-size camps in the party's level band keep priority over smaller camps and wider level bands. If all nearby camps are taken, parties still share a nearby safe camp before seeking a distant free one. Occupancy checks and crowd scoring use direct loops without intermediate filtered lists or sorting. Camp danger checks index the same threats by region and 2,500-unit cells, then check exact distances in neighboring cells instead of searching every threat in the region for each candidate.

Region scans and distance-independent rankings retain their 15-game-second cache lifetime. Concurrent misses for the same key share one computation, while independent regions, levels and party sizes compute outside the shared cache lock. The cell grid is also built once per scan. Ranking counts nearby prey and danger during the range scan, without collecting and revisiting the same neighbors or repeating their level-color checks. Per-party distance, randomness and learned scores remain separate from the shared ranking.

Full-size and half-size tiers share their geometry and monster statistics because only their minimum prey count differs. Each tier filters the unsorted geometry, then applies the original score sort before assigning per-party randomness, preserving equal-score ordering. Wider level bands still get separate geometry.

Learned-danger reads reuse a small per-thread key buffer and pooled storage for unusually long names, then query the existing dictionary through a span. Persisted key formatting, invariant name casing, level bands, party-size categories and thresholds are unchanged. Reads still observe current kill/death counters under the existing lock.

Restoring a bot also validates that its saved coordinates belong to a loaded zone. Invalid positions and expired instances use the saved party home before constructing the player, so an invalid bind point cannot leave it permanently outside the world. The corrected character position is saved through normal persistence; identity, progression, inventory and money are retained.

Each eligible member visits and accepts; members who already completed it can assist. Combat credit comes from the normal kill and group systems. Individual dialogue and turn-ins are performed for each member, so members can catch up when their progress differs. Bot quest completions do not send server-wide announcements. Normal quest rewards, credit and messages to the completing character are unchanged.

Supported actions are mapped kills/named kills, NPC interactions, visible bracketed whisper choices, item deliveries, area travel and `/search`, plus NPC and button reward turn-ins. Invisible area starters are approached and allowed to grant their quests normally. Bots use the existing travel, combat, rest, training and resurrection behavior. They never set goal counters or grant themselves completion. A stalled quest is retained in the journal and deferred for ten minutes after three minutes without progress; the party can hunt or try another quest in the meantime.

Current limits: the planner uses reward-quest templates and same-region markers. Quest Director definitions, crafting, PvP/capture objectives, item-use puzzles and dialogue without a visible choice need additional action support. Unavailable markers, unsafe targets and unsupported objectives do not grant artificial progress. New quests are selected within 20,000 world units below level 15 and 60,000 above that. This does not establish real-map navigability; that still needs a server run with real navmeshes.

## Controls and diagnostics

- `/autobot do <name> quest`: enable quests and look for a quest.
- `/autobot do <name> hunt`: select a hunting camp now; automatic XP-based quest choices stay enabled.
- `/autobot quests <name> on|off`: toggle quest/API activity for a comparison run.
- `/autobot info <name>`: current quest, each player's request/failure counts, last request latency and API status.
- `/autobot report [hours]`: aggregate quest API counters and per-player details in the JSON report. Regular API profiling also sees these HTTP requests.

Quest toggles, like the existing trial toggle, last for the current server session. Normal character quest persistence restores journals after a restart.

The API client follows a loopback `Kestrel__Endpoints__Http__Url` when configured (including Kiki's assigned API port), otherwise defaults to `http://127.0.0.1:5000/`. Set `BLACKTHORN_BOT_QUEST_API_URL` before spawning/restoring bots to explicitly choose another **loopback** HTTP(S) base URL. Set it to `off` to disable these API clients. No production load test is launched by building or running the tests.

## Verification

`Tests/Bots` includes planner tests, HTTP parsing/auth-header/error tests, and a local Kestrel world test using signed accounts and the real quest routes. The world test exercises solo and party acceptance, actual bot combat, and both native NPC and HTTP button turn-ins. Synthetic test-world NPCs and quests do not depend on production world anchors.

## Global quest switch and level announcements

`/autobot quests all off` sets the persisted `autobot_quests_enabled` server property to `false`. This overrides individual party settings for existing, newly spawned and restored bots. Current quest plans are deferred on their next quest update; journals are retained and ordinary hunting remains available. In-flight HTTP requests may finish. `/autobot quests all on` re-enables questing subject to each party's own setting; individually disabled parties stay disabled. The property defaults to `true`. `/autobot info <name>` reports when questing is disabled globally.

Bot level-up announcements to the whole server occur only at levels 10, 20, 30, 40, 50 and subsequent multiples of ten. Local level-up speech and character saving still happen at every level.

## Enemy player combat

Autonomous parties proactively attack visible, detectable enemy players within 3,000 units of any living, non-passive member. Parties without a valid player target scan at most once per 500 milliseconds, sharing one scan schedule and target across the party. The nearest eligible enemy becomes the shared focus, ahead of current monsters, chain pulls and quest combat. Stealth detection, housing visibility and normal attack permissions still apply. Paused parties and parties whose members are all passive do not initiate proximity attacks.

Attacks on any member still trigger group retaliation, including while paused or passive. Missed, blocked and resisted attacks count; attacks by a controlled pet identify its player owner. The party keeps its shared focus when other enemies approach, then selects a new enemy when that target dies or becomes invalid. Healing and cures still support the party. Parties stand and fight attackers instead of fleeing or trying to bring an engaged mob back to camp.

Retaliation also works while the party is paused or a member is passive. Aggressors must remain within 3,500 units of a living party member in the same region. They are forgotten after 30 seconds without another attack once out of combat, or when dead, removed, out of range or protected by attack rules. Once acquired, nearby enemies use the existing 3,500-unit pursuit limit and combat memory. Targets that can no longer be seen or detected are dropped. PvE casts are interrupted when player combat starts; group-support casts continue. Registered player attackers also count when choosing area-damage spells.

## Group defence, travel recovery and frontier respawns

A mob attacking any member interrupts the party's pulls and travel. The shared threat scan covers every living member and their native recent-attacker lists, so a follower beyond the leader's scan still receives help. Overpowering mobs are fought once engaged; automatic fleeing is removed. Interrupted autonomous healers no longer repeatedly step away instead of fighting, and casters do not kite a mob attacking their party.

Travel detours only avoid unengaged overpowering mobs, with a smaller safety margin. An existing side step is kept until reached, rather than recalculated every half second. Stuck recovery measures movement in any direction, allowing a legitimate detour to move away from the destination. It recalls only after a full minute of continuously stationary travel; combat, gathering and other interruptions reset the timer. This improves recovery logic but does not establish that every live navmesh or gate route is valid.

Casters skip active DoTs that conflict under the native stacking rules: matching IDs, effect groups, or ungrouped DoTs of the same type and pulse frequency. This applies to targeted and point-blank DoTs. They choose another available damage spell and can use the DoT again after its effect ends. Distinct stacking families remain available.

Guard player-aggro checks, including relic guards, use a nearby real client for bot line-of-sight checks when available, otherwise the existing bot-compatible direct-aggro fallback. Bots no longer need to answer a client-only check.

Initial spawns stay at the command position, and restored bots keep their saved position. Only death respawns (individual deaths and party wipes) in OF/frontier zones use the nearest loaded friendly keep in the same region that is not under siege. If none qualifies, they use the nearest loaded friendly border-keep teleport. Ownership and siege state come from the keep manager and border locations from the native teleport cache. PvE starter zones retain normal respawn behaviour even when their containing region is marked as frontier.

Frontier death respawns restore life before moving so border keeps in another region are reachable. Revived followers walk back to their group without catch-up teleports; across regions they wait at safety to regroup. A returning bot does not displace a surviving leader. If no safe keep or loaded border destination is available, the bots wait dead and retry instead of reviving at the corpse.

## Bot kill rewards and individual stealth detection

Eligible player kills of autonomous bots award normal realm points. The ordinary grey-con and recent-death worth rules still apply. Companion and generic fake players retain their existing zero-RP policy; this change does not add XP or bounty-point rewards for bot kills.

A shared player target does not share stealth detection. Every bot must be able to see and detect that player through its own normal player detection rules before targeting, assisting, retaining a cached target or counting it for area-spell selection. A bot drops an undetectable player target, stops its attack/chase and offensive cast, and disengages its controlled pet from that target. Other group members who can legitimately detect the player at close range can continue fighting.
