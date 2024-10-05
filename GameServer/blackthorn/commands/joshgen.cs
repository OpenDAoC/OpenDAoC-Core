 
using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Friends;
using DOL.GS.API;
using log4net;
using DOL.Network;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace DOL.GS.Commands
{
    [Cmd(
        "&genquests",
        ePrivLevel.Admin,
        "genquests.",
        "genquests"
        )]
    public class GenQuestsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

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
        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Account.Name != "gesh") return;

            client.Player.Say($"Generating"); 

            List<DBRewardQuestStep> allDbSteps = GameServer.Database.SelectAllObjects<DBRewardQuestStep>().ToList();
            List<DBRewardQuest> allDbQuests = GameServer.Database.SelectAllObjects<DBRewardQuest>().ToList();
            List<DbZonePoint> allZonePoints = GameServer.Database.SelectAllObjects<DbZonePoint>().ToList();

            List<GameNPC> potentialGivers = new();
            List<GameNPC> potentialStepNPCs = new();

            List<string> takenNames = new List<string>();
            potentialGivers = WorldMgr.GetAllRegions().SelectMany(a => a.Objects.OfType<GameNPC>()).Where(a => a.Realm != eRealm.None && a.Name != "New Mob" && a is GameHastener == false && a is GameTeleporter == false && a is ExplorationAreaControllerNPC == false && a is GameTrainingDummy == false).OrderBy(a => System.Guid.NewGuid().ToString()).ToList();

          //  potentialGivers = WorldMgr.GetNPCsFromRegion(client.Player.CurrentRegionID).Where(a => a.Realm != eRealm.None && a.Name != "New Mob" &&  a is GameHastener == false && a is GameTeleporter == false && a is ExplorationAreaControllerNPC == false && a is GameTrainingDummy == false).OrderBy(a => System.Guid.NewGuid().ToString()).ToList();
            potentialStepNPCs = WorldMgr.GetNPCsFromRegion(client.Player.CurrentRegionID).Where(a => a.Name != "New Mob" && a.GetType().FullName == "DOL.GS.GameNPC" && a is GameHastener == false && a is GameTeleporter == false && a is ExplorationAreaControllerNPC == false && a is GameTrainingDummy == false).OrderBy(a => System.Guid.NewGuid().ToString()).ToList();

            potentialGivers = potentialGivers.Where(a => potentialGivers.Where(b => a.Name == b.Name).ToList().Count <= 1).ToList();
            //capital cities
            /*
            if (Util.Chance(30))
            {

                if (Util.Chance(30))
                {
                    //alb
                    potentialGivers = WorldMgr.GetNPCsFromRegion(10).OrderBy(a => System.Guid.NewGuid().ToString()).ToList();
                    potentialStepNPCs = WorldMgr.GetNPCsFromRegion(1).OrderBy(a => System.Guid.NewGuid().ToString()).ToList();

                }

            } 
            else //normal zones
            {
                potentialGivers = WorldMgr.GetNPCsFromRegion(client.Player.CurrentRegionID).OrderBy(a => System.Guid.NewGuid().ToString()).ToList(); 
                potentialStepNPCs = WorldMgr.GetNPCsFromRegion(client.Player.CurrentRegionID).OrderBy(a => System.Guid.NewGuid().ToString()).ToList();
            }*/


            int addedQuests = 0;
            int hmms = 0;
            int wrongs = 0;


            //4th oct 2024 - thisis probably gonna be really slow & since it'll be calleed regularly, it probably needs to be optimised (the whole thing lol)
            //also as of rn, if a mob is dead, it cant become a target during gen, that's quite bad.. we should select mobs directly from the db i think

            foreach (var region in WorldMgr.GetAllRegions())
            {
                if (region.ID != client.Player.CurrentRegionID) continue;
                foreach (var zone in region.Zones)
                {
                    if (zone.ID != client.Player.CurrentZone.ID) continue;
                    for (int questPerZone = 1; questPerZone <= 1; questPerZone++)
                    {
                        GameNPC killTarget = zone.GetNPCsOfZone(eRealm.None).Where(a => a.GetType().FullName == "DOL.GS.GameNPC" && a is GameHastener == false && a is GameTeleporter == false && a is ExplorationAreaControllerNPC == false && a is GameTrainingDummy == false).OrderBy(a => System.Guid.NewGuid()).FirstOrDefault();
                        if (killTarget == null)
                        {
                            Console.WriteLine($"No kill target in {zone.ID}");
                            continue;
                        }
                        byte questLevel = killTarget.Level;
                        client.Player.Say($"KillTArget {killTarget.Name} Level {killTarget.Level}");


                        byte minLevel = (byte)(questLevel - 4);
                        byte maxLevel = (byte)(questLevel + 1);
                        if (questLevel < 10)
                        {
                            minLevel = (byte)(questLevel - 1);
                            maxLevel = (byte)(questLevel + 2);
                        }
                        if (minLevel < 1)
                        {
                            minLevel = 1;
                        }

                        GameNPC questGiver = null;
                        switch (killTarget.CurrentRegion.IsDungeon)
                        {
                            case false:
                                for (int distance = 20000; distance <= 100000; distance += 10000)
                                {
                                    questGiver = FindNormalQuestGiver(distance, minLevel, maxLevel, allZonePoints, killTarget, potentialGivers, allDbQuests);

                                    if (questGiver != null) break;
                                }
                                break;
                            case true:
                              
                                for (int maxDungeonDistance = 20000; maxDungeonDistance <= 100000; maxDungeonDistance += 10000)
                                {
                                    questGiver = FindDungeonQuestGiver(maxDungeonDistance, minLevel, maxLevel, allZonePoints, killTarget, potentialGivers, allDbQuests);
                                    if (questGiver != null) break;
                                }
                                break;
                        } 
                        if (questGiver == null)
                        {
                            Console.WriteLine($"No quest giverff in {zone.ID}");
                            continue;
                        }
                        if (minLevel > 55)
                        {
                            client.Player.Say($"Something went wrong generatnig for {questGiver.Name}");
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

                        List<GameNPC> stepNpcs = new List<GameNPC>();

                        List<DBRewardQuestStep> questSteps = new List<DBRewardQuestStep>();

                        DBRewardQuest dbQuest = new DBRewardQuest()
                        {
                            Name = questName,
                            StartNPC = questGiver.Name,
                            StartRegionID = questGiver.CurrentRegionID,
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
                        };



                        dbQuest.StoryText = dbQuest.Summary;


                        int maxRange = minLevel >= 15 ? 100000 : 20000;
                        if (minLevel >= 40)
                        {
                            maxRange = 100000;
                        }
                        if (questGiver.CurrentRegion.IsDungeon)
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
                            else if (i > 1 && Util.Chance(15))
                            {
                                stepAction = EPlayerAction.InteractWithNPC;
                                count = 1;
                                GameNPC randomNPC = null;
                                foreach (GameNPC potential in potentialStepNPCs.Where(a => !a.Flags.HasFlag(GameNPC.eFlags.CANTTARGET) && a.Flags.HasFlag(GameNPC.eFlags.PEACE) && ((dbQuest.MinLevel > 10 && a.GetDistanceTo(killTarget) <= 50000) || (a.GetDistanceTo(killTarget) < 13000))).OrderBy(a => System.Guid.NewGuid().ToString()).OrderBy(a => System.Guid.NewGuid().ToString()))
                                {
                                    if (stepNpcs.Exists(b => b.Name == potential.Name)) continue;
                                    if (takenNames.Contains(potential.Name)) continue;
                                    GameNPC stepNpcClose = stepNpcs.Where(a => a.GetDistanceTo(potential) < 50000).FirstOrDefault();
                                    if (stepNpcs.Count == 0 || stepNpcClose != null)
                                    {
                                        randomNPC = potential;
                                        break;
                                    }
                                }
                                if (randomNPC == null)
                                {
                                    // client.Player.Say($"Something went wrong getting random npc");
                                    continue;
                                }
                                description = $"Find {randomNPC.Name} in {randomNPC.CurrentZone.Description}!";
                                xOffset = randomNPC.X - (randomNPC.CurrentZone.XOffset);// * 65536);
                                yOffset = randomNPC.Y - (randomNPC.CurrentZone.YOffset);// * 65536);
                                zoneID = randomNPC.CurrentZone.ID;
                                stepNpcs.Add(randomNPC);
                                takenNames.Add(randomNPC.Name);
                                // stepRequirement = "{\"Name\":\"" + randomNPC.Name + "\"}";
                                stepRequirement = "{\"equals\":{\"Target\":{\"Name\":\"" + randomNPC.Name + "\"}}}";

                            }
                            else
                            {
                                /*
                                if (questSteps.Count == 0 || questSteps.All(a => a.RequirementType == EPlayerAction.KillMob.GetStringValue()))
                                {
                                    client.Player.Say($"Reset levels, no killmobs yet");

                                    dbQuest.MinLevel = 1;
                                    dbQuest.MaxLevel = 50;
                                }*/

                                stepAction = EPlayerAction.KillMob;
                                count = Util.Random(1, 5) * 3;
                                if (dbQuest.MinLevel < 20)
                                {
                                    count = Util.Random(1, 3) * 3;
                                }
                                if (dbQuest.MinLevel < 5)
                                {
                                    count = Util.Random(2, 3);
                                }

                                GameNPC randomMob = null;
                                if (i == 1)
                                {
                                    randomMob = killTarget;
                                }
                                string checkType = "";
                                if (randomMob == null && Util.Chance(30)) //boss
                                {
                                    checkType = "boss";
                                    foreach (GameNPC potential in potentialStepNPCs.Where(a => a.GetDistanceTo(killTarget) < maxRange && a.Realm == eRealm.None && a.Level >= dbQuest.MinLevel && a.Level <= dbQuest.MaxLevel && a.Name != a.Name.ToLower() && !a.Flags.HasFlag(GameNPC.eFlags.PEACE) && a.GetDistanceTo(killTarget) >= 2000).OrderBy(a => System.Guid.NewGuid().ToString()))
                                    {
                                        if (stepNpcs.Exists(b => b.Name == potential.Name)) continue;
                                        if (takenNames.Contains(potential.Name)) continue;
                                        if (allDbSteps.Exists(a => a.Description.Contains($"Kill {potential.Name}s ")))
                                        {
                                            continue;
                                        }
                                        GameNPC stepNpcClose = stepNpcs.Where(a => a.GetDistanceTo(potential) < 50000).FirstOrDefault();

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

                                    var potentials = potentialStepNPCs.Where(a => a.GetDistanceTo(killTarget) < maxRange && a.Realm == eRealm.None && a.Level >= dbQuest.MinLevel && a.Level <= dbQuest.MaxLevel && a.Name == a.Name.ToLower() && !a.Flags.HasFlag(GameNPC.eFlags.PEACE) && a.GetDistanceTo(killTarget) >= 2000).OrderBy(a => System.Guid.NewGuid().ToString());
                                    //client.Player.Say($"potentials {potentials.ToList().Count} alrdy {stepNpcs.Count} in there :<");
                                    foreach (GameNPC potential in potentials)
                                    {
                                        if (stepNpcs.Exists(b => b.Name == potential.Name)) continue;

                                        if (takenNames.Contains(potential.Name)) continue;
                                        if (allDbSteps.Exists(a => a.Description.Contains($"Kill {potential.Name} ")))
                                        {
                                            continue;
                                        }

                                        List<GameNPC> sameNamedPotentials = potential.GetNPCsInRadius(30000).Where(a => a.Name == potential.Name).ToList();
                                        if (sameNamedPotentials.Count < 6) continue;

                                        if (dbQuest.MinLevel < 15)
                                        {
                                            //   client.Player.Say($"Distance between {potential.Name} and {npc.Name} is {potential.GetDistanceTo(npc)}");
                                        }
                                        GameNPC stepNpcClose = stepNpcs.Where(a => a.GetDistanceTo(potential) < 50000).FirstOrDefault();
                                        if (stepNpcs.Count == 0 || stepNpcClose != null)
                                        {
                                            randomMob = potential;
                                            break;
                                        }
                                    }
                                }
                                if (randomMob == null)
                                {
                                    client.Player.Say($"Something went wrong getting random {checkType} between {dbQuest.MinLevel} - {dbQuest.MaxLevel} maxRange:{maxRange}");
                                    continue;
                                }
                                description = $"Kill {randomMob.Name}s in {randomMob.CurrentZone.Description}!";
                                if (count == 1)
                                {
                                    description = $"Kill {randomMob.Name} in {randomMob.CurrentZone.Description}!";

                                }
                                //stepRequirement = "{\"Name\":\"" + randomMob.Name + "\"}";
                                stepRequirement = "{\"equals\":{\"Target\":{\"Name\":\"" + randomMob.Name + "\"}}}";
                                //xOffset = randomMob.CurrentZone.XOffset +  randomMob.CurrentZone.Width
                                xOffset = randomMob.X - (randomMob.CurrentZone.XOffset);// * 65536);
                                yOffset = randomMob.Y - (randomMob.CurrentZone.YOffset);// * 65536);
                                zoneID = randomMob.CurrentZone.ID;
                                stepNpcs.Add(randomMob);
                                takenNames.Add(randomMob.Name);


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
                        if (questSteps.Count <= 1)
                        {
                            //client.Player.Say($"Something went wrong with {npc.Name}");
                            wrongs += 1;
                            continue;
                        }
                        if (!questSteps.Exists(a => a.RequirementType == EPlayerAction.KillMob.GetStringValue()))
                        {

                            client.Player.Say($"No kill step, can't do it");
                            wrongs += 1;
                            continue;
                        }
                        //GameServer.Database.AddObject(dbQuest);

                        client.Player.Say($"Generated {questName} level {dbQuest.MinLevel} - {dbQuest.MaxLevel} ");
                        dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(dbQuest.MaxLevel - 3) * stepCount * (dbQuest.MaxLevel - 3));
                        dbQuest.RewardMoney = (dbQuest.MaxLevel * dbQuest.MaxLevel * 9) * 10;

                        client.Player.Say("Story " + dbQuest.StoryText);
                        string sql = "insert into rewardquest (Name, StartNPC, StartRegionID, Summary, StoryText, AcceptText, MaxCount, MinLevel, MaxLevel, RewardMoney, RewardXP, FinishType) values (";
                        sql += $"'{GameServer.Database.Escape(dbQuest.Name)}', '{GameServer.Database.Escape(dbQuest.StartNPC)}', {dbQuest.StartRegionID}, '{GameServer.Database.Escape(dbQuest.Summary)}', '{GameServer.Database.Escape(dbQuest.StoryText)}',  '{GameServer.Database.Escape(dbQuest.AcceptText)}',";
                        sql += $" {dbQuest.MaxCount}, {dbQuest.MinLevel}, {dbQuest.MaxLevel}, {dbQuest.RewardMoney}, {dbQuest.RewardXP}, {dbQuest.FinishType}";
                        sql += ");";
                        Console.WriteLine(sql);
                        allDbQuests.Add(dbQuest);
                        GameServer.Database.ExecuteNonQuery(sql);
                        DBRewardQuest questInDb = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("Summary").IsEqualTo(dbQuest.Summary).And(DB.Column("StartNPC").IsEqualTo(questGiver.Name)));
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
                            Console.WriteLine(stepSql);
                            GameServer.Database.ExecuteNonQuery(stepSql);
                        }

                        questGiver.TempProperties.SetProperty("gen_q", true);
                        addedQuests += 1;

                        if (addedQuests >= 200)
                        {
                            break;
                        }



                    }
                }
            }
            client.Player.Say($"Done, added {addedQuests} quests {potentialGivers.Count} potentialGivers and {hmms} hmms  {wrongs} wrongs");

            GameObject.FillDQRewardQCache();
        }
        public static bool RangesOverlap(int x1, int y1, int x2, int y2)
        {
            // Check if the ranges (x1, y1) and (x2, y2) overlap
            return x1 <= y2 && x2 <= y1;
        }

        //not for dungeons
        public static GameNPC FindNormalQuestGiver(int maxDistance, int minLevel, int maxLevel, List<DbZonePoint> allZonePoints, GameNPC killTarget, List<GameNPC> potentialGivers, List<DBRewardQuest> allDbQuests)
        {
            if (allDbZones == null)
            {
                allDbZones = GameServer.Database.SelectAllObjects<DbZone>().ToList();
            }
            GameNPC questGiver = null;
            foreach (var zonepoint in allZonePoints.Where(a => a.TargetRegion == killTarget.CurrentRegionID))
            {
                Zone zonePointZone = GetZone(zonepoint.SourceRegion, zonepoint.SourceX, zonepoint.SourceY);
                if (zonePointZone == null)
                {
                    Console.WriteLine($"Cant find zone for {zonepoint.Id} {allDbZones.Count} allDbZones");
                    continue;
                }
                questGiver = potentialGivers.Where(a => a.CurrentZone.ID == zonePointZone.ID && a.CurrentRegionID == killTarget.CurrentRegionID && a.GetDistanceTo(killTarget) < maxDistance &&
                        !allDbQuests.Exists(q => q.StartNPC == a.Name && q.StartRegionID == a.CurrentRegionID && RangesOverlap(q.MinLevel, q.MaxLevel, minLevel, maxLevel))).FirstOrDefault();

                if (questGiver != null) return questGiver;
            }
            return questGiver;
        }

        static List<DbZone> allDbZones = null;
        public static GameNPC FindDungeonQuestGiver(int maxDistance, int minLevel, int maxLevel, List<DbZonePoint> allZonePoints, GameNPC killTarget, List<GameNPC> potentialGivers, List<DBRewardQuest> allDbQuests)
        { 
            if (allDbZones == null)
            {
                allDbZones = GameServer.Database.SelectAllObjects<DbZone>().ToList();
            }
            GameNPC questGiver = null;
            foreach (var zonepoint in allZonePoints.Where(a => a.TargetRegion == killTarget.CurrentRegionID))
            {
                Zone zonePointZone = GetZone(zonepoint.SourceRegion, zonepoint.SourceX, zonepoint.SourceY);
                if (zonePointZone == null)
                {
                    Console.WriteLine($"Cant find zone for {zonepoint.Id} {allDbZones.Count} allDbZones");
                    continue;
                }
                questGiver = potentialGivers.Where(a => a.CurrentZone.ID == zonePointZone.ID && a.CurrentRegionID == zonepoint.SourceRegion && a.GetDistanceTo(new Point3D(zonepoint.SourceX, zonepoint.SourceY, zonepoint.SourceZ)) < maxDistance &&
        !allDbQuests.Exists(q => q.StartNPC == a.Name && q.StartRegionID == zonepoint.SourceRegion && RangesOverlap(q.MinLevel, q.MaxLevel, minLevel, maxLevel))).FirstOrDefault();

                if (questGiver != null) {
                    Console.WriteLine($"Found questgiver at maxDisntance {maxDistance}");
                    return questGiver;
                }
            }
            return questGiver;
        }


        static Zone GetZone(int regionId, int x, int y)
        {
            foreach (var region in WorldMgr.GetAllRegions())
            {
                if (region.ID != regionId) continue;
                Zone zone = region.GetZone(x, y);
                return zone;
            }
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

}