using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    /// <summary>
    /// Manages quest generation by orchestrating different quest generator types
    /// </summary>
    public class QuestManager
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        /// <summary>
        /// Available quest generator types
        /// </summary>
        private static readonly Type[] QuestGeneratorTypes = new Type[]
        {
             typeof(QuestGen_KillMobs),
          //   typeof(QuestGen_PlayerBasedKill),
            //typeof(QuestGen_LootItemAndDeliver),
        //    typeof(QuestGen_CraftedItemsMerchantTask),
            //typeof(QuestGen_ExploreArea),
            //typeof(QuestGen_InfiltrateAndCollect)
        };




        public static Type[] ValidQuestGeneratorsForQuestGiver(GameNPC questGiver)
        {
            /*
            if (questGiver.ClassType == typeof(GameCraftedItemsMerchant).FullName)
            {
                return new Type[]
                {
                    typeof(QuestGen_CraftedItemsMerchantTask)
                };
            }*/
            return new Type[]
            {
                typeof(QuestGen_KillMobs),
                typeof(QuestGen_PlayerBasedKill)
            };

        }

        /// <summary>
        /// Valid quest generators for player-specific quest generation
        /// </summary>
        public static Type[] ValidQuestGeneratorsForPlayer(GamePlayer player)
        {
            // For now, only support kill mob quests for players
            // This can be expanded in the future to include class-specific quest types
            return new Type[]
            {
                typeof(QuestGen_PlayerBasedKill)
            };
        }

        /// <summary>
        /// Generate a quest using weighted random selection of quest types
        /// </summary>
        public static async Task<DBRewardQuest> GenerateQuest(Region region, LevelRange levelRange, List<GameNPC> potentialStepEnemies, GameNPC questGiver)
        {
            List<DBRewardQuestStep> allDbSteps = new List<DBRewardQuestStep>();
            
            // Create instances of all quest generators with their weights
            var questGenerators = new List<(QuestGenBase generator, int weight)>();
            var validTypes = ValidQuestGeneratorsForQuestGiver(questGiver);
            foreach (var generatorType in QuestGeneratorTypes.Where(a => validTypes.Contains(a)))
            {
                try
                {
                    var generator = (QuestGenBase)Activator.CreateInstance(generatorType, levelRange, allDbSteps);
                    generator.Region = region;
                    generator.LevelRange = levelRange;

                    int weight = generator.GetProbabilityWeight();
                    if (weight == 0)
                    {
                        continue;
                    }
                    questGenerators.Add((generator, weight));
                    
                    QuestGen.Debug($"Added quest generator: {generator.GetQuestTypeName()} with weight {weight}");
                }
                catch (Exception ex)
                {
                    log.Error($"Failed to create quest generator of type {generatorType.Name}: {ex.Message}");
                }
            }
            
            if (questGenerators.Count == 0)
            {
                QuestGen.Error("No quest generators available");
                return null;
            }
            
            // Select a quest generator using weighted random selection
            var selectedGenerator = SelectWeightedRandom(questGenerators);
            if (selectedGenerator == null)
            {
                QuestGen.Error("Failed to select a quest generator");
                return null;
            }
            
            QuestGen.Debug($"Selected quest generator: {selectedGenerator.GetQuestTypeName()}");
            
            try
            {
                var quest = await selectedGenerator.Generate(potentialStepEnemies, questGiver);
                if (quest != null)
                {
                    QuestGen.Debug($"Successfully generated quest: {quest.Name} using {selectedGenerator.GetQuestTypeName()}");
                } 
                
                return quest;
            }
            catch (Exception ex)
            {
                log.Error($"Error generating quest with {selectedGenerator.GetQuestTypeName()}: {ex.Message}"); 
            }
            return null;
        }

        /// <summary>
        /// Generate a personalized quest for a specific player
        /// </summary>
        public static async Task<DBRewardQuest> GeneratePlayerQuest(GamePlayer player, List<GameNPC> potentialStepEnemies, GameNPC questGiver, QuestDifficulty difficulty = QuestDifficulty.Medium, PlayerQuestConfig config = null)
        {
            if (player == null)
            {
                log.Error("Cannot generate quest for null player");
                return null;
            }

            // Create level range based on player level
            int minLevel = Math.Max(1, player.Level - 2);
            int maxLevel = Math.Min(50, player.Level + 2);
            var levelRange = new LevelRange(minLevel, maxLevel);
             
            List<DBRewardQuestStep> allDbSteps = new List<DBRewardQuestStep>();
            
            // Create instances of player-specific quest generators with their weights
            var questGenerators = new List<(QuestGenBase generator, int weight)>();
            var validTypes = ValidQuestGeneratorsForPlayer(player);


            QuestGenBase generator = new QuestGen_PlayerBasedKill(levelRange, allDbSteps, player, difficulty, config);
 

            generator.Region = player.CurrentRegion;
            generator.LevelRange = levelRange;

            int weight = generator.GetProbabilityWeight();
            if (weight == 0)
            {
                log.Info($"GeneratePlayerQuest weight 0");
                return null;
            }
            questGenerators.Add((generator, weight));

            QuestGen.Debug($"Added player quest generator: {generator.GetQuestTypeName()} with weight {weight}");


            if (questGenerators.Count == 0)
            {
                QuestGen.Error($"No player quest generators available for {player.Name}");
                return null;
            }
            
            // Select a quest generator using weighted random selection
            var selectedGenerator = SelectWeightedRandom(questGenerators);
            if (selectedGenerator == null)
            {
                QuestGen.Error("Failed to select a player quest generator");
                return null;
            }
            
            QuestGen.Debug($"Selected player quest generator: {selectedGenerator.GetQuestTypeName()}");
            
            try
            {
                var quest = await selectedGenerator.Generate(potentialStepEnemies, questGiver);
                if (quest != null)
                {
                    QuestGen.Debug($"Successfully generated player quest: {quest.Name} for {player.Name} using {selectedGenerator.GetQuestTypeName()}");
                }  
                else
                {

                    log.Info($"GeneratePlayerQuest null");
                }

                    return quest;
            }
            catch (Exception ex)
            {
                log.Error($"Error generating player quest with {selectedGenerator.GetQuestTypeName()}: {ex.Message}"); 
            }
            return null;
        }
        
 
        /// <summary>
        /// Select a quest generator using weighted random selection
        /// </summary>
        private static QuestGenBase SelectWeightedRandom(List<(QuestGenBase generator, int weight)> questGenerators)
        {
            int totalWeight = questGenerators.Sum(qg => qg.weight);
            if (totalWeight <= 0)
            {
                QuestGen.Error("Total weight is 0 or negative");
                return null;
            }
            
            int randomValue = Util.Random(1, totalWeight);
            int currentWeight = 0;
            
            foreach (var (generator, weight) in questGenerators)
            {
                currentWeight += weight;
                if (randomValue <= currentWeight)
                {
                    return generator;
                }
            }
            
            // Fallback to first generator (shouldn't happen)
            QuestGen.Error("Weighted selection failed, using first generator as fallback");
            return questGenerators.First().generator;
        }
        
        /// <summary>
        /// Get statistics about available quest generators
        /// </summary>
        public static List<(string name, int weight, string description)> GetQuestGeneratorStats()
        {
            var stats = new List<(string name, int weight, string description)>();
            List<DBRewardQuestStep> tempSteps = new List<DBRewardQuestStep>();
            
            foreach (var generatorType in QuestGeneratorTypes)
            {
                try
                {
                    // Create a temporary instance to get stats
                    var generator = (QuestGenBase)Activator.CreateInstance(generatorType, new LevelRange(1, 50), tempSteps);
                    stats.Add((generator.GetQuestTypeName(), generator.GetProbabilityWeight(), generatorType.Name));
                }
                catch (Exception ex)
                {
                    log.Error($"Failed to get stats for quest generator {generatorType.Name}: {ex.Message}");
                    stats.Add((generatorType.Name, 0, "Error getting stats"));
                }
            }
            
            return stats;
        }
        

        /// <summary>
        /// Initialize quest generation system
        /// </summary>
        public static void Initialize()
        {
            QuestGen.InitializeGlobalUsedMobs();
            
            var stats = GetQuestGeneratorStats();
            int totalWeight = stats.Sum(s => s.weight);
            
            log.Info("Quest generation system initialized:");
            foreach (var (name, weight, description) in stats)
            {
                double percentage = totalWeight > 0 ? (double)weight / totalWeight * 100 : 0;
                log.Info($"  {name}: {weight} weight ({percentage:F1}%) - {description}");
            }
        }

        public static DQRewardQ GetDQRewardQ(BTPlayer player, DQRewardQ baseQuest, string classType, DbCharacterXRewardQuest characterQuestInfo)
        {
            if (string.IsNullOrEmpty(classType))
            {
                return new DQRewardQ(player, characterQuestInfo, baseQuest);
            }
            else
            {

                Type questType = Type.GetType(classType);
                if (questType != null)
                {
                    var questInstance = Activator.CreateInstance(questType, player, characterQuestInfo, baseQuest) as DQRewardQ;
                    return questInstance;
                }
                log.Error($"Failed to load {classType}");
                return null;
            }
        }
    }
} 