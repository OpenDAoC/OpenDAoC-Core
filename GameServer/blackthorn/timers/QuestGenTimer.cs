using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.GameEvents;
using DOL.GS.Quests;
using Google.Api;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;

namespace Blackthorn.GS
{
    public class QuestGenTimer
    {
      //  static Dictionary<ushort, List<QuestGenMob>> RegionXMobs = new Dictionary<ushort, List<QuestGenMob>>();
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        public static bool isTryGenerateRunning = false;


        public static bool ENABLE_DEBUG = false;

        static List<DbZone> allDbZones = null;
        static List<DbRegion> allDbRegions = null;



        static List<LevelRange> LEVEL_RANGES = new List<LevelRange>()
        {
            //new LevelRange(1, 2),
            //new LevelRange(3, 4),
            
            new LevelRange(5, 7),
            new LevelRange(8, 12),
            new LevelRange(13, 18),
            new LevelRange(19, 25),
            new LevelRange(26, 31),
            new LevelRange(32, 38),
            new LevelRange(39, 44),
            new LevelRange(42, 52),
            new LevelRange(42, 54),


            //cross fade ranges
            new LevelRange(10, 15),
            new LevelRange(16, 21),
            new LevelRange(22, 28),
            new LevelRange(29, 35),
            new LevelRange(36, 41),
            new LevelRange(42, 47),
            new LevelRange(46, 51),



            /*
            new LevelRange(44, 54),
            new LevelRange(47, 55),*/
        };



        public static List<QuestGenZone> QuestGenZones = new List<QuestGenZone>() {
            new QuestGenZone(19, "Stonehenge Barrows", 36, 48),

            new QuestGenZone(21, "Tomb of Mithra", 8, 14),
            new QuestGenZone(22, "Keltoi Fogou", 20, 25),
            new QuestGenZone(23, "Catacombs of Cardova", 29, 33),
            new QuestGenZone(24, "Tepok's Mine", 20, 33),
            new QuestGenZone(125, "Spindelhalla", 36, 50),

            new QuestGenZone(126, "Vendo Caverns", 18, 30),
            new QuestGenZone(127, "Varulvhamn", 34, 45),
            new QuestGenZone(128, "Cursed Tomb", 19, 25),
            new QuestGenZone(129, "Nisse's Lair", 10, 18),
            new QuestGenZone(220, "Coruscating Mine", 36, 50),
            new QuestGenZone(221, "Muire Tomb", 12, 21),
            new QuestGenZone(222, "Spraggon Den", 18, 26),
            new QuestGenZone(223, "Koalinth Caverns", 18, 28),
            new QuestGenZone(224, "Treibh Caillte", 1, 42),
            new QuestGenZone(0, "Camelot Hills", 1, 11),
            new QuestGenZone(4, "Dartmoor", 36, 65),
            new QuestGenZone(15, "Hadrian's Wall", 33, 54),
            new QuestGenZone(2, "Black Mtns. South", 1, 20),
            new QuestGenZone(1, "Salisbury Plains", 5, 27),
            new QuestGenZone(12, "Snowdonia", 24, 53),
            new QuestGenZone(8, "Campacorentin Forest", 1, 30),
            new QuestGenZone(7, "Llyn Barfog", 18, 57),
            new QuestGenZone(6, "Cornwall", 12, 43),
            new QuestGenZone(10, "Lyonesse", 32, 63),
            new QuestGenZone(3, "Black Mtns. North", 4, 19),
            new QuestGenZone(11, "Forest Sauvage", 13, 41),
            new QuestGenZone(14, "Pennine Mountains", 37, 57),
            new QuestGenZone(9, "Avalon Marsh", 1, 18),
            new QuestGenZone(107, "Vanern Swamp", 35, 56),
            new QuestGenZone(101, "East Svealand", 1, 10),
            new QuestGenZone(116, "Malmohus", 40, 58),
            new QuestGenZone(103, "Gotar", 1, 16),
            new QuestGenZone(111, "Uppland", 21, 49),
            new QuestGenZone(115, "Odin's Gate", 1, 55),
            new QuestGenZone(113, "Jamtland Mountains", 28, 58),
            new QuestGenZone(104, "Muspelheim", 20, 30),
            new QuestGenZone(105, "Myrkwood Forest", 1, 35),
            new QuestGenZone(108, "Raumarik", 43, 61),
            new QuestGenZone(106, "West Skona", 22, 44),
            new QuestGenZone(102, "West Svealand", 10, 20),
            new QuestGenZone(112, "Yggdra Forest", 23, 49),
            new QuestGenZone(100, "Vale of Mularn", 1, 15),
            new QuestGenZone(208, "Cursed Forest", 49, 63),
            new QuestGenZone(212, "Breifine", 41, 64),
            new QuestGenZone(200, "Lough Derg", 1, 21),
            new QuestGenZone(203, "Cliffs of Moher", 15, 40),
            new QuestGenZone(206, "Valley of Bri Leith", 10, 38),
            new QuestGenZone(214, "Emain Macha", 1, 53),
            new QuestGenZone(210, "Mount Collory", 21, 50),
            new QuestGenZone(205, "Bog of Cullen", 21, 62),
            new QuestGenZone(216, "Sheeroe Hills", 39, 65),
            new QuestGenZone(207, "Connacht", 1, 39),
            new QuestGenZone(202, "Shannon Estuary", 1, 34),
            new QuestGenZone(201, "Silvermine Mts.", 2, 25),
            new QuestGenZone(204, "Lough Gur", 16, 55),
            new QuestGenZone(211, "Cruachan Gorge", 20, 50),
            new QuestGenZone(246, "Dodens Gruva", 41, 57),
            // Zone ids 245 and 247 are the out-of-game duplicates of these two; the live rows are 277 and 276.
            new QuestGenZone(277, "Hall of the Corrupt", 41, 59),
            new QuestGenZone(276, "Marfach Caverns", 41, 62)

        };

