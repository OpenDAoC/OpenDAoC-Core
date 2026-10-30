using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "TimeTrialRun")]
    public class DbTimeTrialRun : DataObject
    {
        private string m_runId;
        private string m_definitionId;
        private string m_weekKey;
        private string m_rulesetKey;
        private string m_displayName;
        private int m_realm;
        private string m_leaderCharacterId;
        private string m_leaderName;
        private int m_groupSize;
        private int m_instanceRegionId;
        private DateTime m_startedAt;
        private DateTime m_completedAt;
        private long m_durationMilliseconds;
        private string m_status;
        private int m_totalMobs;
        private int m_killedMobs;
        private string m_disqualifiedReason;
        private string m_objectiveType = string.Empty;
        private int m_wavesCompleted;
        private string m_endReason = string.Empty;
        private int m_forfeitedMobs;
        private long m_penaltyMilliseconds;
        private int m_botCount;

        /// <summary>How many of the participants were companion bots.</summary>
        [DataElement(AllowDbNull = false)]
        public int BotCount
        {
            get => m_botCount;
            set { Dirty = true; m_botCount = value; }
        }

        [DataElement(AllowDbNull = false, Varchar = 32)]
        public string ObjectiveType
        {
            get => m_objectiveType;
            set { Dirty = true; m_objectiveType = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int WavesCompleted
        {
            get => m_wavesCompleted;
            set { Dirty = true; m_wavesCompleted = value; }
        }

        [DataElement(AllowDbNull = false, Varchar = 255)]
        public string EndReason
        {
            get => m_endReason;
            set { Dirty = true; m_endReason = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int ForfeitedMobs
        {
            get => m_forfeitedMobs;
            set { Dirty = true; m_forfeitedMobs = value; }
        }

        [DataElement(AllowDbNull = false)]
        public long PenaltyMilliseconds
        {
            get => m_penaltyMilliseconds;
            set { Dirty = true; m_penaltyMilliseconds = value; }
        }

        public DbTimeTrialRun()
        {
            m_runId = string.Empty;
            m_definitionId = string.Empty;
            m_weekKey = string.Empty;
            m_rulesetKey = string.Empty;
            m_displayName = string.Empty;
            m_leaderCharacterId = string.Empty;
            m_leaderName = string.Empty;
            m_status = "Running";
            m_disqualifiedReason = string.Empty;
            m_startedAt = DateTime.UtcNow;
            m_completedAt = DateTime.MinValue;
        }

        [PrimaryKey]
        public string RunId
        {
            get { return m_runId; }
            set { Dirty = true; m_runId = value; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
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

        [DataElement(AllowDbNull = false, Index = true, Varchar = 128)]
        public string RulesetKey
        {
            get { return m_rulesetKey; }
            set { Dirty = true; m_rulesetKey = value; }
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

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string LeaderCharacterId
        {
            get { return m_leaderCharacterId; }
            set { Dirty = true; m_leaderCharacterId = value; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string LeaderName
        {
            get { return m_leaderName; }
            set { Dirty = true; m_leaderName = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int GroupSize
        {
            get { return m_groupSize; }
            set { Dirty = true; m_groupSize = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public int InstanceRegionId
        {
            get { return m_instanceRegionId; }
            set { Dirty = true; m_instanceRegionId = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public DateTime StartedAt
        {
            get { return m_startedAt; }
            set { Dirty = true; m_startedAt = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public DateTime CompletedAt
        {
            get { return m_completedAt; }
            set { Dirty = true; m_completedAt = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public long DurationMilliseconds
        {
            get { return m_durationMilliseconds; }
            set { Dirty = true; m_durationMilliseconds = value; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 32)]
        public string Status
        {
            get { return m_status; }
            set { Dirty = true; m_status = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int TotalMobs
        {
            get { return m_totalMobs; }
            set { Dirty = true; m_totalMobs = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int KilledMobs
        {
            get { return m_killedMobs; }
            set { Dirty = true; m_killedMobs = value; }
        }

        [DataElement(AllowDbNull = false, Varchar = 255)]
        public string DisqualifiedReason
        {
            get { return m_disqualifiedReason; }
            set { Dirty = true; m_disqualifiedReason = value; }
        }
    }
}
