using System;
using System.Linq;
using DOL.GS.Quests;

namespace DOL.GS
{
    public class TriggerResultHandler_GiveQuestIfQualified : TriggerResultHandler
    {
        public override void Handle(BTPlayer player, Trigger trigger, EventArgs args, string data)
        {
            if (player == null || string.IsNullOrWhiteSpace(data) || !int.TryParse(data.Trim(), out int questId))
            {
                return;
            }

            if (player.HasCompletedDQuest(questId) || player.QuestList.Keys.OfType<PlayerRewardQuestProgress>().Any(q => q.ID == questId))
            {
                return;
            }

            RewardQuestTemplate questTemplate = GameObject.DataQuestCache.FirstOrDefault(q => q.ID == questId);
            if (questTemplate == null || !questTemplate.CheckQuestQualification(null, player))
            {
                return;
            }

            player.GiveQuest(questId);
        }
    }
}
