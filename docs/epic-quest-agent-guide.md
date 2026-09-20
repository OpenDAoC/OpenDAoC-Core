# Epic Quest Authoring and Audit Contract

This document is the working contract for agents changing the XML epic quests under
`GameServer/blackthorn/director/quest/epic/`. Read it before editing a quest. The goal is
that a player can follow the source quest, the journal can explain the current action, and
the runtime cannot silently accept a structurally incomplete definition.

## 1. Start routing is class-specific only when the source says it is

`startNpcId` is the fallback giver. If `<offer-npcs>` contains class-specific entries,
`QuestDirectorOfferService` uses those entries for the matching numeric class. Adding one
entry therefore changes who can offer the quest; it does not merely annotate the XML.

For a trainer-started epic:

1. Put every eligible class in `<offer-npcs>`.
2. Use the exact production NPC ID for that class's trainer.
3. Make the first step a class-trainer interaction (normally `requiredObjectives="1"`
   with one objective per eligible trainer), then route into the shared story.
4. Keep fixed-giver continuation chapters fixed-giver. Do not add guessed trainer IDs to
   a continuation just because its eligibility contains several classes.

Numeric IDs are the authoritative class contract. Do not infer an NPC ID from a name,
another realm, a reward class, or a nearby quest. Verify new world anchors with the
read-only production database before authoring them. If that connection is unavailable,
leave the mapping in the audit report instead of substituting a guess.

## 2. Every whisper is a same-step conversation

A `<whisper-npc>` objective is a clickable player response, not a journal-only link. The
same step must contain:

```xml
<npc-behaviors>
  <npc npcId="the-speaking-npc">
    <on-whisper phrase="exact phrase">
      <actions>
        <say-to-player target="event-player">NPC response and the next instruction.</say-to-player>
      </actions>
    </on-whisper>
  </npc>
</npc-behaviors>
<objectives>
  <whisper-npc npcId="the-speaking-npc" phrase="exact phrase"
               prompt="The NPC asks whether you will [exact phrase]." />
</objectives>
```

The NPC ID and phrase must match case-insensitively. A response in `<on-complete>`,
`<message>`, or `<complete-quest>` is not a substitute: it is shown after progression,
when the old NPC behavior may already be detached. System text must never contain
`[clickable links]`; those links are inert outside NPC speech and whisper prompts.

Epic quest audits reject missing same-step whisper responses through the static
`QuestDirectorEpicStructureValidator` and `EpicQuestStructureValidationTests`. The general
XML loader retains its legacy fallback for older non-epic definitions, so do not treat a
successful parse as proof that an epic whisper is wired correctly.

## 3. Combat transitions must be explicit

An NPC that is friendly or passive in the shared world must not become globally hostile
just because an epic quest needs a fight. Use a quest-scoped NPC Director behavior and an
explicit `start-attack` action after the authored interaction or item hand-in. Realm `0`
encounter actors are player-attackable through the Director flag while remaining neutral
to ordinary realm hostility. Do not turn a shared world NPC aggressive globally to fix one
quest.

If the symptom is that a shared database NPC is already aggressive before the player can
interact, verify its production faction/realm/brain state first. The database audit is
read-only; a failed connection is a blocker for changing that world anchor, not a reason
to invent a replacement NPC.

## 4. Nested and prerequisite quest structure

Use separate quest definitions when the source names a child quest. A parent chapter must
wait on the child with an explicit `quest-completed` prerequisite/objective, and the child
must have its own journal entry, rewards, anchors, and provenance. Do not flatten a child
into unrelated parent steps merely because it is convenient for one test character: that
removes the separate map/journal state and causes the parent to dead-end when the source
expects a side quest. Use `<start-quest questId="..." />` only for a verified child whose
eligibility is satisfied by the parent; the action is persisted and the child appears as a
separate journal/map entry.

