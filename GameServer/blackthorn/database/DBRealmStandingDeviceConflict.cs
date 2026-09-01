using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// Records one machine holding sworn oaths to more than one realm. A warning starts a grace
    /// period, and playing a foreign realm past it forsakes the conflicting oaths.
    /// </summary>
    [DataTable(TableName = "realm_standing_device_conflict")]
    public class DBRealmStandingDeviceConflict : DataObject
    {
        private string m_hwidHash;
        private DateTime m_firstDetectedAt;
        private DateTime m_warningExpiresAt;
        private DateTime m_resolvedAt;
        private string m_status;
        private string m_conflictSummary;

        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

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

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBRealmStandingDeviceConflict));
        }
    }
}
