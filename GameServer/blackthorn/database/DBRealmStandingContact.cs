using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// A unique social contact earned by grouping with another account of the same realm. The first
    /// time a pair is recorded it awards the new contact standing source.
    /// </summary>
    [DataTable(TableName = "realm_standing_contact")]
    public class DBRealmStandingContact : DataObject
    {
        private string m_accountName;
        private string m_contactAccountName;
        private byte m_realm;
        private DateTime m_firstGroupedAt;
        private DateTime m_lastGroupedAt;
        private int m_groupCount;

        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
        public string AccountName
        {
            get { return m_accountName; }
            set { m_accountName = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
        public string ContactAccountName
        {
            get { return m_contactAccountName; }
            set { m_contactAccountName = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public byte Realm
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

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBRealmStandingContact));
        }
    }
}
