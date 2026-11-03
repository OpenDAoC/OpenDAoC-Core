using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "BadgeXAccount")]
    public class DbBadgeXAccount : DataObject
    {
        private string m_accountName;
        private string m_badgeKey;
        private DateTime m_dateAwarded;

        [DataElement(AllowDbNull = false, Index = true)]
        public string AccountName
        {
            get { return m_accountName; }
            set { m_accountName = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public string BadgeKey
        {
            get { return m_badgeKey; }
            set { m_badgeKey = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime DateAwarded
        {
            get { return m_dateAwarded; }
            set { m_dateAwarded = value; Dirty = true; }
        }



        [Relation(LocalField = "BadgeKey", RemoteField = "Badge_ID", AutoLoad = true, AutoDelete = true)]
        public DbBadge Badge;
    }
}
