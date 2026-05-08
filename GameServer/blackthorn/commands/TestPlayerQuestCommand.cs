using DOL.GS;
using DOL.GS.Commands;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Blackthorn.Commands
{
    /// <summary>
    /// Admin command to test the player quest generation system
    /// Usage: /testplayerquest [playername] [difficulty]
    /// </summary>
    [CmdAttribute(
        "&testplayerquest",
        new string[] { "&tpq" },
        ePrivLevel.GM,
        "Test the player quest generation system",
        "/testplayerquest [playername] - Test quest generation for a specific player\n" +
        "/testplayerquest [playername] [difficulty] - Test with specific difficulty (easy/medium/hard/nightmare)")]
    public class TestPlayerQuestCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            var player = client.Player;
            if (player == null) return;

            GamePlayer targetPlayer = player;
            Blackthorn.GS.QuestDifficulty difficulty = Blackthorn.GS.QuestDifficulty.Medium;

            // If a player name is specified, find that player
            if (args.Length > 1)
            {
                targetPlayer = ClientService.Instance.GetPlayerByPartialName(args[1], out var _);
                if (targetPlayer == null)
                {
                    DisplayMessage(player, $"Player '{args[1]}' not found.");
                    return;
                }
            }

            // If a difficulty is specified, parse it
            if (args.Length > 2)
            {
                if (!TryParseDifficulty(args[2], out difficulty))
                {
                    DisplayMessage(player, "Invalid difficulty. Valid difficulties: easy, medium, hard, nightmare");
                    return;
                }
            }

            TestPlayerQuestGeneration(player, targetPlayer, difficulty);
        }

        private bool TryParseDifficulty(string difficultyStr, out Blackthorn.GS.QuestDifficulty difficulty)
        {
            difficulty = Blackthorn.GS.QuestDifficulty.Medium;
            
            switch (difficultyStr.ToLower())
            {
                case "easy":
                case "e":
                    difficulty = Blackthorn.GS.QuestDifficulty.Easy;
                    return true;
                case "medium":
                case "med":
                case "m":
                    difficulty = Blackthorn.GS.QuestDifficulty.Medium;
                    return true;
                case "hard":
                case "h":
                    difficulty = Blackthorn.GS.QuestDifficulty.Hard;
                    return true;
                case "nightmare":
                case "nm":
                case "n":
                    difficulty = Blackthorn.GS.QuestDifficulty.Nightmare;
                    return true;
                default:
                    return false;
            }
        }

        private async void TestPlayerQuestGeneration(GamePlayer adminPlayer, GamePlayer targetPlayer, Blackthorn.GS.QuestDifficulty difficulty = Blackthorn.GS.QuestDifficulty.Medium)
        {
            try
            {
                DisplayMessage(adminPlayer, $"=== Testing Player Quest Generation for {targetPlayer.Name} ===");
                DisplayMessage(adminPlayer, $"Player Level: {targetPlayer.Level}");
                DisplayMessage(adminPlayer, $"Player Class: {targetPlayer.CharacterClass.Name}");
                DisplayMessage(adminPlayer, $"Quest Difficulty: {difficulty}");
                DisplayMessage(adminPlayer, $"Current Region: {targetPlayer.CurrentRegion?.ID ?? 0} ({targetPlayer.CurrentRegion?.Name ?? "Unknown"})");
                DisplayMessage(adminPlayer, $"Player Position: {targetPlayer.X}, {targetPlayer.Y}, {targetPlayer.Z}");

                // Show difficulty-specific level ranges
                ShowDifficultyLevelRanges(adminPlayer, targetPlayer, difficulty);

                // Get player quest statistics
                var stats = Blackthorn.GS.PlayerQuestService.GetPlayerQuestStats(targetPlayer);
                DisplayMessage(adminPlayer, $"Can Receive Quests: {stats.CanReceiveQuests}");
                DisplayMessage(adminPlayer, $"Potential Enemies: {stats.PotentialEnemyCount}");
                DisplayMessage(adminPlayer, $"Potential Quest Givers: {stats.PotentialQuestGiverCount}");

                // Show distance analysis for nearby enemies
                ShowNearbyEnemyAnalysis(adminPlayer, targetPlayer, difficulty);

           

                if (!stats.CanReceiveQuests)
                {
                    DisplayMessage(adminPlayer, "❌ Cannot generate quests for this player in their current situation.");
                    return;
                }

                DisplayMessage(adminPlayer, $"🔄 Attempting to generate personalized {difficulty} quest...");

                // Test quest generation
                var quest = await Blackthorn.GS.PlayerQuestService.GeneratePersonalizedQuestForPlayer(targetPlayer, difficulty);

                if (quest != null)
                {
                    DisplayMessage(adminPlayer, "✅ Quest generation successful!");
                    DisplayMessage(adminPlayer, $"Quest Name: {quest.Name}");
                    DisplayMessage(adminPlayer, $"Quest Level: {quest.MinLevel}-{quest.MaxLevel}");
                    DisplayMessage(adminPlayer, $"Experience Reward: {quest.RewardXP:N0} XP");
                    DisplayMessage(adminPlayer, $"Money Reward: {quest.RewardMoney:N0} copper");
               //     DisplayMessage(adminPlayer, $"Quest Giver: {quest.Metadata?.GiverName ?? "Unknown"}");
                 //   DisplayMessage(adminPlayer, $"Target Zone: {quest.Metadata?.ZoneID ?? 0}");

                    // Show quest rewards
                    try
                    {
                        var rewards = !string.IsNullOrWhiteSpace(quest.UUID)
                            ? GameServer.Database.SelectObjects<DOL.Database.DBRewardQuestReward>(
                                DOL.Database.DB.Column(nameof(DOL.Database.DBRewardQuestReward.DataQuestCode)).IsEqualTo(quest.UUID))
                            : GameServer.Database.SelectObjects<DOL.Database.DBRewardQuestReward>(
                                DOL.Database.DB.Column("QuestID").IsEqualTo(quest.ID));
                        if (rewards.Count == 0)
                        {
                            rewards = GameServer.Database.SelectObjects<DOL.Database.DBRewardQuestReward>(
                                DOL.Database.DB.Column("QuestID").IsEqualTo(quest.ID));
                        }
                        
                        if (rewards.Count > 0)
                        {
                            DisplayMessage(adminPlayer, "Quest Rewards:");
                            foreach (var reward in rewards.Take(5))
                            {
                                var item = GameServer.Database.FindObjectByKey<DOL.Database.DbItemTemplate>(reward.ItemTemplateID);
                                if (item != null)
                                {
                                    DisplayMessage(adminPlayer, $"  - {item.Name} (Level {item.Level}, {(DOL.GS.eObjectType)item.Object_Type})");
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        DisplayMessage(adminPlayer, $"Error loading quest rewards: {ex.Message}");
                    }

                    DisplayMessage(targetPlayer, $"A test quest '{quest.Name}' has been generated for you by {adminPlayer.Name}!");
                }
                else
                {
                    DisplayMessage(adminPlayer, "❌ Quest generation failed. Check logs for details.");
                }
            }
            catch (Exception ex)
            {
                DisplayMessage(adminPlayer, $"Error during quest generation test: {ex.Message}");
            }
        }

        private void ShowDifficultyLevelRanges(GamePlayer adminPlayer, GamePlayer targetPlayer, Blackthorn.GS.QuestDifficulty difficulty)
        {
            var (minLevel, maxLevel) = GetLevelRangeForDifficulty(targetPlayer.Level, difficulty);
            var (dungeonMinLevel, dungeonMaxLevel) = GetDungeonLevelRangeForDifficulty(targetPlayer.Level, difficulty);
            
            DisplayMessage(adminPlayer, "=== Difficulty Level Ranges ===");
            DisplayMessage(adminPlayer, $"Regular Enemies: Level {minLevel}-{maxLevel}");
            DisplayMessage(adminPlayer, $"Dungeon Enemies: Level {dungeonMinLevel}-{dungeonMaxLevel}");
            
            var (xpMult, moneyMult) = GetDifficultyMultipliers(difficulty);
            DisplayMessage(adminPlayer, $"XP Multiplier: {xpMult:F1}x, Money Multiplier: {moneyMult:F1}x");
        }

        private void ShowNearbyEnemyAnalysis(GamePlayer adminPlayer, GamePlayer targetPlayer, Blackthorn.GS.QuestDifficulty difficulty = Blackthorn.GS.QuestDifficulty.Medium)
        {
            return;
            /*
            try
            {
                DisplayMessage(adminPlayer, "=== Nearby Enemies Analysis ===");

                // Get all potential enemies in the current region based on difficulty
                var (minLevel, maxLevel) = GetLevelRangeForDifficulty(targetPlayer.Level, difficulty);
                var currentRegionEnemies = GameServer.Database.SelectObjects<DOL.Database.DbMob>(
                    DOL.Database.DB.Column("Region").IsEqualTo(targetPlayer.CurrentRegion.ID)
                    .And(DOL.Database.DB.Column("Level").IsGreaterOrEqualTo(minLevel))
                    .And(DOL.Database.DB.Column("Level").IsLessOrEqualTo(maxLevel))
                    .And(DOL.Database.DB.Column("Realm").IsEqualTo(0)))
                    .Where(mob => Blackthorn.GS.QuestGenBase.IsQuestStepOk(mob))
                    .ToList();

                var playerPosition = new DOL.GS.Point3D(targetPlayer.X, targetPlayer.Y, targetPlayer.Z);
                
                // Show current region enemies
                if (currentRegionEnemies.Count > 0)
                {
                    var nearbyEnemies = currentRegionEnemies
                        .Select(enemy => new {
                            Enemy = enemy,
                            Distance = playerPosition.GetDistanceTo(new DOL.GS.Point3D(enemy.X, enemy.Y, enemy.Z)),
                            Location = "Current Region"
                        })
                        .OrderBy(x => x.Distance)
                        .Take(3)
                        .ToList();

                    DisplayMessage(adminPlayer, $"Current Region ({targetPlayer.CurrentRegion.Name}):");
                    foreach (var enemyInfo in nearbyEnemies)
                    {
                        string lootInfo = GetLootInfo(enemyInfo.Enemy);
                        DisplayMessage(adminPlayer, $"  {enemyInfo.Enemy.Name} (Lv.{enemyInfo.Enemy.Level}) - {enemyInfo.Distance:F0} units - {lootInfo}");
                    }
                }
                else
                {
                    DisplayMessage(adminPlayer, "No suitable enemies found in current region.");
                }

                // Show accessible dungeons if player is not in a dungeon
                if (!targetPlayer.CurrentRegion.IsDungeon && targetPlayer.Level >= 10)
                {
                    ShowAccessibleDungeons(adminPlayer, targetPlayer);
                }

                // Show max quest distance for this player
                var maxDistance = GetMaxQuestDistanceForPlayer(targetPlayer);
                DisplayMessage(adminPlayer, $"Max Quest Distance: {maxDistance} units");
                
                if (currentRegionEnemies.Count > 0)
                {
                    var inRangeCount = currentRegionEnemies.Count(enemy => 
                        playerPosition.GetDistanceTo(new DOL.GS.Point3D(enemy.X, enemy.Y, enemy.Z)) <= maxDistance);
                    DisplayMessage(adminPlayer, $"Enemies in Quest Range: {inRangeCount}/{currentRegionEnemies.Count}");
                }
            }
            catch (Exception ex)
            {
                DisplayMessage(adminPlayer, $"Error analyzing nearby enemies: {ex.Message}");
            }*/
        }

        private void ShowAccessibleDungeons(GamePlayer adminPlayer, GamePlayer targetPlayer)
        {
            /*
            try
            {
                var allZonePoints = GameServer.Database.SelectAllObjects<DOL.Database.DbZonePoint>().ToList();
                var accessibleZonePoints = allZonePoints.Where(zp => 
                    zp.SourceRegion == targetPlayer.CurrentRegion.ID &&
                    (zp.Realm == 0 || zp.Realm == (int)targetPlayer.Realm)).ToList();

                if (accessibleZonePoints.Count == 0)
                {
                    DisplayMessage(adminPlayer, "No accessible zone points found.");
                    return;
                }

                DisplayMessage(adminPlayer, "=== Accessible Dungeons ===");
                var playerPosition = new DOL.GS.Point3D(targetPlayer.X, targetPlayer.Y, targetPlayer.Z);
                var maxDistance = GetMaxQuestDistanceForPlayer(targetPlayer);

                foreach (var zonePoint in accessibleZonePoints.Take(5))
                {
                    var targetRegion = DOL.GS.WorldMgr.GetRegion(zonePoint.TargetRegion);
                    if (targetRegion == null)
                        continue;

                    var zonePointDistance = playerPosition.GetDistanceTo(
                        new DOL.GS.Point3D(zonePoint.SourceX, zonePoint.SourceY, zonePoint.SourceZ));

                    string regionType = targetRegion.IsDungeon ? "Dungeon" : "Region";
                    string accessibility = zonePointDistance <= (maxDistance * 0.7) ? "✓ Accessible" : "❌ Too Far";

                    // Count enemies in this region
                    var enemyCount = GameServer.Database.SelectObjects<DOL.Database.DbMob>(
                        DOL.Database.DB.Column("Region").IsEqualTo(zonePoint.TargetRegion)
                        .And(DOL.Database.DB.Column("Level").IsGreaterOrEqualTo(Math.Max(1, targetPlayer.Level - 2)))
                        .And(DOL.Database.DB.Column("Level").IsLessOrEqualTo(Math.Min(50, targetPlayer.Level + 2)))
                        .And(DOL.Database.DB.Column("Realm").IsEqualTo(0)))
                        .Where(mob => Blackthorn.GS.QuestGenBase.IsQuestStepOk(mob))
                        .Count();

                    DisplayMessage(adminPlayer, $"  {targetRegion.Name} ({regionType}) - {zonePointDistance:F0} units - {enemyCount} enemies - {accessibility}");
                }
            }
            catch (Exception ex)
            {
                DisplayMessage(adminPlayer, $"Error showing accessible dungeons: {ex.Message}");
            }8*/
        }

        private string GetLootInfo(DOL.Database.DbMob enemy)
        {
            if (string.IsNullOrEmpty(enemy.LootListID))
                return "No loot";

            var lootList = DOL.GS.LootGeneratorTemplateSets.GetLootTemplatesForName(enemy.LootListID.ToLower());
            if (lootList != null && lootList.Values.Count > 0)
            {
                return $"{lootList.Values.Count} items";
            }
            return "No loot";
        }

        private int GetMaxQuestDistanceForPlayer(GamePlayer player)
        {
            // Replicate the logic from QuestGen_PlayerBasedKill
            int baseDistance = 8000; // ~1 zone distance

            // Higher level players can travel further for better quests
            if (player.Level >= 30)
                baseDistance = 16000; // ~2 zones
            else if (player.Level >= 15)
                baseDistance = 12000; // ~1.5 zones

            // Dungeons should have shorter distances
            if (player.CurrentRegion?.IsDungeon == true)
                baseDistance = Math.Min(baseDistance, 6000);

            // Newbie areas should have very short distances
            if (player.Level < 10)
                baseDistance = 4000;

            return baseDistance;
        }

        /// <summary>
        /// Get level range for enemies based on difficulty setting
        /// </summary>
        private (int minLevel, int maxLevel) GetLevelRangeForDifficulty(int playerLevel, Blackthorn.GS.QuestDifficulty difficulty)
        {
            return difficulty switch
            {
                Blackthorn.GS.QuestDifficulty.Easy => (Math.Max(1, playerLevel - 3), Math.Max(1, playerLevel - 2)),
                Blackthorn.GS.QuestDifficulty.Medium => (Math.Max(1, playerLevel - 1), Math.Min(50, playerLevel + 1)),
                Blackthorn.GS.QuestDifficulty.Hard => (Math.Min(50, playerLevel + 2), Math.Min(50, playerLevel + 4)),
                Blackthorn.GS.QuestDifficulty.Nightmare => (Math.Min(50, playerLevel + 5), Math.Min(50, playerLevel + 7)),
                _ => (Math.Max(1, playerLevel - 1), Math.Min(50, playerLevel + 1))
            };
        }

        /// <summary>
        /// Get level range for dungeon enemies based on difficulty (more restrictive than regular enemies)
        /// </summary>
        private (int minLevel, int maxLevel) GetDungeonLevelRangeForDifficulty(int playerLevel, Blackthorn.GS.QuestDifficulty difficulty)
        {
            return difficulty switch
            {
                Blackthorn.GS.QuestDifficulty.Easy => (Math.Max(1, playerLevel - 2), Math.Max(1, playerLevel - 1)),
                Blackthorn.GS.QuestDifficulty.Medium => (playerLevel, Math.Min(50, playerLevel + 1)),
                Blackthorn.GS.QuestDifficulty.Hard => (Math.Min(50, playerLevel + 2), Math.Min(50, playerLevel + 3)),
                Blackthorn.GS.QuestDifficulty.Nightmare => (Math.Min(50, playerLevel + 4), Math.Min(50, playerLevel + 6)),
                _ => (playerLevel, Math.Min(50, playerLevel + 1))
            };
        }

        /// <summary>
        /// Get difficulty-based multipliers for rewards
        /// </summary>
        private (double xpMultiplier, double moneyMultiplier) GetDifficultyMultipliers(Blackthorn.GS.QuestDifficulty difficulty)
        {
            return difficulty switch
            {
                Blackthorn.GS.QuestDifficulty.Easy => (0.8, 0.9),        // Reduced rewards for easier content
                Blackthorn.GS.QuestDifficulty.Medium => (1.0, 1.0),      // Standard rewards
                Blackthorn.GS.QuestDifficulty.Hard => (1.5, 1.3),        // Bonus rewards for harder content
                Blackthorn.GS.QuestDifficulty.Nightmare => (2.2, 1.8),   // Significant bonus for nightmare difficulty
                _ => (1.0, 1.0)
            };
        }
    }
} 
