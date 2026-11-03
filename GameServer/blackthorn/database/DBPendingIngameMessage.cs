using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    [DataTable(TableName = "pendingingamemessage")]
    public class DBPendingIngameMessage : DataObject
    {
        [DataElement(AllowDbNull = false, Index = true)]
        public string OwnerID { get; set; }

        [DataElement(AllowDbNull = true, Index = true)]
        public string Category { get; set; }

        [DataElement(AllowDbNull = false)]
        public string Message { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public DateTime CreatedAt { get; set; }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBPendingIngameMessage));
        }
    }
}
