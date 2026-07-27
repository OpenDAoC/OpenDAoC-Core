# BT Lore JSON Quest Rules

Apply these rules to every new `bt_lore` JSON quest.

## World grounding

- Verify every friendly quest giver, hostile target, zone, location, and reward item in production MariaDB before authoring.
- Friendly quest givers must be real Realm 2 or Realm 3 NPCs with exact class type `DOL.GS.GameNPC` or `DOL.GS.GameMerchant`.
- Select a local giver near the objective population; do not reuse a giver merely to create a chain.
- Combat targets must be real hostile mobs with `Realm = 0` and `Flags = 0`.
- Do not present mythology as an NPC or physical world object unless that entity/object exists in the database.
- Use Celtic lore for Hibernia and Norse lore for Midgard as tone and narrative context.

## Coverage and levels

- Do not create quests above recommended level 53.
- Use the lowest validated combat-target level as `recommendedLevel`.
- Set `minLevel = recommendedLevel - 3`.
- Set `maxLevel = recommendedLevel + 5`.
- Overland zones: one quest per level below 10; two quests per level from 10 onward.
- Dungeon zones: one quest per level at all levels.
- Treibh Caillte begins at level 28.

## Steps and completion

- Recommended levels 3 through 25 have exactly two objective steps.
- Recommended levels 26 through 40 have exactly three objective steps.
- Recommended levels 41 and higher have exactly four objective steps.
- Do not use `questDependency`, `startQuestOnFinishId`, or `autoFinishOnFinalStep` for `bt_lore`.
- Do not configure a finish NPC. Players complete `bt_lore` quests through `/finish` or BTMap.

## Rewards

- Set `category` to `bt_lore`.
- Use `rewardForLevelXp`, not fixed `expReward`.
- Follow ZoneTaskGen's normal-kill formula: total kill count multiplied by 3.
- Use ZoneTaskGen's money basis: `minLoot = 2 + ((recommendedLevel + 1)^3 >> 3)`, multiplied by total kill count; apply the server money-drop rate at runtime where available.
- Give each quest up to six optional reward items through `optionalRewardItemIds`.
- Reward items must come from the whole quest zone's actual loot pools, be valid for the realm, and have item level within the quest's `minLevel` and `maxLevel`.
- Prefer distinct object types in each optional-reward pool.

## Validation

- Parse every edited JSON file.
- Check that all target populations have `Flags = 0`.
- Confirm all optional reward IDs are real production item templates and no pool exceeds six items.
- Confirm every quest has the required objective-step count.
- Build `GameServer\\GameServer.csproj --no-restore`.
