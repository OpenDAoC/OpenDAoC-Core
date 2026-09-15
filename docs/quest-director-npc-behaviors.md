# Quest Director NPC behavior routing

Quest-owned actors and NPC Director actors are not identified the same way at runtime.

## Required XML metadata

An NPC Director actor is spawned from an `.npc.xml` definition and is identified by its Director definition ID. When a quest adds behavior for that actor, the behavior must include both attributes, with the same value:

```xml
<npc npcId="epic-hibernia-harmony-blademaster-lough-gur"
     directorId="epic-hibernia-harmony-blademaster-lough-gur">
  <on-interact>
    <actions>
      <start-attack target="event-player" />
    </actions>
  </on-interact>
</npc>
```

`npcId` is the quest-facing target used by objectives. `directorId` routes the behavior to the spawned actor's `NpcDirectorBrain.DefinitionId`. The runtime cannot reliably use `InternalID` for these script-owned actors, so leaving out `directorId` makes the behavior block invisible to interaction, whisper, and item-delivery dispatch. A scripted encounter may then appear friendly and actions such as `start-attack` will never run.

The `directorId` belongs on `<steps><step><npc-behaviors><npc>` behavior entries. It is not needed on an ordinary database NPC behavior, and it should not be added as a substitute for the `npcId` used by quest objectives.

## Encounter behavior

Keep a scripted encounter passive until its quest event starts it. `passive` controls the actor's normal aggro behavior; `directorId` controls whether the quest event reaches the actor. Fixing routing does not require removing the passive flag.

## Verification

`QuestDirectorXmlLoaderTests.ScriptOwnedQuestNpcBehaviorsDeclareMatchingDirectorIds` scans every checked-in quest and NPC Director XML file. It fails if a behavior targets an NPC Director definition without a matching `directorId`. Run the focused test after adding or changing quest behavior:

```powershell
dotnet test Tests\UnitTests\blackthorn\Blackthorn.UnitTests.csproj --no-restore --filter "FullyQualifiedName~ScriptOwnedQuestNpcBehaviorsDeclareMatchingDirectorIds"
```

This check is intentionally repository-wide so a fix for one epic quest does not leave the same routing defect in another realm or quest chain.
