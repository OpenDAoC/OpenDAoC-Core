# XML Quest Director contract (v1)

Quest Director files end in `.quest.xml`. The natural root is `<quest>`; identity and offer configuration are attributes on that root. Element and attribute names are case-sensitive. Unknown blocks, malformed values, duplicate IDs, raw movement coordinates, and unresolved database references reject the complete reload batch.

Repository-authored definitions live under `GameServer/blackthorn/director/quest`; NPC definitions live beside them under `GameServer/blackthorn/director/npc`. The build copies both canonical folders into the runtime `quest-director` and `npc-director` directories scanned by `DirectorStartupService`. The legacy root folders remain build inputs for existing examples and definitions during migration.

Root definitions may use `visibility="draft"`, `visibility="archived"`, or `visibility="live"` (the default). Draft and archived quests remain parseable, reference-validatable, and addressable for diagnostics, but they are excluded from quest-giver offers, cannot start, and do not synchronize inline item templates. Draft and archived NPC Director definitions are likewise loaded for reference validation but are never spawned. Promotion to `live` is therefore the explicit publication step.

## Publish, reload, and start

Saving in the DB editor commits the canonical XML file to GitHub; it does not by itself modify an already-running GameServer process. A normal build/deployment copies `GameServer/blackthorn/director/quest/*.quest.xml` into the server output's `quest-director` directory and copies NPC definitions into `npc-director`. For a local server that is already running, copy or build the updated content into those runtime folders before reloading.

## Database overrides

The `directoroverload` table optionally replaces a Director file during startup or reload. `Key` identifies the file and `Contents` contains the complete replacement XML document. Keys may be the path relative to the Director directory (for example, `epic/albion/chapter.quest.xml`), the runtime path, or the file name. A matching row takes precedence over the file; without a matching row, the file is loaded normally. The same table is used for both Quest Director (`*.quest.xml`) and NPC Director (`*.npc.xml`) definitions.

Use the GM commands in this order:

1. `/questdirector status` — confirms the exact runtime folder and currently loaded definition count.
2. `/questdirector validate` — parses and validates the complete folder without replacing the active registry.
3. `/questdirector reload` — atomically loads valid files and preserves the previous registry if any file fails.
4. `/questdirector start <quest-id>` — starts that exact root `<quest id="...">` for the invoking GM.

If Start reports that a definition was not found, check that the XML exists in the runtime folder reported by Status, then run Validate and Reload. The repository filename and display name are not the runtime lookup key; the root `id` is.

```xml
<quest id="stable-id" version="1" name="Player-facing name"
       startNpcId="Mob.ObjectId" minLevel="1" maxLevel="50" repeatLimit="1">
  <summary>Short journal summary.</summary>
  <story>Long-form story.</story>
  <eligibility><!-- condition blocks --></eligibility>
  <on-accept><message>Your hunt begins.</message></on-accept>
  <on-decline><message>Return if you change your mind.</message></on-decline>
  <state><variable name="branch" initial="unset" /></state>
  <steps><!-- ordered step blocks --></steps>
  <on-abandon>
    <remove-item itemId="borrowed_relic" count="1" />
    <message>The relic hunt has been abandoned.</message>
  </on-abandon>
  <rewards experience="0" money="0" realmPoints="0" bountyPoints="0">
    <item itemId="ItemTemplate.Id_nb" count="1" choice="false" class="Armsman" />
  </rewards>
</quest>
```

`<on-abandon>` is optional. Its actions run when `/directorquest abandon <quest-id>` is confirmed, before the runtime is detached. Use it for cleanup and feedback. Recursive terminal actions (`complete-quest`, `fail-quest`, and `abandon-quest`) are invalid in this hook.

`<on-accept>` runs once after acceptance and before first-step actions. `<on-decline>` runs without creating a runtime, so actions that require active quest state (`set-state`, `clear-state`, `start-timer`, and terminal actions) are invalid there.

Root attributes:

| Attribute | Type/default | Meaning |
|---|---|---|
| `id` | required string | Stable persistence/reload identity. Never recycle. |
| `version` | integer, `1` | Author revision used in diagnostics/rebinding. |
| `name` | required string | Player-facing quest title. |
| `startNpcId` | required string | Exact `Mob.ObjectId` or NPC Director definition ID, validated and cached during load. |
| `minLevel`, `maxLevel` | 1..50 | Eligibility band; defaults 1 and 50. |
| `repeatLimit` | integer, `1` | `0` means unlimited; otherwise lifetime completions. |

