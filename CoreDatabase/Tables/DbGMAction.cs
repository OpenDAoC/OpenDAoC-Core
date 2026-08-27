using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "gmaction")]
    public class DbGMAction : DataObject
    {
        private long m_id;
        private DateTime m_createdAt = DateTime.UtcNow;
        private string m_author = string.Empty;
        private string m_action = string.Empty;

        [PrimaryKey(AutoIncrement = true)]
        public long ID
        {
            get { return m_id; }
            set { m_id = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public DateTime CreatedAt
        {
            get { return m_createdAt; }
            set { m_createdAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string Author
        {
            get { return m_author; }
            set { m_author = value ?? string.Empty; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Varchar = 0)]
        public string Action
        {
            get { return m_action; }
            set { m_action = value ?? string.Empty; Dirty = true; }
        }
    }
}
