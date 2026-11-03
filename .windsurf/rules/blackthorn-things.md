---
trigger: always_on
---

To generate quest items: BTUTils.CreateQuestItem
To get a BTPlayer's influence: player.GetEntityInfluence
To increase a BTPlayer's influence: player.IncreaseEntityInfluence
Quests are built out of steps, which use EPlayerAction and Triggers.
You can create custom TriggerResults, look at TriggerResult_TownInteractionHandler for inspiraton