Interacting with the matching `startNpcId` presents an accept/decline dialog containing the quest name, summary, and first instruction. Acceptance rechecks range, definition version, level range, eligibility, active state, and repeat limit before creating the per-player runtime. When one giver has several available quests, the dialogs show their position and advance through every eligible offer in deterministic display-name order as the player declines them.

Players can use `/directorquest` to list active Quest Director quests, `/directorquest <quest id>` to see the current step, instruction, objective, and counted progress, or `/directorquest abandon <quest id>` to open a confirmation before abandoning. Selectable completion rewards use `/questreward <quest id> <item id>` after the runtime presents the available choices.

Each `<step id="stable-step-id" optional="false">` may contain a concise `<title>` for the journal/workbench, a player-facing `<description>`, optional `<conditions>`, required `<objectives>`, and optional `<on-start>` / `<on-complete>` action lists. Older files without `<title>` fall back to the description or step ID. Step IDs are persistent migration anchors: renaming or removing the active step leaves that live quest bound to its previous valid definition. Objectives in a step are ANDed. Conditions are ANDed; `not="true"` negates one condition. Ordered steps are linear in v1; state conditions provide explicit branches by skipping inapplicable optional steps.

### Step-scoped NPC behavior

Quest-only NPC reactions live inside the relevant step. Step membership is implicit: handlers run only for the interacting player while that player's Quest Director runtime is on the containing step. Other players see the NPC's normal behavior.

```xml
<npc-behaviors>
  <npc npcId="Mob.ObjectId" directorId="village-sage">
    <on-interact>
      <conditions><event-player-within radius="500" /></conditions>
      <actions><say-to-player target="event-player">Ask me about the [oath].</say-to-player></actions>
    </on-interact>
    <on-whisper phrase="oath">
      <actions><say-to-player target="event-player">Then listen carefully.</say-to-player></actions>
    </on-whisper>
  </npc>
</npc-behaviors>
```

`directorId` is optional and references an existing `*.npc.xml` definition. Its events and initial state are inherited, then inline handlers are appended as step-specific extra logic. A reference-only `<npc ... />` is valid. If the world NPC already runs that exact Director definition, inherited handlers are not dispatched twice; only the inline additions run through quest scope.

The nested events use the NPC Director condition/action contract directly. Quest scope dispatches `on-interact` and `on-whisper`; ambient/combat/tick events remain owned by standalone NPC Director definitions. Delayed inline actions are rejected with a load diagnostic until quest-scoped runtimes have a tick lifecycle, so accepted XML never silently queues work that cannot run. Runtime adapters should create player-bound state with `QuestDirectorRegistry.CreateRuntime(id, player)` and detach it on completion or abandonment.

For live verification, a GM can use `/questdirector start <questId>`, `/questdirector step <questId> <stepId>`, and `/questdirector stop <questId>`. These commands bind only the invoking player and make it easy to confirm that the same NPC responds differently as the active step changes.

### Runtime execution

`CreateRuntime(id, player)` starts the first step, executes its `on-start` actions, and subscribes one player-scoped adapter set. Interactions, whispers, delivered items, enemy kills, collected items, used inventory slots, area entry, and timer expiry feed the same deterministic state machine. Counted progress uses stable step/objective keys; completing an objective atomically applies state and terminal actions, runs `on-complete`, advances in document order, then runs the next step's `on-start` actions.

World actions execute `say`, `message`, `dialogue`, `give-item`, `remove-item`, `start-timer`, and `follow-db-path`, including configured delays. A named `start-timer` signals only a timer objective with the same `target`; an untargeted timer objective starts automatically with its step. Completion grants XP, money, realm points, bounty points, and item rewards. A fixed reward item may use `class="Armsman"`; the value follows the same class-name, base-class-name, or numeric-ID matching rules as an eligibility `<class>` condition, and only matching players receive that item. Class-filtered choice rewards are rejected because reward choices are presented without a player filter. When rewards marked `choice="true"` exist, the runtime enters a persisted `AwaitingRewardChoice` state and lists the valid item IDs; the player selects one with `/questreward <quest id> <item id>`. The selected item ID is checkpointed before delivery, so reconnecting resumes the exact choice instead of silently selecting or losing one. Item templates for one action/reward batch are loaded together rather than fetched one at a time. Full-backpack rewards fall to the ground with a player warning.

