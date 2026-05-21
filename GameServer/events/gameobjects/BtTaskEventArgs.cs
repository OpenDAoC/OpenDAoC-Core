using System;
using Blackthorn.GS.Tasks;

namespace DOL.Events
{
    public class BtTaskEventArgs : EventArgs
    {
        public BtTaskEventArgs(string taskType, EBlackthornDailyTaskCategory category, int completedTier, int pointsAwarded)
        {
            TaskType = taskType;
            Category = category;
            CompletedTier = completedTier;
            PointsAwarded = pointsAwarded;
        }

        public string TaskType { get; }
        public EBlackthornDailyTaskCategory Category { get; }
        public int CompletedTier { get; }
        public int PointsAwarded { get; }
    }
}
