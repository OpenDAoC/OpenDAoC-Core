using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    /// <summary>
    /// Service for generating personalized quests for players based on their level and class
    /// </summary>
    public static class PlayerQuestService
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// Generate a personalized quest for a specific player
        /// </summary>
        /// <param name="player">The target player</param>
        /// <param name="difficulty">Quest difficulty level</param>
        /// <param name="questGiver">Optional specific quest giver. If null, will find suitable quest giver</param>
        /// <param name="config">Optional quest config specifying acceptable item types. If null, will use default for player class</param>
        /// <returns>Generated quest or null if generation failed</returns>
        public static async Task<DBRewardQuest> GeneratePersonalizedQuestForPlayer(GamePlayer player, QuestDifficulty difficulty = QuestDifficulty.Medium, GameNPC questGiver = null, PlayerQuestConfig config = null)
        {
            log.Info("GeneratePersonalizedQuestForPlayer");
            if (player == null)
            {
                log.Error("Cannot generate quest for null player");
                return null;
            }

            try
            {
                // Get the player's current region
                var region = player.CurrentRegion;
                if (region == null)
                {
                    log.Error($"Player {player.Name} has no current region");
                    return null;
                }

                // Find potential enemies in the region suitable for the player's level
                var potentialEnemies = GetPotentialEnemiesForPlayer(player, region, difficulty);
                if (potentialEnemies.Count == 0)
                {
                    log.Info($"No suitable enemies found for player {player.Name} in region {region.ID} at {difficulty} difficulty");
                    return null;
                }

                // Find or use provided quest giver
                if (questGiver == null)
                {
                    questGiver = FindSuitableQuestGiver(player, region, potentialEnemies);
                    if (questGiver == null)
                    {
                        log.Info($"No suitable quest giver found for player {player.Name} in region {region.ID}");
                        return null;
                    }
                }

                // Generate the quest using the quest manager
                var quest = await QuestManager.GeneratePlayerQuest(player, potentialEnemies, questGiver, difficulty, config);
                
                if (quest != null)
                {
                    log.Info($"Successfully generated personalized quest '{quest.Name}' for player {player.Name}");
                }
                else
                {
                    log.Info($"Failed to generate personalized quest for player {player.Name}, but giver {questGiver.Name}");
                }

                return quest;
            }
            catch (Exception ex)
            {
                log.Error($"Error generating personalized quest for player {player.Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Generate multiple personalized quests for a player
        /// </summary>
        /// <param name="player">The target player</param>
        /// <param name="maxQuests">Maximum number of quests to generate</param>
        /// <param name="difficulty">Quest difficulty level</param>
        /// <param name="config">Optional quest config specifying acceptable item types. If null, will use default for player class</param>
        /// <returns>List of generated quests</returns>
        public static async Task<List<DBRewardQuest>> GenerateMultiplePersonalizedQuests(GamePlayer player, int maxQuests = 3, QuestDifficulty difficulty = QuestDifficulty.Medium, PlayerQuestConfig config = null)
        {
            var quests = new List<DBRewardQuest>();

            for (int i = 0; i < maxQuests; i++)
            {
                var quest = await GeneratePersonalizedQuestForPlayer(player, difficulty, null, config);
                if (quest != null)
                {
                    quests.Add(quest);
                    
                    // Small delay to avoid duplicate quest names
                    await Task.Delay(100);
                }
            }

            log.Info($"Generated {quests.Count} personalized quests for player {player.Name}");
            return quests;
        }

        /// <summary>
        /// Check if a player can receive personalized quests
        /// </summary>
        /// <param name="player">The player to check</param>
        /// <returns>True if the player can receive personalized quests</returns>
        public static bool CanPlayerReceivePersonalizedQuests(GamePlayer player)
        {
            if (player == null)
                return false;

            // Basic level check
            if (player.Level < 1 || player.Level > 50)
                return false;

            // Check if player is in a valid region
            if (player.CurrentRegion == null)
                return false;

            // Check if there are potential enemies for the player
            var potentialEnemies = GetPotentialEnemiesForPlayer(player, player.CurrentRegion);
            return potentialEnemies.Count > 0;
        }

        /// <summary>
        /// Get potential enemies for a player in their current region and accessible dungeons
        /// </summary>
        private static List<GameNPC> GetPotentialEnemiesForPlayer(GamePlayer player, Region region, QuestDifficulty difficulty = QuestDifficulty.Medium)
        {
            return new List<GameNPC>();
            /*
            try
            {
                // Get level range based on difficulty
                var (minLevel, maxLevel) = GetLevelRangeForDifficulty(player.Level, difficulty);

                var potentialEnemies = GameServer.Database.SelectObjects<DbMob>(
                    DB.Column("Region").IsEqualTo(region.ID)
                    .And(DB.Column("Level").IsGreaterOrEqualTo(minLevel))
                    .And(DB.Column("Level").IsLessOrEqualTo(maxLevel))
                    .And(DB.Column("Realm").IsEqualTo(0))) // Neutral mobs
                    .Where(mob => QuestGenBase.IsQuestStepOk(mob))
                    .ToList();

                QuestGenBase.Debug($"Found {potentialEnemies.Count} potential enemies for player {player.Name} in region {region.ID} at {difficulty} difficulty (levels {minLevel}-{maxLevel})");

                // If player is not in a dungeon and is high enough level, also get enemies from accessible dungeons
                if (!region.IsDungeon && player.Level >= 10)
                {
                    var dungeonEnemies = GetDungeonEnemiesViaZonePoints(player, difficulty);
                    potentialEnemies.AddRange(dungeonEnemies);
                    
                    QuestGenBase.Debug($"Added {dungeonEnemies.Count} dungeon enemies via zone points, total: {potentialEnemies.Count}");
                }

                return potentialEnemies;
            }
            catch (Exception ex)
            {
                log.Error($"Error getting potential enemies for player {player.Name}: {ex.Message}");
                return new List<DbMob>();
            }*/
        }

        /// <summary>
        /// Get level range for enemies based on difficulty setting
        /// </summary>
        private static (int minLevel, int maxLevel) GetLevelRangeForDifficulty(int playerLevel, QuestDifficulty difficulty)
        {
            return difficulty switch
            {
                QuestDifficulty.Easy => (Math.Max(1, playerLevel - 3), Math.Max(1, playerLevel - 2)),
                QuestDifficulty.Medium => (Math.Max(1, playerLevel - 1), Math.Min(50, playerLevel + 1)),
                QuestDifficulty.Hard => (Math.Min(50, playerLevel + 2), Math.Min(50, playerLevel + 4)),
                QuestDifficulty.Nightmare => (Math.Min(50, playerLevel + 5), Math.Min(50, playerLevel + 7)),
                _ => (Math.Max(1, playerLevel - 1), Math.Min(50, playerLevel + 1))
            };
        }

        /// <summary>
        /// Get enemies from dungeons accessible via zone points
        /// </summary>
        private static List<DbMob> GetDungeonEnemiesViaZonePoints(GamePlayer player, QuestDifficulty difficulty)
        {
            var dungeonEnemies = new List<DbMob>();
            return dungeonEnemies;
            /*
            try
            {
                // Get all zone points from the player's current region
                var allZonePoints = GameServer.Database.SelectAllObjects<DbZonePoint>().ToList();
                var accessibleZonePoints = allZonePoints.Where(zp => 
                    zp.SourceRegion == player.CurrentRegion.ID &&
                    (zp.Realm == 0 || zp.Realm == (int)player.Realm)).ToList();

                QuestGenBase.Debug($"Found {accessibleZonePoints.Count} zone points from region {player.CurrentRegion.ID}");

                foreach (var zonePoint in accessibleZonePoints)
                {
                    // Check if target region is a dungeon
                    var targetRegion = WorldMgr.GetRegion(zonePoint.TargetRegion);
                    if (targetRegion == null || !targetRegion.IsDungeon)
                    {
                        QuestGenBase.Debug($"{targetRegion?.Description} is not a dungeon");
                        continue;
                    }

                    QuestGenBase.Debug($"Checking dungeon region {targetRegion.Description} (ID: {zonePoint.TargetRegion})");

                    // Get more restrictive level range for dungeons based on difficulty
                    var (minLevel, maxLevel) = GetDungeonLevelRangeForDifficulty(player.Level, difficulty);
       
                    var dungeonMobs = GameServer.Database.SelectObjects<DbMob>(
                        DB.Column("Region").IsEqualTo(zonePoint.TargetRegion)
                        .And(DB.Column("Level").IsGreaterOrEqualTo(minLevel))
                        .And(DB.Column("Level").IsLessOrEqualTo(maxLevel))
                        .And(DB.Column("Realm").IsEqualTo(0)))
                        .Where(mob => QuestGenBase.IsQuestStepOk(mob))
                        .ToList();  

                    dungeonEnemies.AddRange(dungeonMobs);
                    QuestGenBase.Debug($"Added {dungeonMobs.Count} enemies from dungeon {targetRegion.Description} (levels {minLevel}-{maxLevel})");

                    // Limit total dungeon enemies to keep performance reasonable
                    if (dungeonEnemies.Count >= 22250)
                        break;
                }
                Console.WriteLine($"----------- done");
                Console.WriteLine(" ");
            }
            catch (Exception ex)
            {
                log.Error($"Error getting dungeon enemies via zone points for player {player.Name}: {ex.Message}");
            }

            return dungeonEnemies;*/
        }

        /// <summary>
        /// Get level range for dungeon enemies based on difficulty (more restrictive than regular enemies)
        /// </summary>
        private static (int minLevel, int maxLevel) GetDungeonLevelRangeForDifficulty(int playerLevel, QuestDifficulty difficulty)
        {
            return difficulty switch
            {
                QuestDifficulty.Easy => (Math.Max(1, playerLevel - 2), Math.Max(1, playerLevel - 1)),
                QuestDifficulty.Medium => (playerLevel, Math.Min(50, playerLevel + 1)),
                QuestDifficulty.Hard => (Math.Min(50, playerLevel + 2), Math.Min(50, playerLevel + 3)),
                QuestDifficulty.Nightmare => (Math.Min(50, playerLevel + 4), Math.Min(50, playerLevel + 6)),
                _ => (playerLevel, Math.Min(50, playerLevel + 1))
            };
        }

        /// <summary>
        /// Find a suitable quest giver for the player
        /// </summary>
        private static GameNPC FindSuitableQuestGiver(GamePlayer player, Region region, List<GameNPC> potentialEnemies)
        {
            return null;
            /*
            try
            {
                // First try to find quest givers in the same region
                var questGivers = GameServer.Database.SelectObjects<DbMob>(
                    DB.Column("Region").IsEqualTo(region.ID)
                    .And(DB.Column("Realm").IsEqualTo(player.Realm)))
                    .Where(mob => QuestGenBase.IsQuestGiverOk(mob))
                    .ToList();

                if (questGivers.Count == 0)
                {
                    QuestGenBase.Debug($"No quest givers found in region {region.ID} for realm {player.Realm}");
                    return null;
                }

                // Find a quest giver that's reasonably close to potential enemies
                questGivers.Shuffle();
                
                foreach (var giver in questGivers)
                {
                    // Check if this quest giver is close enough to potential enemies
                    var giverPoint = new Point3D(giver.X, giver.Y, giver.Z);
                    bool hasNearbyEnemies = potentialEnemies.Any(enemy => 
                        new Point3D(enemy.X, enemy.Y, enemy.Z).GetDistanceTo(giverPoint) < 20000);

                    if (hasNearbyEnemies)
                    {
                        QuestGenBase.Debug($"Found suitable quest giver: {giver.Name} for player {player.Name}");
                        return giver;
                    }
                }

                // If no quest giver is close to enemies, just return the first available one
                QuestGenBase.Debug($"Using fallback quest giver: {questGivers[0].Name} for player {player.Name}");
                return questGivers[0];
            }
            catch (Exception ex)
            {
                log.Error($"Error finding quest giver for player {player.Name}: {ex.Message}");
                return null;
            }*/
        }

        /// <summary>
        /// Get quest generation statistics for a player
        /// </summary>
        /// <param name="player">The player to analyze</param>
        /// <returns>Statistics about quest generation potential</returns>
        public static PlayerQuestStats GetPlayerQuestStats(GamePlayer player)
        {
            return null;
            /*
            var stats = new PlayerQuestStats
            {
                PlayerName = player?.Name ?? "Unknown",
                PlayerLevel = player?.Level ?? 0,
                PlayerClass = player?.CharacterClass?.Name ?? "Unknown",
                CanReceiveQuests = false,
                PotentialEnemyCount = 0,
                PotentialQuestGiverCount = 0, 
            };

            if (player == null || player.CurrentRegion == null)
                return stats;

            try
            {
                stats.CanReceiveQuests = CanPlayerReceivePersonalizedQuests(player);
                
                var potentialEnemies = GetPotentialEnemiesForPlayer(player, player.CurrentRegion);
                stats.PotentialEnemyCount = potentialEnemies.Count;

                var questGivers = GameServer.Database.SelectObjects<DbMob>(
                    DB.Column("Region").IsEqualTo(player.CurrentRegion.ID)
                    .And(DB.Column("Realm").IsEqualTo(player.Realm)))
                    .Where(mob => QuestGenBase.IsQuestGiverOk(mob))
                    .ToList();
                stats.PotentialQuestGiverCount = questGivers.Count;
                 
            }
            catch (Exception ex)
            {
                log.Error($"Error getting quest stats for player {player.Name}: {ex.Message}");
            }

            return stats;*/
        }
    }

    /// <summary>
    /// Statistics about a player's quest generation potential
    /// </summary>
    public class PlayerQuestStats
    {
        public string PlayerName { get; set; }
        public int PlayerLevel { get; set; }
        public string PlayerClass { get; set; }
        public bool CanReceiveQuests { get; set; }
        public int PotentialEnemyCount { get; set; }
        public int PotentialQuestGiverCount { get; set; } 
    }
} 