Eligibility conditions are combined with AND. Use `<class value="Armsman" />` for one class or `<class-any value="Armsman, Friar, Scout, Theurgist" />` when a guild/path quest is open to any class in a comma-separated set. Each entry follows the same promoted-name, base-name, or numeric-ID matching rules. Fixed NPC Director definition IDs are valid quest givers and friendly NPC objective targets. A hostile NPC Director definition (`realm="0"`) is also a valid `<kill mobId="..." />` target; kill credit uses its stable Director ID instead of its transient world-object ID.

Every active Quest Director quest is also projected into the player's native quest journal. Its current step, instruction, objective target, and numeric progress update from the canonical runtime; reward-choice state is explained in the journal. The projection owns no separate database state. Abandoning the journal entry invokes the same Quest Director abandonment path and cleanup hooks, and terminal quests are removed automatically. `/directorquest` remains available as a detailed fallback when a client's journal is full.

Steps may branch with an ordered `<transitions>` list. The runtime takes the first transition whose nested `<conditions>` all match; every explicit list must end with one unconditional fallback. Targets must exist, duplicate targets and unreachable steps are rejected, and cycles are forbidden. A step without `<transitions>` retains backwards-compatible fall-through to the next listed step. For example:

```xml
<transitions>
  <transition to="bold-route">
    <conditions><state-is name="approach" value="bold" /></conditions>
  </transition>
  <transition to="safe-route" />
</transitions>
```

Active runtime snapshots are stored per character in `DOLCharactersXQuestDirector`. Each matched objective checkpoints version, stable step ID, status, completion count, variables, objective counters, any selected reward, and the authored failure/abandonment reason. Quit and linkdeath flush all attached runtimes; `GameEntered` restores every active or reward-pending row in one query. Restoration validates the quest identity and active step against the current registry and never replays already-run `on-start` actions. Reward delivery uses a persisted `RewardsPending` checkpoint and retries after a disconnect; this intentionally favors delivery over silently losing rewards if the process stops during the final handoff. Invalid snapshots remain stored and produce a diagnostic so operators can recover them rather than silently losing player progress. Starting a quest enforces its level range, eligibility conditions, active-instance uniqueness, and lifetime `repeatLimit` (`0` means unlimited).

## Automatic rewards

`experience` takes a number, `epic`, or `auto`. `epic` pays the player's own level x one yellow-con kill at that level x 2, whatever the quest's level, so it suits epics and storylines meant to stay worthwhile at any level. `auto` pays for the work the quest asks for, priced at the player's level from `minLevel` up to 4 levels above it.

Write `experience="auto"` and/or `money="auto"` on `<rewards>` to have the amounts computed on load
(`QuestDirectorRewardCalculator`) instead of guessed. The calculator counts the quest's work in
units, one unit being a kill of an even-level, non-named mob:

- kill / encounter (a target named by `match="name"` is the spawn of that name closest to `minLevel`): `count` x level factor (1 + 0.12 per level the target is above or below
  `minLevel`, clamped 0.4-2.5) x 3 if named x its `healthMultiplier`, plus every add its own cues and
  events summon;
- talk (interact) 0.5, a whispered answer 1, every foe the quest spawns as a kill, deliver 1, use or equip an item 0.5, each collected item 1,
  enter an area 2, a timer 1 per minute; an "any N of M" step counts its cheapest N objectives;
- travel: each leg between steps (and back to the giver) is the quickest `/travel` route for the giver's realm
  with every teleport unlocked (walking, teleporters, horse routes, dungeon doors), 1 unit per 30 seconds, at most 10
  minutes a leg, or 3 units when no route exists; a summoned encounter with no fixed spawn adds no leg;
- x1.25 when any fight the player does is 5+ levels above `minLevel` or has `healthMultiplier` 4 or more (group);
  a fight in an "any N of M" step the player can skip does not count.

Experience is units x one mob's experience x 1.5 (no share-of-a-level floor: a mob is 0.09% of a level at 50), capped at 40%
of the level (60% up to level 15, sliding to 40% by level 20: early levels are only 15-25 kills, and
zone tasks there pay about twice grinding) and by how much of the quest is fighting (the whole cap at
6+ units of kills and quest-spawned foes, half for a quest with none, so a talk-only quest never reaches what a fight-heavy one reaches), where the level is the player's own when they finish, clamped to `minLevel`..`minLevel`+4
(each level needs about a third more experience than the last, so a single `minLevel` price was a
sliver of a level for anyone a few levels over; generated zone tasks are always made at the player's
level and offered up to 4 over). Money is
units x one mob's coin drop at `minLevel` x `MONEY_DROP` x 2. `/questdirector rewards <quest id>`
prints the step-by-step breakdown; the load log prints each auto quest's total.

