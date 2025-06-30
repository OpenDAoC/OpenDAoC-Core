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
    public class QuestGen_ExploreArea : QuestGenBase
    {
        public QuestGen_ExploreArea(LevelRange levelRange, List<DBRewardQuestStep> allDbSteps) : base(levelRange, allDbSteps)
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

            // Step 1: Enter exploration area
            var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };
            QuestStepGen_ExplorationQuest explorationQuest = new QuestStepGen_ExplorationQuest(questGenWrapper);
            DBRewardQuestStep firstStep = explorationQuest.Generate(steps, potentialStepEnemies, regionPotentialGiversNPCs);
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
            DbMob reportBackNPC = regionPotentialGiversNPCs.FirstOrDefault();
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

            return await FinalizeQuest(steps, expMult, potentialStepEnemies, explorationQuest, regionPotentialGiversNPCs);
        }

        private async Task<DBRewardQuest> FinalizeQuest(List<QuestStepGen> steps, double expMult, List<DbMob> potentialStepEnemies, QuestStepGen_ExplorationQuest explorationQuest, List<DbMob> regionPotentialGiversNPCs)
        {
            var dbRegion = allDbRegions.Where(a => a.RegionID == Region.ID).FirstOrDefault();
            if (dbRegion == null)
            {
                Error($"No region found for {Region.ID}");
                return null;
            }
            
            List<DBRewardQuest> allDbQuests = GameServer.Database.SelectAllObjects<DBRewardQuest>().ToList();
            
            // Find quest giver - for exploration quests, try to find someone near the exploration area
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
                FinishText = $"Excellent work! Your reconnaissance mission has been completed successfully.",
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
            
            // Use a special quest generation approach for exploration quests
            for (int i = 1; i <= 20; i++)
            {
                var questInfo = await GetExplorationQuestInfo(QuestGiver.Name, questGiverZone.Name, race, explorationQuest.TargetArea.Name);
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
            
            // For exploration quests, give more diverse rewards including maps and exploration items
            List<DbItemTemplate> optionalItems = GetExplorationQuestRewards(FirstStepTarget, potentialStepEnemies, alchemyIngredients);

            dbQuest.StoryText = dbQuest.Summary;

            int questLevel = (MinLevel + MaxLevel) / 2; // Use average level for exploration quests

            // Exploration quests give substantial experience for the multi-step process
            if (dbQuest.MaxLevel < 5)
            {
                dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(questLevel) * steps.Count * 5 * expMult);
            }
            else
            {
                dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(questLevel) * steps.Count * 4 * expMult);
            }

            int moneyLvl = questLevel + 1;
            if (moneyLvl < 1) moneyLvl = 1;
            int minLoot = 2 + ((moneyLvl * moneyLvl * moneyLvl) >> 3);

            long moneyCount = minLoot + Util.Random(minLoot >> 1);
            moneyCount = (long)((double)moneyCount * DOL.GS.ServerProperties.Properties.MONEY_DROP);
            moneyCount = (long)(moneyCount * expMult * 2.0); // Generous money reward for exploration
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

            Debug($"Generated {questName} level {dbQuest.MinLevel} - {dbQuest.MaxLevel} in {targetZone.Name}");
            return dbQuest;
        }

        private async Task<QuestInfo> GetExplorationQuestInfo(string startnpc, string zone, string race, string areaName)
        {
            if (_httpClient == null)
            {
                return null;
            }
            if (race == "Unknown") race = "";
            
            // Use a special URL for exploration quests if available, otherwise fall back to kill quest
            string url = $"https://dol-db-editor-production.up.railway.app/api/ai/explorationquest?startnpc={startnpc}&zone={zone}&race={race}&area={areaName}";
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
                log.Error($"Something went wrong getting exploration quest info, url {url}. Falling back to kill quest API.");
                // Fall back to regular kill quest API with generic target
                return await GetQuestInfo(startnpc, zone, race, "ancient ruins", 1);
            }
        }

        private List<DbItemTemplate> GetExplorationQuestRewards(DbMob target, List<DbMob> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients)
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