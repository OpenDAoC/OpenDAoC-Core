using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// A standing source an account can only ever claim once, such as clearing a zone's nameds or
    /// taking a character to level 50. The key identifies what was achieved, so the row itself is
    /// the guard that stops it paying out a second time.
    /// </summary>
    [DataTable(TableName = "realm_standing_milestone")]
    public class DBRealmStandingMilestone : DataObject
    {
        private string m_accountName;
        private string m_milestoneKey;
        private byte m_realm;
        private int m_source;
        private int m_points;
        private DateTime m_awardedAt;

        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
        public string AccountName
        {
            get { return m_accountName; }
            set { m_accountName = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
        public string MilestoneKey
        {
            get { return m_milestoneKey; }
            set { m_milestoneKey = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public byte Realm
        {
            get { return m_realm; }
            set { m_realm = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public int Source
        {
            get { return m_source; }
            set { m_source = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public int Points
        {
            get { return m_points; }
            set { m_points = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime AwardedAt
        {
            get { return m_awardedAt; }
            set { m_awardedAt = value; Dirty = true; }
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBRealmStandingMilestone));
        }
    }
}
