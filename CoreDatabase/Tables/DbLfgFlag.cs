using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "lfg_flag")]
    public class DbLfgFlag : DataObject
    {
        private string m_characterId;
        private string m_accountName;
        private string m_characterName;
        private string m_guildName;
        private int m_level;
        private int m_classId;
        private int m_realm;
        private string m_flaggedByCharacterId;
        private DateTime m_flaggedAt;
        private DateTime m_expiresAt;
        private string m_note;
        private int m_bufferSeconds;
        private DateTime m_lastBufferTickAt;
        private DateTime m_lastGroupInviteDeclinedAt;

        public DbLfgFlag()
        {
            m_flaggedAt = DateTime.UtcNow;
            m_expiresAt = DateTime.UtcNow.AddHours(4);
            m_note = string.Empty;
            m_lastBufferTickAt = DateTime.UtcNow;
            m_lastGroupInviteDeclinedAt = DateTime.MinValue;
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public string CharacterId
        {
            get { return m_characterId; }
            set { Dirty = true; m_characterId = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public string AccountName
        {
            get { return m_accountName; }
            set { Dirty = true; m_accountName = value; }
        }

        [DataElement(AllowDbNull = false)]
        public string CharacterName
        {
            get { return m_characterName; }
            set { Dirty = true; m_characterName = value; }
        }

        [DataElement(AllowDbNull = true)]
        public string GuildName
        {
            get { return m_guildName; }
            set { Dirty = true; m_guildName = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int Level
        {
            get { return m_level; }
            set { Dirty = true; m_level = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int ClassId
        {
            get { return m_classId; }
            set { Dirty = true; m_classId = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public int Realm
        {
            get { return m_realm; }
            set { Dirty = true; m_realm = value; }
        }

        [DataElement(AllowDbNull = true, Index = true)]
        public string FlaggedByCharacterId
        {
            get { return m_flaggedByCharacterId; }
            set { Dirty = true; m_flaggedByCharacterId = value; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime FlaggedAt
        {
            get { return m_flaggedAt; }
            set { Dirty = true; m_flaggedAt = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public DateTime ExpiresAt
        {
            get { return m_expiresAt; }
            set { Dirty = true; m_expiresAt = value; }
        }

        [DataElement(AllowDbNull = true, Varchar = 120)]
        public string Note
        {
            get { return m_note; }
            set { Dirty = true; m_note = value ?? string.Empty; }
        }

        [DataElement(AllowDbNull = false)]
        public int BufferSeconds
        {
            get { return m_bufferSeconds; }
            set { Dirty = true; m_bufferSeconds = value; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime LastBufferTickAt
        {
            get { return m_lastBufferTickAt; }
            set { Dirty = true; m_lastBufferTickAt = value; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime LastGroupInviteDeclinedAt
        {
            get { return m_lastGroupInviteDeclinedAt; }
            set { Dirty = true; m_lastGroupInviteDeclinedAt = value; }
        }
    }
}
