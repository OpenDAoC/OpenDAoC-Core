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
    public class QuestGen_KillMobs : QuestGenBase
    {
        public QuestGen_KillMobs(LevelRange levelRange, List<DBRewardQuestStep> allDbSteps) : base(levelRange, allDbSteps)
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
            int MaxRange = MinLevel >= 15 ? 100000 : 20000;

            if (MinLevel >= 40)
            {
                MaxRange = 100000;
            }
            if (Region.IsDungeon)
            {
                MaxRange = 20000;
            }

            int stepCount = 1;
            if (LevelRange.Min >= 20)
            {
                stepCount = 2;
            }
            List<QuestStepGen> steps = new();
            double expMult = 0;

            // Generate kill mob quest steps
            for (int i = 0; i < stepCount; i++)
            {
                // Create a wrapper QuestGen for compatibility with existing QuestStepGen classes
                var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };
                QuestStepGen_KillMob killMobStep = new QuestStepGen_KillMob(questGenWrapper);
                DBRewardQuestStep dbStep = killMobStep.Generate(steps, potentialStepEnemies, regionPotentialGiversNPCs);
                
                if (dbStep == null)
                {
                    break;
                }

                expMult += killMobStep.ExpMult;
                steps.Add(killMobStep);
                
                // Copy FirstStepTarget from wrapper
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

            return await FinalizeQuest(steps, expMult, potentialStepEnemies, regionPotentialGiversNPCs);
        }

        private async Task<DBRewardQuest> FinalizeQuest(List<QuestStepGen> steps, double expMult, List<DbMob> potentialStepEnemies, List<DbMob> regionPotentialGiversNPCs)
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
                            Data2 = LevelRange.Min < 20 ? "20" : "10"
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

            DbZone killTargetZone = GetZone(FirstStepTarget.Region, FirstStepTarget.X, FirstStepTarget.Y);
            DBRewardQuest dbQuest = new DBRewardQuest()
            {
                Name = "newnameneeded",
                StartObject = $"{{\"InternalID\": \"{QuestGiver.ObjectId}\"}}",
                Summary = "summary",
                MaxCount = 1,
                MinLevel = MinLevel,
                MaxLevel = MaxLevel,
                FinishText = $"Quest complete!",
                FinishType = (int)eQuestFinishType.Button, 
                FinishNPC = "",
                StartQuestOnFinish = 0,
                LastTimeRowUpdated = DateTime.UtcNow, 
                AcceptText = "",
                StartTime = DateTime.UtcNow,
                Metadata = new QuestMetadata()
                {
                    ZoneID = killTargetZone.ZoneID,
                    Realm = (byte)QuestGiver.Realm,
                    GiverName = QuestGiver.Name,
                    GiverZone = questGiverZone.Name,
                },
            };

            string questName = "unknown quest";
            string race = ((eRace)QuestGiver.Race).ToString();
            for (int i = 1; i <= 20; i++)
            {
                var questInfo = await GetQuestInfo(QuestGiver.Name, questGiverZone.Name, race, FirstStepTarget.Name, steps[0].DBStep.RepeatNo);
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
            List<DbItemTemplate> optionalItems = GetQuestRewards(FirstStepTarget, potentialStepEnemies, alchemyIngredients);

            dbQuest.StoryText = dbQuest.Summary;

            int questLevel = FirstStepTarget.Level;

            if (dbQuest.MaxLevel < 5)
            {
                dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(questLevel) * steps.Count * 3 * expMult);
            }
            else
            {
                dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(questLevel) * steps.Count * 2 * expMult);
            }

            int moneyLvl = questLevel + 1;
            if (moneyLvl < 1) moneyLvl = 1;
            int minLoot = 2 + ((moneyLvl * moneyLvl * moneyLvl) >> 3);

            long moneyCount = minLoot + Util.Random(minLoot >> 1);
            moneyCount = (long)((double)moneyCount * DOL.GS.ServerProperties.Properties.MONEY_DROP);
            moneyCount = (long)(moneyCount * expMult);
            dbQuest.RewardMoney = moneyCount;

            int insertedQuestId = SaveQuestIntoDB(dbQuest, QuestGiver, steps.Select(A => A.DBStep).ToList(), optionalItems);
            if (insertedQuestId == 0)
            {
                Error($"Failed to insert quest into db");
                return null;
            }
            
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

            Debug($"Generated {questName} level {dbQuest.MinLevel} - {dbQuest.MaxLevel} in {killTargetZone.Name}");
            return dbQuest;
        }

        public override int GetProbabilityWeight()
        {
            return 30; // 30% chance for kill mob quests
        }

        public override string GetQuestTypeName()
        {
            return "Kill Mobs";
        }
    }
} 