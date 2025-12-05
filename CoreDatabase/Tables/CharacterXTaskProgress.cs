using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// Holds task progress for characters
    /// </summary>
    [DataTable(TableName = "CharacterXTaskProgress")]
    public class DbCharacterXTaskProgress : DataObject
    {
        private int m_id;
        private string m_characterID;
        private string m_task;
        private string m_progress;

        public DbCharacterXTaskProgress()
        {
        }

        [PrimaryKey(AutoIncrement = true)]
        public int ID
        {
            get { return m_id; }
            set { m_id = value; }
        }

        /// <summary>
        /// Character_ID of the player
        /// </summary>
        [DataElement(Varchar = 100, AllowDbNull = false, Index =  true)]
        public string Character_ID
        {
            get { return m_characterID; }
            set { m_characterID = value; Dirty = true; }
        }

        /// <summary>
        /// The Task identifier (e.g. "MobTypeQuest")
        /// </summary>
        [DataElement(Varchar = 255, AllowDbNull = false, Index = true)]
        public string Task
        {
            get { return m_task; }
            set { m_task = value; Dirty = true; }
        }

        /// <summary>
        /// JSON progress data
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string Progress
        {
            get { return m_progress; }
            set { m_progress = value; Dirty = true; }
        }
    }
}
