using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "AccountRealmLoyaltyDailyPoint")]
    public class DbAccountRealmLoyaltyDailyPoint : DataObject
    {
        private int m_id;
        private string m_accountName;
        private int m_realm;
        private DateTime m_earnedDate;
        private bool m_played;
        private bool m_grouped;
        private bool m_newContact;
        private DateTime m_updatedAt;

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

        [DataElement(AllowDbNull = false, Index = true)]
        public int Realm
        {
            get { return m_realm; }
            set { m_realm = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public DateTime EarnedDate
        {
            get { return m_earnedDate; }
            set { m_earnedDate = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public bool Played
        {
            get { return m_played; }
            set { m_played = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public bool Grouped
        {
            get { return m_grouped; }
            set { m_grouped = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public bool NewContact
        {
            get { return m_newContact; }
            set { m_newContact = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime UpdatedAt
        {
            get { return m_updatedAt; }
            set { m_updatedAt = value; Dirty = true; }
        }
    }
}
