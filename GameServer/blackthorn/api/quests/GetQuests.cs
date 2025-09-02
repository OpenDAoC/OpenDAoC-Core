using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Quests;
using System;
using Microsoft.CodeAnalysis;
using Blackthorn.GS;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/quests/get", "Get player quests", runOnGameLoop: true)]
    public class GetQuests : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static List<int> INTRODUCTION_QUEST_IDs = new List<int>()
        {
            2,
            4,
            9
        };

        public static List<BTUIQuest> GetPlayerQuests(BTPlayer player)
        {

            /*
             * 
                Markers.Add(new BTUIMapMarker()
                {
                    id = $"quest_{dataQuest.ID}_finish",
                    name = $"{dataQuest.Name}",
                    type = EMapMarkerType.QuestFinish.GetStringValue(),
                    x = this.StartObject.X - (this.StartObject.CurrentZone.XOffset),
                    y = this.StartObject.Y - (this.StartObject.CurrentZone.YOffset),
                    z = this.StartObject.Z,
                    zoneId = this.StartObject.CurrentZone.ID,
                    questId = dataQuest.ID,
                  
                });
            */
            List<BTUIQuest> btQuests = new List<BTUIQuest>();
            foreach (var quest in player.QuestList.Keys.Where(a => a is DQRewardQ))
            {
                DQRewardQ dataQuest = quest as DQRewardQ;
                if (dataQuest.Category == "ingameonly") continue;

                /*if (dataQuest.StartObject == null)
                {
                    dataQuest.StartObject = dataQuest.FindStartNPC();
                }*/
                //dataQuest.LoadTriggers(); dont do this, bad perf

                var allMapMarkers = dataQuest.Goals.SelectMany(a => a.MapMarkers).ToList();
                BTUIQuest btQuest = new BTUIQuest(dataQuest, player.Level);
                /*
                Console.WriteLine("@@@@@@@@@@@@@@@@@@");
                Console.WriteLine($"allMapMarkers {allMapMarkers.Count}");
                Console.WriteLine($"{btQuest.Name} dataQuest markers {btQuest.Markers.Count}");
                Console.WriteLine($"{btQuest.Name} dataQuest markers {btQuest.Markers.Count}");
                Console.WriteLine($"{btQuest.Name} dataQuest markers {btQuest.Markers.Count}");
                Console.WriteLine($"dataQuest markers {btQuest.Markers.Count}");*/

                foreach (var giver in dataQuest.Givers)
                {
                    btQuest.Markers.Add(new BTUIMapMarker()
                    {
                        id = $"quest_{dataQuest.ID}_finish",
                        name = $"{giver.Name}",
                        type = EMapMarkerType.QuestFinish.GetStringValue(),
                        x = giver.X - (giver.CurrentZone.XOffset),
                        y = giver.Y - (giver.CurrentZone.YOffset),
                        z = giver.Z,
                        zoneId = giver.CurrentZone.ID,
                        questId = dataQuest.ID,

                    });
                }
                btQuests.Add(btQuest);

            }

            List<int> questIdsToHide = player.TempProperties.GetProperty<List<int>>("QUEST_IDS_TO_HIDE");
            if (questIdsToHide == null) questIdsToHide = new List<int>();
            List<BTUIQuest> btFinishedQuests = player.GetFinishedQuests().Where(a => a is DQRewardQ).Select(a => new BTUIQuest(a as DQRewardQ, player.Level)).Where(a => (questIdsToHide.Contains(a.ID) || INTRODUCTION_QUEST_IDs.Contains(a.ID))).ToList();

            foreach (var qq in btFinishedQuests)
            {
                qq.IsFinished = true;
                foreach (var step in qq.Steps)
                {
                    step.isComplete = true;
                    step.Current = step.Max;
                }
            }

            btQuests.AddRange(btFinishedQuests);

            foreach (BTUIQuest quest in btQuests)
            {
                quest.PlayerHas = true;
                if (string.IsNullOrEmpty(quest.Category))
                {
                    quest.Category = INTRODUCTION_QUEST_IDs.Contains(quest.ID) ? "Introduction" : "Journal";

                    quest.Category = quest.Zone;
                }
                if (string.IsNullOrEmpty(quest.Category))
                {
                    quest.Category = "Blackthorn";
                }

            }
            return btQuests;
        }

        static List<DbZonePoint> zonePoints = null;
        public static List<BTUIQuest> GetAvailableQuests(eRealm realm, int playerLevel)
        {

            //   var validQuests = GameObject.DQRewardCache.Where(A => A.EndTime.Year == 1 || DateTime.UtcNow < A.EndTime).ToList();
            // var validQuests = DataQuestManager.Quests.Values;
            var validQuests = GameObject.DataQuestCache;
            //validQuests = validQuests.Where(a => a.Name.Contains("Fallen Kin")).ToList();
            List<BTUIQuest> availableQuests = new List<BTUIQuest>();

            if (zonePoints == null)
            {
                zonePoints = GameServer.Database.SelectAllObjects<DbZonePoint>().ToList();
            }
            //Console.WriteLine($"{realm} forrr validQuests " + validQuests.Count);

            ERegion startRegion = 0;
            switch (realm)
            {
                case eRealm.Albion:
                    startRegion = ERegion.AlbionMainland;
                    break;
                case eRealm.Midgard:
                    startRegion = ERegion.MidgardMainland;
                    break;
                case eRealm.Hibernia:
                    startRegion = ERegion.HiberniaMainland;
                    break;
            }
            List<ushort> validRegionIds = zonePoints.Where(a => a.SourceRegion == (int)startRegion).Select(a => a.TargetRegion).Distinct().ToList();
            validRegionIds.Add((ushort)startRegion);

            foreach (var quest in validQuests)
            {
                if (quest.Type == EQuestType.DynamicTimed && quest.EndTime.Year > 1 && DateTime.UtcNow.AddMinutes(2) > quest.EndTime)
                {
                    continue;
                }
            /*    QuestMetadata metadata = JsonConvert.DeserializeObject<QuestMetadata>(quest.Metadata.ToString());
                var zone = WorldMgr.GetZone((ushort)metadata.ZoneID);
                if (zone == null) continue;*/

                BTUIQuest availableQuest = new BTUIQuest(quest, playerLevel);
                /*if (quest.StartObject == null)
                {
                    quest.StartObject = quest.FindStartNPC();
                }
                if (quest.StartObject == null)
                {
                    log.Info($"quest.startObject still null? {quest.DBDataQuest.ID}, startObject: {quest.DBDataQuest.StartObject}");
                    continue;
                }*/

                if (availableQuest.Markers == null)
                {
                    availableQuest.Markers = new List<BTUIMapMarker>();
                }
                foreach (var giver in quest.Givers)
                {
                    if (giver.CurrentZone == null) continue;
                    availableQuest.Markers.Add(new BTUIMapMarker()
                    {
                        id = $"quest_{quest.ID}",
                        name = $"{quest.Name}",
                        type = EMapMarkerType.QuestAccept.GetStringValue(),
                        x = giver.X - (giver.CurrentZone.XOffset),
                        y = giver.Y - (giver.CurrentZone.YOffset),
                        z = giver.Z,
                        zoneId = giver.CurrentZone.ID,
                        questId = quest.ID
                    });
                }
                /*availableQuest.Markers = quest.Markers.ToList();
                if (quest.CurrentGoal?.MapMarkers != null)
                {
                    availableQuest.Markers.AddRange(quest.CurrentGoal.MapMarkers);
                }*/





                availableQuest.PlayerHas = false;
                availableQuest.Category = availableQuest.Zone;
                availableQuest.IsLocked = false;

                foreach (var step in availableQuest.Steps)
                {
                    step.Current = 0;
                    step.isComplete = false;
                } 
                if (quest.Givers.Count == 0)
                {
                    if (quest.StartCriteria != null && quest.StartCriteria.Count == 1)
                    {
                        log.Info($"getAvailableQuests startCriteria fix for {quest.Name}");
                        if (quest.StartCriteria.ContainsKey("InternalID"))
                        {
                            string internalId = quest.StartCriteria["InternalID"].ToString();
                            GameNPC npc = WorldMgr.GetNPCByInternalID(internalId);
                            if (npc != null)
                            {
                                quest.Givers.Add(npc);
                                if (!npc.DQRewardQList.Contains(quest))
                                {
                                    npc.DQRewardQList.Add(quest);
                                }
                            }
                        }
                    }
                }
                if (quest.Givers.Count > 0)
                {
                    string desc = $"Talk to {quest.Givers[0].Name} to start the quest";
                    if (quest.Givers[0] is GameNPC npc)
                    {
                        if (npc.LocalTownController != null)
                        {

                            desc = $"Talk to {npc.Name} in {npc.LocalTownController.Name} to start the quest";
                        } else
                        { 
                        }
                    }
                    
                    availableQuest.Steps.Insert(0, new BTUIQuestStep()
                    {
                        Current = 0,
                        Description = desc,
                         isComplete = false,
                         ID = 9999
                    });
                    /*
                    if (quest.DBDataQuest?.Creator == "Generator")
                    {

                        availableQuest.Steps.Insert(0, new BTUIQuestStep()
                        {
                            Current = 0,
                            Description = $"Talk to {quest.Givers[0].Name} to finish this quest, or use /btmap",
                            isComplete = false,
                            ID = 99999
                        });
                    } */
                    availableQuest.CurrentStepId = 9999;
                } else
                {
                    string str = "str";
                    foreach (var kvp in quest.StartCriteria)
                    { 
                        str += $"{kvp.Key} {kvp.Value} ";
                    }
                    log.Error($"{quest.Name} does not have a giver set. {quest.StartCriteria.Count} startcriteria {str}");
                }
                availableQuest.IsComplete = false;
                //Console.WriteLine($"{availableQuest.Name} has {availableQuest.Steps.Count} steps level {availableQuest.MinLevel} -> {availableQuest.MaxLevel}");
                //   bool isQuestValid = validRegionIds.Contains(zone.ZoneRegion.ID);
                var zone = WorldMgr.GetZone((ushort)availableQuest.ZoneId);
                if (zone == null)
                {
                    Console.WriteLine($"No zone for {quest.Name}");
                    continue;
                }
                bool isQuestValid = validRegionIds.Contains(zone.ZoneRegion.ID);
                if (!isQuestValid)
                {

                    //Console.WriteLine($"{quest.Name} not valid {string.Join(',', validRegionIds)} : needs {zone.ZoneRegion.ID} zoneid: ({availableQuest.ZoneId})");
                    continue;
                }
                /*
                availableQuest.ID = quest.ID;
                availableQuest.MinLevel = quest.MinLevel;
                availableQuest.MaxLevel = quest.MaxLevel;
                availableQuest.Description = $"This quest starts at {metadata.GiverName} in {metadata.GiverZone}.\n{quest.Summary}";
                availableQuest.Name = quest.Name;
                availableQuest.Zone = zone.Description;
                availableQuest.PlayerHas = false;
                availableQuest.Steps = new List<BTUIQuestStep>();
                availableQuest.Category = availableQuest.Zone;
                availableQuest.ZoneId = metadata.ZoneID;

                foreach (var goal in quest.Goals)
                {
                    availableQuest.Steps.Add(new BTUIQuestStep()
                    {
                        ID = goal.DBStepID,
                        Description = goal.DBGoal.Description,
                        Current = goal.Current,
                        Max = goal.Target,
                        isComplete = goal.Current >= goal.Target
                    });
                }
                */
                //Console.WriteLine($"Added {availableQuest.Name}");
                availableQuests.Add(availableQuest);
            }
            return availableQuests;
        }
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
           
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            List<BTUIQuest> btQuests = GetPlayerQuests(player);
            List<int> playerQuestIds = btQuests.Select(a => a.ID).ToList();
            List<int> finishedPlayerQuestIds = player.GetFinishedQuests().Where(a => a is DQRewardQ).Select(a => (a as DQRewardQ).ID).ToList();
            //quest level 18-20
            //player level 21


            List<BTUIQuest> availableQuests = BTCache.GetOrUpdate<List<BTUIQuest>>($"AVAILABLE_QUESTSss_{player.Realm}_{player.Level}", () => GetAvailableQuests(player.Realm, player.Level), 60);
           // availableQuests = availableQuests.Where(a => !playerQuestIds.Contains(a.ID) && player.Level <= a.MaxLevel && (int)Math.Abs(a.MaxLevel - player.Level) <= 5).ToList();
            availableQuests = availableQuests.Where(a => !playerQuestIds.Contains(a.ID) && !finishedPlayerQuestIds.Contains(a.ID) && player.Level <= a.MaxLevel && player.Level >= a.MinLevel).ToList();
      

            List<BTUIQuest> newQuestsList = btQuests.ToList();
            newQuestsList.AddRange(availableQuests);
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                quests = btQuests,
                allQuests = newQuestsList
                /*
                questsByZone = btQuests.GroupBy(a => a.Zone).Select(a => new ZoneWrapper()
                {
                    ZoneName = a.Key,
                    Quests = a.ToList()
                }),
                availableQuests = availableQuests.GroupBy(a => a.Zone).Select(a => new ZoneWrapper()
                {
                    ZoneName = a.Key,
                    Quests = a.ToList()
                })*/
            });
        }
    }

    public class ZoneWrapper
    {
        public string ZoneName
        {
            get;
            set;
        }
        public List<BTUIQuest> Quests
        {
            get;
            set;
        }
    }
    public class TownInfluenceReward
    {
        public string Name
        {
            get;set;
        }
        public int Value
        {
            get;
            set;
        }
    }
    public class BTUIQuest
    {
        public BTUIQuest()
        {

        }
        public BTUIQuest(DQRewardQ quest, int playerLevel) {
            ID = quest.ID;
            Name = quest.Name;
            Description = quest.Story;
            Steps = new List<BTUIQuestStep>();
            CurrentStepId = quest.CurrentGoal == null ? -1 :  quest.CurrentGoal.ID;
            IsLocked = quest.IsLocked; 
            ExpReward = quest.ExperiencePercent(playerLevel - 1);
            MoneyReward = quest.RewardMoney;
            RewardBP = quest.DBDataQuest.RewardBP;
            RewardRP = quest.DBDataQuest.RewardRP;
            RewardCLXP = quest.DBDataQuest.RewardCLXP;
            FinalRewardCount = quest.FinalRewards.Count;
            OptionalRewardCount = quest.OptionalRewards.Count;
            NumOptionalRewardsChoice = quest.NumOptionalRewardsChoice;
            FinishType = quest.FinishType;
            IsComplete = quest.GoalsCompleted();
            Position = quest.Position;
            MinLevel = quest.Level;
            MaxLevel = quest.MaxLevel;
            CustomDesign = quest.CustomDesign; 

            Zone = quest.Zone?.Description;
            ZoneId = quest.Zone?.ID ?? 0;
            Category = quest.Category;

            FinalRewards = quest.FinalRewards.Select(template => new AppInventoryItem(template)).ToList();
            OptionalRewards = quest.OptionalRewards.Select(template => new AppInventoryItem(template)).ToList();

            foreach (var goal in quest.Goals)
            {
                var step = new BTUIQuestStep()
                {
                    ID = goal.ID,
                    Description = goal.BaseDescription,
                    Current = goal.Current,
                    Max = goal.Target,
                    isComplete = goal.Type == DQRQuestGoal.GoalType.InteractFinish ? true : goal.Current >= goal.Target
                };
                step.TownInfluenceRewards = goal.Triggers.SelectMany(a => a.TriggerResults.Where(b => b.ResultType == ETriggerResult.GiveInfluence)).Select(a =>
                {
                    return new TownInfluenceReward()
                    {
                        Name = a.DBTriggerResult.Data,
                        Value = int.Parse(a.DBTriggerResult.Data2)
                    };
                }).ToList();


                Steps.Add(step);
            }

            Markers = quest.Markers.ToList();
            if (quest.CurrentGoal?.MapMarkers != null)
            {
                if (quest.Name == "Nature's Reckoning")
                {
                    Console.WriteLine($"Fallen embers has {quest.CurrentGoal.MapMarkers.Count} mapmarkers");
                    Console.WriteLine($"Fallen embers has {quest.CurrentGoal.MapMarkers.Count} mapmarkers");
                    Console.WriteLine($"Fallen embers has {quest.CurrentGoal.MapMarkers.Count} mapmarkers");
                    Console.WriteLine($"Fallen embers has {quest.CurrentGoal.MapMarkers.Count} mapmarkers");
                }
                Markers.AddRange(quest.CurrentGoal.MapMarkers);

            }
            if (quest.CurrentGoal == null)
            {
                Console.WriteLine($"Quest has no currentGoal");
            }

        }
        public int ID
        {
            get;
            set;
        }
        public int CurrentStepId
        {
            get;
            set;
        }
        public string Name
        {
            get;
            set;
        }
        public string Description
        {
            get;
            set;
        }
        public List<BTUIQuestStep> Steps
        {
            get;
            set;
        }
        public string Category
        {
            get; set;
        }
        public bool IsLocked
        {
            get;
            set;
        }
        public string PlayerRequirementText
        {
            get;
            set;
        }
        public long ExpReward
        {
            get;
            set;
        }
        public long MoneyReward
        {
            get;
            set;
        }
        public long RewardBP
        {
            get;
            set;
        }
        public long RewardRP
        {
            get;
            set;
        }
        public long RewardCLXP
        {
            get;
            set;
        }
        public int FinalRewardCount
        {
            get;
            set;
        }
        public int OptionalRewardCount
        {
            get;
            set;
        }
        public int NumOptionalRewardsChoice
        {
            get;
            set;
        }
        public int FinishType
        {
            get;
            set;
        }
        public bool IsComplete
        {
            get;
            set;
        }
        public int Position
        {
            get;
            set;
        }
        public int MinLevel
        {
            get;
            set;
        }
        public int MaxLevel
        {
            get;
            set;
        }
        public string CustomDesign
        {
            get;
            set;
        }
        public bool IsFinished { get; set; }
        public bool PlayerHas { get; internal set; }
        public string Zone { get; internal set; }
        public ushort ZoneId { get; internal set; }

        public List<BTUIMapMarker> Markers
        {
            get;
            set;
        }
        public List<AppInventoryItem> FinalRewards
        {
            get;
            set;
        }
        public List<AppInventoryItem> OptionalRewards
        {
            get;
            set;
        }
    }
    public class BTUIQuestStep
    {
        public int ID
        {
            get;
            set;
        }
        public string Description
        {
            get;
            set;
        }
        public int Current
        {
            get;
            set;
        }
        public int Max
        {
            get;
            set;
        }
        public bool isComplete
        {
            get;
            set;
        }
        public List<TownInfluenceReward> TownInfluenceRewards
        {
            get;
            set;
        }
    }
}