The Hibernia Path of Essence Moonstone source specifically distinguishes Merle's
Informant, the Maeve main chapter, and Criostoin's Promise. The repository now models
those as `hibernia-essence-epic-15-merles-informant`,
`hibernia-essence-epic-20-seek-the-moonstone-ii`, and
`hibernia-essence-epic-20-criostoins-promise`; Merle's child auto-starts after Moonstone I,
Moonstone II starts at Maeve, and the Promise child auto-starts from Moonstone II and is
explicitly awaited after Watcher Rylie.

## 5. Journal and rewards

The native journal description and goal are generated from the current step. Descriptions
should state the current action and location, not generic text such as “what you carry
now.” After every progression change, confirm the next step's description and goal are
the intended player-facing instructions.

The final completion reward package—completion XP/money and the class-filtered choice
gear—belongs in the quest's `<rewards>` block. Do not put that full epic reward set on an
intermediate step or on a child merely to make a test character advance. A step-level
`<give-item>` is still appropriate for a quest-state item that must be carried to the next
NPC; a step-level XP or money grant is only appropriate when the source explicitly awards
an intermediate payment rather than the chapter completion reward. When an NPC is supposed
to hand the same quest-state item back after receiving it, the delivery step must explicitly
`<remove-item>` and then `<give-item>` that item again. The generic delivery cleanup will
consume the handed-in copy, so omitting the re-give leaves the player without the item for
the next step. Class filters must be numeric or verified class names, and every eligible
class must receive the source-appropriate reward. A PR description must name the quest(s)
whose rewards changed.

## 6. Keep live step IDs and cover duplicate world rows

Active Director quests persist their current step ID in the character record. Once a quest
is live, do not rename an existing step just because a new route step was inserted before
it. Keep the old ID on the equivalent step, bump the quest version, and add a regression
test that restores a snapshot using the old ID. Renaming a live step makes the quest fail
to restore; the character can lose the journal entry while the persisted active row still
blocks a new offer.

If the production DB has more than one row for the same NPC name, bind every verified row
that should satisfy the interaction. Use one objective per NPC ID with
`requiredObjectives="1"`, and give each objective a matching `<on-interact>` behavior.
Never assume that the first UUID found for a duplicate name is the one the player will
click.

## 7. Required audit and PR record

Before opening a PR, an agent should:

1. Parse all epic XML files.
2. Run `EpicQuestStructureValidationTests` and the dialogue validation tests.
3. Report every class-routing warning, including fixed-giver exceptions and unresolved
   production anchors.
4. Check every realm/class sibling quest for the same failure mode; do not repair only the
   quest named in one report when the XML pattern is shared.
5. Validate changed NPC, mob, item, zone, and area IDs against the read-only production DB.
6. Re-check source provenance in `docs/research/epic-quest-source-matrix.md`.

The PR description must include:

- the exact quest IDs fixed and what each quest now does;
- the related Endoria report/message, summarized or linked when available;
- the cross-quest audit result and any sibling quests deliberately left unchanged;
- structural validator/test results;
- any live-DB verification blocker and the unresolved IDs it affects.

Useful focused commands:

```powershell
dotnet test Tests/UnitTests/blackthorn/Blackthorn.UnitTests.csproj --no-restore --filter "FullyQualifiedName~EpicQuest"
rg -n "<whisper-npc|<on-whisper|<offer-npcs|<start-attack" GameServer/blackthorn/director/quest/epic
```

The validator is deliberately database-free. Database reference validation remains a
separate read-only audit so CI can catch structure even when production is unavailable.

The current class-routing audit has eight warnings: the Cleric class (numeric `6`) is
missing from six Albion Church chapters, and the Spiritmaster class (numeric `27`) is
missing from two early Midgard Mystic chapters. Those trainer IDs were not guessed because
the live read-only DB connection was unavailable during this audit. The verified Runemaster,
Bonedancer, Sorcerer, Theurgist, Albion Defender, and Hibernia Path trainer mappings were
repaired; keep the warning count test synchronized when a new production-verified mapping
is added.

## 7. Current Endoria report provenance

