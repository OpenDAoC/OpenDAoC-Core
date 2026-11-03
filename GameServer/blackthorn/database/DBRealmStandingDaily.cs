using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// One row per account, realm and earning day. The rollover consumes unprocessed rows for days
    /// that have closed, which keeps the nightly job bounded by recently active players rather than
    /// by the total account count.
    /// </summary>
    [DataTable(TableName = "realm_standing_daily")]
    public class DBRealmStandingDaily : DataObject
    {
        private string m_accountName;
        private byte m_realm;
        private int m_earnDay;
        private int m_points;
        private int m_actions;
        private int m_sourceMask;
        private long m_sourceCounts;
        private long m_sourceCounts2;
        private bool m_processed;
        private DateTime m_updatedAt;

        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
        public string AccountName
        {
            get { return m_accountName; }
            set { m_accountName = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public byte Realm
        {
            get { return m_realm; }
            set { m_realm = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public int EarnDay
        {
            get { return m_earnDay; }
            set { m_earnDay = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public int Points
        {
            get { return m_points; }
            set { m_points = value; Dirty = true; }
        }

        /// <summary>
        /// How many times the account did something that earns standing today, counting attempts
        /// that a source's daily limit refused as well as the ones that paid out.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public int Actions
        {
            get { return m_actions; }
            set { m_actions = value; Dirty = true; }
        }

        /// <summary>
        /// One bit per source that may only be claimed once a day. No source uses it at present; the
        /// column is kept so a future once per day source needs no migration.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public int SourceMask
        {
            get { return m_sourceMask; }
            set { m_sourceMask = value; Dirty = true; }
        }

        /// <summary>
        /// Packed occurrence counters for the repeatable sources, four bits each. Read and written
        /// through <see cref="DOL.GS.RealmStandingPolicy.GetSourceCount"/>.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public long SourceCounts
        {
            get { return m_sourceCounts; }
            set { m_sourceCounts = value; Dirty = true; }
        }

        /// <summary>
        /// The second word of packed counters, holding the slots past the sixteen the first word
        /// can carry. Never read on its own: it is passed alongside <see cref="SourceCounts"/>.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public long SourceCounts2
        {
            get { return m_sourceCounts2; }
            set { m_sourceCounts2 = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public bool Processed
        {
            get { return m_processed; }
            set { m_processed = value; Dirty = true; }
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
            GameServer.Database.RegisterDataObject(typeof(DBRealmStandingDaily));
        }
    }
}
