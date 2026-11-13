using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// A message in a planned group's private room (leader and accepted players).
    /// </summary>
    [DataTable(TableName = "lfg_chat_message")]
    public class DbLfgChatMessage : DataObject
    {
        private string m_postingId;
        private string m_accountName;
        private string m_authorName;
        private string m_text;
        private DateTime m_createdAt;

        [DataElement(AllowDbNull = false, Index = true)]
        public string PostingId
        {
            get => m_postingId;
            set { Dirty = true; m_postingId = value; }
        }

        [DataElement(AllowDbNull = false, Varchar = 255)]
        public string AccountName
        {
            get => m_accountName;
            set { Dirty = true; m_accountName = value; }
        }

        [DataElement(AllowDbNull = false, Varchar = 40)]
        public string AuthorName
        {
            get => m_authorName;
            set { Dirty = true; m_authorName = value; }
        }

        [DataElement(AllowDbNull = false)]
        public string Text
        {
            get => m_text;
            set { Dirty = true; m_text = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public DateTime CreatedAt
        {
            get => m_createdAt;
            set { Dirty = true; m_createdAt = value; }
        }
    }
}
