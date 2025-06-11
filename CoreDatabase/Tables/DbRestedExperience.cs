using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "RestedExperience")]
    public class DbRestedExperience : DataObject
    {
        private string m_characterId = string.Empty;
        private DateTime m_lastLogoutTime;
        private long m_restedBuffer;
        
        [DataElement(AllowDbNull = false, Unique = true)]
        public string CharacterId
        {
            get { return m_characterId; }
            set { m_characterId = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public DateTime LastLogoutTime
        {
            get { return m_lastLogoutTime; }
            set { m_lastLogoutTime = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public long RestedBuffer
        {
            get { return m_restedBuffer; }
            set { m_restedBuffer = value; Dirty = true; }
        }
    }
}