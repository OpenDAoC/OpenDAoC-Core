# Player-Based Quest Generation System

This system generates personalized quests for players based on their level and class, ensuring that the quest rewards contain items that the player can actually use.

## Features

- **Difficulty System**: Four difficulty levels (Easy/Medium/Hard/Nightmare) that affect enemy levels and rewards
- **Level-Appropriate Enemies**: Finds monsters within difficulty-adjusted level ranges
- **Class-Specific Rewards**: Only rewards items that the player's class can use
- **Loot-Based Targeting**: Only targets monsters that drop useful items for the player
- **Distance-Based Prioritization**: Prioritizes monsters close to the player's current location
- **Smart Distance Limits**: Max quest distance scales with player level and region type
- **Dungeon Integration**: Automatically finds accessible dungeons via zone points
- **Dungeon Quest Bonuses**: Higher XP/money rewards for dungeon expeditions
- **Personalized Quest Text**: Uses AI to generate quest names and stories
- **Balanced Rewards**: Provides appropriate XP, money, and item rewards scaled by difficulty

## How It Works

1. **Player Analysis**: The system analyzes the player's level, class, and current location
2. **Enemy Filtering**: Finds monsters in the area that drop items the player can use
3. **Dungeon Discovery**: If not in a dungeon, finds accessible dungeons via DbZonePoint data
4. **Distance Filtering**: Filters out monsters that are too far from the player's current position
5. **Distance Prioritization**: Sorts remaining monsters by proximity (direct or via zone points)
6. **Quest Type Selection**: Determines if this should be a local hunt or dungeon expedition
7. **Quest Giver Selection**: Locates an appropriate NPC to give the quest
8. **Quest Generation**: Creates a kill quest targeting the filtered and prioritized enemies
9. **Reward Assignment**: Uses the monster's loot table to provide class-appropriate rewards

## Commands

### For Players
```
/generatepersonalquest - Generate a Medium difficulty quest for yourself
/generatepersonalquest [difficulty] - Generate a quest with specific difficulty (easy/medium/hard/nightmare)
/generatepersonalquest stats - Show your quest generation statistics
```

### For Admins
```
/generatepersonalquest [playername] - Generate a Medium difficulty quest for another player
/generatepersonalquest [difficulty] [playername] - Generate a quest with difficulty for another player
/generatepersonalquest [difficulty] [playername] [count] - Generate multiple quests with specified difficulty
/testplayerquest [playername] - Test quest generation and show detailed info
/testplayerquest [playername] [difficulty] - Test quest generation with specific difficulty
```

## Difficulty Levels

### Easy
- **Enemy Levels**: 2-3 levels below player
- **XP Reward**: 80% of normal (reduced)
- **Money Reward**: 90% of normal (reduced)
- **Best For**: New players, learning mechanics, relaxed gameplay

### Medium (Default)
- **Enemy Levels**: Player level ±1
- **XP Reward**: 100% of normal (standard)
- **Money Reward**: 100% of normal (standard)
- **Best For**: Regular gameplay, balanced challenge

### Hard
- **Enemy Levels**: 2-4 levels above player
- **XP Reward**: 150% of normal (bonus)
- **Money Reward**: 130% of normal (bonus)
- **Best For**: Experienced players, challenge seekers

### Nightmare
- **Enemy Levels**: 5-7 levels above player
- **XP Reward**: 220% of normal (high bonus)
- **Money Reward**: 180% of normal (high bonus)
- **Best For**: Expert players, maximum challenge and rewards

## Usage Examples

### Basic Player Usage
```
/generatepersonalquest
```
This will generate a Medium difficulty quest for you.

```
/generatepersonalquest hard
```
This will generate a Hard difficulty quest with tougher enemies and better rewards.

### Admin Testing
```
/testplayerquest Somedude nightmare
```
This will show detailed information about Nightmare difficulty quest generation for "Somedude":
- Player statistics (level, class, location)
- Difficulty-specific level ranges for enemies
- XP and money multipliers for the difficulty
- Available enemies and quest givers in current region
- Accessible dungeons via zone points
- Nearest enemies analysis with distances
- Maximum quest distance for the player's level
- Usable item types for their class
- Generated quest details and rewards

## Technical Details

### Difficulty-Based Level Targeting
The system uses different level ranges based on difficulty:
- **Easy**: Targets enemies 2-3 levels below player (safer content)
- **Medium**: Targets enemies at player level ±1 (standard challenge)
- **Hard**: Targets enemies 2-4 levels above player (challenging content)
- **Nightmare**: Targets enemies 5-7 levels above player (extreme challenge)

### Class Restrictions
The system respects class restrictions for:
- **Weapons**: Only includes weapon types the class can use
- **Armor**: Respects armor level restrictions (cloth/leather/chain/plate)
- **Jewelry**: Generally available to all classes

### Distance-Based Targeting
The system uses smart distance limits to ensure quests are conveniently located:
- **Level 1-9**: 4,000 units max (very close for new players)
- **Level 10-14**: 8,000 units max (~1 zone distance)
- **Level 15-29**: 12,000 units max (~1.5 zones)
- **Level 30+**: 16,000 units max (~2 zones)
- **Dungeons**: Reduced to 6,000 units max (smaller enclosed spaces)

Monsters are sorted by distance, so the closest suitable enemies are always preferred.

### Dungeon Quest Mechanics
The system intelligently handles dungeons through DbZonePoint integration:

**Dungeon Discovery:**
- Scans for zone points from the player's current region
- Identifies which zone points lead to actual dungeons (IsDungeon = true)
- Only considers dungeons accessible to the player's realm

