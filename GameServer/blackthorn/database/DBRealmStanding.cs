using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// One row per account and realm. Holds the standing score, the earned rank and whether the
    /// player still owes a rank decision. Points are only ever moved here by the nightly rollover.
    /// </summary>
    [DataTable(TableName = "realm_standing")]
    public class DBRealmStanding : DataObject
    {
        private string m_accountName;
        private byte m_realm;
        private int m_standingPoints;
        private int m_rank;
        private bool m_pendingDecision;
        private DateTime m_createdAt;
        private DateTime m_updatedAt;

        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
        public string AccountName
        {
            get { return m_accountName; }
            set { m_accountName = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Unique = true, UniqueColumns = "AccountName")]
        public byte Realm
        {
            get { return m_realm; }
            set { m_realm = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public int StandingPoints
        {
            get { return m_standingPoints; }
            set { m_standingPoints = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public int Rank
        {
            get { return m_rank; }
            set { m_rank = value; Dirty = true; }
        }

        /// <summary>
        /// True while the player owes a decision: advance a rank, or re-pick an earlier rank's bonus.
        /// Standing is frozen for this realm until it is resolved.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public bool PendingDecision
        {
            get { return m_pendingDecision; }
            set { m_pendingDecision = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt
        {
            get { return m_createdAt; }
            set { m_createdAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime UpdatedAt
        {
            get { return m_updatedAt; }
            set { m_updatedAt = value; Dirty = true; }
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBRealmStanding));
        }
    }
}
