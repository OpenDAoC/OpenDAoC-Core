using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Quests;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Blackthorn.GS
{
    public enum TaskGroupSize
    {
        Solo,
        Small, // 2-3
        Medium, // 4-5
        Large // 6+
    }

    // Enum for specific kill objectives that require counting
    public enum TaskKillType
    {
        Mob45Solo,
        Mob50Small,
        Mob55Medium,
        Mob55Large
        // Add more if other specific mob kill counts are needed
    }
    /// <summary>
    /// Dynamic Taskmaster quest that adapts to player group size and provides frontier objectives
    /// </summary>
    [QuestStep(typeof(Step_TaskmasterObjectives), Order = 1)]
    public class TaskmasterQuest : BlackthornQuest
    {
        public const int MAX_TASK_POINTS = 100;
        public const int TASKMASTER_QUEST_ID = 999999; // Special quest ID for taskmaster quests

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // Load from database (on initial server load, player doesn't exist)

// Player is getting the quest from the taskmaster
        public TaskmasterQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, RewardQuestTemplate baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {
        }

        // Dynamic rewards are paid by TaskmasterService at the Taskmaster, never by BTMap.
        // Override legacy database definitions that still specify Button completion.
        public override int FinishType => (int)eQuestFinishType.None;

        public override bool FinishQuest(GameObject obj)
        {
            if (obj is not Taskmaster_BT taskmaster || !CanFinishQuestAtNPC(taskmaster, QuestPlayer))
                return false;

            return base.FinishQuest(obj);
        }

        public override string Story
        {
            get
            {
                return "Your realm needs your aid in the frontier. Complete various objectives to earn points and contribute to the war effort.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                var step = CurrentGoal as Step_TaskmasterObjectives;
                if (step != null)
                {
                    return $"Earn {step.Current}/{MAX_TASK_POINTS} task points through frontier activities.";
                }
                return "Complete taskmaster objectives in the frontier.";
            }
        }

        public override bool CanObjectStartQuest(GameObject obj)
        {
            return obj is Taskmaster_BT taskmaster && TaskmasterService.IsTaskmasterActive && TaskmasterService.ActiveTaskmasterBt == taskmaster;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!GoalsCompleted()) return false;
            return npc is Taskmaster_BT taskmaster && TaskmasterService.IsTaskmasterActive && TaskmasterService.ActiveTaskmasterBt == taskmaster;
        }

        /// <summary>
        /// Gets the group size when the task was started
        /// </summary>
        public TaskGroupSize GroupSizeAtTaskStart
        {
            get
            {
                var step = CurrentGoal as Step_TaskmasterObjectives;
                return step?.GroupSizeAtTaskStart ?? TaskGroupSize.Solo;
            }
        }

        /// <summary>
        /// Gets the current task points
        /// </summary>
        public int CurrentTaskPoints
        {
            get
            {
                var step = CurrentGoal as Step_TaskmasterObjectives;
                return step?.Current ?? 0;
            }
        }

        /// <summary>
        /// Adds points to the task
        /// </summary>
        public void AddTaskPoints(int points, string messageTemplate)
        {
            var step = CurrentGoal as Step_TaskmasterObjectives;
            step?.AddPoints(points, messageTemplate);
        }

        /// <summary>
        /// Increments kill count for threshold-based objectives
        /// </summary>
        public bool IncrementKillCount(TaskKillType killType, int threshold, int pointsToAward, string messageTemplate)
        {
            var step = CurrentGoal as Step_TaskmasterObjectives;
            return step?.IncrementKillCount(killType, threshold, pointsToAward, messageTemplate) ?? false;
        }

        /// <summary>
        /// Resets progress and assignment metadata when a completed task row is reused.
        /// </summary>
        public void ResetForNewAssignment()
        {
            var step = CurrentGoal as Step_TaskmasterObjectives;
            step?.ResetForNewAssignment();
        }

        /// <summary>
        /// Initialize the TaskmasterQuest in the database if it doesn't exist
        /// </summary>
        public static void InitializeTaskmasterQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.FindObjectByKey<DBRewardQuest>(TASKMASTER_QUEST_ID);
                if (existingQuest != null)
                {
                    log.Debug("TaskmasterQuest already exists in database");
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = TASKMASTER_QUEST_ID,
                    Name = "Taskmaster Assignment",
                    Category = $"Frontiers",
                    StartObject = "Taskmaster_BT",
                    Summary = "Complete frontier objectives to earn task points and contribute to your realm's war effort.",
                    StoryText = "Your realm needs your aid in the frontier. Complete various objectives to earn points and contribute to the war effort.",
                    AcceptText = "Your task has been assigned. Good luck.",
                    MaxCount = 1,
                    MinLevel = 1,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0, // XP will be calculated dynamically
                    RewardRP = 0, // RP will be calculated dynamically
                    FinishType = (int)eQuestFinishType.None,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "TaskmasterService",
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(TaskmasterQuest).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                // Add a single step for the task objectives
                var dbStep = new DBRewardQuestStep
                {
                    QuestID = TASKMASTER_QUEST_ID,
                    Description = "Complete frontier objectives to earn task points",
                    StepType = 1,
                    RepeatNo = MAX_TASK_POINTS,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0
                };

                GameServer.Database.AddObject(dbStep);

                // Add to cache
                GameObject.AddDataQuestToCache(dbQuest, typeof(TaskmasterQuest));

                log.Info("TaskmasterQuest initialized in database");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize TaskmasterQuest: {ex.Message}", ex);
            }
        }
    }

    /// <summary>
    /// The main task step that handles all taskmaster objectives
    /// </summary>
    public class Step_TaskmasterObjectives : BlackthornQuestStep
    {
        public TaskGroupSize GroupSizeAtTaskStart { get; private set; }
        public DateTime StartTime { get; private set; }
        public eRealm TaskmasterRealm { get; private set; }

        // Counters for kill/damage objectives
        private readonly Dictionary<TaskKillType, int> _killProgress = new Dictionary<TaskKillType, int>();

        public Step_TaskmasterObjectives(BTPlayer player, TaskmasterQuest quest) : base(player, quest)
        {
            Target = TaskmasterQuest.MAX_TASK_POINTS;

            if (LoadPersistedState())
                return;

            StartTime = DateTime.UtcNow;
            GroupSizeAtTaskStart = TaskmasterService.GetGroupSize(player);
            TaskmasterRealm = TaskmasterService.ActiveTaskmasterBt?.Realm ?? player.Realm;
            InitializeKillProgress();
            SavePersistedState();
        }

        private bool LoadPersistedState()
        {
            var prop = Quest.GetDQCustomProperty("tmGroupSize");
            if (prop == null)
                return false;

            if (Enum.TryParse<TaskGroupSize>(prop, out var groupSize))
                GroupSizeAtTaskStart = groupSize;

            prop = Quest.GetDQCustomProperty("tmRealm");
            if (prop != null && Enum.TryParse<eRealm>(prop, out var realm))
                TaskmasterRealm = realm;
            else
                TaskmasterRealm = TaskmasterService.ActiveTaskmasterBt?.Realm ?? (Quest.QuestPlayer as BTPlayer)?.Realm ?? eRealm.None;

            prop = Quest.GetDQCustomProperty("tmStartTime");
            if (prop != null && long.TryParse(prop, out var ticks))
                StartTime = new DateTime(ticks, DateTimeKind.Utc);
            else
                StartTime = DateTime.UtcNow;

            InitializeKillProgress();
            foreach (TaskKillType type in Enum.GetValues(typeof(TaskKillType)))
            {
                prop = Quest.GetDQCustomProperty($"tmKill_{type}");
                if (prop != null && int.TryParse(prop, out var count))
                    _killProgress[type] = count;
            }

            return true;
        }

        private void SavePersistedState()
        {
            Quest.SetDQCustomProperty("tmGroupSize", GroupSizeAtTaskStart.ToString());
            Quest.SetDQCustomProperty("tmRealm", TaskmasterRealm.ToString());
            Quest.SetDQCustomProperty("tmStartTime", StartTime.Ticks.ToString());
            foreach (var kvp in _killProgress)
                Quest.SetDQCustomProperty($"tmKill_{kvp.Key}", kvp.Value.ToString());
        }

        public void ResetForNewAssignment()
        {
            var player = Quest.QuestPlayer as BTPlayer;
            if (player == null)
                return;

            Current = 0;
            StartTime = DateTime.UtcNow;
            GroupSizeAtTaskStart = TaskmasterService.GetGroupSize(player);
            TaskmasterRealm = TaskmasterService.ActiveTaskmasterBt?.Realm ?? player.Realm;
            _killProgress.Clear();
            InitializeKillProgress();
            SavePersistedState();
        }

        private void InitializeKillProgress()
        {
            foreach (TaskKillType type in Enum.GetValues(typeof(TaskKillType)))
            {
                if (!_killProgress.ContainsKey(type))
                    _killProgress[type] = 0;
            }
        }

        public override string Description
        {
            get
            {
                if (Current >= Target)
                {
                    return "Task completed! Return to the Taskmaster to collect your reward.";
                }
                return $"Complete frontier objectives to earn task points: {Current}/{Target}";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (Current >= Target) return;
            HandleEnemyKilled(args);
        }
        
        public override void OnKillPlayer(EnemyKilledEventArgs args)
        {
            if (Current >= Target) return;
            HandleEnemyKilled(args);
        }
        private void HandleEnemyKilled(EnemyKilledEventArgs args)
        {
            var player = Quest.QuestPlayer as BTPlayer;
            if (player == null) return;

            // Only award points if in the same region as taskmaster
            if (!TaskmasterService.IsTaskmasterActive ||
                TaskmasterService.ActiveTaskmasterBt == null ||
                player.CurrentRegionID != TaskmasterService.ActiveTaskmasterBt.CurrentRegionID)
            {
                return;
            }

            // Handle player kills
            if (args.Target is GamePlayer victim && victim.Realm != player.Realm)
            {
                int conLevel = CharacterConLevelGrid.GetConLevel(player.LevelToUse, victim.LevelToUse);
                var isGreyCon = CharacterConLevelGrid.GetConColor(conLevel) == ConColor.Grey;
                if (isGreyCon)
                {
                    return;
                }
                // Check group size requirements
                int killerGroupSize = player.Group?.MemberCount ?? 1;
                int victimGroupSize = victim.Group?.MemberCount ?? 1;
                if (killerGroupSize > victimGroupSize) return;

                AddPoints(50, "You have defeated a worthy foe and earned {0}/{1} taskpoints!");
                return;
            }

            // Handle NPC kills
            if (args.Target is GameNPC npc)
            {
                string killType = "";
                if (npc is GuardLord) killType = "KeepLord";
                else if (npc is GameKeepGuard) killType = "Guard";
                else if (npc.IsNamed) killType = "Named";
                else killType = "Mob";

                AwardPointsForNpcKill(killType, npc.Level);
            }
        }

        private void AwardPointsForNpcKill(string killType, int level)
        {
            int points = 0;
            string message = "";
            bool useThreshold = false;

            switch (GroupSizeAtTaskStart)
            {
                case TaskGroupSize.Solo:
                    if (killType == "Guard") { points = 50; message = "You have slain an enemy guard and earned {0}/{1} taskpoints!"; }
                    else if (killType == "Mob" && level >= 45) { useThreshold = true; }
                    else if (killType == "Named" && level >= 45 && level < 55) { points = 25; message = "You have slain a mighty beast and earned {0}/{1} taskpoints!"; }
                    else if (killType == "Named" && level >= 55 && level < 60) { points = 50; message = "You have slain a mighty beast and earned {0}/{1} taskpoints!"; }
                    else if (killType == "Named" && level >= 60) { points = 100; message = "You have slain a mighty beast and earned {0}/{1} taskpoints!"; }
                    else if (killType == "KeepLord") { points = 100; message = "You have conquered the keep, return to the taskmaster to collect your reward!"; }
                    break;
                case TaskGroupSize.Small:
                    if (killType == "Guard") { points = 25; message = "You have slain an enemy guard and earned {0}/{1} taskpoints!"; }
                    else if (killType == "Mob" && level >= 50) { useThreshold = true; }
                    else if (killType == "Named" && level >= 55 && level < 60) { points = 25; message = "You have slain a mighty beast and earned {0}/{1} taskpoints!"; }
                    else if (killType == "Named" && level >= 60) { points = 50; message = "You have slain a mighty beast and earned {0}/{1} taskpoints!"; }
                    else if (killType == "KeepLord") { points = 100; message = "You have conquered the keep, return to the taskmaster to collect your reward!"; }
                    break;
                case TaskGroupSize.Medium:
                    if (killType == "Guard") { points = 10; message = "You have slain an enemy guard and earned {0}/{1} taskpoints!"; }
                    else if (killType == "Mob" && level >= 55) { useThreshold = true; }
                    else if (killType == "Named" && level >= 60) { points = 25; message = "You have slain a mighty beast and earned {0}/{1} taskpoints!"; }
                    else if (killType == "KeepLord") { points = 100; message = "You have conquered the keep, return to the taskmaster to collect your reward!"; }
                    break;
                case TaskGroupSize.Large:
                    if (killType == "Guard") { points = 5; message = "You have slain an enemy guard and earned {0}/{1} taskpoints!"; }
                    else if (killType == "Mob" && level >= 55) { useThreshold = true; }
                    else if (killType == "KeepLord") { points = 100; message = "You have conquered the keep, return to the taskmaster to collect your reward!"; }
                    break;
            }

            if (useThreshold) HandleThresholdKill();
            else if (points > 0) AddPoints(points, message);
        }

        private void HandleThresholdKill()
        {
            TaskKillType killType;
            int threshold;
            int points = 50;
            string message = "You have fulfilled a part of your task and earned {0}/{1} taskpoints!";

            switch (GroupSizeAtTaskStart)
            {
                case TaskGroupSize.Solo: killType = TaskKillType.Mob45Solo; threshold = 25; break;
                case TaskGroupSize.Small: killType = TaskKillType.Mob50Small; threshold = 50; break;
                case TaskGroupSize.Medium: killType = TaskKillType.Mob55Medium; threshold = 75; break;
                case TaskGroupSize.Large: killType = TaskKillType.Mob55Large; threshold = 100; break;
                default: return;
            }
            IncrementKillCount(killType, threshold, points, message);
        }

        public void AddPoints(int points, string messageTemplate)
        {
            if (Current >= Target || points <= 0) return;

            var btPlayer = Quest.QuestPlayer as BTPlayer;
            if (btPlayer == null) return;

            // SECONDARY QUEUE DISABLED - All contender participation now opt-in via /contender join
            // if (btPlayer.Group == null || btPlayer.Group.MemberCount <= 1)
            // {
            //     ContenderService.AddPlayerToSecondaryQueue(btPlayer);
            // }

            Current += points;
            bool justCompleted = false;

            if (Current >= Target)
            {
                Current = Target;
                justCompleted = true;
            }

            // Save progress
            // SaveToDatabase();

            if (!string.IsNullOrEmpty(messageTemplate))
            {
                string message;
                if (messageTemplate.Contains("{0}") && messageTemplate.Contains("{1}"))
                {
                    message = string.Format(messageTemplate, Current, Target);
                }
                else
                {
                    message = messageTemplate;
                }
                btPlayer.Out.SendMessage(message, eChatType.CT_ScreenCenterSmaller_And_CT_System, eChatLoc.CL_SystemWindow);
            }

            if (justCompleted)
            {
                btPlayer.Out.SendMessage("You have completed the task, return to the taskmaster to collect your reward!", eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);
            }


            btPlayer.Out.SendQuestListUpdate();
            btPlayer.OnProgressQuestStep((PlayerRewardQuestProgress)this.Quest, this);
        }

        public bool IncrementKillCount(TaskKillType killType, int threshold, int pointsToAward, string messageTemplate)
        {
            if (Current >= Target) return false;

            _killProgress[killType]++;
            if (_killProgress[killType] >= threshold)
            {
                _killProgress[killType] = 0;
                Quest.SetDQCustomProperty($"tmKill_{killType}", "0");
                AddPoints(pointsToAward, messageTemplate);
                return true;
            }
            Quest.SetDQCustomProperty($"tmKill_{killType}", _killProgress[killType].ToString());
            return false;
        }

        public int GetKillCount(TaskKillType killType)
        {
            if (_killProgress.TryGetValue(killType, out int count))
                return count;
            return 0;
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is Taskmaster_BT taskmaster && 
                   TaskmasterService.IsTaskmasterActive && 
                   TaskmasterService.ActiveTaskmasterBt == taskmaster &&
                   Current >= Target;
        }
    }
}
