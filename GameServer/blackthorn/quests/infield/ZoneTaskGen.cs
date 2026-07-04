using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using log4net;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    /// <summary>
    /// Zone-wide task generation that keeps a baseline of area + NPC tasks per zone.
    /// </summary>
    public static class ZoneTaskGen
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod()?.DeclaringType);

        private const string CreatorName = "ZoneTaskGen";
        private static readonly string[] CreatorNames = { CreatorName, "ZoneQuestGen" };
        private const int BookOfSecretsItemModel = 499;
        private const int MinQuestCountPerZone = 17;
        private const int GeneratedQuestMinLevelOffset = 3;
        private const int GeneratedQuestMaxLevelOffset = 4;
        private const int AreaQuestMinLevelOffset = 8;
        private const int AreaQuestMaxLevelOffset = 10;
        private static readonly int ObjectiveAlertGlobalCooldownMilliseconds = 1000 * DOL.GS.ServerProperties.Properties.OBJECTIVE_ALERT_GLOBAL_COOLDOWN_SECONDS;
        private const int ObjectiveRumorYellDistance = 2000;
        private const int ObjectiveAlertQuestCooldownMilliseconds = 1000 * 60 * 30;
        private const int ObjectiveRumorCooldownMilliseconds = 1000 * 60 * 3;
        private const string ObjectiveAlertGlobalCooldownKey = "last_quest_objective_alert";
        private static int _isRunning;
        private static readonly ConcurrentDictionary<ushort, byte> _zoneGenerationInFlight = new();
        private static readonly ConcurrentDictionary<ushort, DQRewardQ[]> _questsByZone = new();

        public static bool TryReserveObjectiveAlert(GamePlayer player)
        {
            if (player == null)
            {
                return false;
            }

            long now = GameLoop.GameLoopTime;
            if (player is BTPlayer btPlayer)
            {
                long observed = Volatile.Read(ref btPlayer.ZoneObjectiveAlertLastGlobalMessageTime);
                if (IsCooldownActive(observed, ObjectiveAlertGlobalCooldownMilliseconds, now))
                {
                    return false;
                }

                if (Interlocked.CompareExchange(ref btPlayer.ZoneObjectiveAlertLastGlobalMessageTime, now, observed) != observed)
                {
                    return false;
                }

                player.TempProperties.SetProperty(ObjectiveAlertGlobalCooldownKey, now);
                return true;
            }

            long lastMessageTime = player.TempProperties.GetProperty<long>(ObjectiveAlertGlobalCooldownKey);
            if (IsCooldownActive(lastMessageTime, ObjectiveAlertGlobalCooldownMilliseconds, now))
            {
                return false;
            }

            player.TempProperties.SetProperty(ObjectiveAlertGlobalCooldownKey, now);
            return true;
        }

        public static void Tick()
        {
            if (!DOL.GS.ServerProperties.Properties.ENABLE_DYNAMIC_QUEST_GEN)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _isRunning, 1, 0) != 0)
            {
                return;
            }

            _ = RunInternal();
        }

        private static async Task RunInternal()
        {
            var totalSw = Stopwatch.StartNew();
            int zonesChecked = 0;
            int questsCreated = 0;

            try
            {
                ReconcileZoneQuestIndex();

                foreach (Zone zone in WorldMgr.Zones.Values)
                {
                    if (!IsValidGenerationZone(zone))
                    {
                        continue;
                    }

                    if (!_zoneGenerationInFlight.TryAdd(zone.ID, 1))
                    {
                        continue;
                    }

                    var zoneSw = Stopwatch.StartNew();
                    zonesChecked++;

                    try
                    { 
                        int activeQuestCount = CountActiveGeneratedZoneQuests(zone.ID);
                        if (activeQuestCount >= GetMinQuestsPerZone(zone))
                        {
                            continue;
                        }

                        ZoneTargetPool targetPool = BuildZoneTargetPool(zone);
                        if (!targetPool.HasAnyTargets)
                        {
                            continue;
                        }

                        int areaCreated = 0;
                        int npcCreated = 0;

                        if (Util.Chance(65))
                        {
                            var questSw = Stopwatch.StartNew();
                            bool created = await TryGenerateAreaQuest(zone, targetPool);
                            questSw.Stop();
                            if (created)
                            {
                                areaCreated++;
                                questsCreated++;
                                log.Debug($"ZoneTaskGen area task generated in {questSw.ElapsedMilliseconds}ms for zone {zone.Description} ({zone.ID})");
                            }
                        }
                        else
                        {
                            var questSw = Stopwatch.StartNew();
                            bool created = await TryGenerateNpcQuest(zone, targetPool);
                            questSw.Stop();
                            if (created)
                            {
                                npcCreated++;
                                questsCreated++;
                                log.Debug($"ZoneTaskGen NPC task generated in {questSw.ElapsedMilliseconds}ms for zone {zone.Description} ({zone.ID})");
                            }
                        }

                        if (areaCreated > 0 || npcCreated > 0)
                        {
                            log.Info($"ZoneTaskGen created {areaCreated} area + {npcCreated} NPC tasks in zone {zone.Description} ({zone.ID})");
                        }
                    }
                    catch (Exception ex)
                    {
                        log.Error($"ZoneTaskGen failed in zone {zone?.Description} ({zone?.ID}): {ex.Message}", ex);
                    }
                    finally
                    {
                        zoneSw.Stop();
                        log.Debug($"ZoneTaskGen zone {zone.Description} ({zone.ID}) processed in {zoneSw.ElapsedMilliseconds}ms");
                        _zoneGenerationInFlight.TryRemove(zone.ID, out _);
                    }

                    await Task.Delay(100);
                }
            }
            finally
            {
                totalSw.Stop();
                Interlocked.Exchange(ref _isRunning, 0);
                log.Debug($"ZoneTaskGen tick complete: {zonesChecked} zones checked, {questsCreated} tasks created, total={totalSw.ElapsedMilliseconds}ms");
            }
        }

        static int GetMinQuestsPerZone(Zone zone)
        {
            if (zone.IsDungeon)
            {
                return 4;
            }
            return 11;
        }

        private static bool IsValidGenerationZone(Zone zone)
        {
            if (zone == null || !zone.InGame || zone.ZoneRegion == null)
            {
                return false;
            }

            if (zone.ZoneRegion.IsHousing || zone.ZoneRegion.IsCapitalCity)
            {
                return false;
            }

            if (!BTUtils.IsRegionInGame(zone.ZoneRegion.ID))
            {
                return false;
            }

            return ResolveZoneGenerationRealm(zone) != eRealm.None;
        }

        private static int CountActiveGeneratedZoneQuests(ushort zoneId)
        {
            return GetActiveGeneratedZoneQuests(zoneId).Length;
        }

        public static DQRewardQ[] GetActiveGeneratedZoneQuests(ushort zoneId)
        {
            if (!_questsByZone.TryGetValue(zoneId, out DQRewardQ[] quests) || quests == null)
            {
                return Array.Empty<DQRewardQ>();
            }

            return quests;
        }

        private static void ReconcileZoneQuestIndex()
        {
            Dictionary<ushort, List<DQRewardQ>> activeQuestsByZone = new();
            foreach (DQRewardQ quest in GameObject.DataQuestCache)
            {
                if (!IsActiveGeneratedZoneQuest(quest))
                {
                    continue;
                }

                if (!TryGetQuestZoneId(quest, out ushort zoneId) || zoneId == 0)
                {
                    continue;
                }

                if (!activeQuestsByZone.TryGetValue(zoneId, out List<DQRewardQ> zoneQuests))
                {
                    zoneQuests = new List<DQRewardQ>();
                    activeQuestsByZone[zoneId] = zoneQuests;
                }

                zoneQuests.Add(quest);
            }

            foreach (KeyValuePair<ushort, List<DQRewardQ>> pair in activeQuestsByZone)
            {
                _questsByZone[pair.Key] = pair.Value.ToArray();
            }

            foreach (ushort staleZoneId in _questsByZone.Keys)
            {
                if (!activeQuestsByZone.ContainsKey(staleZoneId))
                {
                    _questsByZone.TryRemove(staleZoneId, out _);
                }
            }
        }

        private static void AddQuestToZoneCache(ushort zoneId, DQRewardQ quest)
        {
            if (zoneId == 0 || !IsActiveGeneratedZoneQuest(quest))
            {
                return;
            }

            _questsByZone.AddOrUpdate(
                zoneId,
                _ => new[] { quest },
                (_, existing) =>
                {
                    for (int i = 0; i < existing.Length; i++)
                    {
                        if (existing[i]?.ID == quest.ID)
                        {
                            return existing;
                        }
                    }

                    if (!IsActiveGeneratedZoneQuest(quest))
                    {
                        return existing;
                    }

                    DQRewardQ[] updated = new DQRewardQ[existing.Length + 1];
                    Array.Copy(existing, updated, existing.Length);
                    updated[existing.Length] = quest;
                    return updated;
                });
        }

        private static bool IsActiveGeneratedZoneQuest(DQRewardQ quest)
        {
            if (quest == null || quest.DBDataQuest == null || !quest.IsActive)
            {
                return false;
            }

            for (int i = 0; i < CreatorNames.Length; i++)
            {
                if (CreatorNames[i] == quest.DBDataQuest.Creator)
                {
                    return true;
                }
            }

            return false;
        }

        private static HashSet<int> GetActiveRecommendedLevelsForZone(ushort zoneId)
        {
            DQRewardQ[] quests = GetActiveGeneratedZoneQuests(zoneId);
            HashSet<int> levels = new();

            for (int i = 0; i < quests.Length; i++)
            {
                DQRewardQ quest = quests[i];
                if (quest?.DBDataQuest != null && quest.DBDataQuest.RecommendedLevel > 0)
                {
                    levels.Add(quest.DBDataQuest.RecommendedLevel);
                }
            }

            return levels;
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

        private static bool TryGetQuestZoneId(DQRewardQ quest, out ushort zoneId)
        {
            zoneId = 0;
            if (!TryGetQuestMetadata(quest, out QuestMetadata metadata))
            {
                return false;
            }

            if (metadata.ZoneID > 0)
            {
                zoneId = (ushort)metadata.ZoneID;
                return true;
            }

            return false;
        }

        private static bool TryGetQuestMetadata(DQRewardQ quest, out QuestMetadata metadata)
        {
            metadata = null;
            if (quest?.DBDataQuest?.Metadata == null)
            {
                return false;
            }

            try
            {
                metadata = quest.DBDataQuest.Metadata;
                return metadata != null;
            }
            catch
            {
                return false;
            }
        }

        private static ZoneTargetPool BuildZoneTargetPool(Zone zone)
        {
            List<GameNPC> zoneNpcs = NpcMgr.GetNPCOfZoneID(zone.ID)
                .Where(IsValidTargetMob)
                .ToList();

            List<IGrouping<string, GameNPC>> campGroups = zoneNpcs
                .GroupBy(n => n.Name)
                .Where(g => g.Count() >= 4)
                .ToList();

            List<GameNPC> namedTargets = zoneNpcs
                .Where(n => n.IsNamed)
                .ToList();

            return new ZoneTargetPool(campGroups, namedTargets);
        }

        private static bool IsValidTargetMob(GameNPC npc)
        {
            if (npc == null || npc.CurrentZone == null || npc.CurrentZone.ID == 0 || npc.Realm != eRealm.None || string.IsNullOrWhiteSpace(npc.Name))
            {
                return false;
            }
            if (npc.Level > 57) return false;

            if (npc is GameGuard || npc is GameTrainingDummy || npc is TeleportPoint)
            {
                return false;
            }

            GameNPC.eFlags flags = (GameNPC.eFlags)npc.Flags;
            if (flags.HasFlag(GameNPC.eFlags.CANTTARGET) || flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS))
            {
                return false;
            }
            foreach (var qq in npc.QuestsPartOf)
            {
                if (qq.IsActive) return false;
            }

            return true;
        }

        private static async Task<bool> TryGenerateAreaQuest(Zone zone, ZoneTargetPool pool)
        {
            HashSet<int> usedLevels = GetActiveRecommendedLevelsForZone(zone?.ID ?? 0);
            ZoneQuestObjective objective = SelectObjective(pool, usedLevels);
            if (objective == null)
            {
                return false;
            }

            /*
            InvisibleQuestStarterNPC areaStarter = CreateInvisibleAreaStarter(objective.Target);
            if (areaStarter == null)
            {
                return false;
            }*/

            string giverNameToUse = "scouts";
            var nearestTown = QuestGenTimer.FindNearestTownInfluenceController(
                                objective.Target.CurrentRegionID, objective.Target.X, objective.Target.Y, objective.Target.Z);

            if (nearestTown != null)
            {
                giverNameToUse = $"the people of {nearestTown.Name}";
            } else
            {
                giverNameToUse = $"the spirits of {objective.Target.CurrentZone.Description}";
            }
            ZoneQuestNarrative narrative = await BuildNarrative(
                fallbackName: objective.IsBookRecovery ? "Forbidden Pages" : (objective.IsNamed ? "Named Hunt" : "Camp Purge"),
                fallbackStory: objective.IsBookRecovery
                    ? $"Rumors say the {objective.DisplayName} of {zone.Description} are hiding {objective.BookItemName}. Slay them until the book turns up."
                    : objective.IsNamed
                        ? $"A dangerous named enemy stalks {zone.Description}. Hunt down {objective.DisplayName}."
                        : $"Hostile forces have formed a camp in {zone.Description}. Clear out {objective.KillCount} {objective.DisplayName}.",
                giverName: giverNameToUse,
                zoneName: zone.Description,
                raceName: "adventurer",
                targetName: objective.IsBookRecovery ? objective.BookItemName : objective.DisplayName,
                count: objective.IsBookRecovery ? 1 : objective.KillCount,
                firstStepTarget: objective.Target);

            if (objective.IsBookRecovery)
            {
                await PopulateBookDelveDescription(objective);
            }

            return PersistQuest(
                zone: zone,
                questGiver: objective.Target,
                objective: objective,
                narrative: narrative,
                isAreaQuest: true);
        }

        private static async Task<bool> TryGenerateNpcQuest(Zone zone, ZoneTargetPool pool)
        {
            HashSet<int> usedLevels = GetActiveRecommendedLevelsForZone(zone?.ID ?? 0);
            ZoneQuestObjective objective = SelectObjective(pool, usedLevels);
            if (objective == null)
            {
                return false;
            }

            GameNPC giver = FindClosestQuestGiverWithoutQuests(zone, objective.Target);
            if (giver == null)
            {
                return false;
            }

            ZoneQuestNarrative narrative = await BuildNarrative(
                fallbackName: objective.IsBookRecovery ? "Hidden Ledger" : (objective.IsNamed ? "Wanted Enemy" : "Camp Cleanup"),
                fallbackStory: objective.IsBookRecovery
                    ? $"{giver.Name} believes the {objective.DisplayName} in {zone.Description} are carrying {objective.BookItemName}. Keep killing them until the book drops."
                    : objective.IsNamed
                        ? $"{giver.Name} needs help eliminating {objective.DisplayName} in {zone.Description}."
                        : $"{giver.Name} needs help clearing a {objective.DisplayName} camp in {zone.Description}.",
                giverName: giver.Name,
                zoneName: zone.Description,
                raceName: ((eRace)giver.Race).ToString(),
                targetName: objective.IsBookRecovery ? objective.BookItemName : objective.DisplayName,
                count: objective.IsBookRecovery ? 1 : objective.KillCount,
                firstStepTarget: objective.Target);

            if (objective.IsBookRecovery)
            {
                await PopulateBookDelveDescription(objective);
            }

            return PersistQuest(
                zone: zone,
                questGiver: giver,
                objective: objective,
                narrative: narrative,
                isAreaQuest: false);
        }

        private static ZoneQuestObjective SelectObjective(ZoneTargetPool pool, HashSet<int> usedLevels)
        {
            if (pool == null || !pool.HasAnyTargets)
            {
                return null;
            }

            usedLevels ??= new HashSet<int>();

            List<ZoneQuestObjective> campObjectives = pool.CampGroups
                .Select(camp =>
                {
                    GameNPC target = camp.FirstOrDefault();
                    if (target == null)
                    {
                        return null;
                    }

                    int killCount = GetKillCountForTarget(target, isNamed: false);
                    return new ZoneQuestObjective(target, camp.Key, killCount, isNamed: false);
                })
                .Where(objective => objective != null && IsRecommendedLevelAllowed(objective.RecommendedLevel, usedLevels))
                .ToList();

            List<ZoneQuestObjective> bookObjectives = pool.CampGroups
                .Select(camp =>
                {
                    GameNPC target = camp.FirstOrDefault();
                    if (target == null)
                    {
                        return null;
                    }

                    return ZoneQuestObjective.CreateBookRecovery(target, camp.Key);
                })
                .Where(objective => objective != null && IsRecommendedLevelAllowed(objective.RecommendedLevel, usedLevels))
                .ToList();

            List<ZoneQuestObjective> namedObjectives = pool.NamedTargets
                .Select(named => named == null ? null : new ZoneQuestObjective(named, named.Name, 1, isNamed: true))
                .Where(objective => objective != null && IsRecommendedLevelAllowed(objective.RecommendedLevel, usedLevels))
                .ToList();

            bool canPickCamp = campObjectives.Count > 0;
            bool canPickBook = bookObjectives.Count > 0;
            bool canPickNamed = namedObjectives.Count > 0;

            if (!canPickCamp && !canPickBook && !canPickNamed)
            {
                return null;
            }

            if (canPickBook && Util.Chance(18))
            {
                return bookObjectives[Util.Random(0, bookObjectives.Count - 1)];
            }

            bool pickCamp = canPickCamp && (!canPickNamed || Util.Chance(80));
            if (pickCamp)
            {
                return campObjectives[Util.Random(0, campObjectives.Count - 1)];
            }

            return namedObjectives[Util.Random(0, namedObjectives.Count - 1)];
        }

        private static int GetKillCountForTarget(GameNPC target, bool isNamed)
        {
            if (isNamed)
            {
                return 1;
            }

            int level = target?.LevelToUse > 0 ? target.LevelToUse : target?.Level ?? 1;
            if (level >= 61)
            {
                return Util.Random(20, 24);
            }

            if (level >= 51)
            {
                return Util.Random(17, 20);
            }

            if (level >= 41)
            {
                return Util.Random(14, 16);
            }

            int minKillCount = 4 + Math.Max(0, (level - 1) / 10) * 2;
            int maxKillCount = minKillCount + 2;
            return Util.Random(minKillCount, maxKillCount);
        }

        /*
        private static InvisibleQuestStarterNPC CreateInvisibleAreaStarter(GameNPC target)
        {
            if (target == null)
            {
                return null;
            }

            try
            {
                InvisibleQuestStarterNPC starter = new InvisibleQuestStarterNPC
                {
                    Name = $"Area Quest {Guid.NewGuid():N}".Substring(0, 20),
                    Model = target.Model,
                    CurrentRegionID = target.CurrentRegionID,
                    X = target.X,
                    Y = target.Y,
                    Z = target.Z,
                    Heading = target.Heading,
                    Realm = target.Realm,
                    Level = (byte)Math.Min(byte.MaxValue, Math.Max(1, (int)target.Level)),
                    LoadedFromScript = true
                };

                starter.SaveIntoDatabase();
                if (!starter.AddToWorld())
                {
                    return null;
                }

                starter.LoadDataQuests(null);
                return starter;
            }
            catch (Exception ex)
            {
                log.Error($"ZoneTaskGen failed to create area starter near {target?.Name}: {ex.Message}", ex);
                return null;
            }
        }*/

        private static GameNPC FindClosestQuestGiverWithoutQuests(Zone zone, GameNPC target)
        {
            if (zone == null || target == null)
            {
                return null;
            }

            List<GameNPC> candidates = NpcMgr.GetNPCOfZoneID(zone.ID)
                .Where(IsTownQuestStarterCandidate)
                .Where(EnsureNpcHasInternalId)
                .ToList();

            if (candidates.Count == 0)
            {
                return null;
            }

            GameNPC closest = null;
            double bestDistance = double.MaxValue;

            foreach (GameNPC candidate in candidates)
            {
                if (!HasNoExistingQuestAssignments(candidate))
                {
                    continue;
                }

                double distance = candidate.GetDistanceTo(target);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    closest = candidate;
                }
            }

            return closest;
        }

        private static bool HasNoExistingQuestAssignments(GameNPC npc)
        {
            if (npc == null || string.IsNullOrWhiteSpace(npc.InternalID))
            {
                return false;
            }

            npc.LoadDataQuests(null);
            if (npc.DQRewardQList != null && npc.DQRewardQList.Count > 0)
            {
                return false;
            }

            string npcId = npc.InternalID;
            foreach (DQRewardQ quest in GameObject.DataQuestCache)
            {
                if (quest == null || quest.Givers == null || quest.Givers.Count == 0)
                {
                    continue;
                }

                if (!quest.IsActive)
                {
                    continue;
                }

                bool hasNpcAsGiver = quest.Givers.Any(g => g != null && string.Equals(g.InternalID, npcId, StringComparison.OrdinalIgnoreCase));
                if (hasNpcAsGiver)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsTownQuestStarterCandidate(GameNPC npc)
        {
            if (npc == null || npc.LocalTownController == null || npc.Realm == eRealm.None)
            {
                return false;
            }

            if (npc is InvisibleQuestStarterNPC || npc is GameGuard || npc is GameTrainingDummy || npc is TeleportPoint)
            {
                return false;
            }

            GameNPC.eFlags flags = (GameNPC.eFlags)npc.Flags;
            if (flags.HasFlag(GameNPC.eFlags.CANTTARGET) || flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS))
            {
                return false;
            }

            return true;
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
            }

            return !string.IsNullOrWhiteSpace(npc.InternalID);
        }

        private static async Task<ZoneQuestNarrative> BuildNarrative(
            string fallbackName,
            string fallbackStory,
            string giverName,
            string zoneName,
            string raceName,
            string targetName,
            int count,
            GameNPC firstStepTarget)
        {
            string resultName = Truncate(fallbackName, 30);
            string resultStory = Truncate(fallbackStory, 400);

            try
            {
                QuestInfo generated = await QuestGenBase.GenerateQuestInfo(
                    giverName,
                    zoneName,
                    raceName,
                    targetName,
                    Math.Max(1, count),
                    "kill",
                    firstStepTarget,
                    maxStoryChars: 170);

                if (generated != null)
                {
                    if (!string.IsNullOrWhiteSpace(generated.name))
                    {
                        string cleaned = CleanupGeneratedQuestName(generated.name.Trim());
                        if (!string.IsNullOrWhiteSpace(cleaned))
                        {
                            resultName = Truncate(cleaned, 30);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(generated.story))
                    {
                        resultStory = Truncate(generated.story.Trim(), 400);
                    }
                }
            }
            catch (Exception ex)
            {
                log.Warn($"ZoneTaskGen AI narrative fallback used: {ex.Message}");
            }

            return new ZoneQuestNarrative(resultName, resultStory);
        }

        public static string CleanupGeneratedQuestName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return value;
            }

            string cleaned = Regex.Replace(value, "\\becho(?:es)?\\b", "", RegexOptions.IgnoreCase);
            cleaned = Regex.Replace(cleaned, "\\s+", " ").Trim();
            cleaned = cleaned.Trim('-', ':', '.', ' ');
            cleaned = Regex.Replace(cleaned, "^(?:of|for|from|against|with|to|in|at|by)\\s+(?=(?:the|a|an)\\b)", "", RegexOptions.IgnoreCase).Trim();
            cleaned = Regex.Replace(cleaned, "^(?:of|for|from|against|with|to|in|at|by)\\s+", "", RegexOptions.IgnoreCase).Trim();
            cleaned = Regex.Replace(cleaned, "^(?:the|a|an)\\s+", "").Trim();
            cleaned = Regex.Replace(cleaned, "\\bOf The\\b", "of the");
            cleaned = Regex.Replace(cleaned, "\\bOf A\\b", "of a");
            cleaned = Regex.Replace(cleaned, "\\bOf An\\b", "of an");
            cleaned = cleaned.Trim('-', ':', '.', ' ');
            return cleaned;
        }

        private static string Truncate(string value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return value;
            }

            return value.Length <= maxLength ? value : value.Substring(0, maxLength);
        }

        private static bool PersistQuest(
            Zone zone,
            GameNPC questGiver,
            ZoneQuestObjective objective,
            ZoneQuestNarrative narrative,
            bool isAreaQuest)
        {
            if (zone == null || questGiver == null || objective?.Target == null || narrative == null)
            {
                return false;
            }

            if (!EnsureNpcHasInternalId(questGiver))
            {
                return false;
            }

            int targetLevel = objective.Target.LevelToUse > 0 ? objective.Target.LevelToUse : objective.Target.Level;
            int recommendedLevel = Math.Max(1, targetLevel + (objective.IsNamed ? 1 : 0));
            double rewardForLevelXp = CalculateRewardForLevelXp(objective.KillCount, objective.IsNamed, isAreaQuest, objective.IsBookRecovery, targetLevel);
            long rewardMoney = isAreaQuest ? 0 : CalculateRewardMoney(targetLevel, objective.KillCount, objective.IsNamed);
            ushort questZoneId = objective.Target.CurrentZone?.ID ?? zone.ID;
            if (questZoneId == 0)
            {
                log.Warn($"ZoneTaskGen skipping task due to unresolved quest zone. target={objective.Target?.Name}, loopZone={zone?.ID}");
                return false;
            }

            HashSet<int> usedLevels = GetActiveRecommendedLevelsForZone(questZoneId);
            if (!IsRecommendedLevelAllowed(recommendedLevel, usedLevels))
            {
                log.Debug($"ZoneTaskGen skipped task in zone {questZoneId} because recommended level {recommendedLevel} is already in use.");
                return false;
            }

            Zone questZone = WorldMgr.GetZone(questZoneId);
            eRealm questRealm = ResolveQuestRealm(zone, objective.Target);
            if (questRealm == eRealm.None)
            {
                log.Warn($"ZoneTaskGen skipping task due to unresolved realm. zone={zone.Description} ({zone.ID}), region={zone.ZoneRegion?.ID}, target={objective.Target?.Name}, targetRegion={objective.Target?.CurrentRegionID}");
                return false;
            }

            string startObjectJson = $"{{\"InternalID\": \"{questGiver.InternalID}\"}}";
            QuestMetadata metadata = new QuestMetadata
            {
                ZoneID = questZoneId,
                Realm = (byte)questRealm,
                GiverName = questGiver.Name,
                GiverZone = questZone?.Description ?? zone.Description,
                MobType = objective.DisplayName,
                Tier = recommendedLevel,
            };

            DateTime createdAt = DateTime.UtcNow;
            DateTime endTime = DateTime.MinValue;
            int minLevelOffset = isAreaQuest ? AreaQuestMinLevelOffset : GeneratedQuestMinLevelOffset;
            int maxLevelOffset = isAreaQuest ? AreaQuestMaxLevelOffset : GeneratedQuestMaxLevelOffset;

            DBRewardQuest dbQuest = new DBRewardQuest
            {
                Name = narrative.Name,
                StartObject = startObjectJson,
                Summary = narrative.Story,
                StoryText = narrative.Story,
                AcceptText = "",
                MaxCount = 1,
                MinLevel = (byte)Math.Max(1, recommendedLevel - minLevelOffset),
                MaxLevel = (byte)Math.Min(65, recommendedLevel + maxLevelOffset),
                RecommendedLevel = (byte)Math.Min(65, recommendedLevel),
                Realm = (byte)questRealm,
                RewardMoney = rewardMoney,
                RewardXP = 0,
                RewardForLevelXP = rewardForLevelXp,
                FinishType = (int)eQuestFinishType.Button,
                Type = (int)EQuestType.DynamicTimed,
                RewardQuestType = "task",
                StartTime = createdAt,
                EndTime = endTime,
                LastTimeRowUpdated = createdAt,
                Metadata = metadata,
                UUID = Guid.NewGuid().ToString("N"),
                NumberOfOptionalRewards = 0,
                Creator = CreatorName,
                FinishInternalIDs = questGiver.InternalID,
                Category = "",
                ClassType = isAreaQuest
                    ? typeof(AreaQuest).FullName
                    : "",
                CustomDesign = ""
            };

            GameServer.Database.AddObject(dbQuest);
            if (dbQuest.ID <= 0)
            {
                return false;
            }

            List<DbItemTemplate> optionalItemRewards = isAreaQuest
                ? new List<DbItemTemplate>()
                : BuildOptionalItemRewards(objective.Target);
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

                    DBRewardQuestReward reward = new DBRewardQuestReward
                    {
                        QuestID = dbQuest.ID,
                        DataQuestCode = dbQuest.UUID,
                        ItemTemplateID = item.Id_nb,
                        IsOptional = true
                    };
                    GameServer.Database.AddObject(reward);
                }
            }

            DBRewardQuestStep step = BuildKillStep(objective);
            step.QuestID = dbQuest.ID;
            step.DataQuestCode = dbQuest.UUID;
            step.Index = 1;
            GameServer.Database.AddObject(step);

            List<DBTriggerResult> triggerResults = new();
            DBTrigger trigger = new DBTrigger
            {
                ObjectId = Guid.NewGuid().ToString(),
                OwnerType = "quest_step",
                OwnerID = step.ID.ToString(),
                Type = EPlayerAction.KillMob.GetStringValue(),
                Target = objective.Target.Name,
                CustomActionPredicate = $"args => args.Target.Name == \"{EscapePredicateString(objective.Target.Name)}\"",
                AllowAdd = true
            };
            if (objective.IsBookRecovery)
            {
                DBTriggerResult result = new DBTriggerResult
                {
                    ObjectId = Guid.NewGuid().ToString(),
                    TriggerID = trigger.ObjectId,
                    Type = ETriggerResult.CustomClass.GetStringValue(),
                    Data = typeof(TriggerResultHandler_InFieldBookDrop).FullName,
                    Data2 = $"{objective.BookItemTemplateId}|{step.ID}"
                };
                triggerResults.Add(result);
            }
            else
            {
                DBTriggerResult result = new DBTriggerResult
                {
                    ObjectId = Guid.NewGuid().ToString(),
                    TriggerID = trigger.ObjectId,
                    Type = ETriggerResult.AdvanceQuestStep.GetStringValue(),
                    Data = step.ID.ToString()
                };
                triggerResults.Add(result);
            }

            step.TriggersJson = DQRewardQ.SerializeStepTriggers(
                step.ID,
                new[] { (trigger, (IEnumerable<DBTriggerResult>)triggerResults) });
            step.Dirty = true;
            GameServer.Database.SaveObject(step);
                
            bool refreshed = GameObject.RefreshQuest(dbQuest.ID);
            if (!refreshed)
            {
                log.Warn($"ZoneTaskGen could not refresh task {dbQuest.ID}");
                return false;
            }

            DQRewardQ loadedQuest = GameObject.DataQuestCache.FirstOrDefault(quest => quest != null && quest.ID == dbQuest.ID);
            AddQuestToZoneCache(questZoneId, loadedQuest);

            questGiver.LoadDataQuests(null);
            return true;
        }

        private static eRealm ResolveQuestRealm(Zone zone, GameNPC target)
        {
            eRealm realm = ResolveZoneGenerationRealm(zone);
            if (realm != eRealm.None)
            {
                return realm;
            }

            return BTUtils.GetRealmFromRegionId(target?.CurrentRegionID ?? 0);
        }

        private static eRealm ResolveZoneGenerationRealm(Zone zone)
        {
            return BTUtils.GetRealmFromRegionId(zone?.ZoneRegion?.ID ?? 0);
        }

        private static DBRewardQuestStep BuildKillStep(ZoneQuestObjective objective)
        {
            GameNPC mapReference = objective.Target;
            Zone targetZone = mapReference?.CurrentZone;
            int xOffset = targetZone != null && mapReference != null ? mapReference.X - targetZone.XOffset : 0;
            int yOffset = targetZone != null && mapReference != null ? mapReference.Y - targetZone.YOffset : 0;
            int zoneId = targetZone?.ID ?? 0;

            string description = objective.IsBookRecovery
                ? $"Slay {objective.DisplayName} until you find {objective.BookItemName}."
                : objective.IsNamed
                    ? $"Defeat {objective.DisplayName}."
                    : $"Clear {objective.KillCount} {objective.DisplayName} from their camp.";

            return new DBRewardQuestStep
            {
                Description = description,
                StepType = (byte)DQRQuestGoal.GoalType.Kill,
                RepeatNo = (ushort)Math.Max(1, objective.KillCount),
                XOffset = xOffset,
                YOffset = yOffset,
                ZoneID = zoneId,
                TargetRegionID = objective.Target.CurrentRegionID,
                CollectItemTemplate = objective.BookItemTemplateId ?? string.Empty
            };
        }

        private static double CalculateRewardForLevelXp(int killCount, bool isNamed, bool isAreaQuest, bool isBookRecovery, int targetLevel)
        {
            double countMultiplier = isBookRecovery
                ? GetExpectedBookRecoveryKillCount(targetLevel)
                : Math.Max(1.0, killCount);
            double namedMultiplier = isNamed ? 3 : 1.0;
            double areaMultiplier = isAreaQuest ? 2: 3;
            return countMultiplier * namedMultiplier * areaMultiplier;
        }

        private static double GetExpectedBookRecoveryKillCount(int targetLevel)
        {
            int dropChancePercent = targetLevel > 0 && targetLevel < 20 ? 20 : 10;
            return Math.Max(1.0, 100.0 / dropChancePercent);
        }

        private static long CalculateRewardMoney(int targetLevel, int killCount, bool isNamed)
        {
            int moneyLvl = Math.Max(1, targetLevel + 1);
            int minLoot = 2 + ((moneyLvl * moneyLvl * moneyLvl) >> 3);
            long moneyCount = minLoot + Util.Random(minLoot >> 1);
            moneyCount = (long)(moneyCount * DOL.GS.ServerProperties.Properties.MONEY_DROP);
            moneyCount *= Math.Max(1, killCount);
            if (isNamed)
            {
                moneyCount = (long)(moneyCount * 5);
            }
            return moneyCount;
        }

        private static List<DbItemTemplate> BuildOptionalItemRewards(GameNPC target)
        {
            if (target == null)
            {
                return new List<DbItemTemplate>();
            }

            List<GameNPC> potentialStepEnemies = target.GetNPCsInRadius(60000)
                .Where(IsValidTargetMob)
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

            List<DbItemTemplate> rewards = QuestGenBase.GetQuestRewards(target, potentialStepEnemies, alchemyIngredients);
            return rewards
                .Where(item => item != null && !string.IsNullOrWhiteSpace(item.Id_nb))
                .GroupBy(item => item.Id_nb)
                .Select(group => group.First())
                .ToList();
        }

        private static string EscapePredicateString(string value)
        {
            return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static async Task PopulateBookDelveDescription(ZoneQuestObjective objective)
        {
            if (objective == null || !objective.IsBookRecovery || string.IsNullOrWhiteSpace(objective.BookItemTemplateId))
            {
                return;
            }

            DbItemTemplate bookItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(objective.BookItemTemplateId);
            if (bookItem == null)
            {
                return;
            }

            string fallbackDescription = $"A weathered volume filled with fearful accounts of {objective.DisplayName}, their habits, and the hard-won secrets torn from their dead.";
            string description = fallbackDescription;

            try
            {
                QuestInfo generated = await QuestGenBase.GenerateQuestInfo(
                    objective.BookItemName,
                    objective.Target?.CurrentZone?.Description ?? "the wilds",
                    "scribe",
                    objective.DisplayName,
                    1,
                    "kill",
                    objective.Target,
                    maxStoryChars: 170);

                if (!string.IsNullOrWhiteSpace(generated?.story))
                {
                    description = Truncate(generated.story.Trim(), 255);
                }
            }
            catch (Exception ex)
            {
                log.Warn($"ZoneTaskGen book delve fallback used for {objective.BookItemName}: {ex.Message}");
            }

            bookItem.AllowUpdate = true;
            bookItem.Description = description;
            GameServer.Database.SaveObject(bookItem);
        }

        private static DbItemTemplate GetOrCreateQuestItem(string itemId, string itemName, int model)
        {
            DbItemTemplate existingItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(itemId);
            if (existingItem != null)
            {
                return existingItem;
            }

            DbItemTemplate item = new DbItemTemplate
            {
                AllowUpdate = true,
                Id_nb = itemId,
                Name = itemName,
                Level = 1,
                Model = model,
                MaxCount = 100,
                Object_Type = (int)eObjectType.GenericItem,
                Item_Type = (int)eInventorySlot.FirstBackpack,
                Weight = 1,
                Quality = 100,
                Price = 0,
                IsDropable = true,
                IsPickable = true,
                IsTradable = true,
            };

            GameServer.Database.AddObject(item);
            return item;
        }

        private static string SanitizeIdentifierFragment(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "unknown";
            }

            char[] sanitizedChars = value
                .Trim()
                .ToLowerInvariant()
                .Select(character => char.IsLetterOrDigit(character) ? character : '_')
                .ToArray();

            string sanitized = new string(sanitizedChars).Trim('_');
            while (sanitized.Contains("__"))
            {
                sanitized = sanitized.Replace("__", "_");
            }

            return string.IsNullOrWhiteSpace(sanitized) ? "unknown" : sanitized;
        }

        private sealed class ZoneTargetPool
        {
            public ZoneTargetPool(List<IGrouping<string, GameNPC>> campGroups, List<GameNPC> namedTargets)
            {
                CampGroups = campGroups ?? new List<IGrouping<string, GameNPC>>();
                NamedTargets = namedTargets ?? new List<GameNPC>();
            }

            public List<IGrouping<string, GameNPC>> CampGroups { get; }
            public List<GameNPC> NamedTargets { get; }
            public bool HasAnyTargets => CampGroups.Count > 0 || NamedTargets.Count > 0;
        }

        private sealed class ZoneQuestObjective
        {
            public ZoneQuestObjective(GameNPC target, string displayName, int killCount, bool isNamed)
            {
                Target = target;
                DisplayName = displayName;
                KillCount = Math.Max(1, killCount);
                IsNamed = isNamed;
                int targetLevel = target?.LevelToUse > 0 ? target.LevelToUse : target?.Level ?? 1;
                RecommendedLevel = Math.Max(1, targetLevel + (isNamed ? 1 : 0));
            }

            private ZoneQuestObjective(GameNPC target, string displayName, int killCount, bool isNamed, string bookItemName, string bookItemTemplateId)
                : this(target, displayName, killCount, isNamed)
            {
                BookItemName = bookItemName;
                BookItemTemplateId = bookItemTemplateId;
            }

            public static ZoneQuestObjective CreateBookRecovery(GameNPC target, string displayName)
            {
                string bookItemName = $"{displayName}'s Book of Secrets";
                string itemId = $"quest_zone_book_{SanitizeIdentifierFragment(displayName)}";
                DbItemTemplate bookItem = GetOrCreateQuestItem(itemId, bookItemName, BookOfSecretsItemModel);
                return new ZoneQuestObjective(target, displayName, 1, isNamed: false, bookItemName, bookItem?.Id_nb);
            }

            public GameNPC Target { get; }
            public string DisplayName { get; }
            public int KillCount { get; }
            public bool IsNamed { get; }
            public int RecommendedLevel { get; }
            public string BookItemName { get; }
            public string BookItemTemplateId { get; }
            public bool IsBookRecovery => !string.IsNullOrWhiteSpace(BookItemTemplateId);
        }

        private sealed class ZoneQuestNarrative
        {
            public ZoneQuestNarrative(string name, string story)
            {
                Name = name;
                Story = story;
            }

            public string Name { get; }
            public string Story { get; }
        }

        public static bool TrySendObjectiveAlertForCachedNpc(BTPlayer player, GameNPC npc)
        {
            if (!CanScanObjectiveAlerts(player) || npc == null || IsObjectiveAlertGlobalCooldownActive(player))
            {
                return false;
            }

            if (TrySendDirectQuestObjectiveAlert(player, npc))
            {
                return true;
            }

            if (IsObjectiveAlertGlobalCooldownActive(player))
            {
                return false;
            }

            return TrySendGeneratedObjectiveRumor(player, npc);
        }

        private static bool CanScanObjectiveAlerts(BTPlayer player)
        {
            return player != null
                && player.Level != 50
                && player.ObjectState == GameObject.eObjectState.Active
                && player.CurrentZone != null
                && QuestRumorSettingsService.AreQuestRumorsEnabled(player);
        }

        private static bool IsObjectiveAlertGlobalCooldownActive(GamePlayer player)
        {
            if (player is BTPlayer btPlayer)
            {
                return IsCooldownActive(
                    Volatile.Read(ref btPlayer.ZoneObjectiveAlertLastGlobalMessageTime),
                    ObjectiveAlertGlobalCooldownMilliseconds,
                    GameLoop.GameLoopTime);
            }

            long lastMessageTime = player.TempProperties.GetProperty<long>(ObjectiveAlertGlobalCooldownKey);
            return IsCooldownActive(lastMessageTime, ObjectiveAlertGlobalCooldownMilliseconds, GameLoop.GameLoopTime);
        }

        private static bool IsCooldownActive(long lastMessageTime, int cooldownMilliseconds, long now)
        {
            return lastMessageTime != 0 && now - lastMessageTime <= cooldownMilliseconds;
        }

        private static bool IsObjectiveAlertCooldownActive(BTPlayer player, string key, int cooldownMilliseconds, long now)
        {
            return player.ZoneObjectiveAlertCooldowns.TryGetValue(key, out long lastMessageTime)
                && IsCooldownActive(lastMessageTime, cooldownMilliseconds, now);
        }

        private static void SetObjectiveAlertCooldown(BTPlayer player, string key, long now)
        {
            player.ZoneObjectiveAlertCooldowns[key] = now;
            player.TempProperties.SetProperty(key, now);
        }

        private static bool TrySendDirectQuestObjectiveAlert(BTPlayer player, GameNPC npc)
        {
            ushort zoneId = player.CurrentZone.ID;
            if (npc == null
                || npc is EchoCampNPC
                || npc.Brain is not StandardMobBrain
                || npc.CurrentZone == null
                || npc.CurrentZone.ID != zoneId
                || npc.QuestsPartOf.Count == 0)
            {
                return false;
            }

            ConColor conDifference = ConLevels.GetConColor(player.GetCharacterConLevel(npc));
            if (conDifference < ConColor.GREEN || (conDifference >= ConColor.PURPLE && player.Group == null))
            {
                return false;
            }

            DQRewardQ[] playerRewardQuests = null;
            long now = GameLoop.GameLoopTime;
            foreach (DQRewardQ questTemplate in npc.QuestsPartOf)
            {
                if (questTemplate == null || !questTemplate.IsActive || questTemplate is not AreaQuest)
                {
                    continue;
                }

                string tempPropKey = $"objectivee_{questTemplate.Name}";
                if (IsObjectiveAlertCooldownActive(player, tempPropKey, ObjectiveAlertQuestCooldownMilliseconds, now))
                {
                    continue;
                }

                playerRewardQuests ??= GetPlayerRewardQuestSnapshot(player);
                DQRewardQ existingQuest = FindPlayerQuestByIdentity(playerRewardQuests, questTemplate);
                if (existingQuest is AreaQuest)
                {
                    continue;
                }

                if (!questTemplate.CheckQuestQualification(npc, player))
                {
                    continue;
                }

                if (!TryReserveObjectiveAlert(player))
                {
                    return false;
                }

                ushort heading = player.GetHeading(npc);
                string msg = $"Nearby Quest Objective: {conDifference.ToString().ToLower()} {npc.Name} - to the {EchoService.Instance.GetDirectionFromHeading(heading)}.";
                player.Out.SendMessage(msg, eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
                SetObjectiveAlertCooldown(player, tempPropKey, now);
                return true;
            }

            return false;
        }

        private static DQRewardQ[] GetPlayerRewardQuestSnapshot(BTPlayer player)
        {
            return player.QuestList.Keys.OfType<DQRewardQ>().ToArray();
        }

        private static DQRewardQ FindPlayerQuestByIdentity(DQRewardQ[] playerRewardQuests, DQRewardQ questTemplate)
        {
            if (playerRewardQuests == null || playerRewardQuests.Length == 0)
            {
                return null;
            }

            foreach (DQRewardQ rewardQuest in playerRewardQuests)
            {
                if (DQRewardQ.IsSameQuestIdentity(rewardQuest, questTemplate))
                {
                    return rewardQuest;
                }
            }

            return null;
        }

        private static bool CanNpcSendObjectiveRumor(GameNPC npc, BTPlayer player)
        {
            if (player == null
                || npc == null
                || npc is EchoCampNPC
                || npc.Brain is not StandardMobBrain
                || npc.Brain is ControlledMobBrain
                || npc.Realm == eRealm.None
                || npc.Level <= 0
                || npc.Name == "horse"
                || player.Realm != npc.Realm
                || !npc.IsVisibleTo(player)
                || npc is GameKeepGuard)
            {
                return false;
            }

            GameNPC.eFlags flags = npc.Flags;
            return (flags & GameNPC.eFlags.INVISIBLETOPLAYERS) == 0
                && (flags & GameNPC.eFlags.DONTSHOWNAME) == 0;
        }

        private static bool TrySendGeneratedObjectiveRumor(BTPlayer player, GameNPC npc)
        {
            if (!CanScanObjectiveAlerts(player) || IsObjectiveAlertGlobalCooldownActive(player) || !CanNpcSendObjectiveRumor(npc, player))
            {
                return false;
            }

            ushort zoneId = player.CurrentZone.ID;
            DQRewardQ[] activeQuests = GetActiveGeneratedZoneQuests(zoneId);
            if (activeQuests.Length == 0)
            {
                return false;
            }

            return TrySendNpcRumor(npc, player, activeQuests, zoneId);
        }

        private static bool TrySendNpcRumor(GameNPC npc, BTPlayer player, DQRewardQ[] activeQuests, ushort zoneId)
        {
            long now = GameLoop.GameLoopTime;
            for (int i = 0; i < activeQuests.Length; i++)
            {
                DQRewardQ quest = activeQuests[i];
                if (quest == null || !quest.IsActive || quest is not AreaQuest)
                {
                    continue;
                }

                GameNPC questObjective = FindQuestObjectiveForZone(quest, zoneId);
                if (questObjective == null)
                {
                    continue;
                }

                string tempPropKey = $"last_quest_alert_{questObjective.Name}";
                if (IsObjectiveAlertCooldownActive(player, tempPropKey, ObjectiveRumorCooldownMilliseconds, now))
                {
                    continue;
                }

                if (!quest.CheckQuestQualification(npc, player))
                {
                    continue;
                }

                ConColor conDifference = ConLevels.GetConColor(player.GetCharacterConLevel(questObjective));
                if (conDifference <= ConColor.GREEN || conDifference >= ConColor.PURPLE)
                {
                    continue;
                }

                if (questObjective.LocalTownController == null)
                {
                    questObjective.LocalTownController = QuestGenTimer.FindNearestTownInfluenceController(questObjective.CurrentRegionID, questObjective.X, questObjective.Y, questObjective.Z);
                }

                if (questObjective.LocalTownController == null)
                {
                    continue;
                }

                if (!TryReserveObjectiveAlert(player))
                {
                    return false;
                }

                ushort heading = questObjective.LocalTownController.GetHeading(questObjective);
                bool shouldYell = !npc.IsWithinRadius(player, ObjectiveRumorYellDistance);
                string msg = BuildQuestObjectiveRumorMessage(player, npc, questObjective, conDifference, heading, shouldYell);
                player.Out.SendMessage(msg, eChatType.CT_Say, eChatLoc.CL_ChatWindow);
                SetObjectiveAlertCooldown(player, tempPropKey, now);
                return true;
            }

            return false;
        }

        private static GameNPC FindQuestObjectiveForZone(DQRewardQ quest, ushort zoneId)
        {
            GameNPC fallback = null;
            foreach (GameNPC questNpc in quest.NPCsPartOf)
            {
                if (questNpc == null)
                {
                    continue;
                }

                fallback ??= questNpc;
                if (questNpc.CurrentZone != null && questNpc.CurrentZone.ID == zoneId)
                {
                    return questNpc;
                }
            }

            return fallback;
        }

        private static readonly string[] QuestObjectiveRumorTemplates =
        {
            "{0} says, \"Greetings, {1}, I have heard faint rumours there is a quest objective to kill {2} {3} {4} of {5}. If you are looking for adventure, perhaps you should look around.\"",
            "{0} says, \"Well met, {1}. Word is spreading about {2} {3} lurking {4} of {5}. If you seek adventure, that may be worth your time.\"",
            "{0} says, \"Hail, {1}. I've heard talk of {2} {3} troubling folk {4} of {5}. There may be coin and glory in dealing with them.\"",
            "{0} says, \"Greetings, {1}. Travelers whisper of {2} {3} roaming {4} of {5}. If you have the stomach for it, you may find what you seek there.\"",
            "{0} says, \"Ah, {1}, a rumor reached me of {2} {3} sighted {4} of {5}. Sounds like the sort of trouble an adventurer handles.\"",
            "{0} says, \"Good day, {1}. I have heard that {2} {3} have been seen {4} of {5}. If you mean to prove yourself, you could start there.\"",
            "{0} says, \"Greetings, {1}. Some say there is work to be done with {2} {3} found {4} of {5}. It may be the opportunity you are after.\"",
            "{0} says, \"Listen well, {1}. I have heard reports of {2} {3} gathering {4} of {5}. Someone should put an end to it.\"",
            "{0} says, \"{1}, if rumors are true, {2} {3} can be found {4} of {5}. That sounds close enough for an enterprising soul to investigate.\"",
            "{0} says, \"A whisper for you, {1}: {2} {3} have drawn attention {4} of {5}. If adventure calls, follow that trail.\"",
            "{0} says, \"I heard from passersby, {1}, that {2} {3} were spotted {4} of {5}. You might find purpose in that direction.\"",
            "{0} says, \"Take this as tavern talk, {1}, but folk are speaking of {2} {3} somewhere {4} of {5}. If you are hunting excitement, start there.\"",
            "{0} says, \"Mind this rumor, {1}: people have been muttering about {2} {3} wandering {4} of {5}. You may find your next task there.\"",
            "{0} says, \"{1}, I've heard uneasy stories of {2} {3} keeping to the lands {4} of {5}. If you're seeking a worthy fight, look that way.\"",
            "{0} says, \"There is talk in the streets, {1}, of {2} {3} making a nuisance of themselves {4} of {5}. Perhaps you should investigate.\"",
            "{0} says, \"I would not ignore this, {1}. Rumor says {2} {3} have been causing trouble {4} of {5}. That sounds like adventurer's work to me.\"",
            "{0} says, \"Hear me, {1}. More than one traveler has mentioned {2} {3} lingering {4} of {5}. There may be danger, and reward, in that direction.\"",
            "{0} says, \"A few locals were speaking of {2} {3} not far {4} of {5}, {1}. If you're in search of a cause, that may serve.\"",
            "{0} says, \"{1}, I keep hearing the same tale: {2} {3} somewhere {4} of {5}. Repeated rumors usually mean there is truth in them.\"",
            "{0} says, \"If you care for gossip with teeth, {1}, folk claim {2} {3} have turned up {4} of {5}. You could do worse than follow that lead.\""
        };

        static string BuildQuestObjectiveRumorMessage(GamePlayer player, GameNPC npc, GameNPC questObjective, ConColor conDifference, ushort heading, bool shouldYell)
        {
            string direction = EchoService.Instance.GetDirectionFromHeading(heading).ToLower();
            string objectiveName = questObjective.IsNamed ? questObjective.Name : $"{questObjective.Name}s";
            string conColor = conDifference.ToString().ToLower();
            string template = QuestObjectiveRumorTemplates[Util.Random(0, QuestObjectiveRumorTemplates.Length - 1)];
            string message = string.Format(template, npc.Name, player.Name, conColor, objectiveName, direction, questObjective.LocalTownController.Name);

            if (shouldYell)
            {
                message = message.Replace($"{npc.Name} says,", $"{npc.Name} yells,");
            }

            return message;
        }
    }
}
