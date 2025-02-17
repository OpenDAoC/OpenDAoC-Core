using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using DOL.GS.API;
using DOL.GS.Quests;
using System;

namespace DOL.GS
{
    public class GetQuests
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

            List<BTUIQuest> btQuests = player.QuestList.Keys.Where(a => a is DQRewardQ).Select(a => new BTUIQuest(a as DQRewardQ)).ToList();

            List<int> questIdsToHide = player.TempProperties.GetProperty<List<int>>("QUEST_IDS_TO_HIDE");
            if (questIdsToHide == null) questIdsToHide = new List<int>();
            List<BTUIQuest> btFinishedQuests = player.GetFinishedQuests().Where(a => a is DQRewardQ).Select(a => new BTUIQuest(a as DQRewardQ)).Where(a => (questIdsToHide.Contains(a.ID) || INTRODUCTION_QUEST_IDs.Contains(a.ID))).ToList();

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
                quest.Category = INTRODUCTION_QUEST_IDs.Contains(quest.ID) ? "Introduction" : "Journal";

                quest.Category = quest.Zone;
            }
            return btQuests;
        }

        static List<DbZonePoint> zonePoints = null;
        public static List<BTUIQuest> GetAvailableQuests(eRealm realm)
        {
            var validQuests = GameObject.DQRewardCache.Where(A => A.EndTime.Year == 1 || DateTime.UtcNow < A.EndTime).ToList();
            List<BTUIQuest> availableQuests = new List<BTUIQuest>();

            if (zonePoints == null)
            {
                zonePoints = GameServer.Database.SelectAllObjects<DbZonePoint>().ToList();
            }
            Console.WriteLine("validQuests " + validQuests.Count);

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
                QuestMetadata metadata = JsonConvert.DeserializeObject<QuestMetadata>(quest.Metadata.ToString());
                var zone = WorldMgr.GetZone((ushort)metadata.ZoneID);
                if (zone == null) continue;

                bool isQuestValid = validRegionIds.Contains(zone.ZoneRegion.ID);
                if (!isQuestValid) continue;

                BTUIQuest availableQuest = new BTUIQuest();
                availableQuest.ID = quest.ID;
                availableQuest.MinLevel = quest.MinLevel;
                availableQuest.MaxLevel = quest.MaxLevel;
                availableQuest.Description = $"This quest starts at {metadata.GiverName} in {metadata.GiverZone}.";
                availableQuest.Name = quest.Name;
                availableQuest.Zone = zone.Description;
                availableQuest.PlayerHas = false;
                availableQuest.Steps = new List<BTUIQuestStep>();
                availableQuest.Category = availableQuest.Zone;
                availableQuests.Add(availableQuest);
            }
            return availableQuests;
        }
        public static async Task Handle(HttpContext c)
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
            //quest level 18-20
            //player level 21


            List<BTUIQuest> availableQuests = BTCache.GetOrUpdate<List<BTUIQuest>>($"AVAILABLE_QUESTS_{player.Realm}", () => GetAvailableQuests(player.Realm), 5);
           // availableQuests = availableQuests.Where(a => !playerQuestIds.Contains(a.ID) && player.Level <= a.MaxLevel && (int)Math.Abs(a.MaxLevel - player.Level) <= 5).ToList();
            availableQuests = availableQuests.Where(a => !playerQuestIds.Contains(a.ID) && player.Level <= a.MaxLevel && player.Level >= a.MinLevel).ToList();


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
    public class BTUIQuest
    {
        public BTUIQuest()
        {

        }
        public BTUIQuest(DQRewardQ quest) {
            ID = quest.ID;
            Name = quest.Name;
            Description = quest.Story;
            Steps = new List<BTUIQuestStep>();
            CurrentStepId = quest.CurrentGoal == null ? -1 :  quest.CurrentGoal.DBStepID;
            IsLocked = quest.IsLocked;
            PlayerRequirementText = quest.DBDataQuest.PlayerRequirementText;
            ExpReward = quest.ExperiencePercent(quest.QuestPlayer);
            MoneyReward = quest.DBDataQuest.RewardMoney;
            FinishType = quest.DBDataQuest.FinishType;
            IsComplete = quest.GoalsCompleted();
            Position = quest.DBDataQuest.Position;
            MinLevel = quest.DBDataQuest.MinLevel;
            MaxLevel = quest.DBDataQuest.MaxLevel;

            Zone = quest.Zone?.Description;

            foreach (var goal in quest.Goals)
            {
                Steps.Add(new BTUIQuestStep()
                {
                    ID = goal.DBStepID,
                    Description = goal.DBGoal.Description,
                    Current = goal.Current,
                    Max = goal.Target,
                    isComplete = goal.Current >= goal.Target
                });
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
        public bool IsFinished { get; set; }
        public bool PlayerHas { get; internal set; }
        public string Zone { get; internal set; }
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
    }
}
