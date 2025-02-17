using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using Blackthorn.GS;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Scripts;
using DOL.GS.Scripts.discord;
using DOL.GS.Spells;
using ECS.Debug;
using log4net;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Caching.Memory;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class DeprecDynamicQuestGenService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const string SERVICE_NAME = nameof(DeprecDynamicQuestGenService);
        private static long lastTick = 0;


        private const long TICK_INTERVAL = 30000; // 1m


        static bool running = false;

        public static void Debug(string msg)
        {
            //Console.WriteLine(msg);
        }

        public static void Error(string msg)
        {
            Console.WriteLine(msg);
        }
        private static IMemoryCache _cache = null;
        static T cache<T>(string key, Func<T> func)
        {
            var doo = _cache.Get<T>(key);
            if (doo != null) return doo;
            var res = func();
            _cache.Set(key, res);
            return res;
        }
        public static void Tick(bool isDebugging = false)
        {
            if (_cache == null)
            {
                _cache = new MemoryCache(new MemoryCacheOptions());
            }
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);

            if (lastTick + TICK_INTERVAL <= GameLoop.GameLoopTime)
            {
                Debug($"DeprecDynamicQuestGenService looping");

                if (running)
                {
                    //Console.WriteLine("DynamicQuestGenService Already running");
                    return;
                }
                try
                {
                    running = true;
                    lastTick = GameLoop.GameLoopTime;
                    Task.Factory.StartNew(TryGenerate).ContinueWith(task =>
                    {
                        if (task.Exception != null)
                        {
                            foreach (Exception e in task.Exception.InnerExceptions)
                            {
                                if (log.IsErrorEnabled)
                                    log.Error(e);
                            }
                        }
                        running = false;
                    });

                }
                catch (Exception e)
                {
                    running = false;
                }

            }
            else
            {

                Diagnostics.StopPerfCounter(SERVICE_NAME);
            }

        }



        static List<DbZone> allDbZones = null;
        static List<DbRegion> allDbRegions = null;



        static List<LevelRange> LEVEL_RANGES = new List<LevelRange>()
        {
            new LevelRange(1, 2),
            new LevelRange(3, 4),
            new LevelRange(5, 6),
            new LevelRange(7, 8),
            new LevelRange(9, 10),
            new LevelRange(11, 12),
            new LevelRange(13, 15),
            new LevelRange(16, 18),
            new LevelRange(19, 21),
            new LevelRange(22, 24),
            new LevelRange(25, 26),
            new LevelRange(26, 29),
            new LevelRange(30, 33),
            new LevelRange(34, 37),
            new LevelRange(38, 41),
            new LevelRange(42, 45),
            new LevelRange(46, 49),
            new LevelRange(50, 50),


        };

        static Dictionary<int, int> zoneFailures = new Dictionary<int, int>();


        static List<QuestGenZone> QuestGenZones = new List<QuestGenZone>() { };
        public static async Task TryGenerate()
        {
            Console.WriteLine("TryGenerate");

            if (!ServerProperties.Properties.ENABLE_DYNAMIC_QUEST_GEN)
            {
                return;
            }
            if (allDbZones == null)
            {
                allDbZones = GameServer.Database.SelectAllObjects<DbZone>().ToList();
                allDbRegions = GameServer.Database.SelectAllObjects<DbRegion>().ToList();
            }


            List<DBRewardQuestStep> allDbSteps = GameServer.Database.SelectAllObjects<DBRewardQuestStep>().ToList();
            List<DBRewardQuest> allDbQuests = GameServer.Database.SelectAllObjects<DBRewardQuest>().ToList();

            Dictionary<int, QuestMetadata> questIdXMetadata = allDbQuests.Where(a => a.Metadata != null).ToDictionary(a => a.ID, a => Newtonsoft.Json.JsonConvert.DeserializeObject<QuestMetadata>(a.Metadata.ToString()));
            allDbQuests = allDbQuests.Where(A => A.EndTime.Year == 1 || DateTime.UtcNow < A.EndTime).ToList();
            List<DbZonePoint> allZonePoints = GameServer.Database.SelectAllObjects<DbZonePoint>().ToList();
            allDbSteps = allDbSteps.Where(a => allDbQuests.Exists(b => b.ID == a.QuestID)).ToList();

            List<ushort> validRegionIds = new List<ushort>();
            validRegionIds.Add(239);
            validRegionIds.Add(240);
            validRegionIds.Add(241);

            validRegionIds.AddRange(allZonePoints.Where(A => validRegionIds.Contains(A.SourceRegion)).Select(A => A.TargetRegion).Distinct().ToList());
            validRegionIds.Remove(2);
            validRegionIds.Remove(102);
            validRegionIds.Remove(202);

            validRegionIds.Remove(120); //jord
            validRegionIds.Remove(10); //camelot
            validRegionIds.Remove(201); //tnn
            List<DBRewardQuest> newQuests = new();
            List<int> newQuestRegionIds = new();

            int addedQuests = 0;
            int hmms = 0;
            int wrongs = 0;


            //4th oct 2024 - thisis probably gonna be really slow & since it'll be calleed regularly, it probably needs to be optimised (the whole thing lol)
            //also as of rn, if a mob is dead, it cant become a target during gen, that's quite bad.. we should select mobs directly from the db i think

            List<string> currentKillTargets = new List<string>();
            foreach (var step in allDbSteps)
            {
                if (step.RequirementType == "KillMob" && step.Requirement != null)
                {
                    dynamic obj = Newtonsoft.Json.JsonConvert.DeserializeObject<dynamic>(step.Requirement.ToString());
                    string target = obj.equals.Target.Name;
                    // Console.WriteLine($"Target {target}");
                    currentKillTargets.Add(target);
                }
            }
            Console.WriteLine($"Currently got {currentKillTargets.Count} currentKillTargets");

            List<int> zoneIgnoreList = allDbZones.Where(a => a.InGame == false).Select(A => A.ZoneID).ToList();
            zoneIgnoreList.Add(120);
            bool finish = false;

            List<string> alchemyIngredientsIds = new List<string>() {
                "Ancient_Troll_Blood", "Ancient_Giant_Blood", "ancient_crushed_focus_stone", "ancient_mirror", "ancient_pure_mercury"
            };
            List<DbItemTemplate> alchemyIngredients = alchemyIngredientsIds.Select(a => GameServer.Database.FindObjectByKey<DbItemTemplate>(a)).ToList();

            const int maxQuestsPerRange = 2;
            int questsPerZone = LEVEL_RANGES.Count * maxQuestsPerRange;
            foreach (var region in WorldMgr.GetAllRegions())
            {
                if (region.IsHousing) continue;
                if (finish) break;
                if (!validRegionIds.Contains(region.ID)) continue;
                // if (region.ID != client.Player.CurrentRegionID) continue;

                List<DbMob> regionPotentialGiversNPCs = GameServer.Database.SelectObjects<DbMob>(DB.Column("Region").IsEqualTo(region.ID).And(DB.Column("Realm").IsGreaterThan(0))).Where(a => IsQuestGiverOk(a)).ToList();

                // if (region.ID != 200) continue;

                foreach (var zone in region.Zones.OrderBy(a => System.Guid.NewGuid().ToString()))
                {
                    QuestGenZone questGenZone = QuestGenZones.FirstOrDefault(a => a.ZoneID == zone.ID);
                    if (questGenZone != null) continue;

                    int zoneCurrentCount = 0;
                    foreach (var quest in allDbQuests)
                    {
                        if (quest.Metadata == null) continue;
                        //    string json = Newtonsoft.Json.JsonConvert.SerializeObject(quest.Metadata);
                        try
                        {
                            QuestMetadata eemetadata = JsonConvert.DeserializeObject<QuestMetadata>(quest.Metadata.ToString());
                            if (eemetadata != null && eemetadata.ZoneID == zone.ID)
                            {
                                zoneCurrentCount += 1;
                            }

                        }
                        catch (Exception e)
                        {
                            // Console.WriteLine($"Exxception {e.Message} {quest.ID}");
                        }
                    }
                    //Console.WriteLine($"{zone.Description} has {zoneCurrentCount} needs {questsPerZone}");
                    if (zoneCurrentCount > questsPerZone)
                    {
                        Console.WriteLine($"{zone.Description} already has enough quests ({questsPerZone})");
                        continue;
                    }
                    // if (zone.ID > 203) continue;
                    // Debug($"Trying to add quests to {zone.Description}");
                    if (zoneIgnoreList.Contains(zone.ID)) continue;
                    // Debug($"Trying to add quests to {zone.Description} 2");


                    int minX = (zone.XOffset * 1);
                    int maxX = ((zone.XOffset + zone.Width));// * 8192); ;

                    int minY = (zone.YOffset * 1);
                    int maxY = ((zone.YOffset + zone.Height));// * 65536);

                    if (zoneFailures.ContainsKey(zone.ID))
                    {
                        // Console.WriteLine($"{zone.Description} has {zoneFailures[zone.ID]} failures");
                        if (zoneFailures[zone.ID] >= 10)
                        {
                            //  Console.WriteLine($"Skip {zone.Description} failed over 10 times");
                            //  continue;
                        }
                    }

                    Stopwatch potentialStepEnemiesWatch = new Stopwatch();
                    potentialStepEnemiesWatch.Start();
                    //List<DbMob> potentialStepEnemies = GameServer.Database.SelectObjects<DbMob>(DB.Column("Region").IsEqualTo(region.ID).And(DB.Column("Realm").IsEqualTo(0))).Where(a => IsQuestStepOk(a)).ToList();
                    List<DbMob> potentialStepEnemies = GameServer.Database.SelectObjects<DbMob>(DB.Column("Region").IsEqualTo(region.ID).And(DB.Column("Realm").IsEqualTo(0).And(DB.Column("X").IsGreaterOrEqualTo(minX).And(DB.Column("X").IsLessOrEqualTo(maxX).And(DB.Column("Y").IsGreaterOrEqualTo(minY).And(DB.Column("Y").IsLessOrEqualTo(maxY))))))).Where(a => IsQuestStepOk(a)).ToList();
                    potentialStepEnemiesWatch.Stop();


                    if (questGenZone == null)
                    {
                        int mobsMinLevel = potentialStepEnemies.Where(a => a.Level > 0).Min(b => b.Level);

                        int minLevel = 0;
                        for (int i = 80; i >= 1; i--)
                        {
                            if (potentialStepEnemies.Where(a => a.Level == i).ToList().Count > 10 && potentialStepEnemies.Where(a => a.Level == i).GroupBy(a => a.Name).ToList().Count >= 2)
                            {
                                minLevel = i;
                            }
                        }


                        int maxLevel = 0;
                        for (int i = 1; i <= 80; i++)
                        {
                            if (potentialStepEnemies.Where(a => a.Level == i).ToList().Count > 10 && potentialStepEnemies.Where(a => a.Level == i).GroupBy(a => a.Name).ToList().Count >= 2)
                            {
                                maxLevel = i;
                            }
                        }
                        /*
                        questGenZone = new QuestGenZone()
                        {
                            MinTest = potentialStepEnemies.Where(a => a.Level == minLevel).FirstOrDefault()?.Name,
                            MinLevel = minLevel,
                            MaxLevel = maxLevel,
                            ZoneID = zone.ID,
                            Name = zone.Description
                        };
                        QuestGenZones.Add(questGenZone);*/
                    }

                    if (potentialStepEnemies.Count == 0)
                    {
                        Console.WriteLine($"Nothing in ");
                    }
                    if (potentialStepEnemiesWatch.ElapsedMilliseconds > 1000)
                    {
                        Console.WriteLine(" ");
                        Console.WriteLine($"potentialStepEnemiesWatch took {potentialStepEnemiesWatch.ElapsedMilliseconds} ms for {potentialStepEnemies.Count} mobs in {region.ID} {zone.Description}");
                    }
                    /*Console.WriteLine($"X: {minX} - {maxX}  ({zone.XOffset}, {zone.YOffset} WIDTTH: {zone.Width}");
                    Console.WriteLine($"Y: {minY} - {maxY}");*/

                    /*List<DbMob> potentialStepNPCs = GameServer.Database.SelectObjects<DbMob>(DB.Column("Region").IsEqualTo(region.ID).And(DB.Column("X").IsGreaterOrEqualTo(minX).And(DB.Column("X").IsLessOrEqualTo(maxX).And(DB.Column("Y").IsGreaterOrEqualTo(minY).And(DB.Column("Y").IsLessOrEqualTo(maxY)).And(DB.Column("Realm").IsGreaterThan(0)))))).Where(a => IsQuestStepOk(a)).ToList();
                    potentialStepNPCs.Shuffle();*/

                    /*
                    if (potentialStepNPCs.Count == 0)
                    {
                        Debug($"No potential step npcs");
                        continue;
                    }*/

                    /* this code is all fucked, we're not doing any of the (6 mobs in area check) etc because of the if statemnets */

                    int addedForLevelRange = 0;
                    Stopwatch levelrangesWatch = new Stopwatch();
                    levelrangesWatch.Start();
                    Debug($"Trying to add quests to {zone.Description} 3");
                    foreach (var levelrange in LEVEL_RANGES)
                    {
                        //int currentZoneQuestCount = allDbQuests.Where(a => questIdXMetadata.ContainsKey(a.ID) && questIdXMetadata[a.ID].ZoneID == zone.ID).ToList().Count;
                        int currentZoneQuestCount = allDbQuests.Where(a => questIdXMetadata.ContainsKey(a.ID) && questIdXMetadata[a.ID].ZoneID == zone.ID && a.MinLevel == levelrange.Min && a.MaxLevel == levelrange.Max).ToList().Count;
                        Debug($"Zone {zone.Description} currently has {currentZoneQuestCount} ");

                        for (int questPerZone = currentZoneQuestCount; questPerZone < maxQuestsPerRange; questPerZone++)
                        {
                            if (addedQuests >= 5) { Debug($"Generated max, break"); finish = true; break; }


                            potentialStepEnemies = potentialStepEnemies.Where(a => !currentKillTargets.Contains(a.Name)).ToList();

                            // DbMob killTarget = potentialStepEnemies.Where(a => a.Realm == 0 && GetZone(a.Region, a.X, a.Y)?.ZoneID == zone.ID).OrderBy(a => System.Guid.NewGuid()).FirstOrDefault();

                            potentialStepEnemies.Shuffle();

                            //  DbMob killTarget = potentialStepEnemies.Where(a => a.Level == levelrange.Max && a.Realm == 0 && GetZone(a.Region, a.X, a.Y)?.ZoneID == zone.ID).OrderBy(a => System.Guid.NewGuid()).FirstOrDefault();
                            DbMob killTarget = null;
                            foreach (DbMob potential in potentialStepEnemies)
                            {
                                if (potential.Level != levelrange.Max) continue;
                                killTarget = potential;
                            }
                            if (killTarget == null)
                            {
                                Debug($"No kill target in {zone.ID} {zone.Description} for range {levelrange.Min}-{levelrange.Max} there are {potentialStepEnemies.Count} potentialStepEnemies");
                                continue;
                            }

                            DbZone killTargetZone = GetZone(killTarget.Region, killTarget.X, killTarget.Y);
                            if (killTargetZone == null)
                            {
                                Error($"Can't find zone for killtarget {killTarget.Region}");
                                continue;
                            }

                            byte questLevel = killTarget.Level;
                            Debug($"KillTArget {killTarget.Name} Level {killTarget.Level}");
                            //questlvl = 20
                            // 16-21
                            /*
                            byte minLevel = (byte)(questLevel - 3);
                            byte maxLevel = (byte)(questLevel);
                            if (questLevel < 10)
                            {
                                minLevel = (byte)(questLevel - 1);
                                maxLevel = (byte)(questLevel + 1);
                            }
                            if (minLevel < 1)
                            {
                                minLevel = 1;
                            }
                            */
                            byte minLevel = (byte)levelrange.Min;
                            byte maxLevel = (byte)levelrange.Max;

                            DbMob questGiver = null;
                            var dbRegion = allDbRegions.Where(a => a.RegionID == killTarget.Region).FirstOrDefault();
                            if (dbRegion == null)
                            {
                                Error($"No region found for {killTarget.Region}");
                                continue;
                            }
                            switch (region.IsDungeon)
                            {
                                case false:
                                    if (killTarget.Level >= 38 && Util.Chance(20))
                                    {

                                    }
                                    for (int distance = 20000; distance <= 100000; distance += 10000)
                                    {
                                        questGiver = FindNormalQuestGiver(distance, minLevel, maxLevel, allZonePoints, killTarget, regionPotentialGiversNPCs, allDbQuests);

                                        if (questGiver != null) break;
                                    }
                                    break;
                                case true:

                                    Debug($"grabbing dungeon for {region.ID}");
                                    for (int maxDungeonDistance = 20000; maxDungeonDistance <= 100000; maxDungeonDistance += 10000)
                                    {
                                        questGiver = FindDungeonQuestGiver(maxDungeonDistance, minLevel, maxLevel, allZonePoints, killTarget, allDbQuests);
                                        if (questGiver != null) break;
                                    }
                                    break;
                            }
                            if (questGiver == null)
                            {
                                //Error($"No quest giverff in {zone.ID} {region.Description}");
                                continue;
                            }
                            DbZone questGiverZone = GetZone(questGiver.Region, questGiver.X, questGiver.Y);
                            if (questGiverZone == null)
                            {
                                continue;
                            }
                            if (minLevel > 55)
                            {
                                Debug($"Something went wrong generatnig for {questGiver.Name}");
                                wrongs += 1;
                                continue;
                            }
                            string questName = "";
                            if (Util.Chance(50))
                            {
                                questName = $"{NAME_POSTFIXES[Util.Random(0, NAME_POSTFIXES.Count - 1)].Replace("{name}", questGiver.Name)}";
                            }
                            else
                            {
                                questName = $"{NAME_PREFIXES[Util.Random(0, NAME_PREFIXES.Count - 1)].Replace("{name}", questGiver.Name)}";
                            }
                            hmms += 1;

                            List<DbMob> stepNpcs = new List<DbMob>();

                            List<DBRewardQuestStep> questSteps = new List<DBRewardQuestStep>();

                            DBRewardQuest dbQuest = new DBRewardQuest()
                            {
                                Name = questName,
                                StartObjectID = questGiver.ObjectId,
                                Summary = $"This is a temporary [dynamic] quest which will be removed after Alpha testing, the purpose of this quest is to test our new Journal feature, which you can access via typing /j.\n\n " + questName + "\n",
                                MaxCount = 1,
                                MinLevel = minLevel,
                                MaxLevel = maxLevel,
                                FinishText = $"Quest complete!",
                                FinishType = (int)eQuestFinishType.Button,
                                FinalRewardItemTemplates = "",
                                FinishNPC = "",
                                StartQuestOnFinish = 0,
                                LastTimeRowUpdated = DateTime.UtcNow,
                                PlayerRequirement = null,
                                PlayerRequirementText = "",
                                AcceptText = "",
                                StartTime = DateTime.UtcNow,
                                Metadata = new QuestMetadata()
                                {
                                    ZoneID = killTargetZone.ZoneID,
                                    Realm = (byte)questGiver.Realm,
                                    GiverName = questGiver.Name,
                                    GiverZone = questGiverZone.Name,

                                }
                            };



                            dbQuest.NumberOfOptionalRewards = 1;
                            List<DbItemTemplate> addedItems = GetQuestRewards(killTarget, potentialStepEnemies, alchemyIngredients);
                            dbQuest.OptionalRewardItemTemplates = string.Join('|', addedItems.Select(A => A.Id_nb).ToList());
                            if (addedItems.Count == 0)
                            {
                                dbQuest.OptionalRewardItemTemplates = "";
                            }


                            dbQuest.StoryText = dbQuest.Summary;


                            int maxRange = minLevel >= 15 ? 100000 : 20000;
                            if (minLevel >= 40)
                            {
                                maxRange = 100000;
                            }
                            if (region.IsDungeon)
                            {
                                maxRange = 20000;
                            }
                            //dbQuest.Name += $" ({dbQuest.MinLevel}-{dbQuest.MaxLevel})";
                            int stepCount = 2;
                            if (Util.Chance(30) && questLevel > 10)
                            {
                                stepCount += 1;
                            }
                            if (Util.Chance(20) && questLevel > 10)
                            {
                                stepCount += 1;
                            }
                            if (stepCount < 3 && dbQuest.MinLevel >= 40)
                            {
                                stepCount = 3;
                            }
                            if (Util.Chance(40) && questLevel >= 40)
                            {
                                stepCount += 1;
                            }

                            stepCount = 1;



                            for (int i = 1; i <= stepCount; i++)
                            {
                                string stepRequirement = null;
                                EPlayerAction stepAction = EPlayerAction.None;
                                int count = 0;
                                string description = "";
                                int xOffset = 0;
                                int yOffset = 0;
                                int zoneID = 0;

                                if (i > 1 && Util.Chance(5) && !questSteps.Exists(a => a.RequirementType == EPlayerAction.EnhanceItem.GetStringValue()) && dbQuest.MinLevel < 45)
                                {
                                    stepAction = EPlayerAction.EnhanceItem;
                                    count = Util.Random(1, 3);
                                    if (dbQuest.MaxLevel < 10)
                                    {
                                        count = 1;
                                    }
                                    description = $"Enhance {count} level {dbQuest.MinLevel}+ items!";
                                    stepRequirement = "{\"equalsOrOver\":{\"Item\":{\"Level\": " + dbQuest.MinLevel + "}}}";
                                }
                                /*
                                else if (i > 1 && Util.Chance(15))
                                {
                                    stepAction = EPlayerAction.InteractWithNPC;
                                    count = 1;
                                    DbMob randomNPC = null;
                                    foreach (DbMob potential in potentialStepNPCs.Where(a => ((dbQuest.MinLevel > 10 && a.GetDistanceTo(killTarget) <= 50000) || (a.GetDistanceTo(killTarget) < 13000))).OrderBy(a => System.Guid.NewGuid().ToString()).OrderBy(a => System.Guid.NewGuid().ToString()))
                                    {
                                        if (stepNpcs.Exists(b => b.Name == potential.Name)) continue;
                                        DbMob stepNpcClose = stepNpcs.Where(a => a.GetDistanceTo(potential) < 50000).FirstOrDefault();
                                        if (stepNpcs.Count == 0 || stepNpcClose != null)
                                        {
                                            randomNPC = potential;
                                            break;
                                        }
                                    }
                                    if (randomNPC == null)
                                    {
                                        // Debug($"Something went wrong getting random npc");
                                        continue;
                                    }
                                    DbZone randomNPCZone = GetZone(randomNPC.Region, randomNPC.X, randomNPC.Y);
                                    if (randomNPCZone == null)
                                    {
                                        // Debug($"Something went wrong getting random npc zone");
                                        continue;
                                    }
                                    description = $"Find {randomNPC.Name} in {randomNPCZone.Name}!";
                                    xOffset = randomNPC.X - (randomNPCZone.OffsetX * 8192);// * 65536);
                                    yOffset = randomNPC.Y - (randomNPCZone.OffsetY * 8192);// * 65536);
                                    zoneID = randomNPCZone.ZoneID;
                                    stepNpcs.Add(randomNPC);
                                    // stepRequirement = "{\"Name\":\"" + randomNPC.Name + "\"}";
                                    stepRequirement = "{\"equals\":{\"Target\":{\"Name\":\"" + randomNPC.Name + "\"}}}";

                                }*/
                                else
                                {

                                    stepAction = EPlayerAction.KillMob;
                                    count = Util.Random(1, 5) * 3;
                                    if (killTarget.Name != killTarget.Name.ToLower())
                                    {
                                        count = 1;
                                    }
                                    else if (dbQuest.MinLevel < 5)
                                    {
                                        count = Util.Random(3, 5);
                                    }
                                    else if (dbQuest.MinLevel < 20)
                                    {
                                        count = Util.Random(2, 3) * 3;
                                    }
                                    else
                                    {
                                        count = Util.Random(5, 10) * 2;
                                    }

                                    DbMob randomMob = null;
                                    if (i == 1)
                                    {
                                        randomMob = killTarget;
                                    }
                                    string checkType = "";
                                    if (randomMob == null && Util.Chance(30)) //boss
                                    {
                                        checkType = "boss";

                                        var bosses = potentialStepEnemies.Where(a => a.GetDistanceTo(killTarget) < maxRange && a.Realm == (byte)eRealm.None && a.Level >= dbQuest.MinLevel && a.Level <= dbQuest.MaxLevel && a.Name != a.Name.ToLower() && a.GetDistanceTo(killTarget) >= 2000).ToList();
                                        bosses.Shuffle();

                                        foreach (DbMob potential in bosses.GroupBy(a => a.Name).Where(A => A.ToList().Count == 1))
                                        {
                                            if (stepNpcs.Exists(b => b.Name == potential.Name)) continue;
                                            if (allDbSteps.Exists(a => a.Description.Contains($"Kill {potential.Name}s ")))
                                            {
                                                continue;
                                            }
                                            DbMob stepNpcClose = stepNpcs.Where(a => a.GetDistanceTo(potential) < 50000).FirstOrDefault();

                                            if (stepNpcs.Count == 0 || stepNpcClose != null)
                                            {
                                                randomMob = potential;
                                                break;
                                            }
                                        }
                                        count = 1;
                                    }
                                    else if (randomMob == null)
                                    {
                                        checkType = "normal mobs";

                                        var potentials = potentialStepEnemies.Where(a => a.GetDistanceTo(killTarget) < maxRange && a.Realm == (byte)eRealm.None && a.Level >= dbQuest.MinLevel && a.Level <= dbQuest.MaxLevel && a.Name == a.Name.ToLower() && a.GetDistanceTo(killTarget) >= 2000).OrderBy(a => System.Guid.NewGuid().ToString());
                                        //Debug($"potentials {potentials.ToList().Count} alrdy {stepNpcs.Count} in there :<");
                                        foreach (DbMob potential in potentials)
                                        {
                                            if (stepNpcs.Exists(b => b.Name == potential.Name)) continue;

                                            if (allDbSteps.Exists(a => a.Description.Contains($"Kill {potential.Name} ")))
                                            {
                                                continue;
                                            }

                                            // List<GameNPC> sameNamedPotentials = potential.GetNPCsInRadius(30000).Where(a => a.Name == potential.Name).ToList();
                                            List<DbMob> sameNamedPotentials = potentialStepEnemies.Where(a => a.Name == potential.Name && a.GetDistanceTo(potential) < WorldMgr.VISIBILITY_DISTANCE).ToList();
                                            if (sameNamedPotentials.Count < 6) continue;


                                            DbMob stepNpcClose = stepNpcs.Where(a => a.GetDistanceTo(potential) < 50000).FirstOrDefault();
                                            if (stepNpcs.Count == 0 || stepNpcClose != null)
                                            {
                                                randomMob = potential;
                                                break;
                                            }
                                        }
                                    }
                                    if (randomMob == null)
                                    {
                                        Debug($"Something went wrong getting random {checkType} between {dbQuest.MinLevel} - {dbQuest.MaxLevel} maxRange:{maxRange}");
                                        continue;
                                    }
                                    DbZone randomMobZone = GetZone(randomMob.Region, randomMob.X, randomMob.Y);
                                    if (randomMobZone == null)
                                    {
                                        Debug($"Can't find zone for randomMobZone {randomMob.Region}");
                                        continue;
                                    }
                                    description = $"Slay {randomMob.Name}s in {randomMobZone.Name}!";
                                    if (count == 1)
                                    {
                                        description = $"Slay {randomMob.Name} in {randomMobZone.Name}!";

                                    }
                                    currentKillTargets.Add(randomMob.Name);
                                    potentialStepEnemies = potentialStepEnemies.Where(a => a.Name != randomMob.Name).ToList();


                                    //stepRequirement = "{\"Name\":\"" + randomMob.Name + "\"}";
                                    stepRequirement = "{\"equals\":{\"Target\":{\"Name\":\"" + randomMob.Name + "\"}}}";
                                    //xOffset = randomMob.CurrentZone.XOffset +  randomMob.CurrentZone.Width
                                    xOffset = randomMob.X - (randomMobZone.OffsetX * 8192);// * 65536);
                                    yOffset = randomMob.Y - (randomMobZone.OffsetY * 8192);// * 65536);
                                    zoneID = randomMobZone.ZoneID;
                                    stepNpcs.Add(randomMob);


                                }
                                DBRewardQuestStep dbStep = new DBRewardQuestStep()
                                {
                                    Description = description,
                                    Requirement = stepRequirement == null ? null : Newtonsoft.Json.JsonConvert.SerializeObject(stepRequirement),
                                    RequirementType = stepAction.GetStringValue(),
                                    XOffset = xOffset,
                                    YOffset = yOffset,
                                    ZoneID = zoneID,
                                    Dirty = true,
                                    RepeatNo = (ushort)count
                                };
                                //GameServer.Database.AddObject(dbStep);

                                dbQuest.StoryText += $"{dbStep.Description}\n";
                                questSteps.Add(dbStep);

                            }
                            if (questSteps.Count <= 0)
                            {
                                //Debug($"Something went wrong with {npc.Name}");
                                wrongs += 1;
                                continue;
                            }
                            if (!questSteps.Exists(a => a.RequirementType == EPlayerAction.KillMob.GetStringValue()))
                            {

                                Debug($"No kill step, can't do it");
                                wrongs += 1;
                                continue;
                            }
                            //GameServer.Database.AddObject(dbQuest);

                            string race = ((eRace)questGiver.Race).ToString();
                            var questInfo = await GetQuestInfo(questGiver.Name, questGiverZone.Name, race, killTarget.Name, questSteps[0].RepeatNo);
                            if (questInfo == null)
                            {
                                Console.WriteLine($"noooo :(");
                                WebhookMessage.LogError($"Questinfo null:(");
                            }
                            else
                            {
                                Console.WriteLine($"Woo got {questInfo.name}");
                                questName = questInfo.name;
                                dbQuest.Name = questName;
                                dbQuest.StoryText = questInfo.story;
                                dbQuest.Summary = questInfo.story;
                            }
                            if (allDbQuests.Exists(b => b.Name == dbQuest.Name))
                            {
                                Console.WriteLine($"There's already a quest called {dbQuest.Name}");
                                return;
                            }
                            Debug($"Generated {questName} level {dbQuest.MinLevel} - {dbQuest.MaxLevel} in {killTargetZone.Name}");

                            int mult = killTarget.Name != killTarget.Name.ToLower() ? 10 : questSteps[0].RepeatNo;
                            if (dbQuest.MaxLevel < 5)
                            {
                                dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(questLevel) * stepCount * 3 * mult);
                            }
                            else
                            {

                                dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(questLevel) * stepCount * 2 * mult);
                            }
                            /*
                            if (dbQuest.MaxLevel < 7)
                            {
                                dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(dbQuest.MaxLevel - 1) * stepCount * 10);

                            }
                            else
                            {
                                dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(dbQuest.MaxLevel - 1) * stepCount * 10);
                            }*/
                            int moneyLvl = questLevel + 1;
                            if (moneyLvl < 1) moneyLvl = 1;
                            int minLoot = 2 + ((moneyLvl * moneyLvl * moneyLvl) >> 3);

                            long moneyCount = minLoot + Util.Random(minLoot >> 1);
                            moneyCount = (long)((double)moneyCount * ServerProperties.Properties.MONEY_DROP);
                            moneyCount = moneyCount * mult;
                            dbQuest.RewardMoney = moneyCount;

                            //  Debug("Story " + dbQuest.StoryText);
                            string uuid = System.Guid.NewGuid().ToString().Replace("-", "");
                            string sql = "insert into rewardquest (Name, StartObjectID, Summary, StoryText, AcceptText, MaxCount, MinLevel, MaxLevel, RewardMoney, RewardXP, FinishType, Type, StartTime, Metadata, UUID, OptionalRewardItemTemplates, NumberOfOptionalRewards) values (";
                            sql += $"'{GameServer.Database.Escape(dbQuest.Name)}', '{GameServer.Database.Escape(dbQuest.StartObjectID)}', '{GameServer.Database.Escape(dbQuest.Summary)}', '{GameServer.Database.Escape(dbQuest.StoryText)}',  '{GameServer.Database.Escape(dbQuest.AcceptText)}',";
                            sql += $" {dbQuest.MaxCount}, {dbQuest.MinLevel}, {dbQuest.MaxLevel}, {dbQuest.RewardMoney}, {dbQuest.RewardXP}, {dbQuest.FinishType}, {(int)EQuestType.DynamicTimed}, now(), '{GameServer.Database.Escape(Newtonsoft.Json.JsonConvert.SerializeObject(dbQuest.Metadata))}', '{uuid}', '{GameServer.Database.Escape(dbQuest.OptionalRewardItemTemplates)}', {dbQuest.NumberOfOptionalRewards}";
                            sql += ");";
                            Debug(sql);
                            allDbQuests.Add(dbQuest);
                            GameServer.Database.ExecuteNonQuery(sql);
                            DBRewardQuest questInDb = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(uuid).And(DB.Column("StartObjectID").IsEqualTo(questGiver.ObjectId)));
                            if (!questIdXMetadata.ContainsKey(questInDb.ID))
                            {
                                questIdXMetadata.Add(questInDb.ID, dbQuest.Metadata as QuestMetadata);
                            }
                            foreach (var dbstep in questSteps)
                            {
                                allDbSteps.Add(dbstep);
                                dbstep.QuestID = questInDb.ID;
                                string stepSql = "insert into rewardqueststep (QuestID, Description, StepType, RepeatNo, XOffset, YOffset, ZoneID, Requirement, RequirementType) values (";
                                //stepSql += $"{dbstep.QuestID}, '{GameServer.Database.Escape(dbstep.Description)}', 3, {dbstep.RepeatNo}, {dbstep.XOffset}, {dbstep.YOffset}, {dbstep.ZoneID}, '{GameServer.Database.Escape(Newtonsoft.Json.JsonConvert.SerializeObject(dbstep.Requirement))}', '{GameServer.Database.Escape(dbstep.RequirementType)}'";
                                stepSql += $"{dbstep.QuestID}, '{GameServer.Database.Escape(dbstep.Description)}', 3, {dbstep.RepeatNo}, {dbstep.XOffset}, {dbstep.YOffset}, {dbstep.ZoneID}, ";
                                if (dbstep.Requirement == null)
                                {
                                    stepSql += "'{}'";
                                }
                                else
                                {
                                    // stepSql += $"'{GameServer.Database.Escape(Newtonsoft.Json.JsonConvert.SerializeObject(dbstep.Requirement))}'";
                                    // stepSql += $"'{Newtonsoft.Json.JsonConvert.SerializeObject(dbstep.Requirement).Replace("'", "\'").Replace("\"", "")}'";
                                    //stepSql += $"'{dbstep.Requirement.ToString().Replace("\"{", "{").Replace("}\"", "}")}'";
                                    stepSql += dbstep.Requirement;
                                }
                                stepSql += $", '{GameServer.Database.Escape(dbstep.RequirementType)}'";
                                stepSql += ");";
                                Debug(stepSql);
                                GameServer.Database.ExecuteNonQuery(stepSql);
                            }
                            addedForLevelRange += 1;
                            //questGiver.TempProperties.SetProperty("gen_q", true);
                            addedQuests += 1;
                            newQuests.Add(dbQuest);
                            newQuestRegionIds.Add(questGiver.Region);

                            if (addedQuests >= 50)
                            {
                                break;
                            }

                        }
                    }
                    levelrangesWatch.Stop();
                    //Console.WriteLine($"levelrangesWatch took {levelrangesWatch.ElapsedMilliseconds}ms");
                    if (addedForLevelRange == 0)
                    {
                        if (!zoneFailures.ContainsKey(zone.ID))
                        {
                            zoneFailures.Add(zone.ID, 0);
                        }
                        zoneFailures[zone.ID] += 1;
                    }
                }
            }
            GameObject.FillDQRewardQCache();
            foreach (var quest in newQuests)
            {
                foreach (var region in WorldMgr.GetAllRegions())
                {
                    if (!newQuestRegionIds.Contains(region.ID)) continue;
                    var npc = region.Objects.Where(a => a != null && a.InternalID == quest.StartObjectID).FirstOrDefault();
                    if (npc != null)
                    {
                        npc.LoadDQRewardQs(null);
                    }
                }
            }
            //  targetMob.LoadDQRewardQs(client.Player);
            Console.WriteLine($"Done, added {addedQuests} quests  and {hmms} hmms  {wrongs} wrongs");


            string output = "";
            foreach (var questGenZone in QuestGenZones)
            {
                output += $"new QuestGenZones({questGenZone.ZoneID}, \"{questGenZone.Name}\", {questGenZone.MinLevel}, {questGenZone.MaxLevel}),\n";
            }
            System.IO.File.WriteAllText($"questgenzones.txt", output);

        }
        static eRealm[] ALL_REALMS = { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia };


        public static List<DbItemTemplate> GetQuestRewards(DbMob killTarget, List<DbMob> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients)
        {
            var lootList = LootGeneratorTemplateSets.GetLootTemplatesForName(killTarget.LootListID.ToLower());
            var lootItems = new List<DbItemTemplate>();
            if (lootList != null && lootList.Values.Count > 0)
            {
                lootItems.AddRange(lootList.Values.Select(a => GameServer.Database.FindObjectByKey<DbItemTemplate>(a.ItemTemplateID)).Where(A => Math.Abs(A.Level - killTarget.Level) <= 3));
            }
            List<string> lootListsAdded = new List<string>()
            {
                killTarget.LootListID.ToLower()
            };
            int tries = 0;
            foreach (DbMob npc in potentialStepEnemies)
            {
                if (Math.Abs(npc.Level) - killTarget.Level >= 5) continue;

                if (lootListsAdded.Contains(npc.LootListID.ToLower())) continue;
                var otherNpcLootlist = LootGeneratorTemplateSets.GetLootTemplatesForName(npc.LootListID.ToLower());
                if (otherNpcLootlist != null && otherNpcLootlist.Values != null)
                {
                    lootItems.AddRange(otherNpcLootlist.Values.Select(a => GameServer.Database.FindObjectByKey<DbItemTemplate>(a.ItemTemplateID)).Where(A => Math.Abs(A.Level - killTarget.Level) <= 3));
                    lootListsAdded.Add(npc.LootListID.ToLower());
                    if (lootItems.Count > 10) break;
                }
            }
            lootItems.Shuffle();
            List<DbItemTemplate> addedItems = new List<DbItemTemplate>();
            foreach (var item in lootItems)
            {
                if (GlobalConstants.IsArmor(item.Object_Type))
                {
                    int currentArmorCount = addedItems.Where(a => GlobalConstants.IsArmor(item.Object_Type)).ToList().Count;
                    if (currentArmorCount < 1)
                    {
                        addedItems.Add(item);
                    }
                }
                else if (GlobalConstants.IsWeapon(item.Object_Type))
                {

                    int currentWeaponCount = addedItems.Where(a => GlobalConstants.IsWeapon(item.Object_Type)).ToList().Count;
                    if (currentWeaponCount < 1)
                    {
                        addedItems.Add(item);
                    }
                }
                else if (item.Object_Type == (int)eObjectType.Magical)
                {
                    int currentJewelryCount = addedItems.Where(a => a.Object_Type == (int)eObjectType.Magical).ToList().Count;
                    if (currentJewelryCount < 1)
                    {
                        addedItems.Add(item);
                    }
                }
            }
            if (killTarget.Level >= 35)
            {
                if (Util.Chance(20))
                {
                    alchemyIngredients.Shuffle();
                    addedItems.Add(alchemyIngredients.FirstOrDefault());
                }
            }
            addedItems = addedItems.OrderBy(a => a.Object_Type).ToList();
            return addedItems;
        }

        private static HttpClient _httpClient = new HttpClient();
        public static async Task<QuestInfo> GetQuestInfo(string startnpc, string zone, string race, string target, int count)
        {
            if (_httpClient == null)
            {
                _httpClient = new HttpClient();
            }
            if (race == "Unknown") race = "";
            string url = $"https://dol-db-editor-production.up.railway.app/api/ai/killquest?startnpc={startnpc}&zone={zone}&race={race}&target={target}&count={count}";
            Console.WriteLine(url);
            var result = await _httpClient.GetStringAsync(url);
            Console.WriteLine("Result is" + result);
            if (result.Contains("quests"))
            {
                WebhookMessage.LogError($"Quest gen api returned quests? weird");
                Console.WriteLine("Quests is weird");
                return null;
            }
            QuestInfoWrapper obj = Newtonsoft.Json.JsonConvert.DeserializeObject<QuestInfoWrapper>(result);
            return obj.quest;
        }
        static List<string> NAME_PREFIXES = new List<string>()
        {
            "A favor for {name}",
            "A request from {name}",
            "Orders from {name}",

        };
        static List<string> NAME_POSTFIXES = new List<string>()
        {
            "{name}'s orders",
            "{name}'s request",
            "{name}'s demands",
        };


        static bool IsQuestGiverOk(DbMob npc)
        {
            List<Type> ignoreList = new List<Type>()
            {
                typeof(GameGuard),
                typeof(GameTrainingDummy),
                typeof(ExplorationAreaControllerNPC),
                typeof(TeleportPoint),
            };

            if (ignoreList.Exists(a => a.FullName == npc.ClassType)) return false;
            if (npc.Name.StartsWith("ambient")) return false;
            if (npc.Name.Contains("horse")) return false;
            if (string.IsNullOrEmpty(npc.ObjectId)) return false;

            DOL.GS.GameNPC.eFlags flags = (DOL.GS.GameNPC.eFlags)npc.Flags;

            if (flags.HasFlag(GameNPC.eFlags.CANTTARGET)) return false;
            if (flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS)) return false;


            return true;
        }
        static bool IsQuestStepOk(DbMob npc)
        {
            List<Type> ignoreList = new List<Type>()
            {
                typeof(GameGuard),
                typeof(GameTrainingDummy),
                typeof(ExplorationAreaControllerNPC),
                typeof(ExploratonAreaControllerNPC),
                typeof(TeleportPoint),
                typeof(GameTrainingDummy),
                typeof(DPSDummy),
                typeof(HealDummy),
                typeof(HitbackDummy),
                typeof(ZonePointTarget),
                typeof(NPCArea_ZonePoint)
            };
            if (ignoreList.Exists(a => a.FullName == npc.ClassType)) return false;
            if (npc.Name.StartsWith("ambient")) return false;
            if (npc.Name.Contains("horse")) return false;
            if (string.IsNullOrEmpty(npc.ObjectId)) return false;

            DOL.GS.GameNPC.eFlags flags = (DOL.GS.GameNPC.eFlags)npc.Flags;

            if (flags.HasFlag(GameNPC.eFlags.CANTTARGET)) return false;
            if (flags.HasFlag(GameNPC.eFlags.PEACE)) return false;
            if (flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS)) return false;

            return true;
        }
        public static bool RangesOverlap(int x1, int y1, int x2, int y2)
        {
            // Check if the ranges (x1, y1) and (x2, y2) overlap
            return x1 <= y2 && x2 <= y1;
        }

        //not for dungeons
        public static DbMob FindNormalQuestGiver(int maxDistance, int minLevel, int maxLevel, List<DbZonePoint> allZonePoints, DbMob killTarget, List<DbMob> potentialGivers, List<DBRewardQuest> allDbQuests)
        {
            DbMob questGiver = null;

            Point3D killTargetPoint = new Point3D(killTarget.X, killTarget.Y, killTarget.Z);
            potentialGivers.Shuffle();
            questGiver = potentialGivers.FirstOrDefault(a => new Point3D(a.X, a.Y, a.Z).GetDistanceTo(killTargetPoint) < maxDistance &&
                    allDbQuests.Where(q => q.StartObjectID == a.ObjectId && RangesOverlap(q.MinLevel, q.MaxLevel, minLevel, maxLevel)).ToList().Count < 2 &&
                    potentialGivers.Where(f => f.Name == a.Name).ToList().Count < 5);
            return questGiver;
        }

        static Dictionary<int, List<DbMob>> regionIdXGivers = new Dictionary<int, List<DbMob>>();
        public static DbMob FindDungeonQuestGiver(int maxDistance, int minLevel, int maxLevel, List<DbZonePoint> allZonePoints, DbMob killTarget, List<DBRewardQuest> allDbQuests)
        {


            DbMob questGiver = null;
            foreach (var zonepoint in allZonePoints.Where(a => a.TargetRegion == killTarget.Region))
            {
                DbZone zonePointZone = GetZone(zonepoint.SourceRegion, zonepoint.SourceX, zonepoint.SourceY);
                if (zonePointZone == null)
                {
                    Debug($"Cant find zone for {zonepoint.Id} {allDbZones.Count} allDbZones");
                    continue;
                }
                List<DbMob> potentialGivers = null;
                if (!regionIdXGivers.ContainsKey(zonepoint.SourceRegion))
                {
                    potentialGivers = GameServer.Database.SelectObjects<DbMob>(DB.Column("Region").IsEqualTo(zonepoint.SourceRegion).And(DB.Column("Realm").IsGreaterThan(0))).Where(a => IsQuestGiverOk(a)).ToList();
                    regionIdXGivers.Add(zonepoint.SourceRegion, potentialGivers);
                }
                else
                {
                    potentialGivers = regionIdXGivers[zonepoint.SourceRegion];
                }
                potentialGivers.Shuffle();
                Debug($"has {potentialGivers.Count} potentialGivers");
                //    questGiver = potentialGivers.Where(a => IsQuestGiverOk(a) && new Point3D(zonepoint.SourceX, zonepoint.SourceY, zonepoint.SourceZ).GetDistanceTo(a) < maxDistance &&
                // !all/DbQuests.Exists(q => q.StartObjectID == a.ObjectId && RangesOverlap(q.MinLevel, q.MaxLevel, minLevel, maxLevel))).FirstOrDefault();

                questGiver = potentialGivers.Where(a => IsQuestGiverOk(a) && new Point3D(zonepoint.SourceX, zonepoint.SourceY, zonepoint.SourceZ).GetDistanceTo(new Point3D(a.X, a.Y, a.Z)) < maxDistance &&
         allDbQuests.Where(q => q.StartObjectID == a.ObjectId && RangesOverlap(q.MinLevel, q.MaxLevel, minLevel, maxLevel)).ToList().Count < 2 &&
         potentialGivers.Where(f => f.Name == a.Name).ToList().Count < 5).FirstOrDefault();

                if (questGiver != null)
                {
                    Debug($"Found questgiver at maxDisntance {maxDistance}");
                    return questGiver;
                }

            }
            return questGiver;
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

            /*
            foreach (var region in WorldMgr.GetAllRegions())
            {
                if (region.ID != regionId) continue;
                Zone zone = region.GetZone(x, y);
                return zone;
            }*/
            /*
            int zone_width = 65535;

            int varX = x;
            int varY = y;

            foreach (DbZone zone in allDbZones)
            {
                if ((zone.OffsetX * zone_width) <= varX && (zone.OffsetY * zone_width) <= varY && ((zone.OffsetX * zone_width) + zone_width) > varX && ((zone.OffsetY * zone_width) + zone_width) > varY)
                    return zone;
            }*/
            return null;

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
}