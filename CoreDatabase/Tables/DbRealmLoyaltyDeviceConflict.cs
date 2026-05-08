using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "RealmLoyaltyDeviceConflict")]
    public class DbRealmLoyaltyDeviceConflict : DataObject
    {
        private int m_id;
        private string m_hwidHash;
        private DateTime m_firstDetectedAt;
        private DateTime m_warningExpiresAt;
        private DateTime m_resolvedAt;
        private string m_status;
        private string m_conflictSummary;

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

        [DataElement(AllowDbNull = false)]
        public DateTime FirstDetectedAt
        {
            get { return m_firstDetectedAt; }
            set { m_firstDetectedAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime WarningExpiresAt
        {
            get { return m_warningExpiresAt; }
            set { m_warningExpiresAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public DateTime ResolvedAt
        {
            get { return m_resolvedAt; }
            set { m_resolvedAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 32)]
        public string Status
        {
            get { return m_status; }
            set { m_status = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true, Varchar = 255)]
        public string ConflictSummary
        {
            get { return m_conflictSummary; }
            set { m_conflictSummary = value; Dirty = true; }
        }
    }
}
