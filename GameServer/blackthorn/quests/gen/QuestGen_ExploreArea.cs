using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestGen_ExploreArea : QuestGenBase
    {
        public QuestGen_ExploreArea(LevelRange levelRange, List<DBRewardQuestStep> allDbSteps) : base(levelRange, allDbSteps)
        {
        }

        public override async Task<QuestGenGenerationAttempt> Generate(List<GameNPC> potentialStepEnemies, GameNPC questGiver)
        {
            if (allZonePoints == null)
            {
                allZonePoints = GameServer.Database.SelectAllObjects<DbZonePoint>().ToList();
            }
            
            MinLevel = (byte)LevelRange.Min;
            MaxLevel = (byte)LevelRange.Max;

            List<QuestStepGen> steps = new();
            double expMult = 0;

            // Step 1: Enter exploration area
            var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };
            QuestStepGen_ExplorationQuest explorationQuest = new QuestStepGen_ExplorationQuest(questGenWrapper);
            DBRewardQuestStep firstStep = explorationQuest.Generate(steps, potentialStepEnemies, questGiver);
            if (firstStep == null)
            {
                Debug($"Failed to generate exploration area step for {LevelRange.Min}-{LevelRange.Max}");
                return null;
            }

            // Add the first step - Enter the exploration area
            steps.Add(explorationQuest);
            expMult += explorationQuest.ExpMult;
            
            // Copy FirstStepTarget from wrapper
            if (this.FirstStepTarget == null && questGenWrapper.FirstStepTarget != null)
            {
                this.FirstStepTarget = questGenWrapper.FirstStepTarget;
            }
            
            // Generate and add the second step - Use /search command
            DBRewardQuestStep secondStep = explorationQuest.GenerateSearchStep();
            if (secondStep == null)
            {
                Error("Failed to generate second step of exploration quest");
                return null;
            }
            
            // Create a new QuestStepGen for the second step
            QuestStepGen secondStepGen = new QuestStepGen(questGenWrapper)
            {
                ActionType = EPlayerAction.UseCommand,
                DBStep = secondStep,
                DBTriggerXResults = new List<DBTriggerXResults>() { explorationQuest.CreateSearchTriggers() }
            };
            
            steps.Add(secondStepGen);
            expMult += 1.5;

            // Find a suitable NPC to report back to from available NPCs
            DbMob reportBackNPC = null;// regionPotentialGiversNPCs.FirstOrDefault();
            if (reportBackNPC == null)
            {
                Error("Failed to find NPC for report back step of exploration quest");
                return null;
            }
            
            // Store the report back NPC for later use
            explorationQuest.ReportBackNPC = reportBackNPC;
            
            // Generate and add the third step - Report back to NPC
            DBRewardQuestStep thirdStep = explorationQuest.GenerateReportBackStep(reportBackNPC);
            if (thirdStep == null)
            {
                Error("Failed to generate third step of exploration quest");
                return null;
            }
            
            // Create a new QuestStepGen for the third step
            QuestStepGen thirdStepGen = new QuestStepGen(questGenWrapper)
            {
                ActionType = EPlayerAction.InteractWithNPC,
                DBStep = thirdStep,
                DBTriggerXResults = new List<DBTriggerXResults>() { explorationQuest.CreateReportBackTriggers() }
            };
            
            steps.Add(thirdStepGen);
            expMult += 2.0; // Extra reward for completing all three steps

            if (steps.Count != 3)
            {
                Error($"Something went wrong, we wanted 3 steps but only got {steps.Count}");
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

            return await FinalizeQuest(steps, expMult, potentialStepEnemies, explorationQuest, questGiver);
        }

        private async Task<QuestGenGenerationAttempt> FinalizeQuest(List<QuestStepGen> steps, double expMult, List<GameNPC> potentialStepEnemies, QuestStepGen_ExplorationQuest explorationQuest, GameNPC questGiver)
        {
            var config = new QuestFinalizationConfig()
            {
                FinishText = "Excellent work! Your reconnaissance mission has been completed successfully.",
                CustomQuestInfoProvider = async (giver, zone, race, target, data) =>
                {
                    string areaName = data as string;
                    return await GenerateQuestInfo(giver, zone, race, areaName, 1, "explore", null);
                },
                CustomQuestInfoData = explorationQuest.TargetArea.Name,
                RewardProvider = GetExplorationQuestRewards,
                XpMultiplier = 1.0,
                MoneyMultiplier = 2.0, // Generous money reward for exploration
                XpStepMultiplier = 4, // For levels >= 5
                XpStepMultiplierLowLevel = 5, // For levels < 5
                QuestLevel = (MinLevel + MaxLevel) / 2, // Use average level for exploration quests
                TownInfluenceAmount = "10" // Fixed influence amount for exploration quests
            };

            return await FinalizeQuestBase(steps, expMult, potentialStepEnemies, questGiver, config);
        }



        private List<DbItemTemplate> GetExplorationQuestRewards(GameNPC target, List<GameNPC> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients)
        {
            // Start with base rewards
            List<DbItemTemplate> rewards = GetQuestRewards(target, potentialStepEnemies, alchemyIngredients);
            
            // Add exploration-specific rewards like maps, gems, or ancient items
            List<string> explorationItemIds = new List<string>() 
            {
                // Add any special exploration reward item IDs here
                // For now, use alchemy ingredients as they fit the exploration theme
            };
            
            // Add a chance for special exploration rewards
            if (Util.Chance(30))
            {
                alchemyIngredients.Shuffle();
                var specialReward = alchemyIngredients.FirstOrDefault();
                if (specialReward != null && !rewards.Contains(specialReward))
                {
                    rewards.Add(specialReward);
                }
            }
            
            return rewards.Take(3).ToList(); // Limit to 3 rewards for exploration quests
        }

        public override int GetProbabilityWeight()
        {
            return 20; // 20% chance for exploration quests
        }

        public override string GetQuestTypeName()
        {
            return "Explore Area";
        } 
    }
} 