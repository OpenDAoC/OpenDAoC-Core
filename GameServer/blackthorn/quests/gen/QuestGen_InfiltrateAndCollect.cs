using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestGen_InfiltrateAndCollect : QuestGenBase
    {
        public QuestGen_InfiltrateAndCollect(LevelRange levelRange, List<DBRewardQuestStep> allDbSteps) : base(levelRange, allDbSteps)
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

            // Step 1: Use infiltration potion to change model
            var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };
            QuestStepGen_UseInfiltrationPotion potionStep = new QuestStepGen_UseInfiltrationPotion(questGenWrapper);
            DBRewardQuestStep potionDbStep = potionStep.Generate(steps, potentialStepEnemies, questGiver);
            
            if (potionDbStep == null)
            {
                Debug($"Failed to generate infiltration potion step for {LevelRange.Min}-{LevelRange.Max}");
                return null;
            }

            expMult += potionStep.ExpMult;
            steps.Add(potionStep);
            
            // Copy FirstStepTarget from wrapper (this will be the mob type we're infiltrating)
            if (this.FirstStepTarget == null && questGenWrapper.FirstStepTarget != null)
            {
                this.FirstStepTarget = questGenWrapper.FirstStepTarget;
            }

            // Step 2: Collect items from ground near the target mobs
            QuestStepGen_CollectGroundItems collectStep = new QuestStepGen_CollectGroundItems(questGenWrapper);
            collectStep.TargetMob = this.FirstStepTarget;
            collectStep.InfiltrationPotion = potionStep.InfiltrationPotion;
            DBRewardQuestStep collectDbStep = collectStep.Generate(steps, potentialStepEnemies, questGiver);
            
            if (collectDbStep == null)
            {
                Debug($"Failed to generate collect ground items step for {LevelRange.Min}-{LevelRange.Max}");
                return null;
            }

            expMult += collectStep.ExpMult;
            steps.Add(collectStep);

            // Step 3: Deliver collected items to an NPC
            QuestStepGen_DeliverInfiltrationItems deliverStep = new QuestStepGen_DeliverInfiltrationItems(questGenWrapper);
            deliverStep.ItemToDeliver = collectStep.CollectedItems.FirstOrDefault();
            deliverStep.RequiredCount = collectStep.GeneratedGroundItems.Count;
            DBRewardQuestStep deliverDbStep = deliverStep.Generate(steps, potentialStepEnemies, questGiver);
            
            if (deliverDbStep == null)
            {
                Debug($"Failed to generate deliver step for {LevelRange.Min}-{LevelRange.Max}");
                return null;
            }

            expMult += deliverStep.ExpMult;
            steps.Add(deliverStep);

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

            return await FinalizeQuest(steps, expMult, potentialStepEnemies, potionStep.InfiltrationPotion, questGiver);
        }

        private async Task<QuestGenGenerationAttempt> FinalizeQuest(List<QuestStepGen> steps, double expMult, List<GameNPC> potentialStepEnemies, DbItemTemplate infiltrationPotion, GameNPC questGiver)
        {
            var config = new QuestFinalizationConfig()
            {
                FinishText = "Excellent work! Your infiltration mission has been completed successfully.",
                CustomQuestInfoProvider = async (giver, zone, race, target, data) =>
                {
                    string potionName = data as string;
                    return await GenerateQuestInfo(giver, zone, race, target, 1, "infiltrate", null);
                },
                CustomQuestInfoData = infiltrationPotion.Name,
                RewardProvider = GetInfiltrationQuestRewards,
                XpMultiplier = 1.0,
                MoneyMultiplier = 2.5, // High money reward for infiltration
                XpStepMultiplier = 5, // For levels >= 5
                XpStepMultiplierLowLevel = 6, // For levels < 5
                TownInfluenceAmount = "10", // Fixed influence amount for infiltration quests
                PostQuestSaveAction = (questId, data) => CreateQuestStartTrigger(questId, infiltrationPotion)
            };

            return await FinalizeQuestBase(steps, expMult, potentialStepEnemies, questGiver, config);
        }



        private List<DbItemTemplate> GetInfiltrationQuestRewards(GameNPC target, List<GameNPC> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients)
        {
            // Start with base rewards
            List<DbItemTemplate> rewards = GetQuestRewards(target, potentialStepEnemies, alchemyIngredients);
            
            // Add infiltration-specific rewards like stealth items, potions, or spy equipment
            List<string> infiltrationItemIds = new List<string>() 
            {
                // Add any special infiltration reward item IDs here
                // For now, use alchemy ingredients as they fit the potion theme
            };
            
            // Add a chance for special infiltration rewards
            if (Util.Chance(40))
            {
                alchemyIngredients.Shuffle();
                var specialReward = alchemyIngredients.FirstOrDefault();
                if (specialReward != null && !rewards.Contains(specialReward))
                {
                    rewards.Add(specialReward);
                }
            }
            
            return rewards.Take(3).ToList(); // Limit to 3 rewards for infiltration quests
        }

        public override int GetProbabilityWeight()
        {
            return 20; // 20% chance for infiltration quests
        }

        public override string GetQuestTypeName()
        {
            return "Infiltrate and Collect";
        }

        private void CreateQuestStartTrigger(int questId, DbItemTemplate infiltrationPotion)
        {
            try
            {
                // Create a trigger that fires when the quest is given to the player
                var startTrigger = new DBTrigger()
                {
                    ObjectId = System.Guid.NewGuid().ToString(),
                    OwnerType = "all_players",
                    OwnerID = "",
                    Type = EPlayerAction.GiveQuest.GetStringValue(),
                    CustomActionPredicate = $"args => args.QuestID == {questId}",
                    Target = "InfiltrationQuest",
                    AllowAdd = true
                };

                GameServer.Database.AddObject(startTrigger);

                // Create the result to give the infiltration potion
                var giveItemResult = new DBTriggerResult()
                {
                    ObjectId = System.Guid.NewGuid().ToString(),
                    TriggerID = startTrigger.ObjectId,
                    Type = ETriggerResult.GiveItem.ToString(),
                    Data = infiltrationPotion.Id_nb
                };

                GameServer.Database.AddObject(giveItemResult);

                // Create and load the trigger
                var trigger = new Trigger(startTrigger, new List<DBTriggerResult> { giveItemResult });
                trigger.Load();
                TriggerManager.AddTrigger(trigger);

                Debug($"Created quest start trigger for infiltration potion: {infiltrationPotion.Name}");
            }
            catch (Exception ex)
            {
                Error($"Failed to create quest start trigger: {ex.Message}");
            }
        }
    }
} 