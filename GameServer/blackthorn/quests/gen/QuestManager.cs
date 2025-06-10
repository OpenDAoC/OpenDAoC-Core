using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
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
            typeof(QuestGen_LootItemAndDeliver),
            //typeof(QuestGen_ExploreArea),
            //typeof(QuestGen_InfiltrateAndCollect)
        };

        /// <summary>
        /// Generate a quest using weighted random selection of quest types
        /// </summary>
        public static async Task<DBRewardQuest> GenerateQuest(Region region, LevelRange levelRange, List<DbMob> potentialStepEnemies, List<DbMob> regionPotentialGiversNPCs)
        {
            List<DBRewardQuestStep> allDbSteps = new List<DBRewardQuestStep>();
            
            // Create instances of all quest generators with their weights
            var questGenerators = new List<(QuestGenBase generator, int weight)>();
            
            foreach (var generatorType in QuestGeneratorTypes)
            {
                try
                {
                    var generator = (QuestGenBase)Activator.CreateInstance(generatorType, levelRange, allDbSteps);
                    generator.Region = region;
                    generator.LevelRange = levelRange;

                    int weight = generator.GetProbabilityWeight();
                    if (weight == 0)
                    {
                        Console.WriteLine($"Generator weight 0, skip");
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
                var quest = await selectedGenerator.Generate(potentialStepEnemies, regionPotentialGiversNPCs);
                if (quest != null)
                {
                    QuestGen.Debug($"Successfully generated quest: {quest.Name} using {selectedGenerator.GetQuestTypeName()}");
                }
                else
                {
                    QuestGen.Debug($"Quest generation failed for {selectedGenerator.GetQuestTypeName()}, trying fallback...");
                    
                    // Try fallback generators if the selected one fails
                    quest = await TryFallbackGenerators(questGenerators, selectedGenerator, potentialStepEnemies, regionPotentialGiversNPCs);
                }
                
                return quest;
            }
            catch (Exception ex)
            {
                log.Error($"Error generating quest with {selectedGenerator.GetQuestTypeName()}: {ex.Message}");
                
                // Try fallback generators
                return await TryFallbackGenerators(questGenerators, selectedGenerator, potentialStepEnemies, regionPotentialGiversNPCs);
            }
        }
        
        /// <summary>
        /// Try fallback quest generators if the primary one fails
        /// </summary>
        private static async Task<DBRewardQuest> TryFallbackGenerators(
            List<(QuestGenBase generator, int weight)> questGenerators,
            QuestGenBase failedGenerator,
            List<DbMob> potentialStepEnemies,
            List<DbMob> regionPotentialGiversNPCs)
        {
            var remainingGenerators = questGenerators.Where(qg => qg.generator != failedGenerator).ToList();
            
            foreach (var (generator, weight) in remainingGenerators.OrderByDescending(qg => qg.weight))
            {
                try
                {
                    QuestGen.Debug($"Trying fallback generator: {generator.GetQuestTypeName()}");
                    
                    var quest = await generator.Generate(potentialStepEnemies, regionPotentialGiversNPCs);
                    if (quest != null)
                    {
                        QuestGen.Debug($"Fallback successful with {generator.GetQuestTypeName()}");
                        return quest;
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"Fallback generator {generator.GetQuestTypeName()} also failed: {ex.Message}");
                }
            }
            
            QuestGen.Error("All quest generators failed");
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
    }
} 