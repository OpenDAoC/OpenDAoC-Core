using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;

namespace DOL.GS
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

    public class PlayerTask
    {
        public GamePlayer Player { get; }
        public int CurrentPoints { get; private set; }
        public const int MaxPoints = 100;
        public DateTime StartTime { get; }
        public eRealm TaskmasterRealm { get; }
        public TaskGroupSize GroupSizeAtTaskStart { get; }

        // Counters for kill/damage objectives
        private readonly Dictionary<TaskKillType, int> _killProgress = new Dictionary<TaskKillType, int>();

        public bool IsCompleted => CurrentPoints >= MaxPoints;

        public PlayerTask(GamePlayer player, eRealm taskmasterRealm, TaskGroupSize groupSize)
        {
            Player = player;
            CurrentPoints = 0;
            StartTime = DateTime.UtcNow;
            TaskmasterRealm = taskmasterRealm;
            GroupSizeAtTaskStart = groupSize;
            InitializeProgressCounters();
        }

        private void InitializeProgressCounters()
        {
            foreach (TaskKillType type in Enum.GetValues(typeof(TaskKillType)))
            {
                _killProgress[type] = 0;
            }
        }

        public void AddPoints(int points, string messageTemplate)
        {
            if (IsCompleted || points <= 0 || Player == null) return;

            var btPlayer = Player as BTPlayer;
            if (btPlayer == null) return;

            CurrentPoints += points;
            bool justCompleted = false;

            if (CurrentPoints >= MaxPoints)
            {
                CurrentPoints = MaxPoints;
                justCompleted = true;
            }

            if (!string.IsNullOrEmpty(messageTemplate))
            {
                string message;
                if (messageTemplate.Contains("{0}") && messageTemplate.Contains("{1}"))
                {
                    message = string.Format(messageTemplate, CurrentPoints, MaxPoints);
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
        }

        public bool IncrementKillCount(TaskKillType killType, int threshold, int pointsToAward, string messageTemplate)
        {
            if (IsCompleted) return false;

            _killProgress[killType]++;
            if (_killProgress[killType] >= threshold)
            {
                AddPoints(pointsToAward, messageTemplate);
                _killProgress[killType] = 0; // Reset for this objective type
                return true; // Threshold met and points awarded
            }
            return false; // Threshold not yet met
        }
        
        public int GetKillCount(TaskKillType killType)
        {
            if (_killProgress.TryGetValue(killType, out int count))
                return count;
            return 0;
        }
    }
} 