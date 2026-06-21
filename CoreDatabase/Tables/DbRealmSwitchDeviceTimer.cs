using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "RealmSwitchDeviceTimer")]
    public class DbRealmSwitchDeviceTimer : DataObject
    {
        private int m_id;
        private string m_hwidHash;
        private int m_realm;
        private DateTime m_lastCombatAt;
        private DateTime m_updatedAt;
        private string m_lastAccountName;

        [PrimaryKey(AutoIncrement = true)]
        public int Id
        {
            get { return m_id; }
            set { m_id = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string HwidHash
        {
            get { return m_hwidHash; }
            set { m_hwidHash = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public int Realm
        {
            get { return m_realm; }
            set { m_realm = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime LastCombatAt
        {
            get { return m_lastCombatAt; }
            set { m_lastCombatAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime UpdatedAt
        {
            get { return m_updatedAt; }
            set { m_updatedAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true, Varchar = 255)]
        public string LastAccountName
        {
            get { return m_lastAccountName; }
            set { m_lastAccountName = value; Dirty = true; }
        }
    }
}
