using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using System.Collections.Generic;
using System.Linq;

namespace Blackthorn.GS
{
    public class AreaQuest : DQRewardQ
    {
        public bool IsAreaActive { get; private set; } = true;

        public override bool UsesInFieldFinishCommand => false;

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

        public override bool AdvanceQuestStep(GameObject obj = null)
        {
            bool advanced = base.AdvanceQuestStep(obj);
            if (advanced)
            {
                TryAutoCompleteAreaTask(obj);
            }
            return advanced;
        }

        public override bool AdvanceQuestStepById(int questStepId, GameObject obj = null)
        {
            bool advanced = base.AdvanceQuestStepById(questStepId, obj);
            if (advanced)
            {
                TryAutoCompleteAreaTask(obj);
            }
            return advanced;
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
                .Where(step => GameObject.IsStepForQuest(step, dataQuest))
                .OrderBy(step => step.Index)
                .ToList();
        }

        private void TryAutoCompleteAreaTask(GameObject obj)
        {
            if (QuestPlayer == null || CharDataQuest == null || !GoalsCompleted() || RequiresRewardChoice())
            {
                return;
            }

            if (FinishQuest(obj))
            {
                QuestPlayer.Out.SendMessage("You have received your quest reward.", eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private bool RequiresRewardChoice()
        {
            return (OptionalRewards != null && OptionalRewards.Count > 0)
                || NumOptionalRewardsChoice > 0;
        }
    }
}
