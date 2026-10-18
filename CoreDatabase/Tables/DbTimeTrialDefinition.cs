using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "TimeTrialDefinition")]
    public class DbTimeTrialDefinition : DataObject
    {
        // The database schema generator uses this as the default for new DATETIME columns.
        public static readonly DateTime UnboundedScheduleValue = new(2000, 1, 1);

        private string m_definitionId;
        private string m_weekKey;
        private DateTime m_startsAtUtc;
        private DateTime m_endsAtUtc;
        private string m_displayName;
        private int m_realm;
        private int m_sourceRegionId;
        private int m_sourceZoneId;
        private string m_objectiveType;
        private byte m_downlevelTo;
        private int m_meleeCleaveRadius;
        private string m_rulesetKey;
        private string m_rulesetJson;
        private bool m_enabled;
        private DateTime m_createdAt;

        public DbTimeTrialDefinition()
        {
            m_definitionId = string.Empty;
            m_weekKey = string.Empty;
            m_startsAtUtc = UnboundedScheduleValue;
            m_endsAtUtc = UnboundedScheduleValue;
            m_displayName = string.Empty;
            m_objectiveType = "kill_all_mobs";
            m_rulesetKey = string.Empty;
            m_rulesetJson = "{}";
            m_enabled = true;
            m_createdAt = DateTime.UtcNow;
        }

        [PrimaryKey]
        public string DefinitionId
        {
            get { return m_definitionId; }
            set { Dirty = true; m_definitionId = value; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 32)]
        public string WeekKey
        {
            get { return m_weekKey; }
            set { Dirty = true; m_weekKey = value; }
        }

        // UTC scheduling window. The database default 2000-01-01 means unbounded.
        [DataElement(AllowDbNull = false)]
        public DateTime StartsAtUtc
        {
            get { return m_startsAtUtc; }
            set { Dirty = true; m_startsAtUtc = value; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime EndsAtUtc
        {
            get { return m_endsAtUtc; }
            set { Dirty = true; m_endsAtUtc = value; }
        }

        [DataElement(AllowDbNull = false, Varchar = 255)]
        public string DisplayName
        {
            get { return m_displayName; }
            set { Dirty = true; m_displayName = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public int Realm
        {
            get { return m_realm; }
            set { Dirty = true; m_realm = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int SourceRegionId
        {
            get { return m_sourceRegionId; }
            set { Dirty = true; m_sourceRegionId = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public int SourceZoneId
        {
            get { return m_sourceZoneId; }
            set { Dirty = true; m_sourceZoneId = value; }
        }

        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string ObjectiveType
        {
            get { return m_objectiveType; }
            set { Dirty = true; m_objectiveType = value; }
        }

        [DataElement(AllowDbNull = false)]
        public byte DownlevelTo
        {
            get { return m_downlevelTo; }
            set { Dirty = true; m_downlevelTo = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int MeleeCleaveRadius
        {
            get { return m_meleeCleaveRadius; }
            set { Dirty = true; m_meleeCleaveRadius = value; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 128)]
        public string RulesetKey
        {
            get { return m_rulesetKey; }
            set { Dirty = true; m_rulesetKey = value; }
        }

        [DataElement(AllowDbNull = false)]
        public string RulesetJson
        {
            get { return m_rulesetJson; }
            set { Dirty = true; m_rulesetJson = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public bool Enabled
        {
            get { return m_enabled; }
            set { Dirty = true; m_enabled = value; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt
        {
            get { return m_createdAt; }
            set { Dirty = true; m_createdAt = value; }
        }
    }
}
