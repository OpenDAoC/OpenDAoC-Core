using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using System.Collections.Generic;
using System.Linq;

namespace Blackthorn.GS
{
    public class AreaQuest : DQRewardQ
    {
        public bool IsAreaActive { get; private set; } = true;

        // Load base quest template from DB/cache during startup.
        public AreaQuest(DBRewardQuest dataQuest)
            : base(dataQuest, GetStepsForQuest(dataQuest))
        {
        }

        // Create the player-specific quest instance from the cached template.
        public AreaQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, DQRewardQ baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {
            SetAreaActive(true);
        }

        public void SetAreaActive(bool isActive)
        {
            IsAreaActive = isActive;
            HideFromJournal = !isActive;
            RefreshActiveGoals();
        }

        public override bool CanProcessGoal(DQRQuestGoal goal)
        {
            if (!IsAreaActive)
            {
                return false;
            }

            return base.CanProcessGoal(goal);
        }

        public override void RefreshActiveGoals()
        {
            base.RefreshActiveGoals();

            if (IsAreaActive || Goals == null)
            {
                return;
            }

            foreach (DQRQuestGoal goal in Goals)
            {
                goal.IsActive = false;
            }
        }

        private static List<DBRewardQuestStep> GetStepsForQuest(DBRewardQuest dataQuest)
        {
            if (dataQuest == null)
            {
                return new List<DBRewardQuestStep>();
            }

            return GameObject.DQRewardStepsCache
                .Where(step => step.QuestID == dataQuest.ID)
                .OrderBy(step => step.Index)
                .ToList();
        }
    }
}