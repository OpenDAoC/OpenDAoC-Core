# Epic quest testing API

Both endpoints require a current administrator token in the `BT` header. Routes are discovered automatically by APIRouteMgr.

## Catalogue

`GET /admin/quests/epic`

Returns `{ success: true, quests: [...] }`. Each entry is the complete loaded Quest Director definition, including IDs, visibility, level range, eligibility, nextQuestId, steps/objectives, dialogue/actions, NPC behaviors, items, rewards and initial state. Only definitions authored under an `epic` directory are included. Rejected/unloaded definitions are not included. Use `quests[].id` and `quests[].steps[].id` for positioning.

## Position a character

`POST /admin/quests/epic/position` with `Content-Type: application/json`:

```json
{
  "playerName": "Testcharacter",
  "questId": "id-from-catalogue",
  "stepId": "step-id-from-catalogue",
  "variables": { "optional-branch-state": "value" }
}
```

The character must be online and playing and match the quest's realm/class. Level and repeat limits are bypassed. Changes run on the game loop under the player's Director execution gate.

The harness resolves completion prerequisites recursively. For `quest-completed-any`, it chooses the first loaded realm/class-compatible alternative in authored order. If no completion prerequisites are declared, a unique compatible incoming `nextQuestId` supplies the predecessor. Missing, ambiguous or cyclic dependencies return 400 before mutations.

Earlier chapters are persisted as completed without rewards. The target is persisted as active at the requested step, with its completion count cleared, zero objective progress, initial variables plus supplied overrides, and no scheduled actions. Existing runtimes and timers for affected quests are removed and the native journal is refreshed. Repeating the request resets the target again without increasing predecessor completion counts. Other quests, including later chapters, retain their state.

This is state positioning: skipped actions and the target's entry actions are not executed. Inventory, spawned actors, location and level are unchanged. Use the returned definition to arrange items/world setup as needed and `variables` for branch-dependent state; the harness does not infer a path through branching steps.

Success returns `{ success: true, result: { playerName, characterId, questId, stepId, completedPrerequisiteQuestIds, state } }`. Invalid input returns 400, an offline character 404, missing/invalid authentication 401, and insufficient privileges 403. Database/runtime failures return 500; writes are per quest, so a failure can leave earlier prerequisites completed. Retrying is safe for completion counts and does not replay rewards.
