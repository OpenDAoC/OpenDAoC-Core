# Blackthorn Epic Quest Redesign

Status: superseded design exploration, 2026-08-21

The implemented direction now follows the researched 1.65 cadence and the requested convergence boundary: eleven class-house/path prologues at levels 7, 11, 15, 20, 25, and 30, followed by one shared campaign per realm at 35, 40, 45, and 50. See [the 1.65 research report](research/daoc-1.65-class-epic-quests.md). The material below is retained as earlier design reasoning; its proposed 10/20/30/40/45/50 cadence and fully shared low-level structure are not the current specification.

This proposal separates two goals which are easy to conflate:

1. Preserve the identity of a class epic: the realm recognizes what the character has become and awards class-specific armor.
2. Make the playable content healthy on a server where finding several players on the same historical line is unreliable.

## Recommendation

Build **one shared epic campaign per realm**, with **class-flavoured framing and class-specific rewards**, rather than one campaign per class or one campaign per historical archetype.

At major chapters, offer a paired alternative:

- **PvE or RvR** for martial chapters.
- **PvE or craft/support** for preparation chapters.
- Occasionally **RvR or craft/support**, where both genuinely express service to the realm.

Do not create three complete PvE, RvR, and crafting campaigns. That triples authoring and testing, fractures the population again, and guarantees that one route becomes the optimal chore. Alternatives should be short ways through the same story beat; every player rejoins the shared campaign immediately afterward.

The reward should remain class-specific. The journey need not be class-exclusive for the ending to say, “this is what your class means to the realm.”

## Why not preserve the old grouping?

The historical groupings are useful flavour, not a sufficient matchmaking system. The surviving level-50 implementations group classes by guild/path or base archetype, and later expansion classes were folded into those buckets. They do not consistently produce a functional party. A Midgard Seer line, for example, contains Healer and Shaman; a Rogue line contains Hunter and Shadowblade. Requiring matching quest eligibility therefore reduces the available population without guaranteeing the roles needed for the encounter.

Use the old guilds and paths as **voices within the shared campaign**:

- A class trainer or guild representative introduces and interprets each chapter.
- The realm-wide objective sends all classes to the same places and threats.
- Dialogue, optional preparations, and the final armor remain class-aware.

This retains reroll flavour without turning rerolls into duplicated mandatory content.

## Campaign shape

Use six milestone chapters, unlocked across levelling rather than left until 50:

| Level | Chapter purpose | Expected play | Reward |
|---:|---|---|---|
| 10 | Calling | Solo, local, class-flavoured initiation | One visible armor piece or cosmetic token |
| 20 | Service | Solo/duo; first PvE-or-support alternative | Second armor piece and useful progression reward |
| 30 | Realm under pressure | Solo baseline; PvE-or-battleground alternative | Third armor piece |
| 40 | Alliance | Shared realm objective designed for spontaneous cooperation | Fourth/fifth armor pieces |
| 45 | Muster | Preparation plus a choice of PvE, RvR, or communal contribution | Final preparation reward |
| 50 | Reckoning | Realm-shared capstone, scalable or credit-friendly | Remaining pieces, title, and complete class appearance |

The exact level cadence can change, but awarding pieces along the way is important. If the only meaningful payoff is the complete suit at 50, the rational behaviour is again to ignore the levelling chapters and return over-levelled.

## What “shared” means

All characters in a realm receive the same chapter ID and can advance from the same encounter. Class identity appears at the edges, not in mutually exclusive objective eligibility:

```text
class trainer introduction
          |
          v
shared realm chapter ---- optional class-specific conversation/preparation
          |
          v
paired OR objective (PvE / RvR / support)
          |
          v
shared consequence and next chapter
          |
          v
class-specific armor selection at milestones
```

Credit rules should favour cooperation:

- Give encounter credit to eligible nearby group members, not only the killing blow or item looter.
- Avoid rare random drops and single-player consumable spawns.
- Keep required world bosses available, quickly respawning, or explicitly summoned by the quest.
- Scale ordinary required combat for solo completion; make the capstone faster or richer with a group, not blocked without one.
- Let a level-50 helper assist without invalidating the levelling player's credit.

## How alternatives should work

The existing reward-quest system has `GoalGroup`: goals sharing a non-zero group run concurrently, and completion of any member satisfies the whole group. Keep capture is already a supported goal. This is enough for **local OR gates**, which is the right initial scope.

Good alternatives represent the same narrative result:

| Story beat | PvE route | RvR route | Craft/support route |
|---|---|---|---|
| Break an enemy supply line | Defeat its named quartermaster | Capture or help capture a qualifying keep | Produce and turn in siege provisions |
| Prove the border is vulnerable | Scout and survive a hostile landmark | Kill guards or participate in a keep capture | Repair/prepare equipment for the muster |
| Consecrate the final armor | Recover a focus from a named threat | Earn a bounded amount of frontier participation | Have an eligible crafter complete a ceremonial commission |

