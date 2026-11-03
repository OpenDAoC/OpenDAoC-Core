using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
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

            int stepCount = 1;
            if (LevelRange.Min >= 20)
            {
                //stepCount = 2;
            }
            List<QuestStepGen> steps = new();
            double expMult = 0;

            // Generate kill mob quest steps
            for (int i = 0; i < stepCount; i++)
            {
                // Create a wrapper QuestGen for compatibility with existing QuestStepGen classes
                var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };
                QuestStepGen_KillMob killMobStep = new QuestStepGen_KillMob(questGenWrapper);
                DBRewardQuestStep dbStep = killMobStep.Generate(steps, potentialStepEnemies, questGiver);
                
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
            if (this.FirstStepTarget == null)
            {

                Error($"FirstStepTarget is null for KillMobs quest");

                return new()
                {
                    Error = $"Null FirstStepTarget"
                };
            }
            //2nd sept 2025, now calculating questgiver here instead, as it really needs to be based on the target instead
            if (questGiver == null && this.FirstStepTarget != null)
            {
                int maxRadius = 130000;
                if (this.FirstStepTarget.Level < 20)
                {
                    maxRadius = 50000;
                }
                else if (this.FirstStepTarget.Level < 40)
                {
                    maxRadius = 80000;
                }
                else if (this.FirstStepTarget.Level < 50)
                {
                    maxRadius = 150000;
                }

                GameNPC npcToLookForGiversAround = this.FirstStepTarget;
                if (this.FirstStepTarget.CurrentZone.IsDungeon)
                {
                    //get random zonepointtarget near the mob
                    //get the zonepoint from that
                    //get npcs near the zonepoint mob

                    var zonePointTargets = this.FirstStepTarget.GetNPCsInRadius(60000).Where(a => a is ZonePointTarget).Select(a => a as ZonePointTarget).Where(a => a.ZonePoint != null).ToList();
                    if (zonePointTargets.Count == 0)
                    {
                        string error = $"Dungeon - cant find any zonepoint targets for {this.FirstStepTarget.Name} - {this.FirstStepTarget.GetNPCsInRadius(60000).Where(a => a is ZonePointTarget).ToList().Count}";
                        Debug(error);
                        return new()
                        {
                            Error = error
                        };
                    }
                    var randomZonePointTarget = zonePointTargets[Util.Random(0, zonePointTargets.Count - 1)];
                    var randomZonePoint = randomZonePointTarget.ZonePoint;
                    npcToLookForGiversAround = randomZonePoint;
                    log.Info($"Dungeon {this.FirstStepTarget.CurrentZone.Description} looking for giver around {npcToLookForGiversAround.Name}!!!");
                }

                //List<GameNPC> regionPotentialGiversNPCs = worldNPCs.Where(a => a.CurrentRegionID == zone.RegionID && a.Realm > 0 && a.RewardQuestTemplates.Count < 2 && a.LocalTownController != null && QuestGenBase.IsQuestGiverOk(a)).ToList();

                List<GameNPC> regionPotentialGiversNPCs = new();
                for (int i = 5; i >= 1; i--) {
                    regionPotentialGiversNPCs = npcToLookForGiversAround.GetNPCsInRadius(maxRadius / i)
                        .Where(a => a.CurrentRegion?.IsHousing != true
                            && a.Realm > 0
                            && a.ActiveRewardQuestTemplateCount < 2
                            && QuestGenBase.IsQuestGiverOk(a))
                        .ToList();
                    if (regionPotentialGiversNPCs.Count > 1) break;
                }
                if (regionPotentialGiversNPCs.Count == 0)
                {
                    string error = $"Cant find any potential quest givers, npcToLookForGiversAround: {npcToLookForGiversAround.Name}, maxRadius: {maxRadius}, level {this.FirstStepTarget.Level}, zone {this.FirstStepTarget.CurrentZone.Description}";
                    Debug(error);
                    return new()
                    {
                        Error = error
                    };
                }
                questGiver = regionPotentialGiversNPCs[Util.Random(0, regionPotentialGiversNPCs.Count - 1)];
                if (questGiver == null)
                {
                    string error = $"Cant find valid questgiver";
                    Debug(error);
                    return new()
                    {
                        Error = error
                    };
                }
            }
            if (questGiver == null)
            {
                Error($"QuestGiver is null for KillMobs quest {this.FirstStepTarget.Name} in {this.FirstStepTarget.CurrentZone.Description}");

                return new()
                {
                    Error = $"Null questgiver"
                };
            }

            if (steps.Count != stepCount)
            {
                Error($"Something went wrong, we wanted {stepCount} but only got {steps.Count}");
                return new()
                {
                    Error = $"Something went wrong, we wanted {stepCount} but only got {steps.Count}"
                };
            }

            var questGenWrapper2 = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };
            QuestStepGen_FinishQuestAtGiver finishStep = new QuestStepGen_FinishQuestAtGiver(questGenWrapper2);
            DBRewardQuestStep finishDbStep = finishStep.Generate(steps, potentialStepEnemies, questGiver);
            steps.Add(finishStep);



            foreach (var step in steps)
            {
                this.AllDbSteps.Add(step.DBStep);
            }
            
            if (FirstStepTarget == null)
            {
                Error($"FirstStepTarget is null, but got {steps.Count} steps");
                return new()
                {
                    Error = $"firststep target is null, {steps.Count} steps"
                };
            }

            // if we add extra steps in the future, we need to add those here tooo
            QuestGen.AddUsedMobName(FirstStepTarget.Name);
            return await FinalizeQuest(steps, expMult, potentialStepEnemies, questGiver);
        }

        private async Task<QuestGenGenerationAttempt> FinalizeQuest(List<QuestStepGen> steps, double expMult, List<GameNPC> potentialStepEnemies, GameNPC questGiver)
        {
            var config = new QuestFinalizationConfig()
            {
                FinishText = "Quest complete!",
                QuestInfoProvider = (startnpc, zone, race, target, count) => 
                    GenerateQuestInfo(startnpc, zone, race, target, count, "kill", FirstStepTarget),
                RewardProvider = GetQuestRewards,
                XpMultiplier = 1.0,
                MoneyMultiplier = 1.0,
                XpStepMultiplier = 1, // For levels >= 5
            };

            return await FinalizeQuestBase(steps, expMult, potentialStepEnemies, questGiver, config);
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
