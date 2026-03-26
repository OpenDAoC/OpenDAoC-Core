using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestGenerationOutcome
    {
        public string error
        {
            get;
            set;
        } 
    }
    /// <summary>
    /// Standalone in-field quest generator for roaming quest NPCs.
    /// This intentionally does not depend on QuestGen/QuestGenBase.
    /// </summary>
    public class InFieldQuestGen
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod()?.DeclaringType);
        private static InFieldQuestGen _instance;
        public static InFieldQuestGen Instance => _instance ??= new InFieldQuestGen();
        private static readonly object s_recentQuestLock = new object();
        private static readonly Dictionary<string, Queue<string>> s_recentQuestSignaturesByGiver = new();
        private static readonly Dictionary<string, Dictionary<string, DateTime>> s_recentMonsterTargetsByGiver = new();
        private const int RecentQuestSignatureLimit = 6;
        private static readonly TimeSpan MonsterTargetReuseCooldown = TimeSpan.FromMinutes(30);
        private const int DungeonLowTargetLevelTolerance = 10; 

        private InFieldQuestGen()
        {
        }

        public async Task<DQRewardQ> GenerateQuestForNPC(GameNPC npc)
        {
            return null;
            string logContext = $"GenerateQuestForNPC";
            if (npc == null || npc.CurrentRegion == null || npc.CurrentZone == null)
            {
                log.Error($"{logContext} - No NPC");
                return null;
            } 
                
            QuestContext context = BuildQuestContext(npc);
            var candidates = BuildGeneratorCandidates();
            log.Info($"{logContext} for {npc.Name} - {candidates.Count} candidates");

            QuestDraft repeatFallbackDraft = null;
            string repeatFallbackName = null;

            while (candidates.Count > 0)
            {
                GeneratorCandidate candidate = PickWeightedCandidate(candidates, context);
                candidates.Remove(candidate);
                    
                try
                {
                    Stopwatch watch = Stopwatch.StartNew();
                    QuestDraft draft = candidate.Build(context); 
                    watch.Stop();
             //       log.Info($"{npc.Name} trying to build for {candidate.Name}, took {watch.ElapsedMilliseconds}ms");
                    if (draft == null)
                    {
                        log.Info($"Draft null");
                        continue;
                    }

                    if (IsRecentlyUsedSignature(npc, draft.Signature))
                    {
                        log.Info($"Recently used signature for {npc.Name} - skip");
                        repeatFallbackDraft ??= draft;
                        repeatFallbackName ??= candidate.Name;
                        continue;
                    }

                    log.Info($"populating narrative");
                    await PopulateQuestNarrative(npc, draft);

                    if (PersistQuest(npc, draft, out int questId))
                    {
                        RememberSignature(npc, draft.Signature);
                        //RememberMonsterTargets(npc, draft);
                        bool refreshed = GameObject.RefreshQuest(questId);
                        if (!refreshed)
                        {
                            log.Warn($"InFieldQuestGen generated quest {questId} for {npc.Name}, but refresh failed.");
                        }

                        npc.LoadDataQuests(null);
                        log.Info($"InFieldQuestGen created quest {questId} ({draft.Name}) for {npc.Name} using {candidate.Name}");
                        return npc.DQRewardQList.FirstOrDefault(a => a.ID == questId);;
                    } else
                    {
                        log.Info($"Failed to persist quest for {npc.Name}");
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"InFieldQuestGen failed for {npc.Name} using {candidate.Name}: {ex.Message}", ex);
                }
            }

            if (repeatFallbackDraft != null)
            {
                try
                {
                    await PopulateQuestNarrative(npc, repeatFallbackDraft);

                    if (PersistQuest(npc, repeatFallbackDraft, out int questId))
                    {
                        RememberSignature(npc, repeatFallbackDraft.Signature);
                        //RememberMonsterTargets(npc, repeatFallbackDraft);
                        bool refreshed = GameObject.RefreshQuest(questId);
                        if (!refreshed)
                        {
                            log.Warn($"InFieldQuestGen generated repeated quest {questId} for {npc.Name}, but refresh failed.");
                        }

                        npc.LoadDataQuests(null);
                        log.Info($"InFieldQuestGen created fallback repeated quest {questId} ({repeatFallbackDraft.Name}) for {npc.Name} using {repeatFallbackName}");
                        return npc.DQRewardQList.FirstOrDefault(a => a.ID == questId); ;
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"InFieldQuestGen fallback generation failed for {npc.Name} using {repeatFallbackName}: {ex.Message}", ex);
                }
            }

            log.Warn($"InFieldQuestGen found no valid quest for roaming NPC {npc.Name}");
            return null;
        }

        private QuestContext BuildQuestContext(GameNPC npc)
        {
          //  bool doGiverConCheck = npc.HasTag(EntityTags.QUESTGIVER);

            bool isNpcInDungeon = npc.CurrentRegion?.IsDungeon == true || npc.CurrentZone?.IsDungeon == true;
            var nearMobs = npc.GetNPCsInRadius(npc.Level > 10 ? 15000 : 10000)
                .Where(m => IsValidQuestTarget(m) && m.Realm == 0 && IsBlueToRedConForNpc(m, npc))
                .ToList();

            var wideMobs = npc.GetNPCsInRadius(npc.Level > 10 ? 30000 : 20000)
                .Where(m => IsValidQuestTarget(m) && m.Realm == 0 && IsBlueToRedConForNpc(m, npc))
                .ToList();

            List<GameNPC> allMobs = nearMobs.Concat(wideMobs).Distinct().ToList();
            List<IGrouping<string, GameNPC>> campGroups = allMobs
                .GroupBy(m => m.Name)
                .Where(g => g.Count() >= 5)
                .ToList();

            List<GameNPC> namedMobs = allMobs.Where(m => m.IsNamed).ToList();
            List<GameNPC> merchants = npc.GetNPCsInRadius(12000)
                .OfType<GameMerchant>()
                .Cast<GameNPC>()
                .Where(IsValidQuestTarget)
                .ToList();
            List<DungeonEntranceCandidate> dungeonEntrances = FindNearbyDungeonEntrances(npc, 25000);

            return new QuestContext
            {
                Npc = npc,
                IsNpcInDungeon = isNpcInDungeon,
                IsNearDungeon = isNpcInDungeon || dungeonEntrances.Count > 0,
                NearMobs = nearMobs,
                WideMobs = wideMobs,
                CampGroups = campGroups,
                NamedMobs = namedMobs,
                Merchants = merchants,
                DungeonEntrances = dungeonEntrances
            };
        }

        private List<GeneratorCandidate> BuildGeneratorCandidates()
        {
            return new List<GeneratorCandidate>
            {
                new GeneratorCandidate
                {
                    Name = "collect_from_cave",
                    GetWeight = c =>
                    {
                        if (c.IsNpcInDungeon) return 220;
                        if (c.IsNearDungeon) return 120;
                        return c.DungeonEntrances.Count > 0 ? 28 : 0;
                    },
                    Build = BuildCollectFromCave
                },
                /*
                new GeneratorCandidate
                {
                    Name = "buy_supplies",
                    GetWeight = c =>
                    {
                        if (c.IsNpcInDungeon) return 0;
                        return c.IsNearDungeon ? (c.Merchants.Count > 0 ? 2 : 0) : (c.Merchants.Count > 0 ? 10 : 0);
                    },
                    Build = BuildBuyAndReturn
                },*/
                new GeneratorCandidate
                {
                    Name = "assassinate_leader",
                    GetWeight = c =>
                    {
                        if (c.IsNpcInDungeon) return 0;
                        return c.IsNearDungeon ? (c.NamedMobs.Count > 0 ? 5 : 0) : (c.NamedMobs.Count > 0 ? 20 : 0);
                    },
                    Build = BuildKillNamedAndReturn
                },
                new GeneratorCandidate
                {
                    Name = "kill_mobs",
                    GetWeight = c =>
                    {
                        if (c.IsNpcInDungeon) return 0;
                        return c.IsNearDungeon ? (c.CampGroups.Count > 0 ? 8 : 2) : (c.CampGroups.Count > 0 ? 32 : 8);
                    },
                    Build = BuildKillDirectional
                },/*
                new GeneratorCandidate
                {
                    Name = "camp_sweep",
                    GetWeight = c =>
                    {
                        if (c.IsNpcInDungeon) return 0;
                        return c.IsNearDungeon ? (c.CampGroups.Count >= 2 ? 4 : 0) : (c.CampGroups.Count >= 2 ? 26 : 0);
                    },
                    Build = BuildCampSweep
                },*/
                new GeneratorCandidate
                {
                    Name = "named_pair_hunt",
                    GetWeight = c =>
                    {
                        if (c.IsNpcInDungeon) return 0;
                        return c.IsNearDungeon ? (c.NamedMobs.Count >= 2 ? 3 : 0) : (c.NamedMobs.Count >= 2 ? 16 : 0);
                    },
                    Build = BuildNamedPairHunt
                },/*
                new GeneratorCandidate
                {
                    Name = "gold_for_xp",
                    GetWeight = c => c.IsNpcInDungeon ? 0 : (c.IsNearDungeon ? 1 : 8),
                    Build = BuildGoldForXP
                }*/
            };
        }

        private static GeneratorCandidate   PickWeightedCandidate(List<GeneratorCandidate> candidates, QuestContext context)
        {
            List<(GeneratorCandidate Candidate, int Weight)> weighted = candidates
                .Select(c => (Candidate: c, Weight: Math.Max(0, c.GetWeight(context))))
                .ToList();

            int totalWeight = weighted.Sum(w => w.Weight);
            if (totalWeight <= 0)
            {
                return candidates[Util.Random(0, candidates.Count - 1)];
            }

            int roll = Util.Random(0, totalWeight - 1);
            int cumulative = 0;
            foreach (var item in weighted)
            {
                cumulative += item.Weight;
                if (roll < cumulative)
                {
                    return item.Candidate;
                }
            }

            return weighted.Last().Candidate;
        }

        private static bool IsRecentlyUsedSignature(GameNPC npc, string signature)
        {
            if (npc == null || string.IsNullOrWhiteSpace(signature))
            {
                return false;
            }
            string giverKey = GetGiverKey(npc);
            if (string.IsNullOrEmpty(giverKey))
            {
                return false;
            }

            lock (s_recentQuestLock)
            {
                if (!s_recentQuestSignaturesByGiver.TryGetValue(giverKey, out Queue<string> recent))
                {
                    return false;
                }

                return recent.Contains(signature);
            }
        }

        private static void RememberSignature(GameNPC npc, string signature)
        {
            if (npc == null || string.IsNullOrWhiteSpace(signature))
            {
                return;
            }
            string giverKey = GetGiverKey(npc);
            if (string.IsNullOrEmpty(giverKey))
            {
                return;
            }

            lock (s_recentQuestLock)
            {
                if (!s_recentQuestSignaturesByGiver.TryGetValue(giverKey, out Queue<string> recent))
                {
                    recent = new Queue<string>();
                    s_recentQuestSignaturesByGiver[giverKey] = recent;
                }

                if (recent.Contains(signature))
                {
                    return;
                }

                recent.Enqueue(signature);
                while (recent.Count > RecentQuestSignatureLimit)
                {
                    recent.Dequeue();
                }
            }
        }

        private static string GetGiverKey(GameNPC npc)
        {
            if (npc == null)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(npc.InternalID))
            {
                return npc.InternalID;
            }

            return $"oid_{npc.ObjectID}";
        }
        
        /*
        private static bool IsMonsterTargetRecentlyUsed(GameNPC npc, string targetName)
        {
            if (npc == null || string.IsNullOrWhiteSpace(targetName))
            {
                return false;
            }


            string giverKey = GetGiverKey(npc);
            if (string.IsNullOrEmpty(giverKey))
            {
                return false;
            }

            string normalizedTarget = targetName.Trim();
            DateTime now = DateTime.UtcNow;

            lock (s_recentQuestLock)
            {
                if (!s_recentMonsterTargetsByGiver.TryGetValue(giverKey, out Dictionary<string, DateTime> recentTargets))
                {
                    return false;
                }

                PruneExpiredMonsterTargets(recentTargets, now);
                if (recentTargets.Count == 0)
                {
                    s_recentMonsterTargetsByGiver.Remove(giverKey);
                    return false;
                }

                return recentTargets.TryGetValue(normalizedTarget, out DateTime expiresAt) && expiresAt > now;
            }
        }
        */
        private static List<GameNPC> PreferOffCooldownTargets(GameNPC npc, IEnumerable<GameNPC> candidates)
        {
            var candidateList = candidates?.Where(c => c != null).ToList() ?? new List<GameNPC>();
            if (candidateList.Count == 0)
            {
                return candidateList;
            }

            /*
            List<GameNPC> preferred = candidateList
                .Where(c => !IsMonsterTargetRecentlyUsed(npc, c.Name))
                .ToList();
            */

            List<GameNPC> preferred = new List<GameNPC>();
            foreach (GameNPC target in candidateList)
            {
                if (target.QuestsPartOf.Count == 0)
                {
                    preferred.Add(target);
                }
            }
            return preferred.Count > 0 ? preferred : candidateList;
        }

        /*
        private static void RememberMonsterTargets(GameNPC npc, QuestDraft draft)
        {
            if (npc == null || draft?.Steps == null || draft.Steps.Count == 0)
            {
                return;
            }

            var targetNames = draft.Steps
                .Where(s => s?.Step != null && s.Step.StepType == (byte)DQRQuestGoal.GoalType.Kill)
                .Select(s => s.TargetName?.Trim())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (string targetName in targetNames)
            {
                RememberMonsterTarget(npc, targetName);
            }
        }

        private static void RememberMonsterTarget(GameNPC npc, string targetName)
        {
            if (npc == null || string.IsNullOrWhiteSpace(targetName))
            {
                return;
            }

            string giverKey = GetGiverKey(npc);
            if (string.IsNullOrEmpty(giverKey))
            {
                return;
            }

            DateTime now = DateTime.UtcNow;
            string normalizedTarget = targetName.Trim();

            lock (s_recentQuestLock)
            {
                if (!s_recentMonsterTargetsByGiver.TryGetValue(giverKey, out Dictionary<string, DateTime> recentTargets))
                {
                    recentTargets = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
                    s_recentMonsterTargetsByGiver[giverKey] = recentTargets;
                }

                PruneExpiredMonsterTargets(recentTargets, now);
                recentTargets[normalizedTarget] = now + MonsterTargetReuseCooldown;
            }
        }

        private static void PruneExpiredMonsterTargets(Dictionary<string, DateTime> recentTargets, DateTime now)
        {
            if (recentTargets == null || recentTargets.Count == 0)
            {
                return;
            }

            var expired = recentTargets
                .Where(entry => entry.Value <= now)
                .Select(entry => entry.Key)
                .ToList();

            foreach (string key in expired)
            {
                recentTargets.Remove(key);
            }
        }*/

        private QuestDraft BuildCollectFromCave(QuestContext context)
        {
            GameNPC npc = context.Npc;
            List<Zone> sourceDungeonZones;
            string dungeonLabel;

            if (context.IsNpcInDungeon)
            {
                sourceDungeonZones = WorldMgr.Zones.Values
                    .Where(z => z.ZoneRegion?.ID == npc.CurrentRegionID && z.IsDungeon)
                    .ToList();
                if (sourceDungeonZones.Count == 0 && npc.CurrentZone?.IsDungeon == true)
                {
                    sourceDungeonZones = new List<Zone> { npc.CurrentZone };
                }
                dungeonLabel = npc.CurrentZone?.Description ?? "the nearby dungeon";
            }
            else
            {
                var dungeonEntrances = context.DungeonEntrances;
                if (dungeonEntrances.Count == 0)
                {
                    log.Info($"Zero dungeon netrances around");
                    return null;
                }

                DungeonEntranceCandidate selectedEntrance = dungeonEntrances[Util.Random(0, dungeonEntrances.Count - 1)];
                sourceDungeonZones = selectedEntrance.DungeonZones;
                dungeonLabel = selectedEntrance.DungeonZones[Util.Random(0, selectedEntrance.DungeonZones.Count - 1)].Description;
            }
             
            var dungeonNPCs = sourceDungeonZones
                .SelectMany(z => NpcMgr.GetNPCOfZoneID(z.ID))
                .Where(m => IsValidQuestTarget(m) && m.Realm == 0 && Math.Abs(m.Level - npc.Level) <= 6)
                .Distinct()
                .ToList();

            if (sourceDungeonZones.Count > 0)
            {
                List<GameNPC> allDungeonMonsters = sourceDungeonZones
                    .SelectMany(z => NpcMgr.GetNPCOfZoneID(z.ID))
                    .Where(m => IsValidQuestTarget(m) && m.Realm == 0)
                    .Distinct()
                    .ToList();

                if (allDungeonMonsters.Count > 0)
                {
                    double averageDungeonLevel = allDungeonMonsters.Average(GetNpcEffectiveLevel);
                    int minAllowedTargetLevel = Math.Max(1, (int)Math.Round(averageDungeonLevel) - DungeonLowTargetLevelTolerance);
                    int preFilterCount = dungeonNPCs.Count;

                    dungeonNPCs = dungeonNPCs
                        .Where(m => GetNpcEffectiveLevel(m) >= minAllowedTargetLevel)
                        .ToList();

                    if (preFilterCount != dungeonNPCs.Count)
                    {
                        log.Info($"Dungeon target filter kept {dungeonNPCs.Count}/{preFilterCount} mobs in {dungeonLabel}. Avg level {averageDungeonLevel:F1}, minimum allowed {minAllowedTargetLevel}.");
                    }
                }
            }

            if (dungeonNPCs.Count == 0)
            {
                log.Info($"BuildCOllectFromCave: no dungeon npcs");
                return null;
            }

            List<GameNPC> preferredDungeonTargets = PreferOffCooldownTargets(npc, dungeonNPCs);
            List<GameNPC> levelSpacedDungeonTargets = PreferTargetsWithLevelSpacing(npc, preferredDungeonTargets);
            if (levelSpacedDungeonTargets.Count == 0)
            {
                return null;
            }
            GameNPC targetMob = levelSpacedDungeonTargets[Util.Random(0, levelSpacedDungeonTargets.Count - 1)];
            var creatureTypes = GroupTaskQuestManager.GetCreatureTypeNames(targetMob)
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim().ToLower())
                .Distinct()
                .ToList();
            string selectedCreatureType = creatureTypes.Count > 0
                ? creatureTypes[Util.Random(0, creatureTypes.Count - 1)]
                : targetMob.Name.ToLower();
            string escapedCreatureType = EscapePredicateString(selectedCreatureType);
            string creatureTypeDisplay = $"{selectedCreatureType}s";
            int requiredCount = GetSingleCampKillCount(npc);
            string objectiveDescription = $"Enter {dungeonLabel} and slay {requiredCount} {creatureTypeDisplay}.";
            var steps = new List<StepDraft>
            {
                BuildStep(
                    description: objectiveDescription,
                    stepType: DQRQuestGoal.GoalType.Kill,
                    repeatNo: (ushort)requiredCount,
                    target: targetMob,
                    triggers: new List<TriggerDraft>
                    {
                        new TriggerDraft
                        {
                            Trigger = new DBTrigger
                            {
                                OwnerType = "quest_step",
                                Type = EPlayerAction.KillMob.GetStringValue(),
                                Target = targetMob.Name,
                                CustomActionPredicate = $"args => args.Target.BTBodyTypes.Contains(\"{escapedCreatureType}\") && args.Target.CurrentRegionID == {targetMob.CurrentRegionID}",
                                AllowAdd = true,
                            },
                            Results = new List<DBTriggerResult>
                            {
                                new DBTriggerResult { Type = ETriggerResult.AdvanceQuestStep.GetStringValue() }
                            }
                        }
                    })
            };

            return new QuestDraft
            {
                Name = BuildName("Echoes Below"),
                Story = $"The caves beneath {dungeonLabel} are overrun. Slay {requiredCount} {creatureTypeDisplay} to break their hold.",
                Steps = steps,
                Signature = $"collect_cave:{npc.CurrentRegionID}:{selectedCreatureType}:{requiredCount}",
                FirstTarget = targetMob,
                QuestLevel = targetMob.Level,
                RewardXpMultiplier = 3,
                RewardMoneyMultiplier = 1.2,
                PromptQuestType = "kill",
                PromptTargetName = creatureTypeDisplay,
                PromptCount = requiredCount,
            };
        }

        private List<DungeonEntranceCandidate> FindNearbyDungeonEntrances(GameNPC npc, int maxEntranceDistance)
        {
            List<NPCArea_ZonePoint> zonePointsFromRegion = NPCArea_ZonePoint.AllZonePoints.Where(a => a.CurrentRegionID == npc.CurrentRegionID && a.jumpToNPCs != null).ToList();
            //var zonePointsFromRegion = NPCArea_ZonePoint.AllZonePoints.Where(a => a.

            var npcPosition = new Point3D(npc.X, npc.Y, npc.Z);
            var candidates = new List<DungeonEntranceCandidate>();

//log.Info($"ZonePoint got {zonePointsFromRegion.Count}");
            foreach (var zonePoint in zonePointsFromRegion)
            {
                if (zonePoint.Realm != 0 && zonePoint.Realm !=  npc.Realm)
                {
                    continue;
                }
               // log.Info($"ZonePoint passed check check");

                double distanceToEntrance = npcPosition.GetDistanceTo(new Point3D(zonePoint.X, zonePoint.Y, zonePoint.Z));
                if (distanceToEntrance > maxEntranceDistance)
                {
                    continue;
                }
              //  log.Info($"ZonePoint passed distance check");
                foreach (var zonePointTarget in zonePoint.jumpToNPCs)
                {
                    Region targetRegion = WorldMgr.GetRegion(zonePointTarget.CurrentRegionID);
                    if (targetRegion == null || !targetRegion.IsDungeon)
                    {
                        continue;
                    }

                   // log.Info($"ZonePoint passed region  check");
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

        private QuestDraft BuildBuyAndReturn(QuestContext context)
        {
            GameNPC npc = context.Npc;
            if (Util.Chance(90)) return null;

            var merchants = context.Merchants.ToList();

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

            return new QuestDraft
            {
                Name = BuildName("Supplies Run"),
                Story = $"{merchant.Name} has what I need. Obtain {itemToBuy.Name} and keep moving.",
                Steps = steps,
                Signature = $"buy_supplies:{merchant.Name}",
                FirstTarget = merchant,
                QuestLevel = Math.Max(npc.Level, merchant.Level),
                RewardXpMultiplier = 1.0,
                RewardMoneyMultiplier = 1.0,
                PromptQuestType = "deliver",
                PromptTargetName = itemToBuy.Name,
                PromptCount = 1,
            };
        }

        private QuestDraft BuildKillNamedAndReturn(QuestContext context)
        {
            GameNPC npc = context.Npc;
            if (Util.Chance(30)) return  null;
            var namedMobs = context.NamedMobs.Where(m => npc.GetDistanceTo(m) <= 5000).ToList();

            if (namedMobs.Count == 0)
            {
                return null;
            }

            List<GameNPC> preferredNamedTargets = PreferOffCooldownTargets(npc, namedMobs);
            List<GameNPC> levelSpacedNamedTargets = PreferTargetsWithLevelSpacing(npc, preferredNamedTargets);
            if (levelSpacedNamedTargets.Count == 0)
            {
                return null;
            }
            GameNPC named = levelSpacedNamedTargets[Util.Random(0, levelSpacedNamedTargets.Count - 1)];

            var steps = new List<StepDraft>
            {
                BuildStep(
                    description: $"Slay {named.Name}.",
                    stepType: DQRQuestGoal.GoalType.Kill,
                    repeatNo: 1,
                    target: named,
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
                            }
                        }
                    })
            };

            return new QuestDraft
            {
                Name = BuildName("Trophy for the Hunt"),
                Story = $"{named.Name} has become too dangerous to ignore. End this threat.",
                Steps = steps,
                Signature = $"assassinate:{named.Name}",
                FirstTarget = named,
                QuestLevel = named.Level,
                RewardXpMultiplier = 7.0,
                RewardMoneyMultiplier = 3,
                PromptQuestType = "kill",
                PromptTargetName = named.Name,
                PromptCount = 1,
            };
        }

        private QuestDraft BuildKillDirectional(QuestContext context)
        {
            GameNPC npc = context.Npc;
            if (Util.Chance(30)) return null;
            log.Info($"Attempting BuildKillDirectional for {npc.Name}");
            var camps = context.CampGroups;

            if (camps.Count == 0)
            {
                camps = context.CampGroups;
            }

            if (camps.Count == 0)
            {
                log.Info($"BuildKill - 0 camps");
                return null;
            }

            var preferredCamps = camps;
            var campPool = preferredCamps.Count > 0 ? preferredCamps : camps;
            var levelSpacedCamps = campPool
                .Where(group => group != null && group.Any() && IsProjectedRecommendedLevelAllowedForZone(npc, group.First()))
                .ToList();
            if (levelSpacedCamps.Count == 0)
            {
                //log.Info($"BuildKillDirectional 0 levelSpacedCamps for {npc.Name}");
                var activeLevels = GetActiveRecommendedLevelsForZone(npc.CurrentZone.ID);
                //ActiveLevels in Silvermine Mts.: 15,6,3,20,18,23,13
                //log.Info($"ActiveLevels in {npc.CurrentZone.Description}: {string.Join(',', activeLevels)}");
             
                return null;
            }
            var selectedCampPool = levelSpacedCamps;
            var selectedCamp = selectedCampPool[Util.Random(0, selectedCampPool.Count - 1)];
            GameNPC target = selectedCamp.First();
            int count = GetSingleCampKillCount(npc);
            string direction = BTUtils.GetDirectionFromHeading(npc.GetHeading(target));

            //log.Info($"BuildKillDirectional has {levelSpacedCamps.Count} levelspaced camps for {npc.Name}");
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

            return new QuestDraft
            {
                Name = BuildName("Camp Clearing"),
                Story = $"A nearby camp of {target.Name}s is threatening local travelers. Thin their numbers.",
                Steps = steps,
                Signature = $"camp_clear:{target.Name}:{count}",
                FirstTarget = target,
                QuestLevel = target.Level,
                RewardXpMultiplier = 2.0,
                RewardMoneyMultiplier = 1.0,
                PromptQuestType = "kill",
                PromptTargetName = target.Name,
                PromptCount = count,
            };
        }

        private QuestDraft BuildGoldForXP(QuestContext context)
        {
            return null;
            GameNPC npc = context.Npc;
            if (Util.Chance(80)) return null;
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
                Signature = $"gold_for_xp:{npc.Level}",
                FirstTarget = npc,
                QuestLevel = npc.Level,
                RewardXpMultiplier = 5.0,
                RewardMoneyMultiplier = 0.0,
                PromptQuestType = "deliver",
                PromptTargetName = $"{goldAmount / 100} gold coins",
                PromptCount = 1,
            };
        }

        private QuestDraft BuildCampSweep(QuestContext context)
        {
            GameNPC npc = context.Npc;
            if (context.CampGroups.Count < 2)
            {
                return null;
            }

            var closestCamps = context.CampGroups
                .OrderBy(g => npc.GetDistanceTo(g.First()))
                .Take(6)
                .ToList();

            if (closestCamps.Count < 2)
            {
                return null;
            }

            var preferredClosestCamps = closestCamps;
            var campPool = preferredClosestCamps.Count >= 2 ? preferredClosestCamps : closestCamps;

            var validPairs = campPool
                .SelectMany(primary => campPool
                    .Where(secondary => secondary.Key != primary.Key)
                    .Select(secondary => (Primary: primary, Secondary: secondary)))
                .Where(pair => AreQuestStepTargetsLevelCompatible(pair.Primary.First(), pair.Secondary.First()))
                .ToList();

            if (validPairs.Count == 0)
            {
                return null;
            }

            var selectedPair = validPairs[Util.Random(0, validPairs.Count - 1)];
            var primary = selectedPair.Primary;
            var secondary = selectedPair.Secondary;
            GameNPC firstTarget = primary.First();
            GameNPC secondTarget = secondary.First();

            int firstCount = GetSweepStepKillCount(npc);
            int secondCount = GetSweepStepKillCount(npc);
            string firstDir = BTUtils.GetDirectionFromHeading(npc.GetHeading(firstTarget));
            string secondDir = BTUtils.GetDirectionFromHeading(npc.GetHeading(secondTarget));

            var steps = new List<StepDraft>
            {
                BuildStep(
                    description: $"Clear {firstCount} {firstTarget.Name}s to the {firstDir}.",
                    stepType: DQRQuestGoal.GoalType.Kill,
                    repeatNo: (ushort)firstCount,
                    target: firstTarget,
                    triggers: new List<TriggerDraft>
                    {
                        new TriggerDraft
                        {
                            Trigger = new DBTrigger
                            {
                                OwnerType = "quest_step",
                                Type = EPlayerAction.KillMob.GetStringValue(),
                                Target = firstTarget.Name,
                                CustomActionPredicate = $"args => args.Target.Name == \"{firstTarget.Name}\"",
                                AllowAdd = true,
                            },
                            Results = new List<DBTriggerResult>
                            {
                                new DBTriggerResult { Type = ETriggerResult.AdvanceQuestStep.GetStringValue() }
                            }
                        }
                    }),
                BuildStep(
                    description: $"Then clear {secondCount} {secondTarget.Name}s to the {secondDir}.",
                    stepType: DQRQuestGoal.GoalType.Kill,
                    repeatNo: (ushort)secondCount,
                    target: secondTarget,
                    triggers: new List<TriggerDraft>
                    {
                        new TriggerDraft
                        {
                            Trigger = new DBTrigger
                            {
                                OwnerType = "quest_step",
                                Type = EPlayerAction.KillMob.GetStringValue(),
                                Target = secondTarget.Name,
                                CustomActionPredicate = $"args => args.Target.Name == \"{secondTarget.Name}\"",
                                AllowAdd = true,
                            },
                            Results = new List<DBTriggerResult>
                            {
                                new DBTriggerResult { Type = ETriggerResult.AdvanceQuestStep.GetStringValue() }
                            }
                        }
                    })
            };

            return new QuestDraft
            {
                Name = BuildName("Frontline Sweep"),
                Story = $"Two hostile camps are closing in. Break the {firstTarget.Name}s first, then push into the {secondTarget.Name}s.",
                Steps = steps,
                Signature = $"camp_sweep:{firstTarget.Name}:{secondTarget.Name}",
                FirstTarget = firstTarget,
                QuestLevel = Math.Max(firstTarget.Level, secondTarget.Level),
                RewardXpMultiplier = 1.8,
                RewardMoneyMultiplier = 1.4,
                PromptQuestType = "kill",
                PromptTargetName = $"{firstTarget.Name} and {secondTarget.Name}",
                PromptCount = firstCount + secondCount
            };
        }

        private QuestDraft BuildNamedPairHunt(QuestContext context)
        {
            if (context.NamedMobs.Count < 2)
            {
                return null;
            }

            GameNPC npc = context.Npc;
            var distinctNamed = context.NamedMobs
                .GroupBy(m => m.Name)
                .Select(g => g.First())
                .OrderBy(m => npc.GetDistanceTo(m))
                .Take(8)
                .ToList();

            if (distinctNamed.Count < 2)
            {
                return null;
            }

            List<GameNPC> preferredNamedPairTargets = PreferOffCooldownTargets(npc, distinctNamed);
            List<(GameNPC First, GameNPC Second)> preferredPairs = preferredNamedPairTargets
                .SelectMany(first => preferredNamedPairTargets
                    .Where(second => second != null && second.Name != first.Name && AreQuestStepTargetsLevelCompatible(first, second))
                    .Select(second => (First: first, Second: second)))
                .ToList();
            List<(GameNPC First, GameNPC Second)> allPairs = distinctNamed
                .SelectMany(first => distinctNamed
                    .Where(second => second != null && second.Name != first.Name && AreQuestStepTargetsLevelCompatible(first, second))
                    .Select(second => (First: first, Second: second)))
                .ToList();

            var levelSpacedPairs = preferredPairs
                .Where(pair => IsProjectedRecommendedLevelAllowedForZone(npc, pair.First, pair.Second))
                .ToList();
            if (levelSpacedPairs.Count == 0)
            {
                levelSpacedPairs = allPairs
                    .Where(pair => IsProjectedRecommendedLevelAllowedForZone(npc, pair.First, pair.Second))
                    .ToList();
            }

            if (levelSpacedPairs.Count == 0)
            {
                return null;
            }
            var selectedPairPool = levelSpacedPairs;
            if (selectedPairPool.Count == 0)
            {
                return null;
            }

            var selectedPair = selectedPairPool[Util.Random(0, selectedPairPool.Count - 1)];
            GameNPC firstNamed = selectedPair.First;
            GameNPC secondNamed = selectedPair.Second;

            var steps = new List<StepDraft>
            {
                BuildStep(
                    description: $"Eliminate {firstNamed.Name}.",
                    stepType: DQRQuestGoal.GoalType.Kill,
                    repeatNo: 1,
                    target: firstNamed,
                    triggers: new List<TriggerDraft>
                    {
                        new TriggerDraft
                        {
                            Trigger = new DBTrigger
                            {
                                OwnerType = "quest_step",
                                Type = EPlayerAction.KillMob.GetStringValue(),
                                Target = firstNamed.Name,
                                CustomActionPredicate = $"args => args.Target.Name == \"{firstNamed.Name}\"",
                                AllowAdd = true,
                            },
                            Results = new List<DBTriggerResult>
                            {
                                new DBTriggerResult { Type = ETriggerResult.AdvanceQuestStep.GetStringValue() }
                            }
                        }
                    }),
                BuildStep(
                    description: $"Then eliminate {secondNamed.Name}.",
                    stepType: DQRQuestGoal.GoalType.Kill,
                    repeatNo: 1,
                    target: secondNamed,
                    triggers: new List<TriggerDraft>
                    {
                        new TriggerDraft
                        {
                            Trigger = new DBTrigger
                            {
                                OwnerType = "quest_step",
                                Type = EPlayerAction.KillMob.GetStringValue(),
                                Target = secondNamed.Name,
                                CustomActionPredicate = $"args => args.Target.Name == \"{secondNamed.Name}\"",
                                AllowAdd = true,
                            },
                            Results = new List<DBTriggerResult>
                            {
                                new DBTriggerResult { Type = ETriggerResult.AdvanceQuestStep.GetStringValue() }
                            }
                        }
                    })
            };

            return new QuestDraft
            {
                Name = BuildName("Heads of the Wild"),
                Story = $"Two dangerous leaders are moving near these lands: {firstNamed.Name} and {secondNamed.Name}. Bring both down.",
                Steps = steps,
                Signature = $"named_pair:{firstNamed.Name}:{secondNamed.Name}",
                FirstTarget = firstNamed,
                QuestLevel = Math.Max(firstNamed.Level, secondNamed.Level),
                RewardXpMultiplier = 7,
                RewardMoneyMultiplier = 3,
                PromptQuestType = "kill",
                PromptTargetName = $"{firstNamed.Name} and {secondNamed.Name}",
                PromptCount = 2
            };
        }

        private static DbItemTemplate GetLootItemFromMob(GameNPC mob)
        {
            if (mob == null)
            {
                return null;
            }

            string lootListId = !string.IsNullOrEmpty(mob.LootListID) ? mob.LootListID : mob.Name;
            var lootTemplates = LootGeneratorTemplateSets.GetLootTemplatesForName(lootListId.ToLower());
            if (lootTemplates == null || lootTemplates.Count == 0)
            {
                return null;
            }

            var possibleItems = lootTemplates.Values
                .Select(template => GameServer.Database.FindObjectByKey<DbItemTemplate>(template.ItemTemplateID))
                .Where(item =>
                    item != null &&
                    !string.IsNullOrWhiteSpace(item.Id_nb) &&
                    !string.IsNullOrWhiteSpace(item.Name) &&
                    Math.Abs(item.Level - mob.Level) <= 10)
                .Distinct()
                .ToList();

            if (possibleItems.Count == 0)
            {
                return null;
            }

            return possibleItems[Util.Random(0, possibleItems.Count - 1)];
        }

        public static bool MatchesCreatureTypeForQuest(GameNPC mob, string creatureType)
        {
            if (mob == null || string.IsNullOrWhiteSpace(creatureType))
            {
                return false;
            }

            string targetType = creatureType.Trim().ToLower();
            return GroupTaskQuestManager.GetCreatureTypeNames(mob)
                .Any(name => string.Equals(name?.Trim(), targetType, StringComparison.OrdinalIgnoreCase));
        }

        private static string EscapePredicateString(string value)
        {
            return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static async Task PopulateQuestNarrative(GameNPC npc, QuestDraft draft)
        {
            if (npc == null || draft == null)
            {
                return;
            }

            string zoneName = npc.CurrentZone?.Description ?? "the frontier";
            string raceName = ((eRace)npc.Race).ToString();

            QuestInfo questInfo = await QuestGenBase.GenerateQuestInfo(
                npc.Name,
                zoneName,
                raceName,
                draft.PromptTargetName ?? draft.FirstTarget?.Name ?? "the objective",
                Math.Max(1, draft.PromptCount),
                draft.PromptQuestType ?? "kill",
                draft.FirstTarget,
                maxStoryChars: 140);

            if (questInfo == null)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(questInfo.name))
            {
                draft.Name = Truncate(questInfo.name.Trim(), 30);
            }

            if (!string.IsNullOrWhiteSpace(questInfo.story))
            {
                draft.Story = Truncate(questInfo.story.Trim(), 400);
            }
        }

        private static string Truncate(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            return value.Length <= maxLength ? value : value.Substring(0, maxLength);
        }

        private bool PersistQuest(GameNPC questGiver, QuestDraft draft, out int questId)
        {
            questId = 0;
            if (!TryResolveQuestStarters(questGiver, draft, out QuestStarterSelection starterSelection))
            {
                log.Warn($"PersistQuest failed to resolve starter NPC for giver {questGiver?.Name}");
                return false;
            }
            GameNPC questStarter = starterSelection.PrimaryStarter;
            bool isAreaQuest = starterSelection.IsAreaQuest;
            string startObjectInternalIds = string.Join(",", starterSelection.Starters.Select(s => s.InternalID).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(startObjectInternalIds))
            {
                return false;
            }
            if (isAreaQuest)
            {
                NormalizeAreaQuestDraftText(draft);
            }

            //byte minLevel = (byte)Math.Max(1, questGiver.Level - 2);
            //byte maxLevel = (byte)Math.Min(50, questGiver.Level + 2);
            int questLevel = Math.Max(1, draft.QuestLevel > 0 ? draft.QuestLevel : questStarter.Level);
            var stepLevels = draft.Steps
                .Select(s => Math.Max(1, s?.TargetLevel > 0 ? s.TargetLevel : questStarter.Level))
                .ToList();
            int effectiveXpLevel = stepLevels.Count > 0 ? (int)Math.Round(stepLevels.Average()) : questLevel;
            long baseStepXp = stepLevels.Sum(level => GameServer.ServerRules.GetExperienceForLiving(level));

            double questXpMult = 1;
            foreach (var step in draft.Steps)
            {
                questXpMult += step.Step.RepeatNo;
            }
            double xpTuningMultiplier = GetInFieldXpTuningMultiplier(effectiveXpLevel);
            log.Info($"PersistQuest with effectiveLevel: {effectiveXpLevel}. StepLevels: {string.Join(',', draft.Steps.Select(a => a.TargetLevel))}. giverLevel: {questStarter.Level}, questXpMult: {questXpMult}");
            long rewardXp = (long)(baseStepXp * draft.RewardXpMultiplier * xpTuningMultiplier * questXpMult);
            long rewardMoney = CalculateRewardMoney(questLevel, draft.RewardMoneyMultiplier);

            ushort questZoneId = draft.FirstTarget?.CurrentZone?.ID ?? questStarter.CurrentZone.ID;

            var metadata = new QuestMetadata
            {
                ZoneID = questZoneId,
                Realm = (byte)questStarter.Realm,
                GiverName = questStarter.Name,
                GiverZone = questStarter.CurrentZone.Description
            };
            DateTime createdAt = DateTime.UtcNow;
           // DateTime expiresAt = createdAt.AddHours(1);
           
            var dbQuest = new DBRewardQuest
            {
                Name = draft.Name,
                StartObject = $"{{\"InternalID\": \"{startObjectInternalIds}\"}}",
                Summary = draft.Story,
                StoryText = draft.Story,
                AcceptText = "",
                MaxCount = 1,
                MinLevel = (byte)Math.Max(1, effectiveXpLevel - 2),
                MaxLevel = (byte)(effectiveXpLevel + 2),
                RecommendedLevel = (byte)(effectiveXpLevel + 1),
                RewardMoney = rewardMoney,
                RewardXP = rewardXp,
                FinishType = (int)eQuestFinishType.Button,
                Type = (int)EQuestType.DynamicTimed,
                StartTime = createdAt,
               // EndTime = null,
                LastTimeRowUpdated = createdAt,
                Metadata = JsonConvert.SerializeObject(metadata),
                UUID = Guid.NewGuid().ToString("N"),
                NumberOfOptionalRewards = 0,
                Creator = "InFieldQuestGen",
                FinishInternalIDs = startObjectInternalIds,
                Category = "",
                ClassType = isAreaQuest ? typeof(AreaQuest).FullName : "",
                CustomDesign = "",
            };

            GameServer.Database.AddObject(dbQuest);
            if (dbQuest.ID <= 0)
            {
                return false;
            }

            List<DbItemTemplate> optionalItemRewards = BuildOptionalItemRewards(questGiver, draft);
            if (optionalItemRewards.Count > 0)
            {
                dbQuest.NumberOfOptionalRewards = 1;
                GameServer.Database.SaveObject(dbQuest);

                foreach (DbItemTemplate item in optionalItemRewards)
                {
                    if (item == null || string.IsNullOrWhiteSpace(item.Id_nb))
                    {
                        continue;
                    }

                    var reward = new DBRewardQuestReward
                    {
                        QuestID = dbQuest.ID,
                        ItemTemplateID = item.Id_nb,
                        IsOptional = true
                    };
                    GameServer.Database.AddObject(reward);
                }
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
            log.Info($"Quest generateed level {dbQuest.RecommendedLevel}");
            return true;
        }

        private bool TryResolveQuestStarters(GameNPC questGiver, QuestDraft draft, out QuestStarterSelection starterSelection)
        {
            starterSelection = null;

            if (!TryResolveTownQuestStarter(questGiver, out GameNPC townStarter))
            {
                return false;
            }

            bool isAreaQuest = Util.Chance(50);
            starterSelection = new QuestStarterSelection(new List<GameNPC> { townStarter }, isAreaQuest);
            return true;
        }

        private static bool TryResolveTownQuestStarter(GameNPC questGiver, out GameNPC townStarter)
        {
            townStarter = null;
            if (questGiver == null || questGiver.CurrentZone == null)
            {
                return false;
            }

            if (IsTownQuestStarterCandidate(questGiver))
            {
                if (EnsureNpcHasInternalId(questGiver))
                {
                    townStarter = questGiver;
                    return true;
                }
            }

            List<GameNPC> candidates = NpcMgr.GetNPCOfZoneID(questGiver.CurrentZone.ID)
                .Where(IsTownQuestStarterCandidate)
                .ToList();
            if (candidates.Count == 0)
            {
                return false;
            }

            GameNPC picked = candidates[Util.Random(0, candidates.Count - 1)];
            if (!EnsureNpcHasInternalId(picked))
            {
                return false;
            }

            townStarter = picked;
            return true;
        }

        private static bool IsTownQuestStarterCandidate(GameNPC npc)
        {
            if (npc == null || npc.LocalTownController == null)
            {
                return false;
            }

            if (npc is GameGuard || npc is GameTrainingDummy || npc is TeleportPoint)
            {
                return false;
            }

            GameNPC.eFlags flags = (GameNPC.eFlags)npc.Flags;
            if (flags.HasFlag(GameNPC.eFlags.CANTTARGET) || flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS))
            {
                return false;
            }

            return npc.Realm != eRealm.None && !string.IsNullOrWhiteSpace(npc.Name);
        }

        private static bool EnsureNpcHasInternalId(GameNPC npc)
        {
            if (npc == null)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(npc.InternalID))
            {
                return true;
            }

            try
            {
                npc.SaveIntoDatabase();
            }
            catch
            {
                // Ignore save failures and fall through to final check.
            }

            return !string.IsNullOrWhiteSpace(npc.InternalID);
        }

        private static void NormalizeAreaQuestDraftText(QuestDraft draft)
        {
            if (draft?.Steps == null || draft.Steps.Count == 0)
            {
                return;
            }

            for (int i = 0; i < draft.Steps.Count; i++)
            {
                StepDraft step = draft.Steps[i];
                if (step?.Step == null)
                {
                    continue;
                }

                if (step.Step.StepType == (byte)DQRQuestGoal.GoalType.Kill)
                {
                    int count = Math.Max(1, (int)step.Step.RepeatNo);
                    string targetName = string.IsNullOrWhiteSpace(step.TargetName) ? "enemies" : step.TargetName;
                    step.Step.Description = count > 1
                        ? $"Eliminate {count} {targetName} in the immediate area."
                        : $"Eliminate {targetName} in the immediate area.";
                }
                else
                {
                    step.Step.Description = "Complete this objective in the immediate area.";
                }
            }

            bool killQuest = string.Equals(draft.PromptQuestType, "kill", StringComparison.OrdinalIgnoreCase);
            string targetLabel = string.IsNullOrWhiteSpace(draft.PromptTargetName) ? "nearby threats" : draft.PromptTargetName;
            int countLabel = Math.Max(1, draft.PromptCount);
            draft.Story = killQuest
                ? $"A threat is active nearby. Eliminate {countLabel} {targetLabel} in the immediate area."
                : "A task awaits in the immediate area. Complete the nearby objective.";
        }

        private sealed class QuestStarterSelection
        {
            public QuestStarterSelection(List<GameNPC> starters, bool isAreaQuest)
            {
                Starters = starters ?? new List<GameNPC>();
                IsAreaQuest = isAreaQuest;
            }

            public List<GameNPC> Starters { get; }
            public bool IsAreaQuest { get; }
            public GameNPC PrimaryStarter => Starters.FirstOrDefault();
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
            moneyCount *= 2;
            return moneyCount;
        }

        private static List<DbItemTemplate> BuildOptionalItemRewards(GameNPC questGiver, QuestDraft draft)
        {
            if (questGiver == null || draft == null || draft.FirstTarget == null)
            {
                return new List<DbItemTemplate>();
            }

            // Mirror old QuestGen behavior: item rewards are generated for kill-oriented quests.
            if (!string.Equals(draft.PromptQuestType, "kill", StringComparison.OrdinalIgnoreCase))
            {
                return new List<DbItemTemplate>();
            }

            List<GameNPC> potentialStepEnemies = draft.FirstTarget.GetNPCsInRadius(60000)
                .Where(IsValidQuestTarget)
                .ToList();

            List<string> alchemyIngredientIds = new()
            {
                "Ancient_Troll_Blood",
                "Ancient_Giant_Blood",
                "ancient_crushed_focus_stone",
                "ancient_mirror",
                "ancient_pure_mercury"
            };

            List<DbItemTemplate> alchemyIngredients = alchemyIngredientIds
                .Select(id => GameServer.Database.FindObjectByKey<DbItemTemplate>(id))
                .Where(item => item != null)
                .ToList();

            List<DbItemTemplate> rewards = QuestGenBase.GetQuestRewards(draft.FirstTarget, potentialStepEnemies, alchemyIngredients);
            return rewards
                .Where(item => item != null && !string.IsNullOrWhiteSpace(item.Id_nb))
                .GroupBy(item => item.Id_nb)
                .Select(group => group.First())
                .ToList();
        }

        private static double GetInFieldXpTuningMultiplier(int questLevel)
        {
            return questLevel < 10 ? 1.60 : 1.30;
        }

        private static bool IsRecommendedLevelAllowed(int candidateLevel, HashSet<int> usedLevels)
        {
            int minGap = candidateLevel < 10 ? 1 : 2;
            foreach (int used in usedLevels)
            {
                if (Math.Abs(candidateLevel - used) < minGap)
                {
                    return false;
                }
            }

            return true;
        }

        private static HashSet<int> GetActiveRecommendedLevelsForZone(ushort zoneId)
        {
            HashSet<int> levels = new();
            if (zoneId == 0)
            {
                return levels;
            }

            foreach (DQRewardQ quest in GameObject.DataQuestCache)
            {
                if (quest == null)
                {
                    continue;
                }

                if (!quest.IsActive || !quest.IsInFieldQuest)
                {
                    continue;
                }

                bool inSameZone = IsQuestInZone(quest, zoneId);
                if (!inSameZone)
                {
                    continue;
                }

                if (quest.DBDataQuest.RecommendedLevel > 0)
                {
                    levels.Add(quest.DBDataQuest.RecommendedLevel);
                }
            }

            return levels;
        }

        private static bool IsQuestInZone(DQRewardQ quest, ushort zoneId)
        {
            if (quest == null || zoneId == 0)
            {
                return false;
            }

            if (quest.Zone?.ID == zoneId)
            {
                return true;
            }

            if (quest.Givers != null && quest.Givers.Any(giver => giver?.CurrentZone?.ID == zoneId))
            {
                return true;
            }

            if (TryGetQuestZoneIdFromMetadata(quest, out ushort metadataZoneId) && metadataZoneId == zoneId)
            {
                return true;
            }

            return false;
        }

        private static bool TryGetQuestZoneIdFromMetadata(DQRewardQ quest, out ushort zoneId)
        {
            zoneId = 0;
            if (quest?.DBDataQuest == null || string.IsNullOrWhiteSpace(quest.DBDataQuest.Metadata.ToString()))
            {
                return false;
            }

            try
            {
                QuestMetadata metadata = JsonConvert.DeserializeObject<QuestMetadata>(quest.DBDataQuest.Metadata.ToString());
                if (metadata?.ZoneID > 0)
                {
                    zoneId = (ushort)metadata.ZoneID;
                    return true;
                }
            }
            catch
            {
                // Ignore malformed metadata and fall back to other zone checks.
            }

            return false;
        }

        private static bool IsProjectedRecommendedLevelAllowedForZone(GameNPC questGiver, params GameNPC[] targets)
        {
            if (questGiver?.CurrentZone == null)
            {
                return true;
            }

            int projectedRecommendedLevel = GetProjectedRecommendedLevel(targets);
            HashSet<int> usedLevels = GetActiveRecommendedLevelsForZone(questGiver.CurrentZone.ID);
            if (usedLevels.Count == 0)
            {
                return true;
            }

            return IsRecommendedLevelAllowed(projectedRecommendedLevel, usedLevels);
        }

        private static int GetProjectedRecommendedLevel(params GameNPC[] targets)
        {
            if (targets == null || targets.Length == 0)
            {
                return 1;
            }

            var levels = targets
                .Where(target => target != null)
                .Select(GetNpcEffectiveLevel)
                .Where(level => level > 0)
                .ToList();

            if (levels.Count == 0)
            {
                return 1;
            }

            int projectedEffectiveLevel = (int)Math.Round(levels.Average());
            return Math.Max(1, projectedEffectiveLevel + 1);
        }

        private static List<GameNPC> PreferTargetsWithLevelSpacing(GameNPC questGiver, IEnumerable<GameNPC> candidates)
        {
            var candidateList = candidates?.Where(candidate => candidate != null).ToList() ?? new List<GameNPC>();
            if (candidateList.Count == 0)
            {
                return candidateList;
            }

            if (questGiver?.CurrentZone == null)
            {
                return candidateList;
            }

            HashSet<int> usedLevels = GetActiveRecommendedLevelsForZone(questGiver.CurrentZone.ID);
            if (usedLevels.Count == 0)
            {
                return candidateList;
            }

            List<GameNPC> spaced = candidateList
                .Where(candidate => IsRecommendedLevelAllowed(GetProjectedRecommendedLevel(candidate), usedLevels))
                .ToList();

            return spaced;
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
                TargetName = target?.Name,
                TargetLevel = target?.LevelToUse ?? target?.Level ?? 0,
                Triggers = triggers ?? new List<TriggerDraft>()
            };
        }

        private static string BuildName(string baseName)
        {
            return $"{baseName} {Guid.NewGuid():N}".Substring(0, Math.Min(30, baseName.Length + 5));
        }

        private static bool AreQuestStepTargetsLevelCompatible(GameNPC firstTarget, GameNPC secondTarget)
        {
            if (firstTarget == null || secondTarget == null)
            {
                return false;
            }

            int firstLevel = firstTarget.LevelToUse > 0 ? firstTarget.LevelToUse : firstTarget.Level;
            int secondLevel = secondTarget.LevelToUse > 0 ? secondTarget.LevelToUse : secondTarget.Level;
            int levelGap = Math.Abs(firstLevel - secondLevel);
            int maxAllowedGap = Math.Min(firstLevel, secondLevel) < 25 ? 2 : 3;
            return levelGap <= maxAllowedGap;
        }

        private static bool IsBlueToRedConForNpc(GameNPC npc, GameNPC target)
        {
            int conLevel = ConLevels.GetCharacterConLevel(npc.LevelToUse, target.LevelToUse);
            return conLevel >= (int)ConColor.BLUE && conLevel < (int)ConColor.PURPLE;
        }

        private static int GetSingleCampKillCount(GameNPC npc)
        {
            return npc.LevelToUse < 10 ? Util.Random(2, 4) : Util.Random(5, 10);
        }

        private static int GetSweepStepKillCount(GameNPC npc)
        {
            return npc.LevelToUse < 10 ? Util.Random(2, 3) : Util.Random(3, 6);
        }

        private static int GetNpcEffectiveLevel(GameNPC npc)
        {
            if (npc == null)
            {
                return 1;
            }

            return npc.LevelToUse > 0 ? npc.LevelToUse : npc.Level;
        }

        private static bool IsValidQuestTarget(GameNPC npc)
        {
            if (npc == null || string.IsNullOrWhiteSpace(npc.Name) || string.IsNullOrWhiteSpace(npc.InternalID))
            {
                return false;
            }

            if (npc is GameGuard || npc is GameTrainingDummy || npc is TeleportPoint)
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
            if (npc.QuestsPartOf.Count > 0) return false;
           
            return true;
        }

        private class QuestDraft
        {
            public string Name { get; set; }
            public string Story { get; set; }
            public List<StepDraft> Steps { get; set; } = new();
            public string Signature { get; set; }
            public GameNPC FirstTarget { get; set; }
            public int QuestLevel { get; set; }
            public double RewardXpMultiplier { get; set; } = 1.0;
            public double RewardMoneyMultiplier { get; set; } = 1.0;
            public string PromptQuestType { get; set; }
            public string PromptTargetName { get; set; }
            public int PromptCount { get; set; } = 1;
        }

        private class QuestContext
        {
            public GameNPC Npc { get; set; }
            public bool IsNpcInDungeon { get; set; }
            public bool IsNearDungeon { get; set; }
            public List<GameNPC> NearMobs { get; set; } = new();
            public List<GameNPC> WideMobs { get; set; } = new();
            public List<IGrouping<string, GameNPC>> CampGroups { get; set; } = new();
            public List<GameNPC> NamedMobs { get; set; } = new();
            public List<GameNPC> Merchants { get; set; } = new();
            public List<DungeonEntranceCandidate> DungeonEntrances { get; set; } = new();
        }

        private class GeneratorCandidate
        {
            public string Name { get; set; }
            public Func<QuestContext, int> GetWeight { get; set; }
            public Func<QuestContext, QuestDraft> Build { get; set; }
        }

        private class StepDraft
        {
            public DBRewardQuestStep Step { get; set; }
            public string TargetName { get; set; }
            public int TargetLevel { get; set; }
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
