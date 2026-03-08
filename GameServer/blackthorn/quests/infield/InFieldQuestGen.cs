using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    /// <summary>
    /// Standalone in-field quest generator for roaming quest NPCs.
    /// This intentionally does not depend on QuestGen/QuestGenBase.
    /// </summary>
    public class InFieldQuestGen
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod()?.DeclaringType);
        private static InFieldQuestGen _instance;
        public static InFieldQuestGen Instance => _instance ??= new InFieldQuestGen();

        private InFieldQuestGen()
        {
        }

        public Task<bool> GenerateQuestForNPC(RoamingQuestNPC npc)
        {
            if (npc == null || npc.CurrentRegion == null || npc.CurrentZone == null)
            {
                return Task.FromResult(false);
            }
            log.Info($"GenerateQuestForNPC");

            var generators = new List<(string Name, Func<RoamingQuestNPC, QuestDraft> Build)>
            {
                ("collect_from_cave", BuildCollectFromCave),
                ("buy_and_return", BuildBuyAndReturn),
                ("kill_named", BuildKillNamedAndReturn),
                ("kill_directional", BuildKillDirectional),
                ("gold_for_xp", BuildGoldForXP),
            };

            foreach (var generator in generators)
            {
                try
                {
                    var draft = generator.Build(npc);
                    if (draft == null)
                    {
                        continue;
                    }

                    if (PersistQuest(npc, draft, out int questId))
                    {
                        bool refreshed = GameObject.RefreshQuest(questId);
                        if (!refreshed)
                        {
                            log.Warn($"InFieldQuestGen generated quest {questId} for {npc.Name}, but refresh failed.");
                        }

                        npc.LoadDataQuests(null);
                        log.Info($"InFieldQuestGen created quest {questId} ({draft.Name}) for {npc.Name} using {generator.Name}");
                        return Task.FromResult(true);
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"InFieldQuestGen failed for {npc.Name} using {generator.Name}: {ex.Message}", ex);
                }
            }

            log.Warn($"InFieldQuestGen found no valid quest for roaming NPC {npc.Name}");
            return Task.FromResult(false);
        }

        private QuestDraft BuildCollectFromCave(RoamingQuestNPC npc)
        {
            var dungeonEntrances = FindNearbyDungeonEntrances(npc, 25000);
            if (dungeonEntrances.Count == 0)
            {
                log.Info($"Zero dungeon netrances around");
                return null;
            }
            log.Info($"got dungeon entrances");

            DungeonEntranceCandidate selectedEntrance = dungeonEntrances[Util.Random(0, dungeonEntrances.Count - 1)];
            Zone dungeonZone = selectedEntrance.DungeonZones[Util.Random(0, selectedEntrance.DungeonZones.Count - 1)];

            var dungeonNPCs = selectedEntrance.DungeonZones
                .SelectMany(z => NpcMgr.GetNPCOfZoneID(z.ID))
                .Where(m => IsValidQuestTarget(m) && m.Realm == 0 && Math.Abs(m.Level - npc.Level) <= 6)
                .Distinct()
                .ToList();

            if (dungeonNPCs.Count == 0)
            {
                log.Info($"BuildCOllectFromCave: no dungeon npcs");
                return null;
            }

            GameNPC targetMob = dungeonNPCs[Util.Random(0, dungeonNPCs.Count - 1)];
            DbItemTemplate relic = BTUtils.CreateQuestItem(480, "Ancient Ceremonial Sword");

            var steps = new List<StepDraft>
            {
                BuildStep(
                    description: $"Enter {dungeonZone.Description} and recover the {relic.Name} from {targetMob.Name}.",
                    stepType: DQRQuestGoal.GoalType.Kill,
                    repeatNo: 1,
                    target: targetMob,
                    collectItemTemplate: relic.Id_nb,
                    triggers: new List<TriggerDraft>
                    {
                        new TriggerDraft
                        {
                            Trigger = new DBTrigger
                            {
                                OwnerType = "quest_step",
                                Type = EPlayerAction.KillMob.GetStringValue(),
                                Target = targetMob.Name,
                                CustomActionPredicate = $"args => args.Target.Name == \"{targetMob.Name}\"",
                                AllowAdd = true,
                            },
                            Results = new List<DBTriggerResult>
                            {
                                new DBTriggerResult { Type = ETriggerResult.AdvanceQuestStep.GetStringValue() },
                                new DBTriggerResult { Type = ETriggerResult.GiveItem.GetStringValue(), Data = relic.Id_nb },
                            }
                        }
                    })
            };

            steps.Add(BuildFinishStep(npc));

            return new QuestDraft
            {
                Name = BuildName("Relic in the Depths"),
                Story = $"A dangerous relic lies within {dungeonZone.Description}. Bring me the {relic.Name} before it falls into the wrong hands.",
                Steps = steps,
                FirstTarget = targetMob,
                QuestLevel = targetMob.Level,
                RewardXpMultiplier = 1.5,
                RewardMoneyMultiplier = 1.2,
            };
        }

        private List<DungeonEntranceCandidate> FindNearbyDungeonEntrances(RoamingQuestNPC npc, int maxEntranceDistance)
        {
            List<NPCArea_ZonePoint> zonePointsFromRegion = NPCArea_ZonePoint.AllZonePoints.Where(a => a.CurrentRegionID == npc.CurrentRegionID && a.jumpToNPCs != null).ToList();
            //var zonePointsFromRegion = NPCArea_ZonePoint.AllZonePoints.Where(a => a.

            var npcPosition = new Point3D(npc.X, npc.Y, npc.Z);
            var candidates = new List<DungeonEntranceCandidate>();

            log.Info($"ZonePoint got {zonePointsFromRegion.Count}");
            foreach (var zonePoint in zonePointsFromRegion)
            {
                if (zonePoint.Realm != 0 && zonePoint.Realm !=  npc.Realm)
                {
                    continue;
                }
                log.Info($"ZonePoint passed check check");

                double distanceToEntrance = npcPosition.GetDistanceTo(new Point3D(zonePoint.X, zonePoint.Y, zonePoint.Z));
                if (distanceToEntrance > maxEntranceDistance)
                {
                    continue;
                }
                log.Info($"ZonePoint passed distance check");
                foreach (var zonePointTarget in zonePoint.jumpToNPCs)
                {
                    Region targetRegion = WorldMgr.GetRegion(zonePointTarget.CurrentRegionID);
                    if (targetRegion == null || !targetRegion.IsDungeon)
                    {
                        continue;
                    }

                    log.Info($"ZonePoint passed region  check");
                    var dungeonZones = WorldMgr.Zones.Values
                        .Where(z => z.ZoneRegion?.ID == zonePointTarget.CurrentRegionID && z.IsDungeon)
                        .ToList();

                    if (dungeonZones.Count == 0)
                    {
                        continue;
                    }

                    candidates.Add(new DungeonEntranceCandidate
                    {
                        ZonePoint = zonePoint,
                        DistanceToEntrance = distanceToEntrance,
                        DungeonZones = dungeonZones
                    });
                }
            }

            return candidates
                .GroupBy(c => c.ZonePoint.CurrentRegionID)
                .Select(g => g.OrderBy(c => c.DistanceToEntrance).First())
                .OrderBy(c => c.DistanceToEntrance)
                .ToList();
        }

        private QuestDraft BuildBuyAndReturn(RoamingQuestNPC npc)
        {
            var merchants = NpcMgr.GetNPCOfZoneID(npc.CurrentZone.ID)
                .OfType<GameMerchant>()
                .Cast<GameNPC>()
                .Where(IsValidQuestTarget)
                .ToList();

            if (merchants.Count == 0)
            {
                merchants = npc.GetNPCsInRadius(10000)
                    .OfType<GameMerchant>()
                    .Cast<GameNPC>()
                    .Where(IsValidQuestTarget)
                    .ToList();
            }

            if (merchants.Count == 0)
            {
                return null;
            }

            GameNPC merchant = merchants.OrderBy(m => m.GetDistanceTo(npc)).First();
            DbItemTemplate itemToBuy = BTUtils.CreateQuestItem(10, "Special Supplies");

            var steps = new List<StepDraft>
            {
                BuildStep(
                    description: $"Travel to {merchant.Name} and obtain {itemToBuy.Name}.",
                    stepType: DQRQuestGoal.GoalType.Interact,
                    repeatNo: 1,
                    target: merchant,
                    triggers: new List<TriggerDraft>
                    {
                        new TriggerDraft
                        {
                            Trigger = new DBTrigger
                            {
                                OwnerType = "quest_step",
                                Type = EPlayerAction.BuyItemFromMerchant.GetStringValue(),
                                Target = merchant.Name,
                                CustomActionPredicate = $"args => args.Merchant.Name == \"{merchant.Name}\"",
                                AllowAdd = true,
                            },
                            Results = new List<DBTriggerResult>
                            {
                                new DBTriggerResult { Type = ETriggerResult.AdvanceQuestStep.GetStringValue() },
                                new DBTriggerResult { Type = ETriggerResult.GiveItem.GetStringValue(), Data = itemToBuy.Id_nb },
                            }
                        }
                    })
            };

            steps.Add(BuildFinishStep(npc));

            return new QuestDraft
            {
                Name = BuildName("Supplies Run"),
                Story = $"{merchant.Name} has what I need. Bring back {itemToBuy.Name} so we can continue our plans here.",
                Steps = steps,
                FirstTarget = merchant,
                QuestLevel = Math.Max(npc.Level, merchant.Level),
                RewardXpMultiplier = 1.0,
                RewardMoneyMultiplier = 1.0,
            };
        }

        private QuestDraft BuildKillNamedAndReturn(RoamingQuestNPC npc)
        {
            var namedMobs = npc.GetNPCsInRadius(5000)
                .Where(m => IsValidQuestTarget(m) && m.IsNamed && m.Realm == 0 && Math.Abs(m.Level - npc.Level) <= 8)
                .ToList();

            if (namedMobs.Count == 0)
            {
                return null;
            }

            GameNPC named = namedMobs[Util.Random(0, namedMobs.Count - 1)];
            DbItemTemplate skull = BTUtils.CreateQuestItem(100, $"{named.Name}'s Skull");

            var steps = new List<StepDraft>
            {
                BuildStep(
                    description: $"Slay {named.Name} and bring back proof of the kill.",
                    stepType: DQRQuestGoal.GoalType.Kill,
                    repeatNo: 1,
                    target: named,
                    collectItemTemplate: skull.Id_nb,
                    triggers: new List<TriggerDraft>
                    {
                        new TriggerDraft
                        {
                            Trigger = new DBTrigger
                            {
                                OwnerType = "quest_step",
                                Type = EPlayerAction.KillMob.GetStringValue(),
                                Target = named.Name,
                                CustomActionPredicate = $"args => args.Target.Name == \"{named.Name}\"",
                                AllowAdd = true,
                            },
                            Results = new List<DBTriggerResult>
                            {
                                new DBTriggerResult { Type = ETriggerResult.AdvanceQuestStep.GetStringValue() },
                                new DBTriggerResult { Type = ETriggerResult.GiveItem.GetStringValue(), Data = skull.Id_nb },
                            }
                        }
                    })
            };

            steps.Add(BuildFinishStep(npc));

            return new QuestDraft
            {
                Name = BuildName("Trophy for the Hunt"),
                Story = $"{named.Name} has become too dangerous to ignore. End this threat and return with proof.",
                Steps = steps,
                FirstTarget = named,
                QuestLevel = named.Level,
                RewardXpMultiplier = 2.0,
                RewardMoneyMultiplier = 1.5,
            };
        }

        private QuestDraft BuildKillDirectional(RoamingQuestNPC npc)
        {
            var nearbyMobs = npc.GetNPCsInRadius(15000)
                .Where(m => IsValidQuestTarget(m) && m.Realm == 0 && Math.Abs(m.Level - npc.Level) <= 5)
                .ToList();

            var camps = nearbyMobs
                .GroupBy(m => m.Name)
                .Where(g => g.Count() >= 5)
                .ToList();

            if (camps.Count == 0)
            {
                nearbyMobs = npc.GetNPCsInRadius(30000)
                    .Where(m => IsValidQuestTarget(m) && m.Realm == 0 && Math.Abs(m.Level - npc.Level) <= 5)
                    .ToList();

                camps = nearbyMobs
                    .GroupBy(m => m.Name)
                    .Where(g => g.Count() >= 5)
                    .ToList();
            }

            if (camps.Count == 0)
            {
                return null;
            }

            var selectedCamp = camps[Util.Random(0, camps.Count - 1)];
            GameNPC target = selectedCamp.First();
            int count = Util.Random(5, 10);
            string direction = BTUtils.GetDirectionFromHeading(npc.GetHeading(target));

            var steps = new List<StepDraft>
            {
                BuildStep(
                    description: $"Eliminate {count} {target.Name}s at their camp to the {direction}.",
                    stepType: DQRQuestGoal.GoalType.Kill,
                    repeatNo: (ushort)count,
                    target: target,
                    triggers: new List<TriggerDraft>
                    {
                        new TriggerDraft
                        {
                            Trigger = new DBTrigger
                            {
                                OwnerType = "quest_step",
                                Type = EPlayerAction.KillMob.GetStringValue(),
                                Target = target.Name,
                                CustomActionPredicate = $"args => args.Target.Name == \"{target.Name}\"",
                                AllowAdd = true,
                            },
                            Results = new List<DBTriggerResult>
                            {
                                new DBTriggerResult { Type = ETriggerResult.AdvanceQuestStep.GetStringValue() }
                            }
                        }
                    })
            };

            steps.Add(BuildFinishStep(npc));

            return new QuestDraft
            {
                Name = BuildName("Camp Clearing"),
                Story = $"A nearby camp of {target.Name}s is threatening local travelers. Thin their numbers and report back.",
                Steps = steps,
                FirstTarget = target,
                QuestLevel = target.Level,
                RewardXpMultiplier = 1.0,
                RewardMoneyMultiplier = 1.0,
            };
        }

        private QuestDraft BuildGoldForXP(RoamingQuestNPC npc)
        {
            long goldAmount = npc.Level * 1000;

            var step = BuildStep(
                description: $"Give {npc.Name} {goldAmount / 100} gold in exchange for experience.",
                stepType: DQRQuestGoal.GoalType.Interact,
                repeatNo: 1,
                target: npc,
                triggers: new List<TriggerDraft>
                {
                    new TriggerDraft
                    {
                        Trigger = new DBTrigger
                        {
                            OwnerType = "quest_step",
                            Type = EPlayerAction.GiveItemToNPC.GetStringValue(),
                            Target = npc.Name,
                            CustomActionPredicate = $"args => args.Target.Name == \"{npc.Name}\" && (args.Source as BTPlayer).GetCurrentMoney() >= {goldAmount}",
                            AllowAdd = true,
                        },
                        Results = new List<DBTriggerResult>
                        {
                            new DBTriggerResult { Type = ETriggerResult.AdvanceQuestStep.GetStringValue() },
                            new DBTriggerResult { Type = ETriggerResult.RemoveMoney.GetStringValue(), Data = goldAmount.ToString() },
                        }
                    }
                });

            return new QuestDraft
            {
                Name = BuildName("A Fair Trade"),
                Story = $"I can share what I have learned in these lands. Bring me {goldAmount / 100} gold and I will pass that knowledge on to you.",
                Steps = new List<StepDraft> { step },
                FirstTarget = npc,
                QuestLevel = npc.Level,
                RewardXpMultiplier = 5.0,
                RewardMoneyMultiplier = 0.0,
            };
        }

        private bool PersistQuest(RoamingQuestNPC questGiver, QuestDraft draft, out int questId)
        {
            questId = 0;

            byte minLevel = (byte)Math.Max(1, questGiver.Level - 2);
            byte maxLevel = (byte)Math.Min(50, questGiver.Level + 2);
            int questLevel = Math.Max(1, draft.QuestLevel > 0 ? draft.QuestLevel : questGiver.Level);

            long livingXp = GameServer.ServerRules.GetExperienceForLiving(questLevel);
            long rewardXp = (long)(livingXp * draft.Steps.Count * draft.RewardXpMultiplier);
            long rewardMoney = CalculateRewardMoney(questLevel, draft.RewardMoneyMultiplier);

            var metadata = new QuestMetadata
            {
                ZoneID = draft.FirstTarget?.CurrentZone?.ID ?? questGiver.CurrentZone.ID,
                Realm = (byte)questGiver.Realm,
                GiverName = questGiver.Name,
                GiverZone = questGiver.CurrentZone.Description
            };

            var dbQuest = new DBRewardQuest
            {
                Name = draft.Name,
                StartObject = $"{{\"InternalID\": \"{questGiver.InternalID}\"}}",
                Summary = draft.Story,
                StoryText = draft.Story,
                AcceptText = "",
                MaxCount = 1,
                MinLevel = minLevel,
                MaxLevel = maxLevel,
                RewardMoney = rewardMoney,
                RewardXP = rewardXp,
                FinishType = (int)eQuestFinishType.Button,
                Type = (int)EQuestType.DynamicTimed,
                StartTime = DateTime.UtcNow,
                LastTimeRowUpdated = DateTime.UtcNow,
                Metadata = JsonConvert.SerializeObject(metadata),
                UUID = Guid.NewGuid().ToString("N"),
                NumberOfOptionalRewards = 0,
                Creator = "InFieldQuestGen",
                FinishInternalIDs = questGiver.InternalID,
                Category = "infield_roaming",
                ClassType = "",
                CustomDesign = "",
            };

            GameServer.Database.AddObject(dbQuest);
            if (dbQuest.ID <= 0)
            {
                return false;
            }

            foreach (var stepDraft in draft.Steps.Select((step, idx) => new { step, idx }))
            {
                var dbStep = stepDraft.step.Step;
                dbStep.QuestID = dbQuest.ID;
                dbStep.Index = stepDraft.idx + 1;
                GameServer.Database.AddObject(dbStep);
            }

            foreach (var stepDraft in draft.Steps)
            {
                foreach (var triggerDraft in stepDraft.Triggers)
                {
                    triggerDraft.Trigger.ObjectId = Guid.NewGuid().ToString();
                    triggerDraft.Trigger.OwnerType = "quest_step";
                    triggerDraft.Trigger.OwnerID = stepDraft.Step.ID.ToString();
                    triggerDraft.Trigger.Target ??= "";
                    if (!string.IsNullOrEmpty(triggerDraft.Trigger.CustomActionPredicate))
                    {
                        triggerDraft.Trigger.CustomActionPredicate = triggerDraft.Trigger.CustomActionPredicate.Replace("{stepid}", stepDraft.Step.ID.ToString());
                    }

                    GameServer.Database.AddObject(triggerDraft.Trigger);

                    foreach (var result in triggerDraft.Results)
                    {
                        result.ObjectId = Guid.NewGuid().ToString();
                        result.TriggerID = triggerDraft.Trigger.ObjectId;
                        if (result.Type == ETriggerResult.AdvanceQuestStep.GetStringValue())
                        {
                            result.Data = stepDraft.Step.ID.ToString();
                        }
                        GameServer.Database.AddObject(result);
                    }

                    Trigger trigger = new Trigger(triggerDraft.Trigger, triggerDraft.Results);
                    trigger.Load();
                    TriggerManager.AddTrigger(trigger);
                }
            }

            questId = dbQuest.ID;
            log.Info($"Quest generateed level {minLevel}-{maxLevel}");
            return true;
        }

        private static long CalculateRewardMoney(int questLevel, double moneyMultiplier)
        {
            if (moneyMultiplier <= 0)
            {
                return 0;
            }

            int moneyLvl = Math.Max(1, questLevel + 1);
            int minLoot = 2 + ((moneyLvl * moneyLvl * moneyLvl) >> 3);
            long moneyCount = minLoot + Util.Random(minLoot >> 1);
            moneyCount = (long)(moneyCount * DOL.GS.ServerProperties.Properties.MONEY_DROP);
            moneyCount = (long)(moneyCount * moneyMultiplier);
            return moneyCount;
        }

        private static StepDraft BuildStep(string description, DQRQuestGoal.GoalType stepType, ushort repeatNo, GameNPC target, List<TriggerDraft> triggers, string collectItemTemplate = "")
        {
            Zone zone = target?.CurrentZone;
            int xOffset = zone != null ? target.X - zone.XOffset : 0;
            int yOffset = zone != null ? target.Y - zone.YOffset : 0;
            int zoneId = zone?.ID ?? 0;
            ushort targetRegionId = target != null ? target.CurrentRegionID : (ushort)0;

            return new StepDraft
            {
                Step = new DBRewardQuestStep
                {
                    Description = description,
                    StepType = (byte)stepType,
                    RepeatNo = repeatNo,
                    XOffset = xOffset,
                    YOffset = yOffset,
                    ZoneID = zoneId,
                    TargetRegionID = targetRegionId,
                    CollectItemTemplate = collectItemTemplate ?? ""
                },
                Triggers = triggers ?? new List<TriggerDraft>()
            };
        }

        private static StepDraft BuildFinishStep(RoamingQuestNPC npc)
        {
            string locationDescription = npc.CurrentZone?.Description ?? "nearby";
            if (npc.LocalTownController != null)
            {
                locationDescription = npc.LocalTownController.Name;
            }

            return new StepDraft
            {
                Step = new DBRewardQuestStep
                {
                    Description = $"Talk to {npc.Name} in {locationDescription} to finish this quest.",
                    StepType = (byte)DQRQuestGoal.GoalType.InteractFinish,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                    TargetRegionID = npc.CurrentRegionID,
                    InteractInternalIDs = npc.InternalID
                },
                Triggers = new List<TriggerDraft>()
            };
        }

        private static string BuildName(string baseName)
        {
            return $"{baseName} {Guid.NewGuid():N}".Substring(0, Math.Min(30, baseName.Length + 5));
        }

        private static bool IsValidQuestTarget(GameNPC npc)
        {
            if (npc == null || string.IsNullOrWhiteSpace(npc.Name) || string.IsNullOrWhiteSpace(npc.InternalID))
            {
                return false;
            }

            if (npc is GameGuard || npc is GameTrainingDummy || npc is TeleportPoint || npc is RoamingQuestNPC)
            {
                return false;
            }

            if (npc.Name.StartsWith("ambient", StringComparison.OrdinalIgnoreCase) || npc.Name.Contains("horse", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var flags = (GameNPC.eFlags)npc.Flags;
            if (flags.HasFlag(GameNPC.eFlags.CANTTARGET) || flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS))
            {
                return false;
            }

            return true;
        }

        private class QuestDraft
        {
            public string Name { get; set; }
            public string Story { get; set; }
            public List<StepDraft> Steps { get; set; } = new();
            public GameNPC FirstTarget { get; set; }
            public int QuestLevel { get; set; }
            public double RewardXpMultiplier { get; set; } = 1.0;
            public double RewardMoneyMultiplier { get; set; } = 1.0;
        }

        private class StepDraft
        {
            public DBRewardQuestStep Step { get; set; }
            public List<TriggerDraft> Triggers { get; set; } = new();
        }

        private class TriggerDraft
        {
            public DBTrigger Trigger { get; set; }
            public List<DBTriggerResult> Results { get; set; } = new();
        }

        private class DungeonEntranceCandidate
        {
            public NPCArea_ZonePoint ZonePoint { get; set; }
            public double DistanceToEntrance { get; set; }
            public List<Zone> DungeonZones { get; set; } = new();
        }
    }
}
