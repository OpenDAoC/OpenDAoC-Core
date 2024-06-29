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

namespace DOL.GS
{
    public class GetQuests
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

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
                quest.Category = INTRODUCTION_QUEST_IDs.Contains(quest.ID) ? "Introduction" : "Journal";
            }
            return btQuests;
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
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                quests = btQuests
            });
        }
    }

    public class BTUIQuest
    {
        public BTUIQuest(DQRewardQ quest) {
            ID = quest.ID;
            Name = quest.Name;
            Description = quest.Description;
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
