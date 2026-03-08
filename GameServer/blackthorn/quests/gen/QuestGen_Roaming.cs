using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestGen_Roaming : QuestGenBase
    {
        private static QuestGen_Roaming _instance;
        public static QuestGen_Roaming Instance => _instance ??= new QuestGen_Roaming(new LevelRange(1, 50), new List<DBRewardQuestStep>());

        public QuestGen_Roaming(LevelRange levelRange, List<DBRewardQuestStep> allDbSteps) : base(levelRange, allDbSteps)
        {
        }
        public override async Task<QuestGenGenerationAttempt> Generate(List<GameNPC> potentialStepEnemies, GameNPC questGiver)
        {
            return new QuestGenGenerationAttempt()
            {
               
            };
        }

        public async Task GenerateQuestForNPC(RoamingQuestNPC npc)
        {
            // Initialize global data if needed
            if (allDbRegions == null)
            {
                allDbRegions = GameServer.Database.SelectAllObjects<DbRegion>().ToList();
                allDbZones = GameServer.Database.SelectAllObjects<DbZone>().ToList();
            }

            int type = Util.Random(1, 5);
            QuestGenGenerationAttempt result = null;

            switch (type)
            {
                case 1:
                    result = await GenerateKillDirectional(npc);
                    break;
                case 2:
                    result = await GenerateCollectFromCave(npc);
                    break;
                case 3:
                    result = await GenerateBuyAndReturn(npc);
                    break;
                case 4:
                    result = await GenerateKillNamedAndReturnSkull(npc);
                    break;
                case 5:
                    result = await GenerateGoldForXP(npc);
                    break;
            }

            if (result?.DBQuest != null)
            {
                log.Info($"Generated {result.DBQuest.Name} for {npc.Name}, type {type}");
            } else
            {
                log.Info($"Failed to gen quest  type {type}");
            }
        }

        private async Task<QuestGenGenerationAttempt> GenerateKillDirectional(RoamingQuestNPC npc)
        {
            // Implementation for KillMobs in a camp with 5+ same named mobs
            MinLevel = (byte)Math.Max(1, npc.Level - 2);
            MaxLevel = (byte)Math.Min(50, npc.Level + 2);
            LevelRange = new LevelRange(MinLevel, MaxLevel);
            Region = npc.CurrentRegion;

            // Find all mobs in radius
            var nearbyMobs = npc.GetNPCsInRadius(15000)
                .Where(m => IsQuestStepOk(m) && m.Realm == 0 && Math.Abs(m.Level - npc.Level) <= 5)
                .ToList();

            // Group by name to find "camps" (5+ of same mob)
            var camps = nearbyMobs.GroupBy(m => m.Name)
                .Where(g => g.Count() >= 5)
                .ToList();

            if (camps.Count == 0)
            {
                // Fallback: try a larger radius if no camps found
                nearbyMobs = npc.GetNPCsInRadius(30000)
                    .Where(m => IsQuestStepOk(m) && m.Realm == 0 && Math.Abs(m.Level - npc.Level) <= 5)
                    .ToList();
                camps = nearbyMobs.GroupBy(m => m.Name)
                    .Where(g => g.Count() >= 5)
                    .ToList();
            }

            if (camps.Count == 0) return null;

            // Pick a random camp
            var selectedCamp = camps[Util.Random(0, camps.Count - 1)];
            var target = selectedCamp.First();
            int count = Util.Random(5, 10);

            // Determine direction to the camp
            ushort heading = npc.GetHeading(target);
            string direction = BTUtils.GetDirectionFromHeading(heading);

            List<QuestStepGen> steps = new();
            var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };
            QuestStepGen_KillMob killStep = new QuestStepGen_KillMob(questGenWrapper);
            
            killStep.ExpMult = count;
            var killTargetZone = GetZone(target.CurrentRegionID, target.X, target.Y);
            killStep.DBStep = new DBRewardQuestStep()
            {
                Description = $"Eliminate {count} {target.Name}s at their camp located to the {direction}!",
                XOffset = target.X - (killTargetZone.OffsetX * 8192),
                YOffset = target.Y - (killTargetZone.OffsetY * 8192),
                ZoneID = killTargetZone.ZoneID,
                RepeatNo = (ushort)count,
                StepType = (byte)DQRQuestGoal.GoalType.Kill
            };
            killStep.DBTriggerXResults.Add(new DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = "quest_step",
                    Type = EPlayerAction.KillMob.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target.Name == \"{target.Name}\"",
                    Target = target.Name,
                    AllowAdd = true,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult() { Type = ETriggerResult.AdvanceQuestStep.ToString() }
                }
            });

            steps.Add(killStep);
            FirstStepTarget = target;

            // Add finish step
            QuestStepGen_FinishQuestAtGiver finishStep = new QuestStepGen_FinishQuestAtGiver(questGenWrapper);
            finishStep.Generate(steps, selectedCamp.ToList(), npc);
            steps.Add(finishStep);

            var config = new QuestFinalizationConfig()
            {
                QuestInfoProvider = (s, z, r, t, c) => GenerateQuestInfo(s, z, r, t, c, "kill", target),
                RewardProvider = GetQuestRewards,
                QuestInfoTargetName = target.Name
            };

            return await FinalizeQuestBase(steps, 1.0, selectedCamp.ToList(), npc, config);
        }

        private async Task<QuestGenGenerationAttempt> GenerateCollectFromCave(RoamingQuestNPC npc)
        {
            // Find a nearby dungeon/cave
            var dungeons = WorldMgr.Zones.Values.Where(z => z.IsDungeon && z.ZoneRegion.ID == npc.CurrentRegionID).ToList();
            if (dungeons.Count == 0) return await GenerateKillDirectional(npc); // Fallback

            var dungeon = dungeons[Util.Random(0, dungeons.Count - 1)];
            var dungeonNPCs = NpcMgr.GetNPCOfZoneID(dungeon.ID).Where(m => IsQuestStepOk(m)).ToList();
            if (dungeonNPCs.Count == 0) return await GenerateKillDirectional(npc);

            var targetMob = dungeonNPCs[Util.Random(0, dungeonNPCs.Count - 1)];
            
            List<QuestStepGen> steps = new();
            var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };
            
            // Step 1: Collect item from NPC in cave
            QuestStepGen_CollectLoot collectStep = new QuestStepGen_CollectLoot(questGenWrapper);
            // We'll use a custom item
            var swordItem = BTUtils.CreateQuestItem(480, "Ancient Ceremonial Sword");
            
            collectStep.SourceMob = targetMob;
            collectStep.LootItem = swordItem;
            var zone = GetZone(targetMob.CurrentRegionID, targetMob.X, targetMob.Y);
            collectStep.DBStep = new DBRewardQuestStep()
            {
                Description = $"Enter the {dungeon.Description} and recover the {swordItem.Name} from a {targetMob.Name}!",
                XOffset = targetMob.X - (zone.OffsetX * 8192),
                YOffset = targetMob.Y - (zone.OffsetY * 8192),
                ZoneID = zone.ZoneID,
                RepeatNo = 1,
                StepType = (byte)DQRQuestGoal.GoalType.Kill
            };
            collectStep.DBTriggerXResults.Add(new DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = "quest_step",
                    Type = EPlayerAction.LootItem.GetStringValue(),
                    CustomActionPredicate = $"args => args.Item.Id_nb == \"{swordItem.Id_nb}\"",
                    Target = targetMob.Name,
                    AllowAdd = true,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult() { Type = ETriggerResult.AdvanceQuestStep.ToString() }
                }
            });
            steps.Add(collectStep);
            FirstStepTarget = targetMob;

            // Step 2: Return to NPC
            QuestStepGen_FinishQuestAtGiver finishStep = new QuestStepGen_FinishQuestAtGiver(questGenWrapper);
            finishStep.Generate(steps, dungeonNPCs, npc);
            steps.Add(finishStep);

            var config = new QuestFinalizationConfig()
            {
                QuestInfoProvider = (s, z, r, t, c) => GenerateQuestInfo(s, z, r, t, c, "collect", targetMob),
                RewardProvider = GetQuestRewards,
                QuestInfoTargetName = swordItem.Name
            };

            return await FinalizeQuestBase(steps, 1.5, dungeonNPCs, npc, config);
        }

        private async Task<QuestGenGenerationAttempt> GenerateBuyAndReturn(RoamingQuestNPC npc)
        {
            // Find a nearby merchant
            var merchants = npc.GetNPCsInRadius(10000).OfType<GameMerchant>().ToList();
            if (merchants.Count == 0) return await GenerateKillDirectional(npc);

            var merchant = merchants[Util.Random(0, merchants.Count - 1)];
            var itemToBuy = BTUtils.CreateQuestItem(10, "Special Supplies");

            List<QuestStepGen> steps = new();
            var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };

            // Step 1: Buy item (simulated by interaction/buy trigger)
            QuestStepGen_DeliverItem buyStep = new QuestStepGen_DeliverItem(questGenWrapper);
            var mZone = GetZone(merchant.CurrentRegionID, merchant.X, merchant.Y);
            buyStep.DBStep = new DBRewardQuestStep()
            {
                Description = $"Travel to {merchant.Name} and obtain {itemToBuy.Name}!",
                XOffset = merchant.X - (mZone.OffsetX * 8192),
                YOffset = merchant.Y - (mZone.OffsetY * 8192),
                ZoneID = mZone.ZoneID,
                RepeatNo = 1
            };
            buyStep.DBTriggerXResults.Add(new DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = "quest_step",
                    Type = EPlayerAction.BuyItemFromMerchant.GetStringValue(),
                    CustomActionPredicate = $"args => args.Merchant.Name == \"{merchant.Name}\"",
                    AllowAdd = true,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult() { Type = ETriggerResult.AdvanceQuestStep.ToString() },
                    new DBTriggerResult() { Type = ETriggerResult.GiveItem.ToString(), Data = itemToBuy.Id_nb }
                }
            });
            steps.Add(buyStep);
            FirstStepTarget = merchant;

            // Step 2: Return to NPC
            QuestStepGen_FinishQuestAtGiver finishStep = new QuestStepGen_FinishQuestAtGiver(questGenWrapper);
            finishStep.Generate(steps, new List<GameNPC>(), npc);
            steps.Add(finishStep);

            var config = new QuestFinalizationConfig()
            {
                QuestInfoProvider = (s, z, r, t, c) => GenerateQuestInfo(s, z, r, t, c, "deliver", merchant),
                RewardProvider = GetQuestRewards,
                QuestInfoTargetName = itemToBuy.Name
            };

            return await FinalizeQuestBase(steps, 1.0, new List<GameNPC>(), npc, config);
        }

        private async Task<QuestGenGenerationAttempt> GenerateKillNamedAndReturnSkull(RoamingQuestNPC npc)
        {
            var namedMobs = npc.GetNPCsInRadius(5000).Where(m => m.IsNamed && m.Realm == 0).ToList();
            if (namedMobs.Count == 0) return await GenerateKillDirectional(npc);

            var named = namedMobs[Util.Random(0, namedMobs.Count - 1)];
            var skullItem = BTUtils.CreateQuestItem(100, $"{named.Name}'s Skull");

            List<QuestStepGen> steps = new();
            var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };

            // Step 1: Kill and get skull
            QuestStepGen_CollectLoot collectStep = new QuestStepGen_CollectLoot(questGenWrapper);
            collectStep.SourceMob = named;
            collectStep.LootItem = skullItem;
            var zone = GetZone(named.CurrentRegionID, named.X, named.Y);
            collectStep.DBStep = new DBRewardQuestStep()
            {
                Description = $"Slay the notorious {named.Name} and bring back its skull!",
                XOffset = named.X - (zone.OffsetX * 8192),
                YOffset = named.Y - (zone.OffsetY * 8192),
                ZoneID = zone.ZoneID,
                RepeatNo = 1
            };
            collectStep.DBTriggerXResults.Add(new DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = "quest_step",
                    Type = EPlayerAction.KillMob.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target.Name == \"{named.Name}\"",
                    AllowAdd = true,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult() { Type = ETriggerResult.AdvanceQuestStep.ToString() },
                    new DBTriggerResult() { Type = ETriggerResult.GiveItem.ToString(), Data = skullItem.Id_nb }
                }
            });
            steps.Add(collectStep);
            FirstStepTarget = named;

            // Step 2: Return to NPC
            QuestStepGen_FinishQuestAtGiver finishStep = new QuestStepGen_FinishQuestAtGiver(questGenWrapper);
            finishStep.Generate(steps, namedMobs, npc);
            steps.Add(finishStep);

            var config = new QuestFinalizationConfig()
            {
                QuestInfoProvider = (s, z, r, t, c) => GenerateQuestInfo(s, z, r, t, c, "kill", named),
                RewardProvider = GetQuestRewards,
                QuestInfoTargetName = named.Name
            };

            return await FinalizeQuestBase(steps, 2.0, namedMobs, npc, config);
        }

        private async Task<QuestGenGenerationAttempt> GenerateGoldForXP(RoamingQuestNPC npc)
        {
            long goldAmount = npc.Level * 1000; // 10 gold per level

            List<QuestStepGen> steps = new();
            var questGenWrapper = new QuestGen(LevelRange, AllDbSteps) { Region = this.Region };

            QuestStepGen_DeliverItem goldStep = new QuestStepGen_DeliverItem(questGenWrapper);
            goldStep.DBStep = new DBRewardQuestStep()
            {
                Description = $"Give {npc.Name} {goldAmount / 100} gold in exchange for experience!",
                RepeatNo = 1
            };
            goldStep.DBTriggerXResults.Add(new DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = "quest_step",
                    Type = EPlayerAction.GiveItemToNPC.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target.Name == \"{npc.Name}\" && (args.Source as BTPlayer).GetCurrentMoney() >= {goldAmount}",
                    AllowAdd = true,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult() { Type = ETriggerResult.AdvanceQuestStep.ToString() },
                    new DBTriggerResult() { Type = ETriggerResult.RemoveMoney.ToString(), Data = goldAmount.ToString() }
                }
            });
            steps.Add(goldStep);
            FirstStepTarget = npc;
            Region = npc.CurrentRegion;

            var config = new QuestFinalizationConfig()
            {
                QuestInfoProvider = (s, z, r, t, c) => Task.FromResult(new QuestInfo { name = "A Fair Trade", story = $"I have much knowledge but little coin. Give me {goldAmount / 100} gold, and I shall share my experiences with you." }),
                RewardProvider = (a, b, c) => new List<DbItemTemplate>(),
                XpMultiplier = 5.0 // High XP reward
            };

            return await FinalizeQuestBase(steps, 5.0, new List<GameNPC>(), npc, config);
        }
        /*
        protected override async Task<QuestGenGenerationAttempt> FinalizeQuestBase(List<QuestStepGen> steps, double expMult, List<GameNPC> potentialStepEnemies, GameNPC questGiver, QuestFinalizationConfig config)
        {
            var result = await base.FinalizeQuestBase(steps, expMult, potentialStepEnemies, questGiver, config);
            if (result?.DBQuest != null)
            {
                result.DBQuest.Creator = "RoamingGenerator";
                GameServer.Database.SaveObject(result.DBQuest);
            }
            return result;
        }*/
       /* {
            return Task.FromResult(new QuestGenGenerationAttempt { Error = "Use GenerateQuestForNPC" });
        }*/

        public override int GetProbabilityWeight() => 0; // Not used by standard QuestManager
        public override string GetQuestTypeName() => "Roaming Quest";
    }
}
