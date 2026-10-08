using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// Retained record of a closed or canceled in-game appeal.
    /// </summary>
    [DataTable(TableName = "AppealHistory")]
    public class DbAppealHistory : DataObject
    {
        private int m_id;
        private string m_name = string.Empty;
        private string m_account = string.Empty;
        private int m_severity;
        private string m_status = string.Empty;
        private string m_timestamp = string.Empty;
        private string m_text = string.Empty;
        private string m_closedBy = string.Empty;
        private DateTime m_closedAt;

        public DbAppealHistory() { }

        public DbAppealHistory(DbAppeal appeal, string closedBy)
        {
            Name = appeal.Name;
            Account = appeal.Account;
            Severity = appeal.Severity;
            Status = appeal.Status;
            Timestamp = appeal.Timestamp;
            Text = appeal.Text;
            ClosedBy = closedBy;
            ClosedAt = DateTime.Now;
        }

        [PrimaryKey]
        public int ID { get => m_id; set { m_id = value; Dirty = true; } }
        [DataElement(AllowDbNull = false)]
        public string Name { get => m_name; set { m_name = value; Dirty = true; } }
        [DataElement(AllowDbNull = false, Index = true)]
        public string Account { get => m_account; set { m_account = value; Dirty = true; } }
        [DataElement(AllowDbNull = false)]
        public int Severity { get => m_severity; set { m_severity = value; Dirty = true; } }
        [DataElement(AllowDbNull = false)]
        public string Status { get => m_status; set { m_status = value; Dirty = true; } }
        [DataElement(AllowDbNull = false)]
        public string Timestamp { get => m_timestamp; set { m_timestamp = value; Dirty = true; } }
        [DataElement(AllowDbNull = false)]
        public string Text { get => m_text; set { m_text = value; Dirty = true; } }
        [DataElement(AllowDbNull = false)]
        public string ClosedBy { get => m_closedBy; set { m_closedBy = value; Dirty = true; } }
        [DataElement(AllowDbNull = false)]
        public DateTime ClosedAt { get => m_closedAt; set { m_closedAt = value; Dirty = true; } }
    }
}
