using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "TimeTrialRunParticipant")]
    public class DbTimeTrialRunParticipant : DataObject
    {
        private string m_participantId;
        private string m_runId;
        private string m_characterId;
        private string m_characterName;
        private int m_classId;
        private int m_level;
        private int m_realm;
        private DateTime m_joinedAt;
        private bool m_completed;

        public DbTimeTrialRunParticipant()
        {
            m_participantId = string.Empty;
            m_runId = string.Empty;
            m_characterId = string.Empty;
            m_characterName = string.Empty;
            m_joinedAt = DateTime.UtcNow;
        }

        [PrimaryKey]
        public string ParticipantId
        {
            get { return m_participantId; }
            set { Dirty = true; m_participantId = value; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string RunId
        {
            get { return m_runId; }
            set { Dirty = true; m_runId = value; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string CharacterId
        {
            get { return m_characterId; }
            set { Dirty = true; m_characterId = value; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string CharacterName
        {
            get { return m_characterName; }
            set { Dirty = true; m_characterName = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int ClassId
        {
            get { return m_classId; }
            set { Dirty = true; m_classId = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int Level
        {
            get { return m_level; }
            set { Dirty = true; m_level = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public int Realm
        {
            get { return m_realm; }
            set { Dirty = true; m_realm = value; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime JoinedAt
        {
            get { return m_joinedAt; }
            set { Dirty = true; m_joinedAt = value; }
        }

        [DataElement(AllowDbNull = false)]
        public bool Completed
        {
            get { return m_completed; }
            set { Dirty = true; m_completed = value; }
        }
    }
}