**Distance Calculation for Dungeons:**
- Uses distance to zone point entrance (not direct distance to monster)
- Adds a small penalty (1000 units) to dungeon distances for fairness
- Limits dungeon access distance to 70% of normal max quest distance

**Level Restrictions for Dungeons:**
- More restrictive level range (±2 levels instead of ±3)
- Only available to players level 10 and above
- Ensures dungeon content remains challenging but achievable

**Dungeon Quest Bonuses:**
- **XP Bonus**: 40% instead of 20% for regular quests
- **Money Bonus**: 30% instead of 10% for regular quests
- **Special Finish Text**: Different completion message for dungeon expeditions

### Reward Selection
Rewards are selected by:
1. Analyzing the target monster's loot table
2. Filtering items by level (±5 levels of player)
3. Checking class compatibility
4. Prioritizing: weapons first, then armor, then jewelry
5. Adding alchemy ingredients for high-level players (35+)

### Quest Generation
- **Single Step**: For players under level 20
- **Two Steps**: For players level 20 and above
- **XP Bonus**: 20% bonus for personalized quests
- **Money Bonus**: 10% bonus for personalized quests

## Configuration

The system can be configured by modifying:

### `QuestGen_PlayerBasedKill.cs`
- `GetProbabilityWeight()`: Adjust how often player quests are generated
- Reward selection logic
- Level ranges and filtering

### `PlayerQuestService.cs`
- Enemy level range (currently ±3 levels)
- Quest giver search radius
- Multiple quest generation limits

## Requirements

- Player must be in a valid region
- Region must contain suitable enemies for the player's level
- Region must contain quest givers of the player's realm
- Monsters must have loot tables with class-appropriate items

## Integration

The system integrates with the existing quest generation framework:
- Extends `QuestGenBase` for consistency
- Uses existing `QuestManager` for weighted selection
- Compatible with existing quest step generators
- Follows existing database patterns

## Error Handling

The system gracefully handles:
- Players in areas with no suitable enemies
- Regions with no quest givers
- Monsters with empty or invalid loot tables
- Database connection issues
- OpenAI API failures (falls back to generic text)

## Example Quest Flows

### Medium Difficulty Quest Example
```
Level 15 Warrior in Shrouded Isles requests Medium personal quest:
1. System targets enemies levels 14-16 (player level ±1)
2. Finds 8 monsters in current region that drop warrior-usable items
3. Excludes monsters beyond 12,000 unit range
4. Prioritizes remaining 5 by distance (closest first)
5. Generates "Personal Hunt" quest targeting nearest suitable monster
6. Player receives quest to kill level 15-16 monsters 3,000 units away!
7. Rewards: Standard XP/money (1.0x multiplier), usable equipment
```

### Hard Difficulty Dungeon Quest Example
```
Level 25 Ranger near Camelot requests Hard personal quest:
1. System targets enemies levels 27-29 (player level +2 to +4)
2. Discovers zone point to Tepok's Mine dungeon (8,500 units away)
3. Finds 12 challenging monsters in dungeon (levels 27-28)
4. Prioritizes dungeon monsters over distant surface monsters
5. Generates "Perilous Dungeon Expedition" quest targeting tough mine creatures
6. Player receives Hard difficulty quest with level 27-28 enemies
7. Rewards: 210% XP bonus (1.4 dungeon × 1.5 hard), 169% money bonus, superior equipment
```

### Nightmare Difficulty Quest Example
```
Level 20 Wizard requests Nightmare personal quest:
1. System targets enemies levels 25-27 (player level +5 to +7)
2. Finds extremely challenging monsters that drop wizard-usable items
3. Generates "Nightmare Trial" quest with very tough enemies
4. Player receives quest to kill monsters 5-7 levels above them!
5. Rewards: 264% XP bonus (1.2 base × 2.2 nightmare), 198% money bonus, epic equipment
```

### Test Command Output
```
/testplayerquest Somedude hard
=== Testing Player Quest Generation for Somedude ===
Player Level: 20 (Paladin)
Player Class: Paladin
Quest Difficulty: Hard
Current Region: 1 (Albion)
Player Position: 533210, 479321, 2280

=== Difficulty Level Ranges ===
Regular Enemies: Level 22-24
Dungeon Enemies: Level 22-23
XP Multiplier: 1.5x, Money Multiplier: 1.3x

=== Nearby Enemies Analysis ===
Current Region (Albion):
  Elite Bandit (Lv.22) - 2341 units - 15 items
  Ancient Wolf (Lv.24) - 3892 units - 8 items
  Veteran Scout (Lv.23) - 5123 units - 12 items

=== Accessible Dungeons ===
  Tepok's Mine (Dungeon) - 8234 units - 12 enemies - ✓ Accessible
  Crypt of Hearts (Dungeon) - 12456 units - 8 enemies - ❌ Too Far
  
Max Quest Distance: 12000 units
Enemies in Quest Range: 3/3

✅ Quest generation successful!
Quest Name: Dangerous Expedition Request
Target: Via Tepok's Mine (ZP: 8234 units)
Experience Reward: 142,800 XP (1.4 dungeon × 1.5 hard = 210% total bonus)
Money Reward: 3,562 copper (1.3 dungeon × 1.3 hard = 169% total bonus)
```

## Future Enhancements

Potential improvements:
- Class-specific quest types (e.g., stealth missions for rogues)
- Crafting quests for appropriate classes
- Exploration quests for scouts
- Group quests for social classes
- Dynamic difficulty scaling
- Player preference learning 