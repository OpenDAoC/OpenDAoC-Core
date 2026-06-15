using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "AccountRealmLoyaltyContact")]
    public class DbAccountRealmLoyaltyContact : DataObject
    {
        private int m_id;
        private string m_accountName;
        private string m_contactAccountName;
        private int m_realm;
        private DateTime m_firstGroupedAt;
        private DateTime m_lastGroupedAt;
        private int m_groupCount;

        [PrimaryKey(AutoIncrement = true)]
        public int Id
        {
            get { return m_id; }
            set { m_id = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string AccountName
        {
            get { return m_accountName; }
            set { m_accountName = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string ContactAccountName
        {
            get { return m_contactAccountName; }
            set { m_contactAccountName = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public int Realm
        {
            get { return m_realm; }
            set { m_realm = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime FirstGroupedAt
        {
            get { return m_firstGroupedAt; }
            set { m_firstGroupedAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime LastGroupedAt
        {
            get { return m_lastGroupedAt; }
            set { m_lastGroupedAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public int GroupCount
        {
            get { return m_groupCount; }
            set { m_groupCount = value; Dirty = true; }
        }
    }
}
