using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// bt_dualspec table
    /// </summary>
    [DataTable(TableName = "dolcharacters_specs")]
    public class DBSpec : DataObject
    {
        [DataElement(AllowDbNull = false, Index = true)]
        public string DOLCharacters_ID { get; set; }

        [DataElement(AllowDbNull = false)]
        public int SpecId { get; set; } = 1;

        [DataElement(AllowDbNull = true)]
        public string SerializedSpecs { get; set; }

        [DataElement(AllowDbNull = true)]
        public string SerializedRealmAbilities { get; set; }

        [DataElement(AllowDbNull = true)]
        public string AutomaticBackupStyles { get; set; }

        [DataElement(AllowDbNull = false)]
        public bool Active { get; set; } = false;

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBSpec));

        }
    }
}
