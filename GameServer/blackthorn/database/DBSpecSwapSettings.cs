using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    [DataTable(TableName = "dolcharacters_specswap_settings")]
    public class DBSpecSwapSettings : DataObject
    {
        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

        [DataElement(AllowDbNull = false, Unique = true, Varchar = 100)]
        public string DOLCharacters_ID { get; set; }

        [DataElement(AllowDbNull = false)]
        public int InvestedStoneCount { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime UpdatedAt { get; set; }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBSpecSwapSettings));
        }
    }
}
