using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using DOL.GS.Scripts.discord;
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

        public override async Task<DBRewardQuest> Generate(List<DbMob> potentialStepEnemies, List<DbMob> regionPotentialGiversNPCs)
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
            DBRewardQuestStep potionDbStep = potionStep.Generate(steps, potentialStepEnemies, regionPotentialGiversNPCs);
            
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
            DBRewardQuestStep collectDbStep = collectStep.Generate(steps, potentialStepEnemies, regionPotentialGiversNPCs);
            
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
            DBRewardQuestStep deliverDbStep = deliverStep.Generate(steps, potentialStepEnemies, regionPotentialGiversNPCs);
            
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

            return await FinalizeQuest(steps, expMult, potentialStepEnemies, potionStep.InfiltrationPotion, regionPotentialGiversNPCs);
        }

        private async Task<DBRewardQuest> FinalizeQuest(List<QuestStepGen> steps, double expMult, List<DbMob> potentialStepEnemies, DbItemTemplate infiltrationPotion, List<DbMob> regionPotentialGiversNPCs)
        {
            var dbRegion = allDbRegions.Where(a => a.RegionID == Region.ID).FirstOrDefault();
            if (dbRegion == null)
            {
                Error($"No region found for {Region.ID}");
                return null;
            }
            
            List<DBRewardQuest> allDbQuests = GameServer.Database.SelectAllObjects<DBRewardQuest>().ToList();
            
            // Find quest giver
            switch (Region.IsDungeon)
            {
                case false:
                    for (int distance = 20000; distance <= 100000; distance += 10000)
                    {
                        QuestGiver = FindNormalQuestGiver(distance, MinLevel, MaxLevel, allZonePoints, FirstStepTarget, regionPotentialGiversNPCs, allDbQuests);
                        if (QuestGiver != null) break;
                    }
                    break;
                case true:
                    Debug($"grabbing dungeon for {Region.ID}");
                    for (int maxDungeonDistance = 20000; maxDungeonDistance <= 100000; maxDungeonDistance += 10000)
                    {
                        QuestGiver = FindDungeonQuestGiver(maxDungeonDistance, MinLevel, MaxLevel, allZonePoints, FirstStepTarget, allDbQuests);
                        if (QuestGiver != null) break;
                    }
                    break;
            }
            
            if (QuestGiver == null)
            {
                return null;
            }

            // Add town influence
            foreach (var step in steps)
            {
                var townInfluence = DynamicQuestGenService.FindTownInfluenceController(QuestGiver.Region, QuestGiver.X, QuestGiver.Y, QuestGiver.Z);
                if (townInfluence == null)
                {
                    log.Info($"cant find towninfluence for {QuestGiver.Name}");
                    continue;
                }
                log.Info($"Found towninfluence for {QuestGiver.Name} {townInfluence.Name}");
                if (step.DBTriggerXResults.Count > 0)
                {
                    log.Info($"inserting towninfluence for {QuestGiver.Name} {townInfluence.Name}");

                    foreach (var advanceTriggers in step.DBTriggerXResults.Where(a => a.Results.Any(b => b.Type == ETriggerResult.AdvanceQuestStep.GetStringValue())))
                    {
                        advanceTriggers.Results.Add(new DBTriggerResult()
                        {
                            Type = ETriggerResult.GiveInfluence.GetStringValue(),
                            Data = townInfluence.Name,
                            Data2 = "10"
                        });
                    }
                }
            }

            DbZone questGiverZone = GetZone(QuestGiver.Region, QuestGiver.X, QuestGiver.Y);
            if (questGiverZone == null)
            {
                return null;
            }

            List<string> alchemyIngredientsIds = new List<string>() {
                "Ancient_Troll_Blood", "Ancient_Giant_Blood", "ancient_crushed_focus_stone", "ancient_mirror", "ancient_pure_mercury"
            };
            List<DbItemTemplate> alchemyIngredients = alchemyIngredientsIds.Select(a => GameServer.Database.FindObjectByKey<DbItemTemplate>(a)).ToList();

            DbZone targetZone = GetZone(FirstStepTarget.Region, FirstStepTarget.X, FirstStepTarget.Y);
            DBRewardQuest dbQuest = new DBRewardQuest()
            {
                Name = "newnameneeded",
                StartObject = $"{{\"InternalID\": \"{QuestGiver.ObjectId}\"}}",
                Summary = "summary",
                MaxCount = 1,
                MinLevel = MinLevel,
                MaxLevel = MaxLevel,
                FinishText = $"Excellent work! Your infiltration mission has been completed successfully.",
                FinishType = (int)eQuestFinishType.Button, 
                FinishNPC = "",
                StartQuestOnFinish = 0,
                LastTimeRowUpdated = DateTime.UtcNow, 
                AcceptText = "",
                StartTime = DateTime.UtcNow,
                Metadata = new QuestMetadata()
                {
                    ZoneID = targetZone.ZoneID,
                    Realm = (byte)QuestGiver.Realm,
                    GiverName = QuestGiver.Name,
                    GiverZone = questGiverZone.Name,
                },
            };

            string questName = "unknown quest";
            string race = ((eRace)QuestGiver.Race).ToString();
            
            // Use a special quest generation approach for infiltration quests
            for (int i = 1; i <= 20; i++)
            {
                var questInfo = await GetInfiltrationQuestInfo(QuestGiver.Name, questGiverZone.Name, race, FirstStepTarget.Name, infiltrationPotion.Name);
                if (questInfo == null)
                {
                    Console.WriteLine($"noooo :(");
                    WebhookMessage.LogError($"Questinfo null:(");
                }
                else
                {
                    Debug($"Woo got {questInfo.name}");
                    questName = questInfo.name;
                    dbQuest.Name = questName;
                    dbQuest.StoryText = questInfo.story;
                    dbQuest.Summary = questInfo.story;
                }
                if (allDbQuests.Exists(b => b.Name == dbQuest.Name))
                {
                    Debug($"There's already a quest called {dbQuest.Name}, trying to generate (loop {i})");
                } 
                else
                {
                    break;
                }
            }

            dbQuest.NumberOfOptionalRewards = 1;
            
            // For infiltration quests, give rewards that fit the stealth/espionage theme
            List<DbItemTemplate> optionalItems = GetInfiltrationQuestRewards(FirstStepTarget, potentialStepEnemies, alchemyIngredients);

            dbQuest.StoryText = dbQuest.Summary;

            int questLevel = FirstStepTarget.Level;

            // Infiltration quests give high experience for the complex multi-step process
            if (dbQuest.MaxLevel < 5)
            {
                dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(questLevel) * steps.Count * 6 * expMult);
            }
            else
            {
                dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(questLevel) * steps.Count * 5 * expMult);
            }

            int moneyLvl = questLevel + 1;
            if (moneyLvl < 1) moneyLvl = 1;
            int minLoot = 2 + ((moneyLvl * moneyLvl * moneyLvl) >> 3);

            long moneyCount = minLoot + Util.Random(minLoot >> 1);
            moneyCount = (long)((double)moneyCount * DOL.GS.ServerProperties.Properties.MONEY_DROP);
            moneyCount = (long)(moneyCount * expMult * 2.5); // High money reward for infiltration
            dbQuest.RewardMoney = moneyCount;

            int insertedQuestId = SaveQuestIntoDB(dbQuest, QuestGiver, steps.Select(A => A.DBStep).ToList(), optionalItems);
            if (insertedQuestId == 0)
            {
                Error($"Failed to insert quest into db");
                return null;
            }

            // Create a trigger to give the infiltration potion when the quest starts
            CreateQuestStartTrigger(insertedQuestId, infiltrationPotion);
            
            List<DBRewardQuestStep> insertedSteps = GameServer.Database.SelectObjectsRaw<DBRewardQuestStep>($"QuestID = {insertedQuestId}");
            foreach (var step in steps)
            {
                foreach (DBTriggerXResults dbTriggerXResults in step.DBTriggerXResults)
                {
                    dbTriggerXResults.Trigger.ObjectId = System.Guid.NewGuid().ToString();
                    DBRewardQuestStep newDbStep = insertedSteps.FirstOrDefault(a => a.Description == step.DBStep.Description);
                    dbTriggerXResults.Trigger.OwnerID = newDbStep.ID.ToString();

                    GameServer.Database.AddObject(dbTriggerXResults.Trigger);

                    foreach (var result in dbTriggerXResults.Results)
                    {
                        result.ObjectId = System.Guid.NewGuid().ToString();
                        result.TriggerID = dbTriggerXResults.Trigger.ObjectId;
                        if (result.Type == ETriggerResult.AdvanceQuestStep.GetStringValue())
                        {
                            result.Data = newDbStep.ID.ToString();
                        }
                        GameServer.Database.AddObject(result);
                    }

                    Trigger trigger = new Trigger(dbTriggerXResults.Trigger, dbTriggerXResults.Results);
                    trigger.Load();
                    TriggerManager.AddTrigger(trigger);
                }
            }

            Debug($"Generated {questName} level {dbQuest.MinLevel} - {dbQuest.MaxLevel} in {targetZone.Name}");
            return dbQuest;
        }

        private async Task<QuestInfo> GetInfiltrationQuestInfo(string startnpc, string zone, string race, string targetMob, string potionName)
        {
            if (_httpClient == null)
            {
                return null;
            }
            if (race == "Unknown") race = "";
            
            // Use a special URL for infiltration quests if available, otherwise fall back to kill quest
            string url = $"https://dol-db-editor-production.up.railway.app/api/ai/infiltrationquest?startnpc={startnpc}&zone={zone}&race={race}&target={targetMob}&potion={potionName}";
            try
            {
                var result = await _httpClient.GetStringAsync(url);
                if (result.Contains("quests"))
                {
                    WebhookMessage.LogError($"Quest gen api returned quests? weird");
                    Console.WriteLine("Quests is weird");
                    return null;
                }
                QuestInfoWrapper obj = Newtonsoft.Json.JsonConvert.DeserializeObject<QuestInfoWrapper>(result);
                return obj.quest;
            }
            catch (Exception ex)
            {
                log.Error($"Something went wrong getting infiltration quest info, url {url}. Falling back to kill quest API.");
                // Fall back to regular kill quest API with infiltration theme
                return await GetQuestInfo(startnpc, zone, race, $"infiltrate {targetMob}", 1);
            }
        }

        private List<DbItemTemplate> GetInfiltrationQuestRewards(DbMob target, List<DbMob> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients)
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