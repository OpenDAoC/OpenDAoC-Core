using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using Blackthorn.GS.QuestDirector;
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
        // Per-zone timing is only worth a log line when a zone is slow.
        private const long SlowZoneLogMs = 100;

        private const string CreatorName = "ZoneTaskGen";
        private static readonly string[] CreatorNames = { CreatorName, "ZoneQuestGen" };
        private const int MinQuestCountPerZone = 17;
        private const int MaxAreaQuestsPerZone = 10;
        private const int MaxNpcQuestsPerZone = 10;
        private const int GeneratedQuestMinLevelOffset = 3;
        private const int GeneratedQuestMaxLevelOffset = 4;
        private const int AreaQuestMinLevelOffset = 8;
        private const int AreaQuestMaxLevelOffset = 10;

        // Multi-step arcs. Below MultiStepMinLevel a task stays a single objective, which keeps
        // the early-game tasks quick to turn over while higher levels get a real chain.
        private const int MultiStepMinLevel = 10;
        private const int ThreeStepMinLevel = 30;
        private const int MaxStepsPerQuest = 3;

        // Kill goals match by mob name, so a camp's spawn count is the population a player can
        // actually farm. Level alone used to set the count, which asked small camps for more kills
        // than existed and turned the task into a respawn-timer grind. Cap at this many clears.
        private const int MaxKillsPerSpawn = 2;

        // Design rule: no task step asks for more than this many kills of one mob.
        private const int MaxKillsPerStep = 20;

        // Extra stages are drawn from mobs within this many levels of the anchor objective so a
        // chain never spikes past the level band the quest is gated to.
        private const int AdditionalStepLevelBand = 3;

        // Regeneration attempts when a generated title is already in use. Bounded because each
        // attempt is a fresh API call; exhausting it falls through to deterministic titles.
        private const int MaxUniqueNameAttempts = 3;
        private const long FailedZoneRetryDelayMs = 30 * 60 * 1000;
        private const string ObjectiveHintCooldownPropertyPrefix = "ZoneTaskGen.ObjectiveHintCooldownUntil_";
        private const long ObjectiveHintCooldownMs = 30 * 1000;

        private static int _isRunning;
        private static readonly ConcurrentDictionary<ushort, byte> _zoneGenerationInFlight = new();
        private static readonly ConcurrentDictionary<ushort, ZoneQuestIndexEntry> _questsByZone = new();
        private static readonly Dictionary<ushort, long> _zoneGenerationRetryAfter = new();
        private static HashSet<string> _assignedQuestGiverInternalIds = new(StringComparer.OrdinalIgnoreCase);

        public static void Tick()
        {
            if (!DOL.GS.ServerProperties.Properties.ENABLE_DYNAMIC_QUEST_GEN)
            {
                return;
            }

            if (!GameObject.IsDataQuestCacheInitialized)
            {
                log.Debug("ZoneTaskGen skipped tick because the data quest cache is still loading.");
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

                    if (IsZoneGenerationDeferred(zone.ID, Environment.TickCount64))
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
                        ZoneQuestQuota quota = GetQuestQuotaForZone(zone);
                        int activeAreaQuests = CountActiveGeneratedZoneQuests(zone.ID, areaQuests: true);
                        int activeNpcQuests = CountActiveGeneratedZoneQuests(zone.ID, areaQuests: false);

                        bool needsArea = activeAreaQuests < quota.AreaQuests;
                        bool needsNpc = activeNpcQuests < quota.NpcQuests;
                        if (!needsArea && !needsNpc)
                        {
                            continue;
                        }

                        ZoneTargetPool targetPool = BuildZoneTargetPool(zone);
                        if (!targetPool.HasAnyTargets)
                        {
                            DeferZoneGeneration(zone, "no eligible quest targets");
                            continue;
                        }

                        // Keep the 40/60 split while both types have room, but only ever roll for a
                        // type that is actually under quota.
                        bool preferArea = needsArea && (!needsNpc || Util.Chance(40));

                        bool created = await TryGenerateQuestOfType(zone, targetPool, preferArea);
                        bool createdArea = created && preferArea;

                        // A failed attempt used to burn the whole tick for this zone, which quietly
                        // starved whichever type failed more often. Fall through to the other type instead.
                        if (!created && needsArea && needsNpc)
                        {
                            created = await TryGenerateQuestOfType(zone, targetPool, !preferArea);
                            createdArea = created && !preferArea;
                        }

                        if (created)
                        {
                            _zoneGenerationRetryAfter.Remove(zone.ID);
                            questsCreated++;
                            log.Info($"ZoneTaskGen created {(createdArea ? "area" : "NPC")} task in zone {zone.Description} ({zone.ID}) " +
                                $"[area {activeAreaQuests + (createdArea ? 1 : 0)}/{quota.AreaQuests}, npc {activeNpcQuests + (createdArea ? 0 : 1)}/{quota.NpcQuests}]");
                        }
                        else
                        {
                            DeferZoneGeneration(zone, "all required quest types failed to generate");
                        }
                    }
                    catch (Exception ex)
                    {
                        DeferZoneGeneration(zone, "generation threw an exception");
                        log.Error($"ZoneTaskGen failed in zone {zone?.Description} ({zone?.ID}): {ex.Message}", ex);
                    }
                    finally
                    {
                        zoneSw.Stop();
                        if (zoneSw.ElapsedMilliseconds >= SlowZoneLogMs)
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

        private static bool IsZoneGenerationDeferred(ushort zoneId, long nowMs)
        {
            if (!_zoneGenerationRetryAfter.TryGetValue(zoneId, out long retryAfterMs))
            {
                return false;
            }

            if (nowMs < retryAfterMs)
            {
                return true;
            }

            _zoneGenerationRetryAfter.Remove(zoneId);
            return false;
        }

        private static void DeferZoneGeneration(Zone zone, string reason)
        {
            if (zone == null)
            {
                return;
            }

            _zoneGenerationRetryAfter[zone.ID] = Environment.TickCount64 + FailedZoneRetryDelayMs;
            if (log.IsDebugEnabled)
            {
                log.Debug($"ZoneTaskGen deferring zone {zone.Description} ({zone.ID}) for 30 minutes: {reason}.");
            }
        }

        /// <summary>
        /// Per-zone cap, tracked separately per task type so a type that fails to generate
        /// cannot eat into the other type's budget.
        /// </summary>
        private readonly record struct ZoneQuestQuota(int AreaQuests, int NpcQuests)
        {
            public int Total => AreaQuests + NpcQuests;
        }

        private static ZoneQuestQuota GetQuestQuotaForZone(Zone zone)
        {
            if (zone.IsDungeon)
            {
                return new ZoneQuestQuota(4, 4);
            }
            if (zone.ID == 200) //lough derg needs extra) 
            {
                return new ZoneQuestQuota(MaxAreaQuestsPerZone * 3, MaxNpcQuestsPerZone * 3);

            }
            return new ZoneQuestQuota(MaxAreaQuestsPerZone, MaxNpcQuestsPerZone);
        }

        private static async Task<bool> TryGenerateQuestOfType(Zone zone, ZoneTargetPool targetPool, bool areaQuest)
        {
            var questSw = Stopwatch.StartNew();
            bool created = areaQuest
                ? await TryGenerateAreaQuest(zone, targetPool)
                : await TryGenerateNpcQuest(zone, targetPool);
            questSw.Stop();

            if (created)
            {
                log.Debug($"ZoneTaskGen {(areaQuest ? "area" : "NPC")} task generated in {questSw.ElapsedMilliseconds}ms for zone {zone.Description} ({zone.ID})");
            }

            return created;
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

        /// <summary>
        /// A zone's generated tasks, split by type so quota checks are a straight count lookup.
        /// Immutable: mutations publish a replacement entry, so readers never see a torn state.
        /// </summary>
        private sealed class ZoneQuestIndexEntry
        {
            public static readonly ZoneQuestIndexEntry Empty = new(Array.Empty<RewardQuestTemplate>(), Array.Empty<RewardQuestTemplate>());

            public ZoneQuestIndexEntry(RewardQuestTemplate[] areaQuests, RewardQuestTemplate[] npcQuests)
            {
                AreaQuests = areaQuests ?? Array.Empty<RewardQuestTemplate>();
                NpcQuests = npcQuests ?? Array.Empty<RewardQuestTemplate>();

                All = new RewardQuestTemplate[AreaQuests.Length + NpcQuests.Length];
                Array.Copy(AreaQuests, All, AreaQuests.Length);
                Array.Copy(NpcQuests, 0, All, AreaQuests.Length, NpcQuests.Length);
            }

            public RewardQuestTemplate[] AreaQuests { get; }
            public RewardQuestTemplate[] NpcQuests { get; }
            public RewardQuestTemplate[] All { get; }

            public int AreaQuestCount => AreaQuests.Length;
            public int NpcQuestCount => NpcQuests.Length;
            public int TotalCount => All.Length;

            public bool Contains(int questId)
            {
                for (int i = 0; i < All.Length; i++)
                {
                    if (All[i]?.ID == questId)
                    {
                        return true;
                    }
                }

                return false;
            }

            public ZoneQuestIndexEntry Add(RewardQuestTemplate quest, bool isAreaQuest)
            {
                RewardQuestTemplate[] bucket = isAreaQuest ? AreaQuests : NpcQuests;
                RewardQuestTemplate[] updated = new RewardQuestTemplate[bucket.Length + 1];
                Array.Copy(bucket, updated, bucket.Length);
                updated[bucket.Length] = quest;

                return isAreaQuest
                    ? new ZoneQuestIndexEntry(updated, NpcQuests)
                    : new ZoneQuestIndexEntry(AreaQuests, updated);
            }
        }

        private static ZoneQuestIndexEntry GetZoneQuestIndexEntry(ushort zoneId)
        {
            return _questsByZone.TryGetValue(zoneId, out ZoneQuestIndexEntry entry) && entry != null
                ? entry
                : ZoneQuestIndexEntry.Empty;
        }

        private static int CountActiveGeneratedZoneQuests(ushort zoneId)
        {
            return GetZoneQuestIndexEntry(zoneId).TotalCount;
        }

        private static int CountActiveGeneratedZoneQuests(ushort zoneId, bool areaQuests)
        {
            ZoneQuestIndexEntry entry = GetZoneQuestIndexEntry(zoneId);
            return areaQuests ? entry.AreaQuestCount : entry.NpcQuestCount;
        }

        public static RewardQuestTemplate[] GetActiveGeneratedZoneQuests(ushort zoneId)
        {
            return GetZoneQuestIndexEntry(zoneId).All;
        }

        private static void ReconcileZoneQuestIndex()
        {
            Dictionary<ushort, (List<RewardQuestTemplate> Area, List<RewardQuestTemplate> Npc)> activeQuestsByZone = new();
            HashSet<string> assignedQuestGiverInternalIds = new(StringComparer.OrdinalIgnoreCase);
            foreach (RewardQuestTemplate questTemplate in GameObject.DataQuestCache)
            {
                RewardQuestTemplate quest = questTemplate;
                AddAssignedQuestGivers(quest, assignedQuestGiverInternalIds);

                if (!IsActiveGeneratedZoneQuest(quest))
                {
                    continue;
                }

                if (!TryGetQuestZoneId(quest, out ushort zoneId))
                {
                    continue;
                }

                if (!activeQuestsByZone.TryGetValue(zoneId, out var zoneQuests))
                {
                    zoneQuests = (new List<RewardQuestTemplate>(), new List<RewardQuestTemplate>());
                    activeQuestsByZone[zoneId] = zoneQuests;
                }
                if (GetQuests.IsAreaQuest(quest))
                {
                    zoneQuests.Area.Add(quest);
                }
                else
                {
                    zoneQuests.Npc.Add(quest);
                }
            }

            foreach (KeyValuePair<ushort, (List<RewardQuestTemplate> Area, List<RewardQuestTemplate> Npc)> pair in activeQuestsByZone)
            {
                _questsByZone[pair.Key] = new ZoneQuestIndexEntry(pair.Value.Area.ToArray(), pair.Value.Npc.ToArray());
            }

            foreach (ushort staleZoneId in _questsByZone.Keys)
            {
                if (!activeQuestsByZone.ContainsKey(staleZoneId))
                {
                    _questsByZone.TryRemove(staleZoneId, out _);
                }
            }

            _assignedQuestGiverInternalIds = assignedQuestGiverInternalIds;
        }

        private static void AddAssignedQuestGivers(RewardQuestTemplate quest, HashSet<string> assignedInternalIds)
        {
            if (quest == null || !quest.IsActive || assignedInternalIds == null)
            {
                return;
            }

            if (quest.Givers != null)
            {
                for (int i = 0; i < quest.Givers.Count; i++)
                {
                    if (quest.Givers[i] is GameNPC giver && !string.IsNullOrWhiteSpace(giver.InternalID))
                    {
                        assignedInternalIds.Add(giver.InternalID);
                    }
                }
            }

            if (!BTUtils.TryGetStartCriteriaValue(quest.StartCriteria, "InternalID", out object internalIdValue))
            {
                return;
            }

            string internalIds = internalIdValue?.ToString();
            if (string.IsNullOrWhiteSpace(internalIds))
            {
                return;
            }

            int separatorIndex = internalIds.IndexOf(',');
            if (separatorIndex < 0)
            {
                assignedInternalIds.Add(internalIds.Trim());
                return;
            }

            int startIndex = 0;
            while (startIndex < internalIds.Length)
            {
                separatorIndex = internalIds.IndexOf(',', startIndex);
                int length = separatorIndex < 0 ? internalIds.Length - startIndex : separatorIndex - startIndex;
                if (length > 0)
                {
                    string internalId = internalIds.Substring(startIndex, length).Trim();
                    if (internalId.Length > 0)
                    {
                        assignedInternalIds.Add(internalId);
                    }
                }

                if (separatorIndex < 0)
                {
                    break;
                }

                startIndex = separatorIndex + 1;
            }
        }

        private static void AddQuestToZoneCache(ushort zoneId, RewardQuestTemplate quest)
        {
            if (!IsActiveGeneratedZoneQuest(quest))
            {
                return;
            }

            bool isAreaQuest = GetQuests.IsAreaQuest(quest);

            _questsByZone.AddOrUpdate(
                zoneId,
                _ => ZoneQuestIndexEntry.Empty.Add(quest, isAreaQuest),
                (_, existing) =>
                {
                    if (existing.Contains(quest.ID) || !IsActiveGeneratedZoneQuest(quest))
                    {
                        return existing;
                    }

                    return existing.Add(quest, isAreaQuest);
                });
        }

        private static bool IsActiveGeneratedZoneQuest(RewardQuestTemplate quest)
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

        /// <summary>
        /// Recommended levels already taken in this zone, per task type. Area and NPC tasks keep
        /// separate sets so an area task at a given level does not block an NPC task at that level.
        /// </summary>
        private static HashSet<int> GetActiveRecommendedLevelsForZone(ushort zoneId, bool areaQuests)
        {
            ZoneQuestIndexEntry entry = GetZoneQuestIndexEntry(zoneId);
            RewardQuestTemplate[] quests = areaQuests ? entry.AreaQuests : entry.NpcQuests;
            HashSet<int> levels = new();

            for (int i = 0; i < quests.Length; i++)
            {
                RewardQuestTemplate quest = quests[i];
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

        private static bool TryGetQuestZoneId(RewardQuestTemplate quest, out ushort zoneId)
        {
            zoneId = 0;
            if (!TryGetQuestMetadata(quest, out QuestMetadata metadata))
            {
                return false;
            }

            if (IsValidZoneId(metadata.ZoneID))
            {
                zoneId = (ushort)metadata.ZoneID;
                return true;
            }

            return false;
        }

        public static bool IsValidZoneId(int zoneId)
        {
            // Zone 0 is Camelot Hills. Absence is represented by failed metadata lookup,
            // not by reserving a valid ushort zone ID as a sentinel.
            return zoneId >= ushort.MinValue && zoneId <= ushort.MaxValue;
        }

        private static bool TryGetQuestMetadata(RewardQuestTemplate quest, out QuestMetadata metadata)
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
            if (npc == null || npc.CurrentZone == null || !IsValidZoneId(npc.CurrentZone.ID) || npc.Realm != eRealm.None || string.IsNullOrWhiteSpace(npc.Name))
            {
                return false;
            }
            if (!string.Equals(npc.ClassType, typeof(GameNPC).FullName, StringComparison.Ordinal))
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
            if (!npc.QuestTemplatesTargetingNpc.IsEmpty)
            {
                foreach (var qq in npc.QuestTemplatesTargetingNpc)
                {
                    if (qq.IsActive) return false;
                }
            }

            return true;
        }

        private static async Task<bool> TryGenerateAreaQuest(Zone zone, ZoneTargetPool pool)
        {
            // Area tasks have no giver NPC to anchor a conversation, so talk stages are excluded.
            HashSet<int> usedLevels = GetActiveRecommendedLevelsForZone(zone?.ID ?? 0, areaQuests: true);
            // AreaQuest is a single-objective task. NPC tasks may use the multi-step plan,
            // but AreaQuest's area-wide completion flow must always have exactly one step.
            ZoneQuestPlan plan = BuildObjectivePlan(pool, usedLevels, maxSteps: 1);
            if (plan == null || plan.StageCount == 0)
            {
                return false;
            }

            ZoneQuestObjective anchor = plan.Anchor;
            RaiseKillsToMinimumUnits(plan, null, ResolveQuestRealm(zone, anchor.Target), isAreaQuest: true);

            /*
            InvisibleQuestStarterNPC areaStarter = CreateInvisibleAreaStarter(objective.Target);
            if (areaStarter == null)
            {
                return false;
            }*/

            string giverNameToUse = "scouts";
            var nearestTown = QuestGenTimer.FindNearestTownInfluenceController(
                                anchor.Target.CurrentRegionID, anchor.Target.X, anchor.Target.Y, anchor.Target.Z);

            if (nearestTown != null)
            {
                giverNameToUse = $"the people of {nearestTown.Name}";
            } else
            {
                giverNameToUse = $"the spirits of {anchor.Target.CurrentZone.Description}";
            }

            ZoneQuestNarrative narrative = await BuildNarrative(
                plan: plan,
                fallbackName: anchor.IsNamed ? "Named Hunt" : "Camp Purge",
                // Area tasks are given collectively ("the people of X"), so first person plural.
                fallbackStory: anchor.IsNamed
                    ? $"We have lost too many to {anchor.DisplayName}. It still stalks {zone.Description}, and we need it put down."
                    : $"We cannot work these lands while a {anchor.DisplayName} camp sits in {zone.Description}. Thin them out for us.",
                giverName: giverNameToUse,
                zoneName: zone.Description,
                raceName: "adventurer");

            if (narrative == null)
            {
                return false;
            }

            return PersistQuest(
                zone: zone,
                questGiver: anchor.Target,
                plan: plan,
                narrative: narrative,
                isAreaQuest: true);
        }

        private static async Task<bool> TryGenerateNpcQuest(Zone zone, ZoneTargetPool pool)
        {
            HashSet<int> usedLevels = GetActiveRecommendedLevelsForZone(zone?.ID ?? 0, areaQuests: false);
            ZoneQuestPlan plan = BuildObjectivePlan(pool, usedLevels);
            if (plan == null || plan.StageCount == 0)
            {
                //log.Info($"ZoneTaskGen - TryGenerateNpcQuest failed objective find {zone.Description}... {string.Join(',', usedLevels)}");
                return false;
            }

            ZoneQuestObjective anchor = plan.Anchor;
            GameNPC giver = FindClosestQuestGiverWithoutQuests(zone, anchor.Target);
            if (giver == null)
            {
                //log.Info($"ZoneTaskGen - TryGenerateNpcQuest failed giver find in {zone.Description} - {anchor.Target?.Name} (dungeon={zone.IsDungeon})");
                return false;
            }

            // Before the narrative, so its step text names the final counts.
            RaiseKillsToMinimumUnits(plan, giver, ResolveQuestRealm(zone, anchor.Target), isAreaQuest: false);

            //log.Info($"ZoneTaskGen - TryGenerateNpcQuest building narrative in {zone.Description} - {anchor.Target?.Name}");
            ZoneQuestNarrative narrative = await BuildNarrative(
                plan: plan,
                fallbackName: anchor.IsNamed ? "Wanted Enemy" : "Camp Cleanup",
                // First person: this is the giver speaking to the player, not narration about them.
                fallbackStory: anchor.IsNamed
                    ? $"I need {anchor.DisplayName} dealt with. It has been preying on us here in {zone.Description}, and I cannot face it myself."
                    : $"I need help. A {anchor.DisplayName} camp has taken hold here in {zone.Description}, and we cannot hold them off alone.",
                giverName: giver.Name,
                zoneName: zone.Description,
                raceName: ((eRace)giver.Race).ToString());

            if (narrative == null)
            {
                return false;
            }

            return PersistQuest(
                zone: zone,
                questGiver: giver,
                plan: plan,
                narrative: narrative,
                isAreaQuest: false);
        }

        private static ZoneQuestObjective SelectObjective(ZoneTargetPool pool, HashSet<int> usedLevels)
        {
            if (pool == null || !pool.HasAnyTargets)
            {
                log.Info($"No pool, or no targets");
                return null;
            }

            usedLevels ??= new HashSet<int>();

            List<ZoneQuestObjective> campObjectives = pool.CampGroups
                .Select(camp =>
                {
                    GameNPC target = camp.FirstOrDefault();
                    if (target == null)
                    {
                        //log.Info($"No camp");
                        return null;
                    }

                    int killCount = GetKillCountForTarget(target, isNamed: false, camp.Count());
                    return new ZoneQuestObjective(target, camp.Key, killCount, isNamed: false, camp.Count());
                })
                .Where(objective => objective != null && IsRecommendedLevelAllowed(objective.RecommendedLevel, usedLevels))
                .ToList();

            List<ZoneQuestObjective> namedObjectives = pool.NamedTargets
                .Select(named => named == null ? null : new ZoneQuestObjective(named, named.Name, 1, isNamed: true))
                .Where(objective => objective != null && IsRecommendedLevelAllowed(objective.RecommendedLevel, usedLevels))
                .ToList();

            bool canPickCamp = campObjectives.Count > 0;
            bool canPickNamed = namedObjectives.Count > 0;

            if (!canPickCamp && !canPickNamed)
            {
                //log.Info($"cant pickcamp, cant pick named poolCampGrps: {pool.CampGroups.Count}... poolNamedTargets: {pool.NamedTargets.Count}.. usedLevels: {string.Join(',', usedLevels)}");
                return null;
            }

            bool pickCamp = canPickCamp && (!canPickNamed || Util.Chance(80));
            if (pickCamp)
            {
                return campObjectives[Util.Random(0, campObjectives.Count - 1)];
            }

            return namedObjectives[Util.Random(0, namedObjectives.Count - 1)];
        }

        /// <summary>
        /// How many stages a task anchored at <paramref name="anchorLevel"/> should have.
        /// </summary>
        private static int GetStepCountForLevel(int anchorLevel)
        {
            if (anchorLevel < MultiStepMinLevel)
            {
                return 1;
            }

            return anchorLevel >= ThreeStepMinLevel ? MaxStepsPerQuest : 2;
        }

        /// <summary>
        /// Builds the ordered chain of objectives for one task. The anchor objective (selected the
        /// same way single-step tasks always were) sets the quest's level band; additional stages are
        /// drawn from nearby-level targets with distinct names.
        ///
        /// Ordering matters: for NPC tasks only the CurrentGoal is processed, so stages resolve
        /// strictly in order. Camp clears come first and any named target is placed last so the
        /// chain escalates instead of opening on the hardest fight.
        /// </summary>
        private static ZoneQuestPlan BuildObjectivePlan(ZoneTargetPool pool, HashSet<int> usedLevels, int maxSteps = int.MaxValue)
        {
            ZoneQuestObjective anchor = SelectObjective(pool, usedLevels);
            if (anchor == null)
            {
                return null;
            }

            List<ZoneQuestObjective> stages = new() { anchor };
            int desiredSteps = Math.Min(GetStepCountForLevel(anchor.RecommendedLevel), Math.Max(1, maxSteps));

            if (desiredSteps > 1)
            {
                using IEnumerator<ZoneQuestObjective> killCandidates =
                    EnumerateAdditionalObjectives(pool, anchor).GetEnumerator();

                while (stages.Count < desiredSteps)
                {
                    ZoneQuestObjective next = NextDistinctKillObjective(killCandidates, stages);
                    if (next == null)
                    {
                        break;
                    }

                    stages.Add(next);
                }
            }

            // Escalate: camps first, named last, and within each group easier levels first.
            // The anchor is carried separately because after this sort it is no longer stages[0],
            // and it is the anchor's level that was validated against the zone's level spacing.
            List<ZoneQuestObjective> ordered = stages
                .OrderBy(objective => objective.IsNamed ? 1 : 0)
                .ThenBy(objective => objective.RecommendedLevel)
                .ToList();

            return new ZoneQuestPlan(anchor, ordered);
        }

        private static ZoneQuestObjective NextDistinctKillObjective(IEnumerator<ZoneQuestObjective> candidates, List<ZoneQuestObjective> stages)
        {
            while (candidates.MoveNext())
            {
                ZoneQuestObjective candidate = candidates.Current;

                // Distinct mob names only: two stages against the same name would be
                // indistinguishable to the player and their kill triggers would overlap.
                if (stages.Any(existing => string.Equals(existing.DisplayName, candidate.DisplayName, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                return candidate;
            }

            return null;
        }


        /// <summary>
        /// Candidate follow-up stages near the anchor's level, camps before named targets.
        /// </summary>
        private static IEnumerable<ZoneQuestObjective> EnumerateAdditionalObjectives(ZoneTargetPool pool, ZoneQuestObjective anchor)
        {
            bool WithinBand(int level) => Math.Abs(level - anchor.RecommendedLevel) <= AdditionalStepLevelBand;

            List<ZoneQuestObjective> camps = new();
            foreach (IGrouping<string, GameNPC> camp in pool.CampGroups)
            {
                GameNPC target = camp.FirstOrDefault();
                if (target == null)
                {
                    continue;
                }

                var objective = new ZoneQuestObjective(target, camp.Key, GetKillCountForTarget(target, isNamed: false, camp.Count()), isNamed: false, camp.Count());
                if (WithinBand(objective.RecommendedLevel))
                {
                    camps.Add(objective);
                }
            }

            List<ZoneQuestObjective> named = new();
            foreach (GameNPC namedTarget in pool.NamedTargets)
            {
                if (namedTarget == null)
                {
                    continue;
                }

                var objective = new ZoneQuestObjective(namedTarget, namedTarget.Name, 1, isNamed: true);
                if (WithinBand(objective.RecommendedLevel))
                {
                    named.Add(objective);
                }
            }

            camps.Shuffle();
            named.Shuffle();

            foreach (ZoneQuestObjective objective in camps)
            {
                yield return objective;
            }

            // A named finisher is the payoff stage, so it is offered after the camp options.
            foreach (ZoneQuestObjective objective in named)
            {
                yield return objective;
            }
        }

        /// <summary>
        /// Kill count for one stage. <paramref name="spawnCount"/> is how many mobs in the zone carry
        /// the target's name; the level-derived count is capped against it so the goal stays farmable.
        /// </summary>
        private static int GetKillCountForTarget(GameNPC target, bool isNamed, int spawnCount)
        {
            if (isNamed)
            {
                return 1;
            }

            int level = target?.LevelToUse > 0 ? target.LevelToUse : target?.Level ?? 1;
            int killCount;
            if (level >= 61)
            {
                killCount = Util.Random(20, 24);
            }
            else if (level >= 51)
            {
                killCount = Util.Random(17, 20);
            }
            else if (level >= 41)
            {
                killCount = Util.Random(14, 16);
            }
            else
            {
                int minKillCount = 4 + Math.Max(0, (level - 1) / 10) * 2;
                int maxKillCount = minKillCount + 2;
                killCount = Util.Random(minKillCount, maxKillCount);
            }

            // A 4-spawn camp asked for 14-16 kills at level 41+, which is four full clears gated
            // behind respawns. Cap so the player never has to clear the camp more than
            // MaxKillsPerSpawn times over.
            int populationCap = Math.Max(1, spawnCount) * MaxKillsPerSpawn;
            return Math.Max(1, Math.Min(Math.Min(killCount, populationCap), MaxKillsPerStep));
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

            GameNPC closest = FindClosestQuestGiverInZone(zone, npc => npc.GetDistanceTo(target), eRealm.None, out _);
            if (closest != null)
            {
                return closest;
            }

            if (zone.IsDungeon)
            {
                // Dungeons carry no town NPCs of their own, so nothing in-zone ever qualifies.
                // Fall back to the closest eligible giver standing outside an entrance that leads here.
                return FindQuestGiverOutsideDungeon(zone);
            }

            return FindQuestGiverInNearestConnectedZone(zone, target);
        }

        private static GameNPC FindQuestGiverInNearestConnectedZone(Zone originZone, GameNPC target)
        {
            List<ZoneBounds> zoneBounds = WorldMgr.Zones.Values
                .Where(zone => zone != null)
                .Select(zone => new ZoneBounds(
                    zone.ID,
                    zone.ZoneRegion?.ID ?? 0,
                    zone.XOffset,
                    zone.YOffset,
                    zone.Width,
                    zone.Height,
                    zone.InGame))
                .ToList();

            foreach (IReadOnlyList<ushort> layer in BuildAdjacentZoneSearchLayers(originZone.ID, zoneBounds))
            {
                GameNPC bestGiver = null;
                double bestDistance = double.MaxValue;

                foreach (ushort zoneId in layer)
                {
                    Zone searchZone = WorldMgr.GetZone(zoneId);
                    GameNPC giver = FindClosestQuestGiverInZone(searchZone, npc => npc.GetDistanceTo(target), eRealm.None, out double distance);
                    if (giver != null && distance < bestDistance)
                    {
                        bestDistance = distance;
                        bestGiver = giver;
                    }
                }

                // Graph distance takes priority over straight-line distance: do not skip a usable
                // neighbouring zone for an NPC several zone crossings farther away.
                if (bestGiver != null)
                {
                    return bestGiver;
                }
            }

            return null;
        }

        internal readonly record struct ZoneBounds(
            ushort Id,
            ushort RegionId,
            int X,
            int Y,
            int Width,
            int Height,
            bool InGame = true);

        internal static IReadOnlyList<IReadOnlyList<ushort>> BuildAdjacentZoneSearchLayers(
            ushort originZoneId,
            IEnumerable<ZoneBounds> zones)
        {
            Dictionary<ushort, ZoneBounds> byId = zones?
                .Where(zone => zone.InGame && zone.Width > 0 && zone.Height > 0)
                .GroupBy(zone => zone.Id)
                .ToDictionary(group => group.Key, group => group.First())
                ?? new Dictionary<ushort, ZoneBounds>();

            if (!byId.TryGetValue(originZoneId, out ZoneBounds origin))
            {
                return Array.Empty<IReadOnlyList<ushort>>();
            }

            List<ZoneBounds> regionZones = byId.Values
                .Where(zone => zone.RegionId == origin.RegionId)
                .OrderBy(zone => zone.Id)
                .ToList();
            HashSet<ushort> visited = new() { originZoneId };
            List<ZoneBounds> frontier = new() { origin };
            List<IReadOnlyList<ushort>> layers = new();

            while (frontier.Count > 0)
            {
                List<ZoneBounds> next = regionZones
                    .Where(candidate => !visited.Contains(candidate.Id)
                        && frontier.Any(current => AreZonesAdjacent(current, candidate)))
                    .ToList();

                if (next.Count == 0)
                {
                    break;
                }

                foreach (ZoneBounds zone in next)
                {
                    visited.Add(zone.Id);
                }

                layers.Add(next.Select(zone => zone.Id).ToArray());
                frontier = next;
            }

            return layers;
        }

        private static bool AreZonesAdjacent(ZoneBounds first, ZoneBounds second)
        {
            long firstRight = (long)first.X + first.Width;
            long secondRight = (long)second.X + second.Width;
            long firstBottom = (long)first.Y + first.Height;
            long secondBottom = (long)second.Y + second.Height;

            bool sharesVerticalEdge = (firstRight == second.X || secondRight == first.X)
                && Math.Max(first.Y, second.Y) < Math.Min(firstBottom, secondBottom);
            bool sharesHorizontalEdge = (firstBottom == second.Y || secondBottom == first.Y)
                && Math.Max(first.X, second.X) < Math.Min(firstRight, secondRight);

            return sharesVerticalEdge || sharesHorizontalEdge;
        }

        private static GameNPC FindClosestQuestGiverInZone(Zone zone, Func<GameNPC, double> distanceTo, eRealm requiredRealm, out double bestDistance)
        {
            bestDistance = double.MaxValue;
            if (zone == null)
            {
                return null;
            }

            // A generated task must be discoverable by name in the world. If the same name is
            // used by another NPC, binding the task to one internal ID makes the quest appear
            // randomly missing depending on which duplicate the player interacts with.
            List<GameNPC> candidates = NpcMgr.GetNPCOfZoneID(zone.ID)
                .Where(IsTownQuestStarterCandidate)
                .Where(npc => !string.IsNullOrWhiteSpace(npc.Name) && NpcMgr.HasUniqueName(npc.Name))
                .Where(npc => requiredRealm == eRealm.None || npc.Realm == requiredRealm)
                .Where(EnsureNpcHasInternalId)
                .ToList();

            if (candidates.Count == 0)
            {
                return null;
            }

            GameNPC closest = null;

            foreach (GameNPC candidate in candidates)
            {
                if (!HasNoExistingQuestAssignments(candidate))
                {
                    continue;
                }

                double distance = distanceTo(candidate);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    closest = candidate;
                }
            }

            return closest;
        }

        private static GameNPC FindQuestGiverOutsideDungeon(Zone dungeonZone)
        {
            ushort dungeonRegionId = dungeonZone?.ZoneRegion?.ID ?? 0;
            if (dungeonRegionId == 0)
            {
                return null;
            }

            eRealm realm = ResolveZoneGenerationRealm(dungeonZone);
            GameNPC bestGiver = null;
            double bestDistance = double.MaxValue;

            foreach (NPCArea_ZonePoint entrance in GetEntrancesLeadingToRegion(dungeonRegionId))
            {
                Point3D entrancePosition = new Point3D(entrance.X, entrance.Y, entrance.Z);
                Zone entranceZone = entrance.CurrentZone;

                // The entrance's own zone first, then the rest of its region if that turns up nothing.
                List<Zone> searchZones = new();
                if (entranceZone != null)
                {
                    searchZones.Add(entranceZone);
                }

                foreach (Zone regionZone in WorldMgr.Zones.Values)
                {
                    if (regionZone?.ZoneRegion?.ID == entrance.CurrentRegionID && regionZone.ID != entranceZone?.ID)
                    {
                        searchZones.Add(regionZone);
                    }
                }

                foreach (Zone searchZone in searchZones)
                {
                    GameNPC giver = FindClosestQuestGiverInZone(searchZone, npc => npc.GetDistanceTo(entrancePosition), realm, out double distance);
                    if (giver != null && distance < bestDistance)
                    {
                        bestDistance = distance;
                        bestGiver = giver;
                    }

                    if (bestGiver != null && searchZone == entranceZone)
                    {
                        break;
                    }
                }
            }

            return bestGiver;
        }

        /// <summary>
        /// Zone points sitting outside <paramref name="regionId"/> whose jump targets land inside it.
        /// </summary>
        private static IEnumerable<NPCArea_ZonePoint> GetEntrancesLeadingToRegion(ushort regionId)
        {
            foreach (NPCArea_ZonePoint zonePoint in NPCArea_ZonePoint.AllZonePoints.ToList())
            {
                if (zonePoint == null || zonePoint.CurrentRegionID == regionId)
                {
                    continue;
                }

                List<ZonePointTarget> targets = zonePoint.jumpToNPCs;
                if (targets == null)
                {
                    try
                    {
                        zonePoint.RelinkJumpTo();
                    }
                    catch (Exception ex)
                    {
                        log.Warn($"ZoneTaskGen failed to relink zone point {zonePoint.Name}: {ex.Message}");
                    }

                    targets = zonePoint.jumpToNPCs;
                }

                if (targets == null || !targets.Any(t => t != null && t.CurrentRegionID == regionId))
                {
                    continue;
                }

                yield return zonePoint;
            }
        }

        private static bool HasNoExistingQuestAssignments(GameNPC npc)
        {
            if (npc == null || string.IsNullOrWhiteSpace(npc.InternalID))
            {
                return false;
            }

            if (npc.ActiveRewardQuestTemplateCount > 0)
            {
                return false;
            }

            return !_assignedQuestGiverInternalIds.Contains(npc.InternalID);
        }

        private static bool IsTownQuestStarterCandidate(GameNPC npc)
        {
            if (QuestGenBase.IsKeepQuestGiver(npc) || QuestGenBase.IsDailyQuestGiver(npc))
            {
                return false;
            }

            if (npc == null
                || npc.Realm == eRealm.None
                || string.Equals(npc.PackageID, "i50EventStartUp", StringComparison.Ordinal))
            {
                return false;
            }

            if (npc is InvisibleQuestStarterNPC || npc is GameGuard || npc is GameTrainingDummy || npc is TeleportPoint || QuestGenBase.IsTimedSpawn(npc))
            {
                return false;
            }

            // Stable mounts and ambient scenery can otherwise pass the candidate checks and end up
            // handing out tasks. The other generators (QuestGenBase.IsQuestGiverOk, InFieldQuestGen)
            // already filter these by name.
            if (npc.Name.Contains("horse", StringComparison.OrdinalIgnoreCase)
                || npc.Name.StartsWith("ambient", StringComparison.OrdinalIgnoreCase))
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

        /// <summary>
        /// Produces the task's title, framing story, and per-stage objective text. Single-stage tasks
        /// keep the original one-shot narrative call; multi-stage tasks ask for the whole arc at once
        /// so later stages read as consequences of earlier ones. Any failure falls back to the
        /// deterministic text, and stage descriptions always fall back individually.
        ///
        /// Titles must be unique across all loaded quests, so a colliding title is regenerated a
        /// bounded number of times before falling through to contextual deterministic names.
        /// Returns null when no free title could be found, which aborts the generation rather than
        /// shipping yet another duplicate.
        /// </summary>
        private static async Task<ZoneQuestNarrative> BuildNarrative(
            ZoneQuestPlan plan,
            string fallbackName,
            string fallbackStory,
            string giverName,
            string zoneName,
            string raceName)
        {
            List<ZoneQuestObjective> stages = plan.Stages;
            string resultStory = Truncate(fallbackStory, 400);
            List<string> stepDescriptions = stages.Select(BuildDefaultStepDescription).ToList();
            string resultName = null;

            for (int attempt = 1; attempt <= MaxUniqueNameAttempts; attempt++)
            {
                GeneratedNarrative generated = await TryGenerateNarrative(stages, giverName, zoneName, raceName);
                if (generated == null)
                {
                    // Narratives are disabled or the call failed outright; retrying will not help.
                    break;
                }

                // Keep the newest usable story even if its title collides, so a title-only clash
                // does not cost us the prose as well.
                resultStory = ApplyGeneratedStory(generated.Story, resultStory, giverName);
                ApplyGeneratedStepDescriptions(generated.Steps, stages, stepDescriptions);

                string candidate = CleanGeneratedName(generated.Name);
                if (candidate == null)
                {
                    continue;
                }

                if (!QuestManager.DoesQuestExistWithName(candidate))
                {
                    resultName = candidate;
                    break;
                }

                log.Debug($"ZoneTaskGen discarded duplicate quest title '{candidate}' (attempt {attempt}/{MaxUniqueNameAttempts}).");
            }

            resultName ??= FindFreeFallbackName(fallbackName, stages[0], zoneName);
            if (resultName == null)
            {
                log.Debug($"ZoneTaskGen found no free title for a task in {zoneName}; skipping generation.");
                return null;
            }

            return new ZoneQuestNarrative(resultName, resultStory, stepDescriptions);
        }

        /// <summary>One narrative attempt. Returns null when the AI path is unavailable or failed.</summary>
        private static async Task<GeneratedNarrative> TryGenerateNarrative(
            List<ZoneQuestObjective> stages,
            string giverName,
            string zoneName,
            string raceName)
        {
            try
            {
                if (stages.Count == 1)
                {
                    ZoneQuestObjective only = stages[0];
                    QuestInfo generated = await QuestGenBase.GenerateQuestInfo(
                        giverName,
                        zoneName,
                        raceName,
                        only.DisplayName,
                        Math.Max(1, only.KillCount),
                        "kill",
                        only.Target,
                        maxStoryChars: 170);

                    return generated == null ? null : new GeneratedNarrative(generated.name, generated.story, null);
                }

                List<QuestGenBase.QuestArcObjective> arcObjectives = stages
                    .Select(objective => new QuestGenBase.QuestArcObjective
                    {
                        TargetName = objective.DisplayName,
                        Count = objective.KillCount,
                        IsNamed = objective.IsNamed,
                        ZoneName = objective.Target?.CurrentZone?.Description
                    })
                    .ToList();

                QuestGenBase.QuestArcInfo arc = await QuestGenBase.GenerateQuestArcInfo(
                    giverName,
                    zoneName,
                    raceName,
                    arcObjectives,
                    maxStoryChars: 300);

                return arc == null ? null : new GeneratedNarrative(arc.name, arc.story, arc.steps);
            }
            catch (Exception ex)
            {
                log.Warn($"ZoneTaskGen AI narrative fallback used: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Copies generated stage text over the defaults, but only when the model returned one line
        /// per stage; a partial list would silently mislabel objectives.
        /// </summary>
        private static void ApplyGeneratedStepDescriptions(List<string> generatedSteps, List<ZoneQuestObjective> stages, List<string> stepDescriptions)
        {
            if (generatedSteps == null || generatedSteps.Count != stages.Count)
            {
                if (stages.Count > 1)
                {
                    log.Debug($"ZoneTaskGen arc returned {generatedSteps?.Count ?? 0} stage descriptions for {stages.Count} stages; using defaults.");
                }

                return;
            }

            for (int i = 0; i < stages.Count; i++)
            {
                string described = generatedSteps[i];
                if (!string.IsNullOrWhiteSpace(described))
                {
                    stepDescriptions[i] = Truncate(described.Trim(), 240);
                }
            }
        }

        /// <summary>
        /// First deterministic title not already taken. Contextual rather than numbered, so a
        /// collision produces "Clear the vendo shaman" instead of "Camp Cleanup 2".
        /// </summary>
        private static string FindFreeFallbackName(string preferred, ZoneQuestObjective anchor, string zoneName)
        {
            foreach (string candidate in EnumerateFallbackNames(preferred, anchor, zoneName))
            {
                string cleaned = Truncate(candidate?.Trim(), 30)?.Trim();
                if (!string.IsNullOrWhiteSpace(cleaned) && !QuestManager.DoesQuestExistWithName(cleaned))
                {
                    return cleaned;
                }
            }

            return null;
        }

        private static IEnumerable<string> EnumerateFallbackNames(string preferred, ZoneQuestObjective anchor, string zoneName)
        {
            yield return preferred;

            string target = anchor.DisplayName;
            yield return anchor.IsNamed ? $"Hunt: {target}" : $"Clear the {target}";
            yield return anchor.IsNamed ? $"Bounty: {target}" : $"{target} Camp";
            yield return anchor.IsNamed ? $"{target}, {zoneName}" : $"{target} of {zoneName}";
        }

        private sealed class GeneratedNarrative
        {
            public GeneratedNarrative(string name, string story, List<string> steps)
            {
                Name = name;
                Story = story;
                Steps = steps;
            }

            public string Name { get; }
            public string Story { get; }
            public List<string> Steps { get; }
        }

        /// <summary>Cleaned, length-capped title, or null when the model returned nothing usable.</summary>
        private static string CleanGeneratedName(string generatedName)
        {
            if (string.IsNullOrWhiteSpace(generatedName))
            {
                return null;
            }

            string cleaned = CleanupGeneratedQuestName(generatedName.Trim());
            if (string.IsNullOrWhiteSpace(cleaned))
            {
                return null;
            }

            cleaned = Truncate(cleaned, 30)?.Trim();
            return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
        }

        private static string ApplyGeneratedStory(string generatedStory, string fallback, string speakerName)
        {
            if (string.IsNullOrWhiteSpace(generatedStory))
            {
                return fallback;
            }

            string story = generatedStory.Trim();
            return IsThirdPersonNarration(story, speakerName) ? fallback : Truncate(story, 400);
        }

        /// <summary>
        /// Quest stories are meant to be the giver speaking in first person. The model occasionally
        /// slips into narrating the giver instead ("Sydney needs your help..."), which reads wrong
        /// in the accept window. Opening with the speaker's own name is the reliable tell, so that
        /// case is rejected back to the deterministic first-person fallback.
        ///
        /// Only the opening is checked: a giver may legitimately mention their own name later, and
        /// collective givers ("the people of Braemar") must stay free to name their town.
        /// </summary>
        public static bool IsThirdPersonNarration(string story, string speakerName)
        {
            if (string.IsNullOrWhiteSpace(speakerName) || string.IsNullOrWhiteSpace(story))
            {
                return false;
            }

            // Collective giver labels are descriptive, not proper names, so they are never a tell.
            if (speakerName.Contains(' '))
            {
                return false;
            }

            return story.StartsWith(speakerName, StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildDefaultStepDescription(ZoneQuestObjective objective)
        {
            return objective.IsNamed
                ? $"Defeat {objective.DisplayName}."
                : $"Clear {objective.KillCount} {objective.DisplayName} from their camp.";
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
            ZoneQuestPlan plan,
            ZoneQuestNarrative narrative,
            bool isAreaQuest)
        {
            if (zone == null || questGiver == null || plan == null || plan.StageCount == 0 || narrative == null)
            {
                return false;
            }

            List<ZoneQuestObjective> stages = plan.Stages;
            ZoneQuestObjective anchor = plan.Anchor;
            if (anchor?.Target == null || stages.Any(objective => objective?.Target == null))
            {
                return false;
            }

            if (!EnsureNpcHasInternalId(questGiver))
            {
                return false;
            }

            // The anchor still sets the level band so the per-zone level spacing rules are unchanged
            // by chaining; extra stages are constrained to a nearby level band when they are chosen.
            int targetLevel = anchor.Target.LevelToUse > 0 ? anchor.Target.LevelToUse : anchor.Target.Level;
            int recommendedLevel = Math.Max(1, targetLevel);

            // Money scales with the whole chain, not just the anchor stage; experience is priced
            // below like Quest Director auto quests, from the kills and the travel between them.
            long rewardMoney = 0;
            foreach (ZoneQuestObjective objective in stages)
            {
                if (!isAreaQuest)
                {
                    int stageLevel = objective.Target.LevelToUse > 0 ? objective.Target.LevelToUse : objective.Target.Level;
                    rewardMoney += CalculateRewardMoney(stageLevel, objective.KillCount, objective.IsNamed);
                }
            }

            ushort questZoneId = anchor.Target.CurrentZone?.ID ?? zone.ID;

            HashSet<int> usedLevels = GetActiveRecommendedLevelsForZone(questZoneId, isAreaQuest);
            if (!IsRecommendedLevelAllowed(recommendedLevel, usedLevels))
            {
                log.Debug($"ZoneTaskGen skipped {(isAreaQuest ? "area" : "NPC")} task in zone {questZoneId} because recommended level {recommendedLevel} is already in use.");
                return false;
            }

            Zone questZone = WorldMgr.GetZone(questZoneId);
            eRealm questRealm = ResolveQuestRealm(zone, anchor.Target);
            if (questRealm == eRealm.None)
            {
                log.Warn($"ZoneTaskGen skipping task due to unresolved realm. zone={zone.Description} ({zone.ID}), region={zone.ZoneRegion?.ID}, target={anchor.Target?.Name}, targetRegion={anchor.Target?.CurrentRegionID}");
                return false;
            }

            QuestDirectorRewardCalculator.TaskPrice price = PriceTaskWork(questGiver, stages, recommendedLevel, questRealm, isAreaQuest);

            string startObjectJson = $"{{\"InternalID\": \"{questGiver.InternalID}\"}}";
            QuestMetadata metadata = new QuestMetadata
            {
                ZoneID = questZoneId,
                Realm = (byte)questRealm,
                GiverName = questGiver.Name,
                GiverZone = questGiver.CurrentZone?.Description ?? questZone?.Description ?? zone.Description,
                MobType = anchor.DisplayName,
                Tier = recommendedLevel,
                AutoUnits = Math.Round(price.Units, 2),
                AutoFightUnits = Math.Round(price.FightUnits, 2),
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
                // Mob kills' worth, for anything that still reads it; payouts use Metadata.AutoUnits.
                RewardForLevelXP = Math.Round(price.Units * QuestDirectorRewardCalculator.ExperiencePerUnit, 2),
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

            // Re-check immediately before the insert: the narrative call above is awaited for
            // seconds, and other generators can claim this title while it is in flight.
            if (QuestManager.DoesQuestExistWithName(dbQuest.Name))
            {
                log.Debug($"ZoneTaskGen skipped task in zone {questZoneId}: title '{dbQuest.Name}' was taken while generating.");
                return false;
            }

            GameServer.Database.AddObject(dbQuest);
            if (dbQuest.ID <= 0)
            {
                return false;
            }

            List<DbItemTemplate> optionalItemRewards = isAreaQuest
                ? new List<DbItemTemplate>()
                : BuildOptionalItemRewards(stages[stages.Count - 1].Target, recommendedLevel);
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

            // One kill goal per stage. Each goal carries its own trigger keyed to its own step ID, so
            // stages advance independently and, for NPC tasks, strictly in Index order.
            for (int stageIndex = 0; stageIndex < stages.Count; stageIndex++)
            {
                ZoneQuestObjective objective = stages[stageIndex];
                string description = stageIndex < narrative.StepDescriptions.Count
                    ? narrative.StepDescriptions[stageIndex]
                    : BuildDefaultStepDescription(objective);

                DBRewardQuestStep step = BuildKillStep(objective, description);
                step.QuestID = dbQuest.ID;
                step.DataQuestCode = dbQuest.UUID;
                step.Index = stageIndex + 1;
                GameServer.Database.AddObject(step);

                List<DBTriggerResult> triggerResults = new();
                DBTrigger trigger = BuildKillTrigger(objective, step);
                DBTriggerResult result = new DBTriggerResult
                {
                    ObjectId = Guid.NewGuid().ToString(),
                    TriggerID = trigger.ObjectId,
                    Type = ETriggerResult.AdvanceQuestStep.GetStringValue(),
                    Data = step.ID.ToString()
                };
                triggerResults.Add(result);

                step.TriggersJson = RewardQuestTemplate.SerializeStepTriggers(
                    step.ID,
                    new[] { (trigger, (IEnumerable<DBTriggerResult>)triggerResults) });
                step.Dirty = true;
                GameServer.Database.SaveObject(step);
            }


            bool refreshed = GameObject.RefreshQuest(dbQuest.ID);
            if (!refreshed)
            {
                log.Warn($"ZoneTaskGen could not refresh task {dbQuest.ID}");
                return false;
            }

            log.Info($"ZoneTaskGen persisted '{dbQuest.Name}' ({stages.Count} stage{(stages.Count == 1 ? "" : "s")}, recLevel {recommendedLevel}) in zone {questZoneId}: " +
                $"{string.Join(" -> ", stages.Select(s => s.IsNamed ? s.DisplayName : $"{s.KillCount}x {s.DisplayName}"))}; " +
                $"{price.FightUnits:0.##} fighting + {price.TravelUnits:0.##} travel ({price.TravelSeconds / 60:0.#} min){(price.Group ? ", group" : "")} = {price.Units:0.##} units, " +
                $"{QuestDirectorRewardCalculator.TaskExperience(price.Units, price.FightUnits, recommendedLevel, recommendedLevel):N0} xp at level {recommendedLevel}");

            RewardQuestTemplate loadedQuest = GameObject.DataQuestCache
				.FirstOrDefault(quest => quest != null && quest.ID == dbQuest.ID)
				;
            AddQuestToZoneCache(questZoneId, loadedQuest);
            _assignedQuestGiverInternalIds.Add(questGiver.InternalID);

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

        private static DBRewardQuestStep BuildKillStep(ZoneQuestObjective objective, string description)
        {
            GameNPC mapReference = objective.Target;
            Zone targetZone = mapReference?.CurrentZone;
            int xOffset = targetZone != null && mapReference != null ? mapReference.X - targetZone.XOffset : 0;
            int yOffset = targetZone != null && mapReference != null ? mapReference.Y - targetZone.YOffset : 0;
            int zoneId = targetZone?.ID ?? 0;

            if (string.IsNullOrWhiteSpace(description))
            {
                description = BuildDefaultStepDescription(objective);
            }

            return new DBRewardQuestStep
            {
                Description = description,
                StepType = (byte)DQRQuestGoal.GoalType.Kill,
                RepeatNo = (ushort)Math.Max(1, objective.KillCount),
                XOffset = xOffset,
                YOffset = yOffset,
                ZoneID = zoneId,
                TargetRegionID = objective.Target.CurrentRegionID,
                CollectItemTemplate = string.Empty
            };
        }

        private static DBTrigger BuildKillTrigger(ZoneQuestObjective objective, DBRewardQuestStep step)
        {
            return new DBTrigger
            {
                ObjectId = Guid.NewGuid().ToString(),
                OwnerType = "quest_step",
                OwnerID = step.ID.ToString(),
                Type = EPlayerAction.KillMob.GetStringValue(),
                Target = objective.Target.Name,
                CustomActionPredicate = $"args => args.Target.Name == \"{EscapePredicateString(objective.Target.Name)}\"",
                AllowAdd = true
            };
        }

        /// <summary>
        /// Moves camp kill counts until the task is worth <see cref="QuestDirectorRewardCalculator.MinUnitsPerLevel"/>
        /// to <see cref="QuestDirectorRewardCalculator.MaxUnitsPerLevel"/> units per level of its recommended
        /// level: up one kill at a time to the camp asked for the fewest (never past <see cref="MaxKillsPerSpawn"/>
        /// clears of a camp or <see cref="MaxKillsPerStep"/> kills in one step), or down one at a time from the
        /// camp asked for the most (never below 1). Named targets stay one kill. A task whose camps are too
        /// small to get there keeps the most they allow.
        /// </summary>
        private static void RaiseKillsToMinimumUnits(ZoneQuestPlan plan, GameNPC giver, eRealm realm, bool isAreaQuest)
        {
            if (plan?.Anchor?.Target == null || plan.StageCount == 0) return;
            int level = plan.Anchor.RecommendedLevel;
            double needed = QuestDirectorRewardCalculator.MinUnitsPerLevel * Math.Clamp(level, 1, 50);
            double most = QuestDirectorRewardCalculator.MaxUnitsPerLevel * Math.Clamp(level, 1, 50);
            QuestDirectorRewardCalculator.TaskPrice price = PriceTaskWork(giver, plan.Stages, level, realm, isAreaQuest);
            double units = price.Units;
            double multiplier = price.Group ? QuestDirectorRewardCalculator.GroupMultiplier : 1;
            List<ZoneQuestObjective> camps = plan.Stages.Where(stage => !stage.IsNamed && stage.Target != null).ToList();
            while (units < needed)
            {
                ZoneQuestObjective next = camps
                    .Where(camp => camp.KillCount < Math.Min(camp.SpawnCount * MaxKillsPerSpawn, MaxKillsPerStep))
                    .OrderBy(camp => camp.KillCount)
                    .FirstOrDefault();
                if (next == null) break;
                next.KillCount++;
                units += KillUnits(next.Target, level) * multiplier;
            }
            while (units > most)
            {
                ZoneQuestObjective next = camps
                    .Where(camp => camp.KillCount > 1)
                    .OrderByDescending(camp => camp.KillCount)
                    .FirstOrDefault();
                if (next == null) break;
                next.KillCount--;
                units -= KillUnits(next.Target, level) * multiplier;
            }
        }

        private static double KillUnits(GameNPC target, int level)
        {
            int targetLevel = target.LevelToUse > 0 ? target.LevelToUse : target.Level;
            return QuestDirectorRewardCalculator.LevelFactor(targetLevel, level);
        }

        /// <summary>
        /// The task's work as Quest Director auto quests count it: each stage's kills against the
        /// task's level, and the /travel time from the giver to the first camp and between camps
        /// (area tasks start at their first camp; tasks finish anywhere, so no walk back).
        /// </summary>
        private static QuestDirectorRewardCalculator.TaskPrice PriceTaskWork(GameNPC giver, List<ZoneQuestObjective> stages,
            int level, eRealm realm, bool isAreaQuest)
        {
            static QuestDirectorRewardCalculator.Target ToTarget(GameNPC npc, bool named) => new(npc.Name,
                npc.LevelToUse > 0 ? npc.LevelToUse : npc.Level, named, 1, npc.CurrentRegionID, npc.X, npc.Y,
                Array.Empty<(string, int)>(), (int) npc.Realm);

            List<(QuestDirectorRewardCalculator.Target, int)> priced = stages
                .Select(stage => (ToTarget(stage.Target, stage.IsNamed), stage.KillCount))
                .ToList();
            try
            {
                return QuestDirectorRewardCalculator.PriceTask(level, isAreaQuest ? null : ToTarget(giver, false), priced, (int) realm);
            }
            catch (Exception ex)
            {
                // Travel planning reads the world; never lose a task over it. Price kills only.
                log.Warn($"ZoneTaskGen could not plan task travel: {ex.Message}");
                return QuestDirectorRewardCalculator.PriceTask(level, null, priced, (int) realm, (_, _, _) => 0);
            }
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

        private static List<DbItemTemplate> BuildOptionalItemRewards(GameNPC target, int rewardLevel)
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

            List<DbItemTemplate> rewards = QuestGenBase.GetQuestRewards(target, potentialStepEnemies, alchemyIngredients, rewardLevel);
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

        /// <summary>
        /// An ordered chain of objectives plus the objective that sets the quest's level band.
        /// <see cref="Anchor"/> is the objective originally drawn against the zone's used-level set,
        /// so it stays the level reference even though <see cref="Stages"/> is reordered to escalate.
        /// </summary>
        private sealed class ZoneQuestPlan
        {
            public ZoneQuestPlan(ZoneQuestObjective anchor, List<ZoneQuestObjective> stages)
            {
                Anchor = anchor;
                Stages = stages ?? new List<ZoneQuestObjective>();
            }

            public ZoneQuestObjective Anchor { get; }
            public List<ZoneQuestObjective> Stages { get; }
            public int StageCount => Stages.Count;
        }

        private sealed class ZoneQuestObjective
        {
            public ZoneQuestObjective(GameNPC target, string displayName, int killCount, bool isNamed, int spawnCount = 1)
            {
                Target = target;
                DisplayName = displayName;
                KillCount = Math.Max(1, killCount);
                IsNamed = isNamed;
                SpawnCount = Math.Max(1, spawnCount);
                int targetLevel = target?.LevelToUse > 0 ? target.LevelToUse : target?.Level ?? 1;
                RecommendedLevel = Math.Max(1, targetLevel);
            }

            public GameNPC Target { get; }
            public string DisplayName { get; }
            public int KillCount { get; set; }
            public bool IsNamed { get; }
            /// <summary>Spawns in the camp: kill counts never ask for more than <see cref="MaxKillsPerSpawn"/> clears of it.</summary>
            public int SpawnCount { get; }
            public int RecommendedLevel { get; }
        }

        private sealed class ZoneQuestNarrative
        {
            public ZoneQuestNarrative(string name, string story, List<string> stepDescriptions)
            {
                Name = name;
                Story = story;
                StepDescriptions = stepDescriptions ?? new List<string>();
            }

            public string Name { get; }
            public string Story { get; }

            /// <summary>Objective text per stage, aligned by index with the quest's objective plan.</summary>
            public List<string> StepDescriptions { get; }
        }

        public static bool TrySayObjectiveHintForInteractedNpc(BTPlayer player, GameNPC npc)
        {
            if (!CanScanObjectiveAlerts(player) || npc == null)
            {
                return false;
            }

            // Keep the cooldown per NPC: interacting with another NPC must still be able to provide
            // its own objective hint immediately. Expired entries are removed below to avoid retaining
            // one temporary property for every NPC the player has ever visited.
            long currentTime = GameLoop.GameLoopTime;
            foreach (string property in player.TempProperties.GetAllProperties())
            {
                if (!property.StartsWith(ObjectiveHintCooldownPropertyPrefix, StringComparison.Ordinal))
                    continue;

                long previous = player.TempProperties.GetProperty<long>(property, 0);
                if (previous <= 0 || currentTime - previous >= ObjectiveHintCooldownMs)
                    player.TempProperties.RemoveProperty(property);
            }

            string npcCooldownId = string.IsNullOrEmpty(npc.InternalID)
                ? $"runtime_{npc.ObjectID}"
                : npc.InternalID;
            string cooldownProperty = ObjectiveHintCooldownPropertyPrefix + npcCooldownId;
            if (player.TempProperties.GetProperty<long>(cooldownProperty, 0) > currentTime)
            {
                return false;
            }

            bool hintSent = TrySayDirectQuestObjectiveHint(player, npc)
                || TrySayGeneratedObjectiveRumor(player, npc);
            if (hintSent)
            {
                player.TempProperties.SetProperty(
                    cooldownProperty,
                    currentTime + ObjectiveHintCooldownMs);
            }

            return hintSent;
        }

        private static bool CanScanObjectiveAlerts(BTPlayer player)
        {
            return player != null
                && player.Level != 50
                && player.ObjectState == GameObject.eObjectState.Active
                && player.CurrentZone != null
                && QuestRumorSettingsService.AreQuestRumorsEnabled(player);
        }

        private static bool TrySayDirectQuestObjectiveHint(BTPlayer player, GameNPC npc)
        {
            ushort zoneId = player.CurrentZone.ID;
            if (npc == null
                || npc is EchoCampNPC
                || npc.Brain is not StandardMobBrain
                || npc.CurrentZone == null
                || npc.CurrentZone.ID != zoneId
                || npc.QuestTemplatesTargetingNpc.IsEmpty)
            {
                return false;
            }

            ConColor conDifference = CharacterConLevelGrid.GetConColor(player.GetConLevel(npc));
            if (conDifference < ConColor.Green || (conDifference >= ConColor.Purple && player.Group == null))
            {
                return false;
            }

            PlayerRewardQuestProgress[] playerRewardQuests = null;
            foreach (RewardQuestTemplate questTemplate in npc.QuestTemplatesTargetingNpc)
            {
                if (questTemplate == null || !questTemplate.IsActive || !typeof(AreaQuest).IsAssignableFrom(questTemplate.ProgressType))
                {
                    continue;
                }

                playerRewardQuests ??= GetPlayerRewardQuestSnapshot(player);
                PlayerRewardQuestProgress existingQuest = FindPlayerQuestByIdentity(playerRewardQuests, questTemplate);
                if (existingQuest is AreaQuest)
                {
                    continue;
                }

                if (!questTemplate.CheckQuestQualification(npc, player))
                {
                    continue;
                }

                ushort heading = player.GetHeading(npc);
                string msg = $"There may be work nearby involving {conDifference.ToString().ToLower()} {npc.Name} to the {EchoService.Instance.GetDirectionFromHeading(heading).ToLower()}. Check the area on your map for what to look for.";
                npc.SayTo(player, eChatLoc.CL_ChatWindow, msg, false);
                return true;
            }

            return false;
        }

        private static PlayerRewardQuestProgress[] GetPlayerRewardQuestSnapshot(BTPlayer player)
        {
            return player.QuestList.Keys.OfType<PlayerRewardQuestProgress>().ToArray();
        }

        private static PlayerRewardQuestProgress FindPlayerQuestByIdentity(PlayerRewardQuestProgress[] playerRewardQuests, RewardQuestTemplate questTemplate)
        {
            if (playerRewardQuests == null || playerRewardQuests.Length == 0)
            {
                return null;
            }

            foreach (PlayerRewardQuestProgress rewardQuest in playerRewardQuests)
            {
                if (PlayerRewardQuestProgress.IsSameQuestIdentity(rewardQuest, questTemplate))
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

        private static bool TrySayGeneratedObjectiveRumor(BTPlayer player, GameNPC npc)
        {
            if (!CanScanObjectiveAlerts(player) || !CanNpcSendObjectiveRumor(npc, player))
            {
                return false;
            }

            ushort zoneId = player.CurrentZone.ID;
            RewardQuestTemplate[] activeQuests = GetActiveGeneratedZoneQuests(zoneId);
            if (activeQuests.Length == 0)
            {
                return false;
            }

            return TrySayNpcRumor(npc, player, activeQuests, zoneId);
        }

        private static bool TrySayNpcRumor(GameNPC npc, BTPlayer player, RewardQuestTemplate[] activeQuests, ushort zoneId)
        {
            for (int i = 0; i < activeQuests.Length; i++)
            {
                RewardQuestTemplate quest = activeQuests[i];
                if (quest == null || !quest.IsActive || !GetQuests.IsAreaQuest(quest))
                {
                    continue;
                }

                GameNPC questObjective = FindQuestObjectiveForZone(quest, zoneId);
                if (questObjective == null)
                {
                    continue;
                }

                if (!quest.CheckQuestQualification(npc, player))
                {
                    continue;
                }

                ConColor conDifference = CharacterConLevelGrid.GetConColor(player.GetConLevel(questObjective));
                if (conDifference <= ConColor.Green || conDifference >= ConColor.Purple)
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

                ushort heading = questObjective.LocalTownController.GetHeading(questObjective);
                string msg = BuildQuestObjectiveRumorMessage(player, questObjective, conDifference, heading);
                npc.SayTo(player, eChatLoc.CL_ChatWindow, msg, false);
                return true;
            }

            return false;
        }

        private static GameNPC FindQuestObjectiveForZone(RewardQuestTemplate quest, ushort zoneId)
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
            "Greetings, {0}, I have heard faint rumours there is work involving {1} {2} {3} of {4}. Check the area on your map for what to look for.",
            "Well met, {0}. Word is spreading about {1} {2} lurking {3} of {4}. Your map should help you narrow the area.",
            "Hail, {0}. I've heard talk of {1} {2} troubling folk {3} of {4}. Look over that area on your map if you want the trail.",
            "Greetings, {0}. Travelers whisper of {1} {2} roaming {3} of {4}. Your map may tell you what to watch for there.",
            "Ah, {0}, a rumor reached me of {1} {2} sighted {3} of {4}. The map should make the right area clear enough.",
            "Good day, {0}. I have heard that {1} {2} have been seen {3} of {4}. If you mean to prove yourself, check that area on your map.",
            "Greetings, {0}. Some say there is work to be done with {1} {2} found {3} of {4}. The area on your map may offer a better clue.",
            "Listen well, {0}. I have heard reports of {1} {2} gathering {3} of {4}. Your map should help you recognize the place.",
            "{0}, if rumors are true, {1} {2} can be found {3} of {4}. Look at that area on your map and mind the details.",
            "A whisper for you, {0}: {1} {2} have drawn attention {3} of {4}. If adventure calls, your map should show the hint.",
            "I heard from passersby, {0}, that {1} {2} were spotted {3} of {4}. You might find purpose by studying that area on your map.",
            "Take this as tavern talk, {0}, but folk are speaking of {1} {2} somewhere {3} of {4}. The map may tell you what to seek.",
            "Mind this rumor, {0}: people have been muttering about {1} {2} wandering {3} of {4}. Your map should now give you a usable hint.",
            "{0}, I've heard uneasy stories of {1} {2} keeping to the lands {3} of {4}. Check that area on your map before you set out.",
            "There is talk in the streets, {0}, of {1} {2} making a nuisance of themselves {3} of {4}. The map should help you identify the area.",
            "I would not ignore this, {0}. Rumor says {1} {2} have been causing trouble {3} of {4}. Your map may show what to look for.",
            "Hear me, {0}. More than one traveler has mentioned {1} {2} lingering {3} of {4}. Look over that area on your map.",
            "A few locals were speaking of {1} {2} not far {3} of {4}, {0}. The map may give you the rest of the clue.",
            "{0}, I keep hearing the same tale: {1} {2} somewhere {3} of {4}. Repeated rumors usually mean the map is worth checking.",
            "If you care for gossip with teeth, {0}, folk claim {1} {2} have turned up {3} of {4}. You could do worse than study that area on your map."
        };

        static string BuildQuestObjectiveRumorMessage(GamePlayer player, GameNPC questObjective, ConColor conDifference, ushort heading)
        {
            string direction = EchoService.Instance.GetDirectionFromHeading(heading).ToLower();
            string objectiveName = questObjective.IsNamed ? questObjective.Name : $"{questObjective.Name}s";
            string conColor = conDifference.ToString().ToLower();
            string template = QuestObjectiveRumorTemplates[Util.Random(0, QuestObjectiveRumorTemplates.Length - 1)];
            return string.Format(template, player.Name, conColor, objectiveName, direction, questObjective.LocalTownController.Name);
        }
    }
}