Every quest should come to **1.3 to 2.2 units per level** of its `minLevel` (a level 45 quest 58-99
units): add kills and steps rather than raising the rate, and no step asks for more than 20 kills of one
mob. The load log warns about an auto quest outside the range.

ZoneTaskGen tasks are priced the same way: each camp's kills against the task's level, plus the
`/travel` time from the giver to the first camp and between camps (area tasks start at their camp, and
no walk back: a task finishes anywhere). Camp kill counts are raised, one kill at a time to the camp
asked for the fewest, until the task reaches 1.3 units per level, never past 2 clears of a camp's spawns
or 20 kills; a task over 2.2 units per level loses kills from its biggest camp.
A task pays at the player's level or its own, whichever is lower, under the same cap; the units are
stored on the task (`Metadata.AutoUnits`, `AutoFightUnits`), and tasks made before that keep their old price.

## Condition blocks

| Block | Attributes |
|---|---|
| `level` | `value` |
| `realm` | `value` |
| `class` | `value` |
| `quest-completed`, `quest-active` | `questId` |
| `has-item` | `itemId`, `count=1` |
| `state-is` | `name`, `value` |
| `in-area` | `value` (exact Area ID) |
| `near-npc` | `value` (Mob ObjectId), `radius` |

All condition blocks also accept `not="true"`.

## Objective blocks

| Block | Attributes |
|---|---|
| `interact-npc` | `npcId` |
| `whisper-npc` | `npcId`, `phrase` |
| `kill` | `mobId`, `count=1` |
| `collect-item` | `itemId`, `count=1` |
| `use-item` | `itemId`, `count=1` |
| `deliver-item` | `npcId`, `itemId`, `count=1` |
| `enter-area` | `areaId` |
| `timer` | `duration` as `hh:mm:ss`; optional `target` for a named timer started by `start-timer` |

NPC/mob identifiers are exact `Mob.ObjectId`; item identifiers are exact `ItemTemplate.Id_nb`; areas use stable database IDs. Runtime matching never queries the database.

## Action blocks

| Block | Attributes/content |
|---|---|
| `say` | `npcId`; element text is world speech |
| `message`, `dialogue` | element text |
| `give-item`, `remove-item` | `itemId`, `count` |
| `set-state` | `target` (variable name), `value` |
| `clear-state` | `target` |
| `start-timer` | `target` (timer name), `value` (`hh:mm:ss`) |
| `complete-quest`, `fail-quest`, `abandon-quest` | optional text |
| `follow-db-path` | `npcId`, `pathId`; fixed world movement must use this block |
| `despawn-summons` | `npcId`; remove summons owned by a quest-scoped NPC behavior |

`spawn-npc-director` may also specify `regionId`, `x`, `y`, `z`, and optional `heading` for an exact summon location. Without those attributes, `radius` is applied around the acting NPC as usual.

World-facing actions accept `delay="hh:mm:ss"`. Pending delayed actions are checkpointed with their UTC due time, restored after reconnect/restart, and removed from persistence before their world mutation so they are not replayed after another restart. Atomic state and terminal actions (`set-state`, `clear-state`, `complete-quest`, `fail-quest`, and `abandon-quest`) intentionally reject delays. Reload validation resolves NPCs, hostile/friendly realm expectations, items, areas/zones, reward items, quest dependencies, and database paths in one cold batch. Validation success atomically swaps the immutable registry. A failure preserves the prior registry and all live behavior. Per-player runtime state stores quest ID, definition version, stable current step ID, status, state variables, objective progress, and pending delayed actions. Compatible definitions rebind by quest/step ID and preserve progress; incompatible live instances retain their previous definition until completion/abandon or a future compatible reload.

## Explicit v1 boundaries

The language is intentionally not a general-purpose scripting language. Escort AI, dynamic spawn/despawn, wave orchestration, arbitrary arithmetic, raw coordinates, custom boss logic, and concurrent graph execution are deferred. Those mechanics belong in narrow typed blocks or the NPC Director, then can be referenced declaratively in a later contract revision.
