using DOL.GS;
using System;

namespace DOL.Events
{
    /// <summary>
    /// Holds the arguments for the GiveQuest event of BTPlayer
    /// </summary>
    public class GiveQuestEventArgs : EventArgs
    {
        private int m_questId;
        private GameNPC m_questGiver;
        private bool m_isSilent;

        /// <summary>
        /// Constructs a new GiveQuestEventArgs
        /// </summary>
        /// <param name="questId">The ID of the quest being given</param>
        /// <param name="questGiver">The NPC that gave the quest (can be null for system-given quests)</param>
        /// <param name="isSilent">Whether the quest was given silently</param>
        public GiveQuestEventArgs(int questId, GameNPC questGiver = null, bool isSilent = false)
        {
            m_questId = questId;
            m_questGiver = questGiver;
            m_isSilent = isSilent;
        }

        /// <summary>
        /// Gets the ID of the quest being given
        /// </summary>
        public int QuestId
        {
            get { return m_questId; }
        }

        /// <summary>
        /// Gets the NPC that gave the quest (can be null)
        /// </summary>
        public GameNPC QuestGiver
        {
            get { return m_questGiver; }
        }

        /// <summary>
        /// Gets whether the quest was given silently
        /// </summary>
        public bool IsSilent
        {
            get { return m_isSilent; }
        }
    }
} 