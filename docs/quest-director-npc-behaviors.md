# Quest Director NPC behavior routing

Quest-owned actors and NPC Director actors are not identified the same way at runtime.

## XML metadata

An NPC Director actor is spawned from an `.npc.xml` definition and is identified by its Director definition ID. For the common case where the quest-facing ID and Director definition ID are the same, specify only `npcId`:

```xml
<npc npcId="epic-hibernia-harmony-blademaster-lough-gur">
  <on-interact>
    <actions>
      <start-attack target="event-player" />
    </actions>
  </on-interact>
</npc>
```

`npcId` is the quest-facing target used by objectives. When the NPC Director registry contains a definition with that same ID, Quest Director automatically uses it as the behavior route to the spawned actor's `NpcDirectorBrain.DefinitionId`. The runtime cannot reliably use `InternalID` for these script-owned actors, so the inference is what makes interaction, whisper, and item-delivery dispatch reach the scripted actor.

Use an explicit `directorId` only when the quest-facing `npcId` differs from the Director definition ID:

```xml
<npc npcId="quest-facing-npc" directorId="scripted-actor-definition">
  ...
</npc>
```

The optional `directorId` belongs on `<steps><step><npc-behaviors><npc>` behavior entries. It is not needed on an ordinary database NPC behavior, and it should not be added as a substitute for the `npcId` used by quest objectives.

## Encounter behavior

Keep a scripted encounter passive until its quest event starts it. `passive` controls the actor's normal aggro behavior; `directorId` controls whether the quest event reaches the actor. Fixing routing does not require removing the passive flag.

## Verification

`QuestDirectorXmlLoaderTests.ScriptOwnedQuestNpcBehaviorsCanOmitRedundantDirectorIds` scans every checked-in quest and NPC Director XML file and ensures redundant duplicate IDs are not required. The companion inference test verifies the runtime resolution rule. Run the focused tests after adding or changing quest behavior:

```powershell
dotnet test Tests\UnitTests\blackthorn\Blackthorn.UnitTests.csproj --no-restore --filter "FullyQualifiedName~ScriptOwnedQuestNpcBehavior"
```

This check is intentionally repository-wide so a fix for one epic quest does not leave the same routing defect in another realm or quest chain.
