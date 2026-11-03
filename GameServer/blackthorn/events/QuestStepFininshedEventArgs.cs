using DOL.GS;
using System;

namespace DOL.Events
{
    public class QuestStepFininshedEventArgs : EventArgs
    {

        public QuestStepFininshedEventArgs(int questId, int questStepId)
        {
            QuestID = questId;
            QuestStepID = questStepId;
        }

        public int QuestID
        {
            get;
            set;
        }
        public int QuestStepID
        {
            get;
            set;
        }
    }
} 