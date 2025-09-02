using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestGen_CraftedItemsMerchantTask : QuestGenBase
    {
        public QuestGen_CraftedItemsMerchantTask(LevelRange levelRange, List<DBRewardQuestStep> allDbSteps) : base(levelRange, allDbSteps)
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

            // Generate craft item quest step
            var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };
            QuestStepGen_CraftItem craftItemStep = new QuestStepGen_CraftItem(questGenWrapper);
            DBRewardQuestStep dbStep = craftItemStep.Generate(steps, potentialStepEnemies, questGiver);
            
            if (dbStep == null)
            {
                Debug($"Failed to generate craft item step for {LevelRange.Min}-{LevelRange.Max}");
                return null;
            }

            expMult += craftItemStep.ExpMult;
            steps.Add(craftItemStep);
            
            // Copy FirstStepTarget from wrapper (this will be the merchant NPC)
            if (this.FirstStepTarget == null && questGenWrapper.FirstStepTarget != null)
            {
                this.FirstStepTarget = questGenWrapper.FirstStepTarget;
            }

            if (FirstStepTarget == null)
            {
                Error($"FirstStepTarget is null for crafted items merchant task");
                return null;
            }

            foreach (var step in steps)
            {
                this.AllDbSteps.Add(step.DBStep);
            }

            return await FinalizeQuest(steps, expMult, potentialStepEnemies, questGiver);
        }

        private async Task<QuestGenGenerationAttempt> FinalizeQuest(List<QuestStepGen> steps, double expMult, List<GameNPC> potentialStepEnemies, GameNPC questGiver)
        {
            // Get the crafted item that needs to be delivered
            var craftStep = steps.FirstOrDefault() as QuestStepGen_CraftItem;
            if (craftStep?.RequiredItem == null)
            {
                Error($"No required item found for crafted items merchant task");
                return null;
            }

            var config = new QuestFinalizationConfig()
            {
                FinishText = "Quest complete!",
                QuestInfoProvider = (startnpc, zone, race, target, count) => 
                    GenerateQuestInfo(startnpc, zone, race, target, count, "craft", null),
                RewardProvider = GetCraftingQuestRewards,
                XpMultiplier = 1.0,
                MoneyMultiplier = 1.0,
                XpStepMultiplier = 2, // For levels >= 5
                XpStepMultiplierLowLevel = 3, // For levels < 5
                QuestInfoTargetName = craftStep.RequiredItem.Name,
                QuestLevel = Math.Max(MinLevel, craftStep.RequiredItem.Level),
                //StartPlayerPredicate = "player.CraftingPrimarySkill == eCraftingSkill.ArmorCrafting"
            }; 

            return await FinalizeQuestBase(steps, expMult, potentialStepEnemies, questGiver, config);
        }

        private List<DbItemTemplate> GetCraftingQuestRewards(GameNPC target, List<GameNPC> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients)
        {
            // Create rewards appropriate for crafting quests
            List<DbItemTemplate> optionalItems = new List<DbItemTemplate>();
            
            // Add some crafting-related rewards
            List<string> craftingRewardIds = new List<string>() {
                "Ancient_Troll_Blood", "Ancient_Giant_Blood", "ancient_crushed_focus_stone", "ancient_mirror", "ancient_pure_mercury"
            };
            
            foreach (var itemId in craftingRewardIds.Take(3))
            {
                var item = GameServer.Database.FindObjectByKey<DbItemTemplate>(itemId);
                if (item != null)
                {
                    optionalItems.Add(item);
                }
            }

            return optionalItems;
        }

        public override int GetProbabilityWeight()
        {
            return 100; // 15% chance for crafted items merchant tasks
        }

        public override string GetQuestTypeName()
        {
            return "Crafted Items Merchant Task";
        }
         
    }
} 