using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// Database table for character login rewards
    /// </summary>
    [DataTable(TableName = "characterloginreward")]
    public class DbCharacterLoginReward : DataObject
    {
        private string m_characterId;
        private string m_type;
        private string m_message;
        private string m_data;
        private bool m_deleted;

        /// <summary>
        /// Create a new DbCharacterLoginReward instance
        /// </summary>
        public DbCharacterLoginReward()
        {
            m_characterId = string.Empty;
            m_type = string.Empty;
            m_message = string.Empty;
            m_data = string.Empty;
            m_deleted = false;
        }

        /// <summary>
        /// The character ID (indexed)
        /// </summary>
        [DataElement(AllowDbNull = false, Index = true)]
        public string Character_ID
        {
            get { return m_characterId; }
            set
            {
                Dirty = true;
                m_characterId = value;
            }
        }

        /// <summary>
        /// The type of login reward
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public string Type
        {
            get { return m_type; }
            set
            {
                Dirty = true;
                m_type = value;
            }
        }

        /// <summary>
        /// The message associated with the login reward
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public string Message
        {
            get { return m_message; }
            set
            {
                Dirty = true;
                m_message = value;
            }
        }

        /// <summary>
        /// Additional data for the login reward (JSON, XML, or other format)
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public string Data
        {
            get { return m_data; }
            set
            {
                Dirty = true;
                m_data = value;
            }
        }

        /// <summary>
        /// Whether this login reward has been deleted
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public bool Deleted
        {
            get { return m_deleted; }
            set
            {
                Dirty = true;
                m_deleted = value;
            }
        }
    }
} 