using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Commands;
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



        static ConcurrentDictionary<ushort, List<DQRewardQ>> questsByZone = null;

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
            if (args is QuestEventArgs qargs && qargs.Source is RoamingQuestNPC npc)
            {
                var quest = GameObject.DataQuestCache.FirstOrDefault(a => a.ID == qargs.QuestID);
                if (quest != null && quest is DQRewardQ dq)
                {
                    npc.OnQuestAccepted(qargs.Player, dq);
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
                questsByZone = new ConcurrentDictionary<ushort, List<DQRewardQ>>();
                foreach (var quest in GameObject.DataQuestCache)
                {
                    if (!quest.IsInFieldQuest) continue;
                    foreach (var giver in quest.Givers)
                    {
                        if (giver.CurrentZone == null) continue;
                        if (!questsByZone.ContainsKey(giver.CurrentZone.ID))
                        {
                            questsByZone[giver.CurrentZone.ID] = new List<DQRewardQ>();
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
                    
                    if (!npc.IsEligibleQuestGiver && npc.DQRewardQList.Count < 2)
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
                    int spawnNeeded = needed - availableCandidates.Count;
                    log.Info($"CheckPopulation - RoamingQuestManager: short {spawnNeeded} candidates in {zone.Description}, attempting to spawn.");

                    HashSet<GameNPC> knownNpcs = new(zoneNpcs);
                    for (int spawnIndex = 0; spawnIndex < spawnNeeded && availableCandidates.Count < needed; spawnIndex++)
                    {
                        GameNPC spawnedNpc = SpawnNPCInZone(zone);
                        if (spawnedNpc == null)
                        {
                            continue;
                        }
                        availableCandidates.Add(spawnedNpc); 
                    }
                }

                if (needed <= 0)
                {
                    continue;
                }

                //for (int i = 0; i < needed && availableCandidates.Count > 0; i++)
                for (int i = 0; i < 1; i++)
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
            var zoneNpcs = NpcMgr.GetNPCOfZoneID(zone.ID).Where(a => a.Realm == eRealm.None).ToList(); //heavy..
            if (zoneNpcs.Count == 0)
            {
                log.Warn($"RoamingQuestManager: no NPC anchors found in zone {zone.Description} ({zone.ID}), skipping spawn.");
                return null;
            }

            var anchorNpc = zoneNpcs[Util.Random(0, zoneNpcs.Count - 1)];
            if (anchorNpc == null)
            {
                return null;
            }


            RoamingQuestNPC npc = new RoamingQuestNPC();
            npc.Name = "Roaming Adventurer " + System.Guid.NewGuid().ToString().Substring(1, 6);
            npc.Model = 10; // Randomize later
            npc.Level = 10; // Adjust based on zone level
            npc.Realm = eRealm.None;
            npc.CurrentRegionID = (ushort)zone.ZoneRegion.ID;
            npc.X = anchorNpc.X;
            npc.Y = anchorNpc.Y;
            npc.Z = anchorNpc.Z;
            npc.LoadedFromScript = false;
            npc.RoamingRange = 15000;
            npc.Realm = BTUtils.GetRealmFromRegionId(npc.CurrentRegionID);
            List<int> nearbyMobLevels = new List<int>();
            foreach (GameNPC mob in anchorNpc.GetNPCsInRadius(20000))
            {
                if (mob.Realm != eRealm.None) continue;
                if (mob.Flags.HasFlag(GameNPC.eFlags.PEACE)) continue;
                if (mob.Level > 60) continue;
                nearbyMobLevels.Add(mob.Level);
            }
            if (nearbyMobLevels.Count > 0)
            {
                npc.Level = (byte)nearbyMobLevels.Average();
            } else
            {
                log.Info($"No nearby mobs found for {npc.Name} in {zone.Description}, defaulting level to 20");
                npc.Level = 20;
            }
            if (npc.Realm == eRealm.None)
            {
                log.Error($"RoamingQuestManager, no realm found for regionId {npc.CurrentRegionID}");
                return null;
            }

            Dictionary<eRealm, List<ushort>> realmXModels = new Dictionary<eRealm, List<ushort>>()
            {
                { eRealm.Albion, new List<ushort>() { 10, 32, 83, 84, 62} },
                { eRealm.Midgard, new List<ushort>() {218, 215, 203, 232, 227, 800} },
                { eRealm.Hibernia, new List<ushort>() {  390, 389, 386, 372, 388} },
            };
            string GetRandomRoamingName(eRealm realm)
            {
                List<string> firstNames = realm switch
                {
                    // Arthurian-adjacent, but grounded.
                    eRealm.Albion => new List<string>
                    {
                        "Bedwyr", "Owain", "Peredur", "Gareth", "Lamorak", "Tristan", "Kay", "Yvain",
                        "Gawain", "Agravaine", "Dinadan", "Palamedes", "Bors", "Lionel", "Ector", "Pellinore",
                        "Caradoc", "Tor", "Elyan", "Dagonet", "Lucan", "Griflet", "Melwas", "Ban",
                        "Bohort", "Morholt", "Cadfan", "Rhydderch", "Emrys", "Cadoc", "Taliesin", "Mael",
                        "Iwan", "Alaric", "Cedric", "Rowan", "Aldren", "Corwin",
                        "Madoc", "Geraint", "Idris", "Tarian", "Brynmor", "Aeron", "Caelin", "Merin",
                        "Pryderi", "Aubrey", "Roland", "Godric", "Baldwin", "Aldric", "Osric", "Leofric",
                        "Wulfric", "Edric", "Hadrian", "Roderic", "Beric", "Everard", "Soren", "Merrick",
                        "Tobin", "Cassian", "Darian", "Brice", "Marlon", "Giles"
                    },
                    // Norse-adjacent, keeping to everyday adventurer tone.
                    eRealm.Midgard => new List<string>
                    {
                        "Eirik", "Leif", "Sven", "Bjorn", "Hakon", "Runa", "Astrid", "Inga",
                        "Stig", "Torsten", "Halfdan", "Ivar", "Knut", "Ulf", "Arne", "Viggo",
                        "Harald", "Frode", "Sigrid", "Solveig", "Freya", "Thyra", "Dagny", "Yrsa",
                        "Rolf", "Snorri", "Ketil", "Asgeir", "Toke", "Vidar", "Hallbjorn", "Styrmir",
                        "Eydis", "Gudrun", "Karsten", "Brandr", "Hjalmar", "Njall",
                        "Bjarni", "Egil", "Gunnar", "Magnus", "Ragnar", "Sigurd", "Trygve", "Valdemar",
                        "Alfhild", "Brynhild", "Gudny", "Helga", "Ragnhild", "Sif", "Torvi", "Ylva",
                        "Orvar", "Skarde", "Thrain", "Vebjorn", "Arvid", "Bodil", "Einar", "Geirmund",
                        "Hervor", "Jorund", "Kolbein", "Lodin", "Ottar", "Steinar"
                    },
                    // Celtic-adjacent names with high-fantasy feel.
                    eRealm.Hibernia => new List<string>
                    {
                        "Aedan", "Bran", "Cian", "Niamh", "Orla", "Fintan", "Ronan", "Maeve",
                        "Conall", "Daire", "Eoghan", "Tadhg", "Saoirse", "Aisling", "Deirdre", "Caoimhe",
                        "Cormac", "Fergus", "Lorcan", "Muirenn", "Sorcha", "Eimear", "Ruarc", "Senan",
                        "Nessa", "Finola", "Ailill", "Donnchad", "Eithne", "Grainne", "Murchad", "Oisin",
                        "Padraig", "Keelin", "Breccan", "Turlough", "Riordan", "Teagan",
                        "Caelan", "Darragh", "Eanna", "Faelan", "Iarlaith", "Killian", "Lugh", "Odran",
                        "Rian", "Tiernan", "Ultan", "Briana", "Clodagh", "Enya", "Fiadh", "Keira",
                        "Laoise", "Mairead", "Neasa", "Roisin", "Sinead", "Aodhan", "Blathnaid", "Colm",
                        "Eannaith", "Fiachra", "Iseult", "Lir", "Muireann", "Naoise"
                    },
                    _ => new List<string> { "Wayfarer" }
                };

                List<string> titles = new()
                {
                    "the wayfarer",
                    "the roadwarden",
                    "the wanderer",
                    "the scout",
                    "the freeblade",
                    "the watchful"
                };

                string first = firstNames[Util.Random(0, firstNames.Count - 1)];
                string title = titles[Util.Random(0, titles.Count - 1)];
                return $"{first}";// {title}";
            }
            ushort GetRandomModel(eRealm realm)
            {
                return realmXModels[realm][Util.Random(0, realmXModels[realm].Count - 1)];
            }
            switch (npc.Realm)
            {
                case eRealm.Albion:
                    npc.Name = GetRandomRoamingName(npc.Realm);
                    npc.Inventory = NGGCommandHandler.GetRandomGameNpcInventoryTemplate(5, Util.Random(0, 20)); //plate
                    npc.BroadcastLivingEquipmentUpdate();
                    break;
                case eRealm.Midgard:
                    npc.Name = GetRandomRoamingName(npc.Realm);
                    npc.Inventory = NGGCommandHandler.GetRandomGameNpcInventoryTemplate(3, Util.Random(0, 20)); //chain
                    npc.BroadcastLivingEquipmentUpdate();
                    break;
                case eRealm.Hibernia:
                    npc.Name = GetRandomRoamingName(npc.Realm);
                    npc.Inventory = NGGCommandHandler.GetRandomGameNpcInventoryTemplate(4, Util.Random(0, 20)); //scale
                    npc.BroadcastLivingEquipmentUpdate();
                    break;
                default:
                    break;
            }
            var bb = new RoamingQuestBrain();
            bb.AggroLevel = 100;
            bb.AggroRange = 2000;
            npc.SetOwnBrain(bb);
            npc.AddToWorld();

            string inventoryId = $"{npc.Name}_{Guid.NewGuid().ToString()}";
            npc.Inventory.SaveIntoDatabase(inventoryId);
            npc.EquipmentTemplateID = inventoryId;
            npc.Model = GetRandomModel(npc.Realm);
            NpcMgr.AddNPC(npc);

            npc.SaveIntoDatabase();
            log.Info($"Spawned RoamingQuestNPC {npc.Name} in {zone.Description} at {npc.X}, {npc.Y}, {npc.Z} (anchor: {anchorNpc.Name}) with level: {npc.Level}");

            return npc;
        }

        public static bool IsEligibleQuestGiver(GameNPC npc)
        {
            if (npc.HasTag(EntityTags.QUESTGIVER) || npc is RoamingQuestNPC) return true;
            return false;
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
            if (questsByZone != null && questsByZone.TryGetValue(zoneId, out List<DQRewardQ> quests))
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

        private static bool TryGetQuestStartInternalId(DQRewardQ quest, out string internalId)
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

        private static bool TryResolveQuestZoneId(DQRewardQ quest, string internalId, out ushort zoneId)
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
            if (!npc.SaveInDB)
            {
                npc.SaveIntoDatabase();
            }
            if (npc == null || string.IsNullOrWhiteSpace(npc.InternalID))
            {
                log.Info($"TryGenerateQuestForNpc failed for {npc.Name} - not saved into database yet? {npc.SaveInDB}"); 
                return false;
            }

            string key = npc.InternalID;
            long now = GameLoop.GameLoopTime;
            if (!_generationInFlightByNpc.TryAdd(key, now))
            {
                log.Info($"Already trying to generate for this {npc.Name}");
               // return false;
            }

            _ = GenerateAndAttachQuest(npc, key);
            return true;
        }

        public static async Task GenerateAndAttachQuest(GameNPC npc, string key)
        {
            Stopwatch watch = Stopwatch.StartNew();
            try
            { 
                DQRewardQ generated = await InFieldQuestGen.Instance.GenerateQuestForNPC(npc);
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
                    _ => new List<DQRewardQ>() { generated },
                    (_, existing) =>
                    {
                        existing.Add(generated);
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