The recent Endoria DM reports map to these repository rules and repairs:

- “Cad Goddeau I sends me to the Blademaster” maps to Hibernia Harmony 15: the objective is
  now the Old Hermit, while the shared Blademaster remains a neutral, passive,
  quest-attackable encounter rather than a globally hostile NPC.
- “Strange Matters Indeed” and the Albion Paladin trainer mismatch map to class-specific
  start routing: trainer-started chapters use the matching class trainer, and the Hibernia
  chapter begins with a one-of-four trainer interaction before its shared story.
- “My stolen skin” maps to Hibernia Essence 11 Roane Skin: the player prompt and whisper
  phrase now use the first-person wording consistently.
- “Macnol attacks before the Moonstone dialogue” maps to Hibernia Essence 15: Macnol is
  kept neutral until the quest-scoped interaction starts the fight.
- “Moonstone II starts at Merle and skips the side quests” maps to the nested graph: Merle's
  Informant is a child started after Moonstone I, Moonstone II starts at Maeve, and
  Criostoin's Promise auto-starts and must complete before the parent finishes.
- Reports of stale or clickable journal text map to the same-step whisper contract and the
  no-links-in-system-text validator. The full completion reward concern from PR 788 maps to
  quest-level `<rewards>` rather than final-step grant actions.
- “Hidden Eye has a chain-legging icon” maps to item presentation, not quest flow:
  keep the carried quest item on the generic eye/gem model (`110`) and the actual
  jewel reward on the jewel model (`114`). Do not copy an equipment model onto a
  quest item or reward just because the names match.
- “Scura Tragedia leads to the Roman fort instead of the Lost Tower” maps to shared
  landmark routing. When an epic NPC is reused by another chapter, move the shared
  actor and audit every quest that targets it; update their journal text together.
  For the Cornwall Lost Tower report, the player supplied `/loc 40,000 / 54,000`,
  which converts to region 239 global X/Y `392256/684784` using the checked-in zone
  offsets. The live DB still needs to confirm the exact Z/ground point before this
  coordinate should be treated as production-verified.
- Endoria's Wizard reports for `albion-academy-epic-30-legione-perso` and
  `albion-academy-epic-40-arc-of-ages` are also part of the current audit. Staff-shaped
  quest items and rewards must use a real staff model; a staff-looking name with a foil or
  buff-icon model is wrong. The Arc quest's state item must be wielded, then it must pass
  through the named Lethantis north platform, Forest Sauvage platform, and Hadrian's Wall
  Arc controllers before its five-second timer changes the Staff into the Tome.
- “Master Eadberth does not progress Passage of Eternity III” maps to two production rows
  named Master Eadberth in Caer Witrin. Both IDs are valid interaction targets, so the step
  accepts either one while requiring only one interaction.
- “Arc of Ages disappeared from my Minstrel after the fix” maps to renamed persisted step
  IDs. The new Lethantis and Forest Sauvage route steps stay new, while the Arc, survival,
  and Vismer steps keep their old `04-arc`, `05-survive`, and `06-vismer` IDs so active
  characters can restore.
- NPC Director encounter actors can declare `<behaviors><passive /></behaviors>` and an
  `<equipment>` block. Use passive behavior for a shared actor that should not randomly
  attack the player, and use quest-scoped `spawn-npc-director target="self"` when an actor
  must attack the current target. The equipment block is the supported way to dress a
  spawned actor; do not leave a source-described NPC naked or make a shared NPC globally
  hostile to fix one epic.
- `enter-area` objectives may use `description:<controller name>` only for a real
  code-backed `NPCArea` controller. The shared adapter emits that signal, and the database
  reference validator intentionally skips it. Do not use this prefix for guessed world
  locations or database-backed areas; those still need a production DB anchor.
- “Gunnolf does not return the Bone White Skull” maps to Midgard Rogue Epic 40: the
  Gunnolf handoff now removes and re-gives `rog40skull`, matching the documented same-item
  return pattern used by the other epic quest handoffs.