Bad alternatives are incomparable chores (“kill 10 wolves OR craft 200 boots”), depend on uncontrollable rare events, or allow one route to be completed passively.

### Narrow backend additions worth making

Add only events that can be credited clearly and cannot be trivially exploited:

1. **Realm participation credit**: bounded RP earned in an appropriate battleground/frontier region, with anti-AFK and repeat-victim protections inherited from normal rewards.
2. **Relic participation**, if desired later: credit participation in the successful objective, not merely possession at one instant. This should not be required for the main campaign because relic events are too population- and schedule-dependent.
3. **Craft commission**: craft a quest-specified category/quality or contribute a bounded material bundle. Prefer account/character contribution limits and trade-aware attribution.

Do not make relic capture part of the first release. Keep capture is already expressive enough to test whether players actually choose RvR alternatives.

## Experience brief

This is a campaign-level brief; each realm should express it in its own mythology.

- **Player fantasy:** Become a publicly recognized champion whose class discipline is one way of serving the whole realm.
- **Hook:** A threat is attacking the compact, oath, or sacred balance that makes the realm cohere.
- **Gameplay promise:** The player investigates a realm-wide danger, prepares the realm by a preferred form of service, and joins other classes for shared confrontations.
- **Signature moment:** At level 50, representatives of the realm's formerly separate class institutions visibly contribute to the player's investiture before the class-specific armor is awarded.
- **Escalation:** Local anomaly -> regional conspiracy -> frontier consequence -> realm-wide reckoning.
- **Reveal:** The apparent class-specific problems are coordinated expressions of one attack on the realm.
- **Payoff:** A complete, class-specific appearance; a title; and a public investiture that acknowledges prior route choices without changing reward power.
- **Route shape:** Each chapter uses one focused region or outward route and ends near the next useful hub; no repeated capital-city courier loops.
- **Friction risks:** Empty-line gating, over-levelling, camped bosses, rare drops, frontier objectives at dead hours, crafting expense, and route imbalance.

## Realm identities

Use a distinct shared premise per realm rather than translating names into the same plot.

- **Albion — The Broken Compact:** The institutions founded to hold Arthur's realm together have each preserved only part of an old oath. The player repairs the compact through duty, witness, and a final investiture. Class houses supply different interpretations and armor, while every class defends the same kingdom.
- **Midgard — The Doom All Houses Share:** Seers, mystics, hunters, and warriors mistake separate omens for separate dangers. The player proves they are one approaching doom and binds the clans to face it without surrender. Class identity is expressed through how each tradition reads and answers fate.
- **Hibernia — The Covenant of the Three Worlds:** Court, grove, and mortal settlement have each broken a different term of an old pact. The player restores the crossings without surrendering Hibernia to the hidden powers. Class paths offer distinct rites and final vestments, but the land's wound is shared.

## Proposed first vertical slice

Implement **one level-30 chapter in one realm** before committing to three full campaigns.

The slice should test:

- one realm-wide quest accepted through any eligible class trainer;
- one class-aware introduction;
- one `GoalGroup` pairing of a named PvE objective and a keep-capture objective;
- shared encounter credit;
- one common reunion scene;
- two class-specific reward outcomes using the same quest completion.

Measure route selection, completion time, abandonment, level at completion, grouping rate, and how often a player is blocked by frontier availability. If the RvR route is rarely chosen, change its availability or framing before multiplying content.

## Current implementation cautions

- The compiled Blackthorn epic work under `GameServer/blackthorn/quests/Epic Quests/` is Albion-only and already contains substantial hand-authored class-line content. Treat it as material to salvage, not as an architecture to copy across all realms.
- The older scripts under `GameServer/scripts/quests/*/epic/` are useful evidence for class-specific level-50 armor and historical groupings, but they represent only the final quest implementations in this checkout.
- `GoalGroup` alternatives exist in the reward-quest runtime and UI.
- The JSON quest loader currently returns early from `LoadAllQuests` under a `//temporary disable` marker. Do not choose JSON as the production epic format until that deployment gate is intentionally resolved.
- The JSON schema does not currently expose `GoalGroup`, even though the underlying reward-quest model supports it. The quest creator/database path or a small JSON-loader extension is required for authored OR gates.

## Decision summary

1. One epic campaign per realm.
2. Class-flavoured framing and class-specific armor; no class-exclusive main objectives.
3. Milestone rewards while levelling, not one delayed payoff at 50.
4. Short OR gates inside one story, not three independent modality campaigns.
5. Solo-completable baseline, cooperation-friendly shared credit, group-enhanced capstones.
6. Ship and measure one level-30 vertical slice before writing the complete trilogy.
