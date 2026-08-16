using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// One row per realm and rotation category holding which daily rotation quest is currently
    /// offered, which one was offered in the previous window, and when the current window started.
    /// </summary>
    [DataTable(TableName = "daily_quest_rotation")]
    public class DBDailyQuestRotation : DataObject
    {
        private int m_id;
        private byte m_realm;
        private string m_category;
        private int m_questID;
        private int m_previousQuestID;
        private int m_rotationDay;
        private DateTime m_rotationStartUtc;

        [PrimaryKey(AutoIncrement = true)]
        public int ID
        {
            get { return m_id; }
            set { m_id = value; }
        }

        /// <summary>
        /// eRealm value this rotation applies to.
        /// </summary>
        [DataElement(AllowDbNull = false, Unique = true, UniqueColumns = "Category")]
        public byte Realm
        {
            get { return m_realm; }
            set { m_realm = value; Dirty = true; }
        }

        /// <summary>
        /// RewardQuest.Category this rotation covers. Each category rotates independently.
        /// </summary>
        [DataElement(Varchar = 100, AllowDbNull = false)]
        public string Category
        {
            get { return m_category; }
            set { m_category = value; Dirty = true; }
        }

        /// <summary>
        /// RewardQuest.ID currently offered to this realm for this category. 0 when none could be picked.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public int QuestID
        {
            get { return m_questID; }
            set { m_questID = value; Dirty = true; }
        }

        /// <summary>
        /// RewardQuest.ID offered in the previous window. Excluded from the next roll.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public int PreviousQuestID
        {
            get { return m_previousQuestID; }
            set { m_previousQuestID = value; Dirty = true; }
        }

        /// <summary>
        /// yyyyMMdd of the local rotation day. Used to detect that a roll is due.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public int RotationDay
        {
            get { return m_rotationDay; }
            set { m_rotationDay = value; Dirty = true; }
        }

        /// <summary>
        /// UTC instant the current window started. A character that completed the offered quest
        /// at or after this instant cannot take it again until the quest comes back around.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public DateTime RotationStartUtc
        {
            get { return m_rotationStartUtc; }
            set { m_rotationStartUtc = value; Dirty = true; }
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBDailyQuestRotation));
        }
    }
}
