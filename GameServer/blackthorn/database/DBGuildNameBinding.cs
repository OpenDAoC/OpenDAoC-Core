using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// Reserves guild names for specific accounts. Only the bound account can
    /// found a guild with the name; anyone else is told the name is taken.
    /// Rows are managed manually in the database and read once per server start.
    /// </summary>
    [DataTable(TableName = "GuildNameBinding")]
    public class DBGuildNameBinding : DataObject
    {
        [DataElement(AllowDbNull = false, Unique = true)]
        public string GuildName { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public string AccountName { get; set; }

        [DataElement(AllowDbNull = true)]
        public string Note { get; set; }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBGuildNameBinding));
        }
    }
}
