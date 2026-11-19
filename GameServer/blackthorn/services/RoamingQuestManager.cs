using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Commands;
using DOL.GS.Keeps;
using DOL.GS.Quests;
using NLog.Targets;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class RoamingQuestManager
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private const int NPCS_PER_ZONE = 9;
        private const long CHECK_INTERVAL_MS = 15000;
        private const int QUEST_EXPIRY_BUFFER_MINUTES = 2;
        private static readonly ConcurrentDictionary<string, long> _generationInFlightByNpc = new();
        //private readonly ConcurrentDictionary<ushort, ConcurrentDictionary<string, byte>> _activeInFieldGiversByZone = new();



        static ConcurrentDictionary<ushort, List<RewardQuestTemplate>> questsByZone = null;

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            log.Info("RoamingQuestManager initialized");
           // Instance.InitialSpawn();
            
            // Register for quest acceptance event
           // GameEventMgr.AddHandler(GamePlayerEvent.AcceptQuest, OnQuestAccepted);
        }

        private static void OnQuestAccepted(DOLEvent e, object sender, EventArgs args)
        {
            if (args is QuestEventArgs qargs && qargs.Source is InvisibleQuestStarterNPC npc)
            {
                var quest = GameObject.DataQuestCache.FirstOrDefault(a => a.ID == qargs.QuestID);
                if (quest != null)
                {
                    npc.OnQuestAccepted(qargs.Player, quest);
                }
            }
        }

        public static void Tick()
        { 
            if (!DOL.GS.ServerProperties.Properties.ENABLE_DYNAMIC_QUEST_GEN)
            {
                log.Info($"In field quest gen is currently disabled");
                return;
            }
            
            if ((questsByZone == null && GameObject.DataQuestCache.Count > 0) || false)
            {
                log.Info($"RoamingQuests: Filling questsByZone");
                questsByZone = new ConcurrentDictionary<ushort, List<RewardQuestTemplate>>();
                foreach (var quest in GameObject.DataQuestCache)
                {
                    if (!quest.IsInFieldQuest) continue;
                    foreach (var giver in quest.Givers)
                    {
                        if (giver.CurrentZone == null) continue;
                        if (!questsByZone.ContainsKey(giver.CurrentZone.ID))
                        {
                            questsByZone[giver.CurrentZone.ID] = new List<RewardQuestTemplate>();
                        }
                        questsByZone[giver.CurrentZone.ID].Add(quest);
                    }
                }
            }
            Stopwatch watch = Stopwatch.StartNew();
            CheckPopulation();
            watch.Stop();
            log.Info($"Check population watch took {watch.ElapsedMilliseconds}ms");
    
        }

        public static void InitialSpawn()
        {
            CheckPopulation();
        }
        static int GetMaxQuestsForZone(Zone zone)
        {
            switch (zone.ID)
            {
                case 0: //camelot hills
                case 100: //mularn
                case 200: //lough derg
                    return 15;
            }
            return 9;
        }

        public static async Task CheckPopulation()
        { 
            int generated = 0;
            DateTime activeQuestCutoff = DateTime.UtcNow.AddMinutes(QUEST_EXPIRY_BUFFER_MINUTES);
            Stopwatch w2 = Stopwatch.StartNew();
            //ReconcileActiveQuestIndex(activeQuestCutoff);
            w2.Stop();
            log.Info($"CheckPopulation - ReconcileActiveQuestIndex took {w2.ElapsedMilliseconds}ms");
            foreach (var zone in WorldMgr.Zones.Values)
            {
                if (zone.IsDungeon || zone.IsRvR || zone.ID == 0 || !zone.InGame || zone.ZoneRegion.IsHousing || zone.ZoneRegion.IsCapitalCity) continue;
                if (!BTUtils.IsRegionInGame(zone.ZoneRegion.ID)) continue;

               // if (zone.ZoneRegion.ID != 241) continue;
                if (!DOL.GS.ServerProperties.Properties.ENABLE_DYNAMIC_QUEST_GEN)
                {
                    log.Info($"CheckPopulation - In field quest gen is currently disabled");
                    return;
                }
                //  if (zone.ZoneRegion.ID != 239) continue;
                var zoneNpcs = NpcMgr.GetNPCOfZoneID(zone.ID);
                if (zoneNpcs.Count == 0)
                {
                    log.Info($"CheckPopulation - Zero npcs in {zone.Description}");
                    continue;
                }

                int activeQuestGiverCount = GetActiveQuestCountForZone(zone.ID);

                int maxQuestsPerZone = GetMaxQuestsForZone(zone);

                if (activeQuestGiverCount >= maxQuestsPerZone)
                {
                    continue;
                }
                List<GameNPC> availableCandidates = new(maxQuestsPerZone);
                for (int i = 0; i < zoneNpcs.Count; i++)
                {
                    GameNPC npc = zoneNpcs[i];
                    
                    if (!IsEligibleQuestGiver(npc))
                    {
                        continue;
                    }
                    /*
                    if (HasActiveInFieldQuest(npc))
                    {
                        continue;
                    }*/
                  //  log.Info($"Lets go");

                    if (availableCandidates.Count < maxQuestsPerZone)
                    {
                        // We never need more than the per-zone cap worth of candidates.
                        availableCandidates.Add(npc);
                    }
                }

                int needed = maxQuestsPerZone - activeQuestGiverCount;
                if (needed > 0 && availableCandidates.Count < needed)
                {
                    int missing = needed - availableCandidates.Count;
                    log.Info($"CheckPopulation - short {missing} ({needed}) town quest giver candidates in {zone.Description}. {availableCandidates.Count} availableCandidate npcs");
                }

                if (needed <= 0)
                {
                    continue;
                }

                //for (int i = 0; i < needed && availableCandidates.Count > 0; i++)
                for (int i = 0; i < 1 && availableCandidates.Count > 0; i++)
                {
                    int pickIndex = Util.Random(0, availableCandidates.Count - 1);
                    GameNPC npc = availableCandidates[pickIndex];
                    int lastIndex = availableCandidates.Count - 1;
                    availableCandidates[pickIndex] = availableCandidates[lastIndex];
                    availableCandidates.RemoveAt(lastIndex);
                    if (TryGenerateQuestForNpc(npc))
                    {
                        generated++;
                    }
                    await Task.Delay(200);
                    if (generated >= 5)
                    {
                        break;
                    }
                }
            }
        }

        public static void OnNPCRemoved(ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            if (zone != null)
            {
                List<GameNPC> zoneNpcs = NpcMgr.GetNPCOfZoneID(zone.ID);
                if (zoneNpcs.Count == 0)
                {
                    return;
                }

                GameNPC selected = null;
                int seen = 0;
                for (int i = 0; i < zoneNpcs.Count; i++)
                {
                    GameNPC npc = zoneNpcs[i];
                    if (!IsEligibleQuestGiver(npc))// || /*HasActiveInFieldQuest(npc)*/)
                    {
                        continue;
                    }

                    seen++;
                    if (Util.Random(1, seen) == 1)
                    {
                        selected = npc;
                    }
                }

                if (selected != null)
                {
                    TryGenerateQuestForNpc(selected);
                }
            }
        }

        public static GameNPC SpawnNPCInZone(Zone zone)
        {
            log.Info($"SpawnNPCInZone is disabled in {zone?.Description}; roaming quest NPCs were removed.");
            return null;
        }

        public static bool IsEligibleQuestGiver(GameNPC npc)
        {
            if (npc == null)// || npc.LocalTownController == null)
            {
                return false;
            }

            // Keep lords derive from GameKeepGuard, so this excludes both keep lords
            // and regular keep guards from dynamically receiving quests.
            if (npc is InvisibleQuestStarterNPC || npc is GameKeepGuard || npc is GameGuard || npc is GameTrainingDummy || npc is TeleportPoint || QuestGenBase.IsDailyQuestGiver(npc))
            {
                return false;
            }

            if (npc.Flags.HasFlag(GameNPC.eFlags.CANTTARGET) || npc.Flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS))
            {
                return false;
            }

            return npc.Realm != eRealm.None;
            /*
            if (npc == null || npc.CurrentZone == null || string.IsNullOrWhiteSpace(npc.InternalID))
            {
                return false;
            }

            if (npc is RoamingQuestNPC || npc is GameGuard || npc is GameTrainingDummy || npc is TeleportPoint)
            {
                return false;
            }

            if (npc.Flags.HasFlag(GameNPC.eFlags.CANTTARGET) || npc.Flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS))
            {
                return false;
            }
            if (npc.Realm == eRealm.None) return false;

            return true;*/
        }
        /*
        private static bool HasActiveInFieldQuest(GameNPC npc)
        {
            return Instance.IsNpcMarkedActive(npc);
        }
        */
        /*
        private bool IsNpcMarkedActive(GameNPC npc)
        {

            if (npc == null || npc.CurrentZone == null || string.IsNullOrWhiteSpace(npc.InternalID))
            {
                return false;
            }

            if (!_activeInFieldGiversByZone.TryGetValue(npc.CurrentZone.ID, out ConcurrentDictionary<string, byte> zoneEntries))
            {
                return false;
            }

            return zoneEntries.ContainsKey(npc.InternalID);
        }*/

        public static int GetActiveQuestCountForZone(ushort zoneId)
        {/*
            if (_activeInFieldGiversByZone.TryGetValue(zoneId, out ConcurrentDictionary<string, byte> zoneEntries))
            {
                return zoneEntries.Count;
            }
            */
            if (questsByZone != null && questsByZone.TryGetValue(zoneId, out List<RewardQuestTemplate> quests))
            {
                int count = 0;
                foreach (var qq in quests)
                {
                    if (qq.IsActive) count += 1;
                }
                return count;
            }
            return 0;
        }

        /*
        private void MarkNpcActive(GameNPC npc)
        {
            if (npc == null || npc.CurrentZone == null || string.IsNullOrWhiteSpace(npc.InternalID))
            {
                return;
            }

            ConcurrentDictionary<string, byte> zoneEntries = _activeInFieldGiversByZone.GetOrAdd(
                npc.CurrentZone.ID,
                _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal));
            zoneEntries[npc.InternalID] = 1;
        }
        */
        /*
        private void ReconcileActiveQuestIndex(DateTime activeQuestCutoff)
        {
            Dictionary<ushort, ConcurrentDictionary<string, byte>> rebuilt = BuildActiveQuestIndexFromCache(activeQuestCutoff);

            foreach (ushort existingZoneId in _activeInFieldGiversByZone.Keys)
            {
                if (!rebuilt.ContainsKey(existingZoneId))
                {
                    _activeInFieldGiversByZone.TryRemove(existingZoneId, out _);
                }
            }

            foreach (var kv in rebuilt)
            {
                _activeInFieldGiversByZone.AddOrUpdate(kv.Key, kv.Value, (_, __) => kv.Value);
            }
        }

        private static Dictionary<ushort, ConcurrentDictionary<string, byte>> BuildActiveQuestIndexFromCache(DateTime activeQuestCutoff)
        {
            Dictionary<ushort, ConcurrentDictionary<string, byte>> byZone = new();
            var questCache = GameObject.DataQuestCache;
            for (int i = 0; i < questCache.Count; i++)
            {
                var quest = questCache[i];
                if (quest == null)
                {
                    continue;
                } 

                if (quest.EndTime.Year > 1 && quest.EndTime <= activeQuestCutoff)
                {
                    continue;
                }

                if (!TryGetQuestStartInternalId(quest, out string internalId) || !TryResolveQuestZoneId(quest, internalId, out ushort zoneId))
                {
                    continue;
                }

                if (!byZone.TryGetValue(zoneId, out ConcurrentDictionary<string, byte> zoneEntries))
                {
                    zoneEntries = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
                    byZone[zoneId] = zoneEntries;
                }

                zoneEntries[internalId] = 1;
            }

            return byZone;
        }

        private static bool TryGetQuestStartInternalId(RewardQuestTemplate quest, out string internalId)
        {
            internalId = null;
            if (quest?.StartCriteria == null || quest.StartCriteria.Count == 0)
            {
                return false;
            }

            object value = null;
            if (!quest.StartCriteria.TryGetValue("InternalID", out value))
            {
                // Fallback for any casing inconsistencies.
                foreach (var kv in quest.StartCriteria)
                {
                    if (string.Equals(kv.Key, "InternalID", StringComparison.OrdinalIgnoreCase))
                    {
                        value = kv.Value;
                        break;
                    }
                }
            }

            if (value == null)
            {
                return false;
            }

            string id = value.ToString();
            if (string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            internalId = id;
            return true;
        }

        private static bool TryResolveQuestZoneId(RewardQuestTemplate quest, string internalId, out ushort zoneId)
        {
            zoneId = 0;

            if (quest?.Givers != null && quest.Givers.Count > 0)
            {
                for (int i = 0; i < quest.Givers.Count; i++)
                {
                    if (quest.Givers[i] is GameNPC giverNpc && giverNpc.CurrentZone != null)
                    {
                        zoneId = giverNpc.CurrentZone.ID;
                        return true;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(internalId))
            {
                GameNPC npc = WorldMgr.GetNPCByInternalID(internalId);
                if (npc?.CurrentZone != null)
                {
                    zoneId = npc.CurrentZone.ID;
                    return true;
                }
            }

            return false;
        }*/

        public static bool TryGenerateQuestForNpc(GameNPC npc)
        {
            if (npc == null || string.IsNullOrWhiteSpace(npc.InternalID))
            {
                log.Info($"TryGenerateQuestForNpc failed for {npc?.Name} - not saved into database yet?");
                return false;
            }

            if (!npc.SaveInDB)
            {
                npc.SaveIntoDatabase();
            }

            string key = npc.InternalID;
            long now = GameLoop.GameLoopTime;
            if (!_generationInFlightByNpc.TryAdd(key, now))
            {
                log.Info($"Already trying to generate for this {npc.Name}");
                return false;
            }

            _ = GenerateAndAttachQuest(npc, key);
            return true;
        }

        public static async Task GenerateAndAttachQuest(GameNPC npc, string key)
        {
            Stopwatch watch = Stopwatch.StartNew();
            try
            { 
                RewardQuestTemplate generated = await InFieldQuestGen.Instance.GenerateQuestForNPC(npc);
                if (generated == null)
                {
                    watch.Stop();
                    log.Info($"###GenerateQuest failed for {npc.Name}, took {watch.ElapsedMilliseconds}ms");
                    return;
                }

                //MarkNpcActive(npc);
                npc.LoadDataQuests(null);
                log.Info($"Attached in-field quest to NPC {npc.Name} ({npc.InternalID}) in zone {npc.CurrentZone?.Description}");
                questsByZone?.AddOrUpdate(
                    npc.CurrentZone.ID,
                    _ => new List<RewardQuestTemplate>() { generated.Template },
                    (_, existing) =>
                    {
                        existing.Add(generated.Template);
                        return existing;
                    });
                watch.Stop();
                log.Info($"###GenerateQuest suceeded for {npc.Name}, took {watch.ElapsedMilliseconds}ms");
            }
            catch (Exception ex)
            {
                log.Error($"Failed attaching in-field quest to {npc?.Name} ({npc?.InternalID}): {ex.Message}", ex);
                watch.Stop();
                log.Info($"###GenerateQuest failed with exception for {npc.Name}, took {watch.ElapsedMilliseconds}ms");
            }
            finally
            {
                _generationInFlightByNpc.TryRemove(key, out _);
            }
        }
    }
}
