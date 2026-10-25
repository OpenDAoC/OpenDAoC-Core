using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    [DataTable(TableName = "chatlink")]
    public sealed class DBChatLink : DataObject
    {
        [DataElement(AllowDbNull = false, Unique = true, Varchar = 24)]
        public string Token { get; set; }
        // Nullable for existing links; no rewrite or expiry of old references.
        [DataElement(AllowDbNull = true, Unique = true, Varchar = 64)]
        public string ContentHash { get; set; }
        [DataElement(AllowDbNull = false)]
        public string Payload { get; set; }
        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt { get; set; }

        [ScriptLoadedEvent]
        public static void Register(DOLEvent e, object sender, EventArgs args)
            => GameServer.Database.RegisterDataObject(typeof(DBChatLink));
    }
}
