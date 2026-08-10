using DOL.Database;

namespace DOL.GS.Quests
{
    /// <summary>
    /// A reward quest accepted by one player, including that player's persistent
    /// step and goal progress. This type is never stored on NPCs or in world caches.
    /// </summary>
    public class PlayerRewardQuestProgress : RewardQuestBase
    {
        protected PlayerRewardQuestProgress()
        {
        }

        internal PlayerRewardQuestProgress(
            GamePlayer player,
            DbCharacterXRewardQuest characterQuest,
            RewardQuestTemplate template)
            : base(player, characterQuest, template)
        {
            QuestTemplate = template;
        }

        public RewardQuestTemplate QuestTemplate { get; private set; }
    }
}
