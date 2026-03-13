using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    [DataTable(TableName = "feedback")]
    public class DBFeedback : DataObject
    {
        [DataElement(AllowDbNull = false, Index = true)]
        public string FeedbackID { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public string OwnerID { get; set; }

        [DataElement(AllowDbNull = true)]
        public string OwnerName { get; set; }

        [DataElement(AllowDbNull = true)]
        public string OwnerType { get; set; }

        [DataElement(AllowDbNull = false)]
        public string Category { get; set; }

        [DataElement(AllowDbNull = false)]
        public string Message { get; set; }

        private DateTime m_creationDate;

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt
        {
            get { return m_creationDate; }
            set
            {
                Dirty = true;
                m_creationDate = value;
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBFeedback));
            Console.WriteLine("DBFeedback DB registered!");
        }
    }
}
