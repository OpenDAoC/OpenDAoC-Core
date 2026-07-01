using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    [DataTable(TableName = "dolcharacters_specswap_usage")]
    public class DBSpecSwapUsage : DataObject
    {
        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
        public string DOLCharacters_ID { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public DateTime UsedAt { get; set; }

        [DataElement(AllowDbNull = false)]
        public int FromSpecId { get; set; }

        [DataElement(AllowDbNull = false)]
        public int ToSpecId { get; set; }

        [DataElement(AllowDbNull = false, Varchar = 32)]
        public string Source { get; set; }

        [DataElement(AllowDbNull = false)]
        public long CostCopper { get; set; }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBSpecSwapUsage));
        }
    }
}
