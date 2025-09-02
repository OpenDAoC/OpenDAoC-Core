using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestGen_LootItemAndDeliver : QuestGenBase
    {
        public QuestGen_LootItemAndDeliver(LevelRange levelRange, List<DBRewardQuestStep> allDbSteps) : base(levelRange, allDbSteps)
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
            int MaxRange = MinLevel >= 15 ? 100000 : 20000;

            if (MinLevel >= 40)
            {
                MaxRange = 100000;
            }
            if (Region.IsDungeon)
            {
                MaxRange = 20000;
            }

            List<QuestStepGen> steps = new();
            double expMult = 0;

            // Step 1: Collect loot from mobs
            var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };
            QuestStepGen_CollectLoot collectLootStep = new QuestStepGen_CollectLoot(questGenWrapper);
            DBRewardQuestStep collectDbStep = collectLootStep.Generate(steps, potentialStepEnemies, questGiver);
            
            if (collectDbStep == null)
            {
                Debug($"Failed to generate collect loot step for {LevelRange.Min}-{LevelRange.Max}");
                return null;
            }

            expMult += collectLootStep.ExpMult;
            steps.Add(collectLootStep);
            
            // Copy FirstStepTarget from wrapper
            if (this.FirstStepTarget == null && questGenWrapper.FirstStepTarget != null)
            {
                this.FirstStepTarget = questGenWrapper.FirstStepTarget;
            }

            // Step 2: Deliver the item to an NPC
            QuestStepGen_DeliverItem deliverStep = new QuestStepGen_DeliverItem(questGenWrapper);
            deliverStep.ItemToDeliver = collectLootStep.LootItem;
            DBRewardQuestStep deliverDbStep = deliverStep.Generate(steps, potentialStepEnemies, questGiver);
            
            if (deliverDbStep == null)
            {
                Debug($"Failed to generate deliver step for {LevelRange.Min}-{LevelRange.Max}");
                return null;
            }

            expMult += deliverStep.ExpMult;
            steps.Add(deliverStep);

            if (steps.Count != 2)
            {
                Error($"Something went wrong, we wanted 2 steps but only got {steps.Count}");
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

            return await FinalizeQuest(steps, expMult, potentialStepEnemies, collectLootStep.LootItem, questGiver);
        }

        private async Task<QuestGenGenerationAttempt> FinalizeQuest(List<QuestStepGen> steps, double expMult, List<GameNPC> potentialStepEnemies, DbItemTemplate lootItem, GameNPC questGiver)
        {
            var config = new QuestFinalizationConfig()
            {
                FinishText = "Quest complete!",
                CustomQuestInfoProvider = async (giver, zone, race, target, data) =>
                {
                    string itemName = data as string;
                    return await GenerateQuestInfo(giver, zone, race, itemName, 1, "collect", null);
                },
                CustomQuestInfoData = lootItem.Name,
                RewardProvider = GetQuestRewards,
                XpMultiplier = 1.0,
                MoneyMultiplier = 1.5, // Bonus money for loot quests
                XpStepMultiplier = 3, // For levels >= 5
                XpStepMultiplierLowLevel = 4, // For levels < 5
            };

            return await FinalizeQuestBase(steps, expMult, potentialStepEnemies, questGiver, config);
        }



        public override int GetProbabilityWeight()
        {
            // Only allow loot and deliver quests if the minimum level is over 40
            if (LevelRange.Min <= 40)
            {
                return 0; // Disabled for non high level ranges
            }
            
            return 30; // 30% chance for loot and deliver quests
        }

        public override string GetQuestTypeName()
        {
            return "Loot Item and Deliver";
        }
    }
} 