        static QuestGenTimer()
        {
            var timer = new System.Timers.Timer(1000 * 10);

            timer.Elapsed += OnElapsed;
            timer.AutoReset = true;
            timer.Start();
            OnElapsed(null, null); //initial trigger so there's some data


        }
        static bool linkedZonePoints = false;
        static bool setupRealmTasks = false;
        static bool setupDeleteLootTemplates = false;
        static bool setupExplorationManager = false;
        static bool setupFilledQuests = false;
        static bool setupMapMarkerCaches = false;
        private static async void OnElapsed(object sender, ElapsedEventArgs e)
        {
            log.Info($"QuestGenTimer fired");

          //  CreateMobTypeQuests.Create();
            if (GameServer.Instance.ServerStatus != DOL.EGameServerStatus.GSS_Open)
            {
                log.Info($"QuestGenTimer, server isnt running yet");
                return;
            }
            if (DOL.GS.ServerProperties.Properties.LOAD_REWARD_QUESTS && !setupFilledQuests)
            {
                setupFilledQuests = true;
                if (!GameObject.IsDataQuestCacheInitialized)
                {
                    log.Info($"Filling quests!");
                    GameObject.FillDataQuestCache();
                    log.Info($"Filled quests!");
                }
            } 

            //Crappy workaround, but I only want tasks to spawn after the server is open
            if (!setupRealmTasks)
            {
                RealmWideTaskManager.CreateRandomObjectivesForRealm(eRealm.Albion);
                RealmWideTaskManager.CreateRandomObjectivesForRealm(eRealm.Midgard);
                RealmWideTaskManager.CreateRandomObjectivesForRealm(eRealm.Hibernia);
                setupRealmTasks = true;
            }
            if (!setupDeleteLootTemplates)
            {
                setupDeleteLootTemplates = true;
                DeleteLootTemplates.Start();
            }
            if (!setupExplorationManager)
            {
                setupExplorationManager = true;
                EchoService.Instance.ScanForCamps();
                //EchoService.Instance.RotateEchoedCamps();
            } 


            if (!linkedZonePoints)
            {
                log.Info($"Linking zonepoints together, so they can be used for dungeon finding");
                foreach (GameNPC npc in WorldMgr.GetNPCsByType(typeof(NPCArea_ZonePoint)))
                {
                    NPCArea_ZonePoint zp = npc as NPCArea_ZonePoint;
                    zp.RelinkJumpTo();
                }
                log.Info($"linked zonepoints together, so they can be used for dungeon finding");
                log.Info($"Making sure towns are initalised, there are {NPCArea_TownInfluence.Towns.Count} towns");
                foreach (GameNPC npc in NPCArea_TownInfluence.Towns)
                {
                    if (!npc.AfterAddToWorldHook)
                    {
                        npc.OnAfterAddToWorld();
                    }
                }

                log.Info($"Running onAfterAddToWorld hook");
                List<GameNPC> worldNpcs = WorldMgr.GetAllNPCs();
                foreach (GameNPC npc in worldNpcs)
                {

                    if (!npc.AfterAddToWorldHook)
                    {
                        npc.OnAfterAddToWorld();
                    }
                }
                log.Info($"ran onAfterAddToWorld hook");
                log.Info($"Precomputing exploration polygon caches");
                GetExplorationPolygons.WarmZonePolygonCaches(worldNpcs);
                log.Info($"Precomputed exploration polygon caches");
                linkedZonePoints = true;
            }
            if (!setupMapMarkerCaches)
            {
                log.Info($"Populating map marker caches!");
                BTPlayer.PopulateMapMarkerCaches();
                setupMapMarkerCaches = true;
                log.Info($"Populated map marker caches!");
            }

            if (!DOL.GS.ServerProperties.Properties.ENABLE_DYNAMIC_QUEST_GEN)
            {
                return;
            }
            if (isTryGenerateRunning)
            {
                log.Info($"QuestGenTimer: TryGenerate is already running, skipping this cycle");
                return;
            }

            await TryGenerate(10, null, null);


        }
        public static void Init() { } // Dummy call to trigger constructor

