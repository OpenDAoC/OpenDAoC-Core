using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    /// <summary>
    /// Configuration for player quest generation that specifies acceptable item types
    /// </summary>
    public class PlayerQuestConfig
    {
        /// <summary>
        /// List of acceptable (ObjectType, ItemType) pairs for quest rewards
        /// </summary>
        public List<(int ObjectType, int ItemType)> AcceptableItemTypes { get; set; } = new List<(int, int)>();
        
        /// <summary>
        /// Optional level range adjustment for items (default ±5 levels)
        /// </summary>
        public int ItemLevelTolerance { get; set; } = 5;
        
        /// <summary>
        /// Whether to allow magical items (jewelry, etc.)
        /// </summary>
        public bool AllowMagicalItems { get; set; } = true;
        
        /// <summary>
        /// Whether to allow alchemy ingredients
        /// </summary>
        public bool AllowAlchemyIngredients { get; set; } = true;

        public PlayerQuestConfig()
        {
        }

        /// <summary>
        /// Create a config with specified item types
        /// </summary>
        public PlayerQuestConfig(List<(int ObjectType, int ItemType)> acceptableItems)
        {
            AcceptableItemTypes = acceptableItems ?? new List<(int, int)>();
        }

        /// <summary>
        /// Create a config that only allows weapons of specific types
        /// </summary>
        public static PlayerQuestConfig CreateWeaponsOnlyConfig(params eObjectType[] weaponTypes)
        {
            var config = new PlayerQuestConfig();
            config.AllowMagicalItems = false;
            config.AllowAlchemyIngredients = false;
            
            foreach (var weaponType in weaponTypes)
            {
                config.AcceptableItemTypes.Add(((int)weaponType, 0));
            }
            
            return config;
        }

        /// <summary>
        /// Create a config that only allows armor of specific types
        /// </summary>
        public static PlayerQuestConfig CreateArmorOnlyConfig(params eObjectType[] armorTypes)
        {
            var config = new PlayerQuestConfig();
            config.AllowMagicalItems = false;
            config.AllowAlchemyIngredients = false;
            
            foreach (var armorType in armorTypes)
            {
                config.AcceptableItemTypes.Add(((int)armorType, 0));
            }
            
            return config;
        }

        /// <summary>
        /// Create a config for specific item types with optional item type filtering
        /// </summary>
        public static PlayerQuestConfig CreateCustomConfig(List<(int ObjectType, int ItemType)> itemTypes, bool allowMagical = true, bool allowAlchemy = true, int levelTolerance = 5)
        {
            var config = new PlayerQuestConfig(itemTypes)
            {
                AllowMagicalItems = allowMagical,
                AllowAlchemyIngredients = allowAlchemy,
                ItemLevelTolerance = levelTolerance
            };
            
            return config;
        }

        /// <summary>
        /// Create a config that only allows magical items (jewelry)
        /// </summary>
        public static PlayerQuestConfig CreateMagicalItemsOnlyConfig()
        {
            var config = new PlayerQuestConfig();
            config.AllowMagicalItems = true;
            config.AllowAlchemyIngredients = false;
            // Don't add any specific object types, so only magical items will be allowed
            
            return config;
        }
    }

    /// <summary>
    /// Difficulty levels for quest generation that affect mob levels and rewards
    /// </summary>
    public enum QuestDifficulty
    {
        Easy = 0,      // Mobs 2-3 levels below player
        Medium = 1,    // Mobs at player level ±1
        Hard = 2,      // Mobs 2-4 levels above player  
        Nightmare = 3  // Mobs 5-7 levels above player
    }

    /// <summary>
    /// Generates personalized kill quests based on a specific player's level and class,
    /// ensuring rewards are appropriate for the player's class and chosen difficulty
    /// </summary>
    public class QuestGen_PlayerBasedKill : QuestGenBase
    {
        private GamePlayer _targetPlayer;
        private List<eObjectType> _usableItemTypes;
        private List<eArmorSlot> _usableArmorSlots;
        private QuestDifficulty _difficulty;
        private PlayerQuestConfig _config;

        public QuestGen_PlayerBasedKill(LevelRange levelRange, List<DBRewardQuestStep> allDbSteps, GamePlayer targetPlayer, QuestDifficulty difficulty = QuestDifficulty.Medium, PlayerQuestConfig config = null) 
            : base(levelRange, allDbSteps)
        {
            _targetPlayer = targetPlayer;
            _difficulty = difficulty; 
            _config = config ?? CreateDefaultConfigForPlayer(targetPlayer);
            _usableArmorSlots = GetUsableArmorSlotsForPlayer(targetPlayer);
        }

        /// <summary>
        /// Create a default config for a player based on their class
        /// </summary>
        private PlayerQuestConfig CreateDefaultConfigForPlayer(GamePlayer player)
        {
            var config = new PlayerQuestConfig();
            
            // Add common item types that most classes can use
            // This is a fallback - ideally the config should be provided
            config.AcceptableItemTypes.Add(((int)eObjectType.Magical, 0)); // Magical items/jewelry
            config.AcceptableItemTypes.Add(((int)eObjectType.GenericItem, 0)); // Generic items
            
            // Add class-specific items based on player's class
            // This is simplified - you might want to make this more sophisticated
            if (player?.CharacterClass != null)
            {
                switch (player.CharacterClass.ID)
                {
                    case (int)eCharacterClass.Fighter:
                    case (int)eCharacterClass.Paladin:
                    case (int)eCharacterClass.Armsman:
                        config.AcceptableItemTypes.Add(((int)eObjectType.Sword, 0));
                        config.AcceptableItemTypes.Add(((int)eObjectType.Hammer, 0));
                        config.AcceptableItemTypes.Add(((int)eObjectType.Shield, 0));
                        config.AcceptableItemTypes.Add(((int)eObjectType.Chain, 0));
                        config.AcceptableItemTypes.Add(((int)eObjectType.Plate, 0));
                        break;
                        
                    case (int)eCharacterClass.Scout:
                    case (int)eCharacterClass.Hunter:
                    case (int)eCharacterClass.Ranger:
                        config.AcceptableItemTypes.Add(((int)eObjectType.Sword, 0));
                        config.AcceptableItemTypes.Add(((int)eObjectType.RecurvedBow, 0));
                        config.AcceptableItemTypes.Add(((int)eObjectType.CompositeBow, 0));
                        config.AcceptableItemTypes.Add(((int)eObjectType.Studded, 0));
                        config.AcceptableItemTypes.Add(((int)eObjectType.Leather, 0));
                        break;
                        
                    case (int)eCharacterClass.Wizard:
                    case (int)eCharacterClass.Sorcerer:
                    case (int)eCharacterClass.Cabalist:
                        config.AcceptableItemTypes.Add(((int)eObjectType.Staff, 0));
                        config.AcceptableItemTypes.Add(((int)eObjectType.Cloth, 0));
                        break;
                        
                    default:
                        // Add generic weapon types for unknown classes
                        config.AcceptableItemTypes.Add(((int)eObjectType.Sword, 0));
                        config.AcceptableItemTypes.Add(((int)eObjectType.Cloth, 0));
                        break;
                }
            }
            
            return config;
        }

        /// <summary>
        /// Get the level range for enemies based on difficulty setting
        /// </summary>
        private (int minLevel, int maxLevel) GetEnemyLevelRange()
        {
            int playerLevel = _targetPlayer.Level;
            
            return _difficulty switch
            {
                QuestDifficulty.Easy => (Math.Max(1, playerLevel - 3), Math.Max(1, playerLevel - 2)),
                QuestDifficulty.Medium => (Math.Max(1, playerLevel - 1), playerLevel + 1),
                QuestDifficulty.Hard => (playerLevel + 2, playerLevel + 4),
                QuestDifficulty.Nightmare => (playerLevel + 5, playerLevel + 7),
                _ => (Math.Max(1, playerLevel - 1), playerLevel + 1)
            };
        }

        /// <summary>
        /// Get the level range for dungeon enemies (more restrictive)
        /// </summary>
        private (int minLevel, int maxLevel) GetDungeonEnemyLevelRange()
        {
            int playerLevel = _targetPlayer.Level;
            
            return _difficulty switch
            {
                QuestDifficulty.Easy => (Math.Max(1, playerLevel - 2), Math.Max(1, playerLevel - 1)),
                QuestDifficulty.Medium => (playerLevel, playerLevel + 1),
                QuestDifficulty.Hard => (playerLevel + 2, playerLevel + 3),
                QuestDifficulty.Nightmare => (playerLevel + 4, playerLevel + 6),
                _ => (playerLevel, playerLevel + 1)
            };
        }

        /// <summary>
        /// Get difficulty-based multipliers for rewards
        /// </summary>
        private (double xpMultiplier, double moneyMultiplier) GetDifficultyMultipliers()
        {
            return _difficulty switch
            {
                QuestDifficulty.Easy => (0.8, 0.9),        // Reduced rewards for easier content
                QuestDifficulty.Medium => (1.0, 1.0),      // Standard rewards
                QuestDifficulty.Hard => (1.5, 1.3),        // Bonus rewards for harder content
                QuestDifficulty.Nightmare => (2.2, 1.8),   // Significant bonus for nightmare difficulty
                _ => (1.0, 1.0)
            };
        }

        public override async Task<QuestGenGenerationAttempt> Generate(List<GameNPC> potentialStepEnemies, GameNPC questGiver)
        {
            if (allZonePoints == null)
            {
                allZonePoints = GameServer.Database.SelectAllObjects<DbZonePoint>().ToList();
            }
            
            MinLevel = (byte)LevelRange.Min;
            MaxLevel = (byte)LevelRange.Max;
            int MaxRange = MinLevel >= 15 ? 100000 : 20000;

            if (MinLevel >= 40)
            {
                MaxRange = 100000;
            }
            if (Region.IsDungeon)
            {
                MaxRange = 20000;
            }

            // Filter enemies to those that drop items suitable for the player and prioritize by distance
            var suitableEnemies = FilterEnemiesByUsefulLootAndDistance(potentialStepEnemies);
            if (suitableEnemies.Count == 0)
            {
                Debug($"No suitable enemies found for player {_targetPlayer.Name} in region {Region.ID}");
                return null;
            }

            int stepCount = 1;
            if (LevelRange.Min >= 20)
            {
                stepCount = 2;
            }
            
            List<QuestStepGen> steps = new();
            double expMult = 0;

            // Generate kill mob quest steps targeting suitable enemies
            for (int i = 0; i < stepCount; i++)
            {
                var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };
                QuestStepGen_KillMob killMobStep = new QuestStepGen_KillMob(questGenWrapper);
                DBRewardQuestStep dbStep = killMobStep.Generate(steps, suitableEnemies, questGiver, true);
                
                if (dbStep == null)
                {
                    break;
                }

                expMult += killMobStep.ExpMult;
                steps.Add(killMobStep);
                
                if (this.FirstStepTarget == null && questGenWrapper.FirstStepTarget != null)
                {
                    this.FirstStepTarget = questGenWrapper.FirstStepTarget;
                }
            }

            if (steps.Count != stepCount)
            {
                Error($"Something went wrong, we wanted {stepCount} but only got {steps.Count}");
                return null;
            }
            
            foreach (var step in steps)
            {
                this.AllDbSteps.Add(step.DBStep);
            }
            
            if (FirstStepTarget == null)
            {
                Error($"FirstStepTarget is null, but got {steps.Count} steps");
                return null;
            }

            return await FinalizeQuest(steps, expMult, suitableEnemies, questGiver);
        }

        private async Task<QuestGenGenerationAttempt> FinalizeQuest(List<QuestStepGen> steps, double expMult, List<GameNPC> potentialStepEnemies, GameNPC questGiver)
        {
            // Check if this is a dungeon quest
            bool isDungeonQuest = FirstStepTarget != null && FirstStepTarget.CurrentRegionID != _targetPlayer.CurrentRegion.ID;
            string questType = isDungeonQuest ? "dungeon_expedition" : "personal_hunt";
            
            // Get difficulty-based multipliers
            var (difficultyXpMult, difficultyMoneyMult) = GetDifficultyMultipliers();
            
            // Combine base multipliers with difficulty multipliers
            double baseXpMult = isDungeonQuest ? 1.4 : 1.2;
            double baseMoneyMult = isDungeonQuest ? 1.3 : 1.1;
            
            double finalXpMult = baseXpMult * difficultyXpMult;
            double finalMoneyMult = baseMoneyMult * difficultyMoneyMult;

            string difficultyText = _difficulty switch
            {
                QuestDifficulty.Easy => "simple",
                QuestDifficulty.Medium => "challenging", 
                QuestDifficulty.Hard => "dangerous",
                QuestDifficulty.Nightmare => "perilous",
                _ => "challenging"
            };

            var config = new QuestFinalizationConfig()
            {
                FinishText = isDungeonQuest ? 
                    $"Outstanding work, {_targetPlayer.Name}! You've proven yourself against {difficultyText} foes in the depths. These treasures are well-earned." :
                    $"Excellent work, {_targetPlayer.Name}! You've conquered {difficultyText} enemies. These items should serve you well.",
                    
                QuestInfoProvider = (startnpc, zone, race, target, count) => 
                    GeneratePlayerSpecificQuestInfo(startnpc, zone, race, target, count, _targetPlayer, questType),
                    
                RewardProvider = (killTarget, enemies, alchemyIngredients) => 
                    GetPlayerSpecificRewards(killTarget, enemies, alchemyIngredients, _targetPlayer),
                    
                XpMultiplier = finalXpMult,
                MoneyMultiplier = finalMoneyMult,
                XpStepMultiplier = 2,
                XpStepMultiplierLowLevel = 3,
                QuestInfoTargetName = FirstStepTarget.Name,
                
                PostQuestSaveAction = (questId, data) => 
                {
                    string questDescription = isDungeonQuest ? "dungeon expedition" : "personal hunt";
                    Debug($"Generated {_difficulty} difficulty {questDescription} quest {questId} for player {_targetPlayer.Name}");
                    Debug($"  XP multiplier: {finalXpMult:F2}, Money multiplier: {finalMoneyMult:F2}");
                    
                    if (isDungeonQuest)
                    {
                        var targetRegion = WorldMgr.GetRegion(FirstStepTarget.CurrentRegionID);
                        Debug($"  Target dungeon: {targetRegion?.Name ?? "Unknown"} (Region {FirstStepTarget.CurrentRegionID})");
                    }
                }
            };

            return await FinalizeQuestBase(steps, expMult, potentialStepEnemies, questGiver, config);
        }

        /// <summary>
        /// Filter enemies to only include those that drop items useful for the target player,
        /// prioritizing enemies that are closer to the player's current location.
        /// Also considers enemies in accessible dungeons via zone points.
        /// </summary>
        private List<GameNPC> FilterEnemiesByUsefulLootAndDistance(List<GameNPC> enemies)
        {
            var suitableEnemies = new List<(GameNPC enemy, double distance, List<DbItemTemplate> items, bool isDungeonEnemy, string accessInfo)>();
            var playerPosition = new Point3D(_targetPlayer.X, _targetPlayer.Y, _targetPlayer.Z);

            // Maximum distance for quest targets (configurable based on player level and region type)
            int maxDistance = GetMaxQuestDistance();

            // Process enemies in the same region first
            foreach (var enemy in enemies.Where(e => e.CurrentRegionID == _targetPlayer.CurrentRegion.ID))
            {
                var items = IsEnemySuitableForPlayer(enemy);

                if (items.Count == 0)
                    continue;

                // Calculate direct distance for same-region enemies
                var enemyPosition = new Point3D(enemy.X, enemy.Y, enemy.Z);
                double distance = playerPosition.GetDistanceTo(enemyPosition);

                // Skip enemies that are too far away
                if (distance > maxDistance)
                {
                   // Debug($"Enemy {enemy.Name} is too far away ({distance:F0} units, max: {maxDistance})");
                   // continue;
                }

                suitableEnemies.Add((enemy, distance, items, false, "Same region"));
              //  Debug($"Added suitable enemy {enemy.Name} at distance {distance:F0}");
            }

            // If player is not in a dungeon and is high enough level, look for accessible dungeons
            if (!Region.IsDungeon && _targetPlayer.Level >= 10)
            {
                var dungeonEnemies = FindAccessibleDungeonEnemies(enemies, maxDistance);
                suitableEnemies.AddRange(dungeonEnemies);
            }

            // Sort by distance (closest first) and return only the enemy objects
            var sortedEnemies = suitableEnemies
                .OrderBy(x => x.distance)
                .Take(10)
                .Select(x => x.enemy)
                .ToList();

            Debug($"Filtered {enemies.Count} enemies to {sortedEnemies.Count} suitable enemies for {_targetPlayer.Name}, sorted by distance");
            if (sortedEnemies.Count > 0)
            {
                var closest = suitableEnemies.OrderBy(x => x.distance).First();
                Debug($"Closest suitable enemy: {closest.enemy.Name} at {closest.distance:F0} units ({closest.accessInfo})");
                foreach (var item in closest.items)
                {
                    Debug($"{item.Name} {GlobalConstants.ObjectTypeToName(item.Object_Type)}");
                }
            }

            return sortedEnemies;
        }

        /// <summary>
        /// Check if an enemy is suitable for the player (has useful loot and appropriate level)
        /// </summary>
        private List<DbItemTemplate>  IsEnemySuitableForPlayer(GameNPC enemy)
        {
            List<DbItemTemplate> items = new List<DbItemTemplate>();
            if (string.IsNullOrEmpty(enemy.LootListID))
                return items;

            // Check level range based on difficulty
            var (minLevel, maxLevel) = GetEnemyLevelRange();
            if (enemy.Level < minLevel || enemy.Level > maxLevel)
            {
                Debug($"Enemy {enemy.Name} level {enemy.Level} outside difficulty range {minLevel}-{maxLevel} ({_difficulty})");
                return items;
            }

            var lootList = LootGeneratorTemplateSets.GetLootTemplatesForName(enemy.LootListID.ToLower());
            if (lootList == null || lootList.Values.Count == 0)
                return items;

            // Check if this enemy drops items useful for the player
            foreach (var lootTemplate in lootList.Values)
            {
                var item = GameServer.Database.FindObjectByKey<DbItemTemplate>(lootTemplate.ItemTemplateID);
                if (item != null && IsItemUsefulForPlayer(item, _targetPlayer))
                {
                    items.Add(item);
                }
            }

            return items;
        }

        /// <summary>
        /// Find enemies in accessible dungeons via zone points
        /// </summary>
        private List<(GameNPC enemy, double distance, List<DbItemTemplate> items, bool isDungeonEnemy, string accessInfo)> FindAccessibleDungeonEnemies(List<GameNPC> allEnemies, int maxDistance)
        {
            var dungeonEnemies = new List<(GameNPC enemy, double distance, List<DbItemTemplate> items, bool isDungeonEnemy, string accessInfo)>();
            var playerPosition = new Point3D(_targetPlayer.X, _targetPlayer.Y, _targetPlayer.Z);

            try
            {
                // Find zone points from player's current region
                var zonePointsFromHere = allZonePoints.Where(zp => 
                    zp.SourceRegion == _targetPlayer.CurrentRegion.ID &&
                    (zp.Realm == 0 || zp.Realm == (int)_targetPlayer.Realm)).ToList();

                Debug($"Found {zonePointsFromHere.Count} zone points from region {_targetPlayer.CurrentRegion.ID}");

                foreach (var zonePoint in zonePointsFromHere)
                {
                    // Calculate distance from player to zone point entrance
                    var zonePointPosition = new Point3D(zonePoint.SourceX, zonePoint.SourceY, zonePoint.SourceZ);
                    double distanceToZonePoint = playerPosition.GetDistanceTo(zonePointPosition);

                    // Skip zone points that are too far away
                    if (distanceToZonePoint > maxDistance * 0.7) // Allow slightly further for dungeon access
                    {
                       // Debug($"Zone point to region {zonePoint.TargetRegion} is too far ({distanceToZonePoint:F0} units)");
                       // continue;
                    }

                    // Check if target region is a dungeon
                    var targetRegion = WorldMgr.GetRegion(zonePoint.TargetRegion);
                    if (targetRegion == null || !targetRegion.IsDungeon)
                    {
                        Debug($"Target region {zonePoint.TargetRegion} is not a dungeon or doesn't exist");
                        continue;
                    }

                    Debug($"Checking accessible dungeon: {targetRegion.Name} (Region {zonePoint.TargetRegion})");

                    // Find suitable enemies in this dungeon
                    var dungeonMobs = allEnemies.Where(e => e.CurrentRegionID == zonePoint.TargetRegion).ToList();
                    Debug($"Found {dungeonMobs.Count} mobs in dungeon {targetRegion.Name}");

                    foreach (var dungeonMob in dungeonMobs)
                    {
                        // Check level range based on difficulty (dungeons use more restrictive range)
                        var (minLevel, maxLevel) = GetDungeonEnemyLevelRange();
                        if (dungeonMob.Level < minLevel || dungeonMob.Level > maxLevel)
                        {
                            Debug($"Dungeon mob {dungeonMob.Name} level {dungeonMob.Level} outside dungeon difficulty range {minLevel}-{maxLevel} ({_difficulty})");
                            continue;
                        } 

                        var dungeonMobItems = IsEnemySuitableForPlayer(dungeonMob);
                        if (dungeonMobItems.Count == 0)
                            continue;

                        // Calculate effective distance (zone point distance + some penalty for being in dungeon)
                        double effectiveDistance = distanceToZonePoint + 1000; // Small penalty for dungeon access

                        string accessInfo = $"Via {targetRegion.Name} (ZP: {distanceToZonePoint:F0} units)";
                        dungeonEnemies.Add((dungeonMob, effectiveDistance, dungeonMobItems,  true, accessInfo));
                        
                        Debug($"Added dungeon enemy {dungeonMob.Name} (Lv.{dungeonMob.Level}) in {targetRegion.Name} with effective distance {effectiveDistance:F0}");

                        // Limit dungeon enemies to avoid overwhelming the list
                        if (dungeonEnemies.Count >= 10)
                            break;
                    }

                    // Don't check too many dungeons
                    if (dungeonEnemies.Count >= 10)
                        break;
                }

                Debug($"Found {dungeonEnemies.Count} suitable dungeon enemies via zone points");
            }
            catch (Exception ex)
            {
                Debug($"Error finding accessible dungeon enemies: {ex.Message}");
            }

            return dungeonEnemies;
        }

        /// <summary>
        /// Get the maximum quest distance based on player level and region type
        /// </summary>
        private int GetMaxQuestDistance()
        {
            // Base distance varies by level and region type
            int baseDistance = 8000; // ~1 zone distance

            // Higher level players can travel further for better quests
            if (_targetPlayer.Level >= 30)
                baseDistance = 16000; // ~2 zones
            else if (_targetPlayer.Level >= 15)
                baseDistance = 12000; // ~1.5 zones

            // Dungeons should have shorter distances
            if (Region.IsDungeon)
                baseDistance = Math.Min(baseDistance, 6000);

            // Newbie areas should have very short distances
            if (_targetPlayer.Level < 10)
                baseDistance = 4000;

            Debug($"Max quest distance for {_targetPlayer.Name} (Level {_targetPlayer.Level}): {baseDistance}");
            return baseDistance;
        }

        /// <summary>
        /// Get quest rewards specifically tailored to the target player's class and level
        /// </summary>
        private List<DbItemTemplate> GetPlayerSpecificRewards(GameNPC killTarget, List<GameNPC> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients, GamePlayer player)
        {
            var playerUsableItems = new List<DbItemTemplate>();

            // Get loot from primary target
            var primaryLoot = GetUsableItemsFromMob(killTarget, player);
            playerUsableItems.AddRange(primaryLoot);

            // Get loot from other enemies if we need more variety
            foreach (var enemy in potentialStepEnemies.Take(5))
            {
                if (Math.Abs(enemy.Level - killTarget.Level) > 3)
                    continue;

                var enemyLoot = GetUsableItemsFromMob(enemy, player);
                playerUsableItems.AddRange(enemyLoot);

                if (playerUsableItems.Count >= 15)
                    break;
            }

            // Filter and organize rewards
            var finalRewards = new List<DbItemTemplate>();
            playerUsableItems.Shuffle();

            // Prioritize by item type - weapons first, then armor, then jewelry
            var weapons = playerUsableItems.Where(i => GlobalConstants.IsWeapon(i.Object_Type)).Take(2);
            var armor = playerUsableItems.Where(i => GlobalConstants.IsArmor(i.Object_Type) ).Take(2);
            var jewelry = playerUsableItems.Where(i => i.Object_Type == (int)eObjectType.Magical).Take(1);

            finalRewards.AddRange(weapons);
            finalRewards.AddRange(armor);
            finalRewards.AddRange(jewelry);

            // Add alchemy ingredients for high level players
            if (killTarget.Level >= 35 && Util.Chance(30))
            {
                alchemyIngredients.Shuffle();
                var ingredient = alchemyIngredients.FirstOrDefault();
                if (ingredient != null)
                {
                    finalRewards.Add(ingredient);
                }
            }

            Debug($"Generated {finalRewards.Count} personalized rewards for {player.Name} ({player.CharacterClass.Name})");
            return finalRewards.Take(4).ToList(); // Limit to 4 rewards
        }

        /// <summary>
        /// Get items from a mob's loot table that are usable by the player
        /// </summary>
        private List<DbItemTemplate> GetUsableItemsFromMob(GameNPC mob, GamePlayer player)
        {
            var usableItems = new List<DbItemTemplate>();

            if (string.IsNullOrEmpty(mob.LootListID))
                return usableItems;

            var lootList = LootGeneratorTemplateSets.GetLootTemplatesForName(mob.LootListID.ToLower());
            if (lootList == null || lootList.Values.Count == 0)
                return usableItems;

            foreach (var lootTemplate in lootList.Values)
            {
                var item = GameServer.Database.FindObjectByKey<DbItemTemplate>(lootTemplate.ItemTemplateID);
                if (item != null && IsItemUsefulForPlayer(item, player))
                {
                    usableItems.Add(item);
                }
            }

            return usableItems;
        }

        /// <summary>
        /// Check if an item is useful for the given player based on the quest config
        /// </summary>
        private bool IsItemUsefulForPlayer(DbItemTemplate item, GamePlayer player)
        {
            if (item == null || _config == null)
                return false;


            if (!BTUtils.IsItemGoodForPlayer(player as BTPlayer, item)) {
                return false;
            }
            // Level check using config tolerance
            if (Math.Abs(item.Level - player.Level) > _config.ItemLevelTolerance)
                return false;

            // Special handling for magical items (jewelry)
            if (item.Object_Type == (int)eObjectType.Magical)
            {
                return _config.AllowMagicalItems;
            }

            // Special handling for alchemy ingredients
            /*
            if (GlobalConstants.IsAlchemyIngredient((eObjectType)item.Object_Type))
            {
                return _config.AllowAlchemyIngredients;
            }*/

            // Check if item matches any of the acceptable types in config
            foreach (var (acceptableObjectType, acceptableItemType) in _config.AcceptableItemTypes)
            {
                // If ItemType is 0, match any item of this ObjectType
                if (acceptableItemType == 0)
                {
                    if (item.Object_Type == acceptableObjectType)
                    {
                        Debug($"Item {item.Name} matches config - ObjectType: {acceptableObjectType}");
                        return true;
                    }
                }
                // Otherwise, match both ObjectType and ItemType
                else
                {
                    if (item.Object_Type == acceptableObjectType && item.Item_Type == acceptableItemType)
                    {
                        Debug($"Item {item.Name} matches config - ObjectType: {acceptableObjectType}, ItemType: {acceptableItemType}");
                        return true;
                    }
                }
            }

            Debug($"Item {item.Name} rejected - ObjectType: {item.Object_Type}, ItemType: {item.Item_Type} not in config");
            return false;
        }

    

 

        /// <summary>
        /// Get armor slots that a player class can use effectively
        /// </summary>
        private List<eArmorSlot> GetUsableArmorSlotsForPlayer(GamePlayer player)
        {
            // Most classes can use all armor slots, but some might have restrictions
            return Enum.GetValues<eArmorSlot>().ToList();
        }

        /// <summary>
        /// Generate quest info specific to the player
        /// </summary>
        private async Task<QuestInfo> GeneratePlayerSpecificQuestInfo(string startnpc, string zone, string race, string target, int count, GamePlayer player, string questType = "personal_hunt")
        {
            string className = player.CharacterClass.Name;
            string playerName = player.Name;
            
            return await GenerateQuestInfo(startnpc, zone, race, target, count, questType, null);
        }

        public override int GetProbabilityWeight()
        {
            return 40; // Higher weight since these are personalized
        }

        public override string GetQuestTypeName()
        {
            return $"Personalized {_difficulty} Kill Quest for {_targetPlayer?.Name ?? "Player"}";
        }
    }
} 