# Classic 1.65 Epic Quest campaign

Status: implemented as live Director content

The campaign exposes only the classic-source epic chapters represented by the local archive, packet logs, and Allakhazam/ZAM corroboration. It does not add a later shared level-35–50 continuation. Historical claims and source confidence are documented in [daoc-1.65-class-epic-quests.md](research/daoc-1.65-class-epic-quests.md).

## Campaign shape

The implementation contains 72 Quest Director definitions and 17 NPC Director definitions:

- 67 classic prologue chapters: one chapter per historical institution/path at levels 7, 11, 15, 20, 25, and 30, plus the additional documented Midgard Mystic chapter;
- 5 nested classic quest definitions restored from the source material;
- 11 fixed chroniclers: Academy, Church, Defenders, Shadows, Mystic, Rogue, Seer, Viking, Essence, Focus, and Harmony.
- 6 fixed legacy encounters formerly created by class quest scripts: Bechard, Silcharde, Sister Blythe, Kelic, Loken, and Ydenia of the Seithkona.

Every epic definition now uses `visibility="live"`. The quests may be offered and started, and the supporting chroniclers and fixed legacy encounters may spawn after the updated content is deployed and the Director registries are reloaded (or the server is restarted).

## Historical prologues

| Realm | Institution/path | Eligible 1.65-era classes represented |
|---|---|---|
| Albion | Academy | Minstrel, Sorcerer, Wizard |
| Albion | Church | Cleric, Paladin |
| Albion | Defenders | Armsman, Friar, Scout, Theurgist |
| Albion | Shadows | Cabalist, Infiltrator, Mercenary, Necromancer, Reaver |
| Midgard | Mystic | Runemaster, Spiritmaster, Bonedancer |
| Midgard | Rogue | Hunter, Shadowblade |
| Midgard | Seer | Healer, Shaman |
| Midgard | Viking | Warrior, Berserker, Skald, Thane, Savage |
| Hibernia | Essence | Bard, Champion, Enchanter, Nightshade |
| Hibernia | Focus | Eldritch, Hero, Ranger, Warden |
| Hibernia | Harmony | Blademaster, Druid, Mentalist, Animist, Valewalker |

The source record often preserves titles and plot motifs without complete patch-exact dialogue or scripting. Each prologue therefore identifies itself as a Blackthorn adaptation rather than presenting invented connective material as verbatim Mythic content.

## Classic-only boundary

The former authored shared chapters at levels 35, 40, 45, and 50 are intentionally absent. Level-30 classic chapters complete without a `nextQuestId`, so players are not offered invented continuations. Quest-owned actors that are still required by classic prologue encounters remain available.

## Rewards

Classic prologue rewards retain source names and add explicit Blackthorn balance supplements. Every main chapter supplies XP, coin, and class-appropriate equipment; nested payouts count toward the chapter budget. Missing equipment stats and unusable assignments use production-verified bases. See [the reward policy, payouts, provenance, and rollout notes](epic-quest-rewards.md).

## Release checklist

Post-promotion staging checks:

1. copy/build the canonical Director folders into a staging server;
2. run `/npcdirector reload` before `/questdirector validate` and `/questdirector reload`;
3. smoke one complete classic prologue per realm;
4. test abandon cleanup and reconnect persistence while carrying each recurring quest item;
5. confirm classic boss availability and travel directions in the live world;
6. validate all source-named reward definitions against the live database.

Automated checks currently cover XML parsing, unique IDs, classic prologue completion, stable NPC Director kill credit, reward syntax, visibility enforcement, and compilation.

Quest behavior routing rules and the regression check for scripted NPC references are documented in [quest-director-npc-behaviors.md](quest-director-npc-behaviors.md).