        public static void Debug(string msg)
        {
            if (QuestGenBase.ENABLE_DEBUG)
            {
                log.Info($"QuestGenDebug {msg}");
            }
        }

        public static void Error(string msg)
        {
            log.Info($"QuestGenError {msg}");
        }
        public static async Task<List<RewardQuestTemplate>> TryGenerate(int maxToGen = 50, BTPlayer player = null, GameNPC startNPC = null)
        {
            // Set the flag to indicate TryGenerate is running
            isTryGenerateRunning = true;
            return new List<RewardQuestTemplate>();
            try
            {
                if (allDbZones == null)
                {
                    allDbZones = GameServer.Database.SelectAllObjects<DbZone>().ToList();
                    allDbRegions = GameServer.Database.SelectAllObjects<DbRegion>().ToList();
                }

            string loopId = System.Guid.NewGuid().ToString().Substring(0, 6);
            // Initialize global used mob tracking
            Stopwatch watch = Stopwatch.StartNew();
            QuestGen.InitializeGlobalUsedMobs();
            watch.Stop();
            log.Info($"InitializeGlobalUsedMobs took {watch.ElapsedMilliseconds}ms");
            
            // Use in-memory DataQuestCache instead of database query - much faster and prevents memory leaks
            // Filter to active quests (not expired) in a single pass
            DateTime now = DateTime.UtcNow;
            List<DBRewardQuest> allDbQuests = new();
            foreach (RewardQuestTemplate questTemplate in GameObject.DataQuestCache)
            {
                RewardQuestTemplate quest = questTemplate;
                if (quest == null || (quest.EndTime.Year != 1 && now >= quest.EndTime) || quest.DBDataQuest == null)
                {
                    continue;
                }

                allDbQuests.Add(quest.DBDataQuest);
            }

            // Build HashSet of active quest IDs for O(1) lookup when filtering steps
            HashSet<int> activeQuestIds = new();
            foreach (DBRewardQuest quest in allDbQuests)
            {
                activeQuestIds.Add(quest.ID);
            }

            // Build metadata dictionary only for quests that have metadata
            Dictionary<int, QuestMetadata> questIdXMetadata = new();
            foreach (DBRewardQuest quest in allDbQuests)
            {
                if (quest.Metadata != null)
                {
                    questIdXMetadata[quest.ID] = quest.Metadata;
                }
            }

            List<DbZonePoint> allZonePoints = GameServer.Database.SelectAllObjects<DbZonePoint>().ToList();
            
            // Use HashSet.Contains for O(1) lookup instead of List.Exists which is O(n)
            List<DBRewardQuestStep> allDbSteps = new();
            foreach (DBRewardQuestStep step in GameObject.DQRewardStepsCache)
            {
                if (step != null && activeQuestIds.Contains(step.QuestID))
                {
                    allDbSteps.Add(step);
                }
            }



            List<DBRewardQuest> newQuests = new();
            List<int> newQuestRegionIds = new();

            int addedQuests = 0;
            int hmms = 0;
            int wrongs = 0;

            Debug($"Starting quest generation with {QuestGen.GetGlobalUsedMobCount()} globally used mobs");

            bool finish = false;


            int maxQuestsPerRange(LevelRange range) 
            {
                return 2;
            }
            //should probably make sure we're adding to this as we're making new quests
            Dictionary<int, List<DBRewardQuest>> questsByZone = GetZoneQuestsDict(allDbQuests);

            QuestGenZones.Shuffle();
                List<GameNPC> worldNPCs = NpcMgr.GetNPCs().Where(npc => npc.IsAlive).ToList();
                if (worldNPCs == null || worldNPCs.Count == 0)
                {
                    log.Info($"Questgen - no world npcs loaded");
                    return new List<RewardQuestTemplate>();
                }
            List<RewardQuestTemplate> newRewardQuests = new List<RewardQuestTemplate>();

            int attempts = 0;
            int genAttempts = 0;
            for (int questGenZoneIndex = 0; questGenZoneIndex < QuestGenZones.Count; questGenZoneIndex++)
            {
                QuestGenZone questGenZone = QuestGenZones[questGenZoneIndex];
                //if (questGenZone.ZoneID != 4) continue;
                if (player != null && player.CurrentZone.ID != questGenZone.ZoneID) continue;
                if (finish)
                {
                    log.Info($"Finished questgenzones looop, break");
                    break;
                } 

                // if (questGenZone.ZoneID != 113) continue;
                
                List<DBRewardQuest> zoneQuests = questsByZone.ContainsKey(questGenZone.ZoneID) ? questsByZone[questGenZone.ZoneID] : new List<DBRewardQuest>();
                int zoneQuestCount = zoneQuests.Count;
    
                DbZone zone = null;
                foreach (DbZone dbZone in allDbZones)
                {
                    if (dbZone.ZoneID == questGenZone.ZoneID)
                    {
                        zone = dbZone;
                        break;
                    }
                }

                if (zone == null)
                {
                    log.Error($"can't find db zone for {questGenZone.ZoneID}");
                    continue;
                } 
                Region region = null;
                foreach (Region worldRegion in WorldMgr.GetAllRegions())
                {
                    if (worldRegion.ID == zone.RegionID)
                    {
                        region = worldRegion;
                        break;
                    }
                }

                if (region == null)
                {
                    log.Error($"can't find region for {zone.RegionID}");
                    continue;
                }
                int minX = (zone.OffsetX * 8192);
                int maxX = ((zone.OffsetX + zone.Width)) * 8192;

                int minY = (zone.OffsetY * 8192);
                int maxY = ((zone.OffsetY + zone.Height)) * 8192;

                //var zzone = WorldMgr.GetZone((ushort)zone.ZoneID);
                //if (zzone == null || zzone.IsRvR) continue;

                //if (zone.ZoneID != 129) continue;
                //levelrange: 10-12
                //zone level: 40-50 

                Debug($"Genearing  11 for {zone.Name}");

                //levelrange 40-42
                //zone level 40-50
                //  List<DbMob> potentialStepEnemies = new List<DbMob>(); 
                List<LevelRange> levelRanges = new();
                foreach (LevelRange candidateRange in LEVEL_RANGES)
                {
                    if (candidateRange.Min >= questGenZone.MinLevel && candidateRange.Min <= questGenZone.MaxLevel)
                    {
                        levelRanges.Add(candidateRange);
                    }
                }
                levelRanges.Sort((left, right) => right.Min.CompareTo(left.Min));

                foreach (var levelrange in levelRanges)
                {
                    attempts += 1;
                    if (addedQuests >= maxToGen)
                    {
                        log.Info($"Generated enough quests, skipping re st");
                        break;
                    }
                    Debug($"Levelrange {levelrange.Min}-{levelrange.Max} forrrrraaa  {questGenZone.Name}");

                    int levelRangeQuestCount = 0;
                    foreach (DBRewardQuest zoneQuest in zoneQuests)
                    {
                        if (zoneQuest.MinLevel >= levelrange.Min && zoneQuest.MinLevel <= levelrange.Min)
                        {
                            levelRangeQuestCount++;
                        }
                    }
            
                    int max = maxQuestsPerRange(levelrange);
                    if (levelRangeQuestCount >= max && player == null)
                    {

                        Debug($"Levelrange {levelrange.Min}-{levelrange.Max}  {questGenZone.Name} -- too many quests, {levelRangeQuestCount}/{max}");
                        continue;
                    }

                    //  Debug($"FAILED-IN-A-ROW {questGenZone.Name} {levelrange.Min}-{levelrange.Max} {failsInArow} times");

                    /*if (failsInArow > 5)
                    {
                        log.Error($"{questGenZone.Name} - {questGenZone.MinLevel}>{questGenZone.MaxLevel} with range {levelrange.Min}>{levelrange.Max} has failed {failsInArow} times in a row");
                    }*/


                    // List<DbMob> regionPotentialGiversNPCs = GameServer.Database.SelectObjectsRaw<DbMob>($"Region = {zone.RegionID} and Realm > 0  AND (SELECT COUNT(*) \r\n       FROM RewardQuest rq \r\n       WHERE CONVERT(rq.Generated_StartObject_InternalID USING utf8mb3) = mob.Mob_ID AND rq.EndTime > NOW()) < 2\r\n\tAND RAND() < 0.2\r\n\tAND ClassType NOT IN ('Blackthorn.GS.ZonePointTarget')").Where(a => QuestGenBase.IsQuestGiverOk(a)).ToList();
                  /*  List<GameNPC> regionPotentialGiversNPCs = worldNPCs.Where(a => a.CurrentRegionID == zone.RegionID && a.Realm > 0 && a.RewardQuestTemplates.Count < 2 && a.LocalTownController != null && QuestGenBase.IsQuestGiverOk(a)).ToList();

                    // check if there are any potential quest givers
                    if (regionPotentialGiversNPCs.Count == 0)
                    {
                        Debug($"Can't find any potential quest givers for region {zone.RegionID}");
                        continue;
                    }

                    GameNPC questGiver = regionPotentialGiversNPCs[Util.Random(0, regionPotentialGiversNPCs.Count - 1)];
                    if (questGiver == null)
                    {
                        Debug($"Can't find a questGiver to use for region {zone.RegionID}");
                        continue;
                    }

                    if (startNPC != null)
                    {
                        questGiver = startNPC;
                    }*/
                  
                    Debug($"Levelrange {levelrange.Min}-{levelrange.Max} forrrrr {questGenZone.Name} 2222");
                    //string cacheKey = $"questgen2:{questGiver.Name}-{questGiver.InternalID}";
                    string cacheKey = $"questgen3:{levelrange.Min}>{levelrange.Max}:{questGenZone.Name}";
                    if (BTCache.Get<bool>(cacheKey) && player == null)
                    {
                        Debug($"Skip for {cacheKey}");
                        continue;
                    }
                    string failsInARowCacheKey = cacheKey + "-failsInARow";
                    int failsInArow = BTCache.Update<int>(failsInARowCacheKey, (current) => current + 1, 99999999);
                    BTCache.Set(cacheKey, () => true, 60);
                    

                 

                    Debug($"Trying to get enemies for {questGenZone.Name} - {levelrange.Min}>{levelrange.Max}"); 

                    Stopwatch newStuffWatch = Stopwatch.StartNew();
                    //Point3D giverPoint = new Point3D(questGiver.X, questGiver.Y, questGiver.Z);
                    if (worldNPCs == null)
                        {
                            Debug($"Worldnpcs null");
                            continue;
                        }
                    //List<GameNPC> potentialStepEnemies = regionMobs.Where(a => a.Level >= 5 && a.CurrentZone != null && a.CurrentZone.ID == zone.ZoneID && !a.CurrentZone.IsRvR && a.GetDistanceTo(giverPoint) <= maxRadius * 3 && QuestGenBase.IsQuestStepOk(a)).ToList();
                    List<GameNPC> potentialStepEnemies = new();
                    foreach (GameNPC candidateNpc in worldNPCs)
                    {
                        if (candidateNpc.CurrentZone != null &&
                            !candidateNpc.CurrentZone.IsRvR &&
                            candidateNpc.Level >= 5 &&
                            candidateNpc.CurrentZone.ID == zone.ZoneID &&
                            QuestGenBase.IsQuestStepOk(candidateNpc))
                        {
                            potentialStepEnemies.Add(candidateNpc);
                        }
                    }
                    newStuffWatch.Stop();
                    Debug($"NewStuffWatch {newStuffWatch.ElapsedMilliseconds}ms");

                    //crappy workaround so bosses are labelled... bosses
                    foreach (GameNPC mob in potentialStepEnemies)
                    {
                        if (!mob.AfterAddToWorldHook)
                        {
                            mob.OnAfterAddToWorld();
                        }
                    }

                    Stopwatch potentialStepEnemiesWatch = new Stopwatch();
                    potentialStepEnemiesWatch.Start();
                   /* potentialStepEnemies = potentialStepEnemies.Where(a =>
                    {
                        if (QuestGen.IsMobNameUsed(a.Name))
                        {
                            return false;
                        }
                        int ourGiverDistance = a.GetDistanceTo(giverPoint);
                        int minDistance = (int)((double)ourGiverDistance * 0.6);
                        //var muchCloserPotentialGivers = regionPotentialGiversNPCs.Count(p => p.GetDistanceTo(questGiver) <= minDistance);
                        var muchCloserPotentialGivers = regionPotentialGiversNPCs.Where(p => a.GetDistanceTo(p) <= minDistance).ToList();
                        if (muchCloserPotentialGivers.Count >= 5)
                        {
                            
                            Debug($"{a.Name} has much closer givers, skip {a.X},{a.Y}");
                            return false;
                        }
                        return true;
                    }).ToList();*/
                    if (potentialStepEnemies.Count < 3)
                    {
                            Debug($"{questGenZone.Name} has less than 3 stepEnemies {potentialStepEnemies.Count}");
                        continue;
                    }
                    potentialStepEnemiesWatch.Stop();
                    Debug($"potentialStepEnemiesWatch took {potentialStepEnemiesWatch.ElapsedMilliseconds}ms for {potentialStepEnemies.Count} mobs ({potentialStepEnemies.Count} potentialStepEnemies)");


                    for (int enemyIndex = potentialStepEnemies.Count - 1; enemyIndex >= 0; enemyIndex--)
                    {
                        if (QuestGenBase.IsMobNameUsed(potentialStepEnemies[enemyIndex].Name))
                        {
                            potentialStepEnemies.RemoveAt(enemyIndex);
                        }
                    }
                    potentialStepEnemies.Shuffle();



                    List<DbMob> stepNpcs = new List<DbMob>();


                    BTCache.Update<int>(failsInARowCacheKey, (current) => 0, 99999999);

                    //                    allDbSteps.Clear();
                    QuestGen questGen = new QuestGen(levelrange, allDbSteps);
                    questGen.Region = region;

                    if (questGen.QuestGiver != null)
                    {
                        newQuestRegionIds.Add(questGen.QuestGiver.CurrentRegionID);
                        if (questGen.FirstStepTarget != null)
                        {
                            newQuestRegionIds.Add(questGen.FirstStepTarget.CurrentRegionID);
                        }
                    }
                    
                    genAttempts += 1;
                    QuestGenGenerationAttempt newDbQuestAttempt = await questGen.Generate(potentialStepEnemies, null);
                    if (newDbQuestAttempt.Error != null)
                    {
                        Debug($"Questgen error: {newDbQuestAttempt.Error}");
                    }
                    if (newDbQuestAttempt.DBQuest != null)
                    {
                        DBRewardQuest newDbQuest = newDbQuestAttempt.DBQuest;
                        DBRewardQuest newQuestInDb = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("Name").IsEqualTo(newDbQuest.Name).And(DB.Column("StartObject").IsEqualTo(newDbQuest.StartObject)).And(DB.Column("Summary").IsEqualTo(newDbQuest.Summary)));
                        if (newQuestInDb != null)
                        {
                            newQuests.Add(newQuestInDb);
                        }
                        else
                        {
                            log.Error($"newQuestInDb not found for questgen, this'll cause issues");
                        }

                        addedQuests += 1;
                        log.Info($"{loopId} - Generated quest {newDbQuest.Name} in {questGenZone.Name} for levelrange {levelrange.Min}>{levelrange.Max}, we thought we had {levelRangeQuestCount}, max is {maxQuestsPerRange(levelrange)}, zoneQuests {zoneQuests.Count}");
                        zoneQuests.Add(newDbQuest);
                        if (addedQuests >= maxToGen)
                        {
                            log.Info($"Generated enough quests, skipping rest");
                            break;
                        }
                    }

                }


            }
            log.Info($"QuestGen .Generate attempts {attempts}, genAttempts {genAttempts}");
            if (player != null)
            {
                newQuestRegionIds.Add(player.CurrentRegionID);
            }
            foreach (var quest in newQuests)
            {
                allDbQuests.Add(quest);
                log.Info($"Created quest {quest.Name} ({newQuests.Count} created)");

                // Do expensive work (DB query, NPC lookup) in async context before posting to game loop
                Stopwatch findNPCWatch = Stopwatch.StartNew();
                var dbQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("ID").IsEqualTo(quest.ID));
                GameNPC matchingNpc = null;

                foreach (var region in WorldMgr.GetAllRegions())
                {
                    if (!newQuestRegionIds.Contains(region.ID)) continue;
                    foreach (GameObject regionObject in region.Objects)
                    {
                        if (regionObject is GameNPC npcObj && DoesQuestMatchNPC(dbQuest, npcObj))
                        {
                            matchingNpc = npcObj;
                            break;
                        }
                    }
                    if (matchingNpc != null)
                        break;
                }
                findNPCWatch.Stop();
                log.Info($"findNPCWatch (async) took {findNPCWatch.ElapsedMilliseconds}ms");

                // Post minimal work to TriggerWriteService for thread-safe trigger operations
                TriggerWriteService.Instance.Post(static state =>
                {
                    var (questId, questName, npc, newRewardQuests, newQuests) = state;
                    Stopwatch refreshQuestWatch = Stopwatch.StartNew();
                    bool refresh = GameObject.RefreshQuest(questId);

                    if (!refresh)
                    {
                        log.Error($"Failed to refresh quest {questId}");
                        return;
                    }
                    refreshQuestWatch.Stop();
                    log.Info($"refreshQuestWatch took {refreshQuestWatch.ElapsedMilliseconds}ms");

                    if (npc != null)
                    {
                        log.Info($"New quest! {questName} - {questId} found npc, adding to it!");
                        npc.LoadDataQuests(null);

                        lock (newRewardQuests)
                        {
                            foreach (RewardQuestTemplate rewardQuestTemplate in npc.RewardQuestTemplates)
                            {
                                RewardQuestTemplate rewardQuest = rewardQuestTemplate;
                                if (newQuests.Exists(dbQuest => dbQuest.Summary == rewardQuest.Story))
                                {
                                    newRewardQuests.Add(rewardQuest);
                                }
                            }
                        }
                    }
                    else
                    {
                        log.Error($"New quest! {questName} - {questId} could not find npc");
                    }
                }, (quest.ID, quest.Name, matchingNpc, newRewardQuests, newQuests));
            }
            //  targetMob.LoadRewardQuests(client.Player);
            log.Info($"Done, added {addedQuests} quests  and {hmms} hmms  {wrongs} wrongs");
            log.Info($"newRewardQuests {newRewardQuests.Count}");

                string output = "";
                foreach (var questGenZone in QuestGenZones)
                {
                    output += $"new QuestGenZone({questGenZone.ZoneID}, \"{questGenZone.Name}\", {questGenZone.MinLevel}, {questGenZone.MaxLevel}),\n";
                }
                //System.IO.File.WriteAllText($"questgenzones.txt", output);
                return newRewardQuests;
            }
            finally
            {
                // Clear the flag when TryGenerate completes
                isTryGenerateRunning = false;
            }
        }

        static eRealm[] ALL_REALMS = { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia };

        public static bool DoesQuestMatchNPC(DBRewardQuest quest, GameNPC npc)
        {
            // var startCriteria = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, object>>(Newtonsoft.Json.JsonConvert.SerializeObject(quest.StartObject));
            var startCriteria = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, object>>(quest.StartObject.ToString());

            return BTUtils.DoesNPCMatchStartCriteria(startCriteria, npc.Name, npc.InternalID, npc.GetType().FullName, npc.CurrentRegionID, quest.ID.ToString());

        }
        public static DbMob FindTownInfluenceController(int regionId, int sourceX, int sourceY, int sourceZ)
        {
            List<DbMob> townInfluenceMobs = GameServer.Database.SelectObjects<DbMob>(
                DB.Column("ClassType").IsEqualTo("Blackthorn.GS.NPCArea_TownInfluence").And(DB.Column("Region").IsEqualTo(regionId))
            ).ToList();
            foreach (DbMob townMob in townInfluenceMobs)
            {
                // Calculate distance (squared) between the mobs
                int deltaX = townMob.X - sourceX;
                int deltaY = townMob.Y - sourceY;
                int distanceSquared = (deltaX * deltaX) + (deltaY * deltaY);

                if (townMob.GetDistanceTo(sourceX, sourceY, sourceZ) <= 10000)
                {
                    double distance = Math.Sqrt(distanceSquared);
                    return townMob;
                }
            }
            return null;
        }

        private static readonly Lock townnpcsLock = new();
        static Dictionary<ushort, List<NPCArea_TownInfluence>> regionIdXTownNPCs = new Dictionary<ushort, List<NPCArea_TownInfluence>>();
        public static NPCArea_TownInfluence FindTownInfluenceController(ushort regionId, int sourceX, int sourceY, int sourceZ)
        {
            lock (townnpcsLock)
            {
                if (!regionIdXTownNPCs.ContainsKey(regionId))
                {
                    regionIdXTownNPCs.Add(regionId, GetTownInfluenceNpcs(regionId));
                }
            }
            if (!regionIdXTownNPCs.ContainsKey(regionId))
            {
                return null;
            }

            List<NPCArea_TownInfluence> npcs = regionIdXTownNPCs[regionId];
            if (npcs == null)
            {
                return null;
            }
            foreach (NPCArea_TownInfluence townMob in npcs)
            {
                // Calculate distance (squared) between the mobs
                int deltaX = townMob.X - sourceX;
                int deltaY = townMob.Y - sourceY;
                int distanceSquared = (deltaX * deltaX) + (deltaY * deltaY);

                if (townMob.GetDistanceTo(new Point3D(sourceX, sourceY, sourceZ)) <= 10000)
                {
                    double distance = Math.Sqrt(distanceSquared);
                    return townMob;
                }
            }
            return null;
        }

        public static NPCArea_TownInfluence FindNearestTownInfluenceController(ushort regionId, int sourceX, int sourceY, int sourceZ)
        {
            lock (townnpcsLock)
            {
                if (!regionIdXTownNPCs.ContainsKey(regionId))
                {
                    regionIdXTownNPCs.Add(regionId, GetTownInfluenceNpcs(regionId));
                }
            }
            if (!regionIdXTownNPCs.ContainsKey(regionId))
            {
                return null;
            }

            List<NPCArea_TownInfluence> npcs = regionIdXTownNPCs[regionId];
            if (npcs == null || npcs.Count == 0)
            {
                return null;
            }

            NPCArea_TownInfluence nearestTown = null;
            double nearestDistance = double.MaxValue;

            foreach (NPCArea_TownInfluence townMob in npcs)
            {
                double distance = townMob.GetDistanceTo(new Point3D(sourceX, sourceY, sourceZ));
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearestTown = townMob;
                }
            }

            return nearestTown;
        }

        private static List<NPCArea_TownInfluence> GetTownInfluenceNpcs(ushort regionId)
        {
            List<NPCArea_TownInfluence> npcs = new();
            foreach (GameNPC npc in WorldMgr.GetNPCsByType(typeof(NPCArea_TownInfluence), regionId))
            {
                if (npc is NPCArea_TownInfluence townInfluence)
                {
                    npcs.Add(townInfluence);
                }
            }

            return npcs;
        }

        //badly optimised, we should create a dict initially then just use that but im being lazy
        static Dictionary<int, List<DBRewardQuest>> GetZoneQuestsDict(List<DBRewardQuest> allDbQuests)
        {
            Dictionary<int, List<DBRewardQuest>> dict = new();
            foreach (var quest in allDbQuests)
            {
                if (quest.Metadata == null) continue;
                try
                {
                    QuestMetadata eemetadata = quest.Metadata;
                    if (eemetadata != null)
                    {
                        if (dict.ContainsKey(eemetadata.ZoneID))
                        {
                            dict[eemetadata.ZoneID].Add(quest);
                        }
                        else
                        {
                            dict.Add(eemetadata.ZoneID, new List<DBRewardQuest>() { quest });
                        }
                    }

                }
                catch (Exception e)
                {
                }
            }
            return dict;
        }

        static DbZone GetZone(int regionId, int x, int y)
        {
            int zoneX = (int)(Math.Floor((double)x / 8192));
            int zoneY = (int)(Math.Floor((double)y / 8192));

            foreach (var zone in allDbZones)
            {
                if (zone.RegionID != regionId) continue;
                bool satX = zoneX >= zone.OffsetX && zoneX < zone.OffsetX + zone.Width;
                bool satY = zoneY >= zone.OffsetY && zoneY < zone.OffsetY + zone.Height;
                if (satX && satY)
                {
                    return zone;
                }
            }
            return null;

        }
    }
    public class EnemyToKill
    {
        public GameNPC Mob
        {
            get;
            set;
        }
        public int Count
        {
            get;
            set;
        }
    }
    public class QuestInfoWrapper
    {
        public QuestInfo quest
        {
            get;
            set;
        }
    }
    public class QuestInfo
    {
        public string name
        {
            get;
            set;
        }
        public string story
        {
            get;
            set;
        }
    }
    public class LevelRange
    {
        public LevelRange(int min, int max)
        {
            this.Min = min;
            this.Max = max;
        }
        public int Min
        {
            get;
            set;
        }
        public int Max
        {
            get;
            set;
        }
    }
    public class QuestGenMob
    {
        public QuestGenMob(GameNPC mob)
        {
            this.Mob = mob;
            this.Point = new Point3D(mob.X, mob.Y, mob.Z);
        }
        public GameNPC Mob
        {
            get;
            set;
        }
        public Point3D Point
        {
            get;
            set;
        }
    }
    public class QuestGenZone
    {
        public QuestGenZone(int zoneId, string name, int minLevel, int maxLevel)
        {
            this.ZoneID = zoneId;
            this.Name = name;
            this.MinLevel = minLevel;
            this.MaxLevel = maxLevel;
        }
        public int ZoneID
        {
            get;
            set;
        }
        public string Name
        {
            get;
            set;
        }
        public int MinLevel
        {
            get;
            set;
        }
        public string MinTest
        {
            get;
            set;
        }
        public int MaxLevel
        {
            get;
            set;
        }
    }
}
