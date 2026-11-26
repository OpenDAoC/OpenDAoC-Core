using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// BT Map fog of war for one character in one zone. ObjectId is "{characterId}:{zoneId}".
    /// Revealed is a bit mask of the static map regions entered (bit n-1 = region id n, see MapFog.MapRegions).
    /// </summary>
    [DataTable(TableName = "character_map_regions")]
    public class DBCharacterMapRegions : DataObject
    {
        [DataElement(AllowDbNull = false, Varchar = 64, Index = true)]
        public string CharacterID { get; set; }

        [DataElement(AllowDbNull = false)]
        public ushort ZoneID { get; set; }

        [DataElement(AllowDbNull = false)]
        public long Revealed { get; set; }

        /// <summary>True once the Veil Dust for charting every region was paid (it survives a GM reset of the fog).</summary>
        [DataElement(AllowDbNull = false)]
        public bool CompletionRewarded { get; set; }

        /// <summary>
        /// True once the experience and money for charting half the regions were paid. Rows from before
        /// the split have only CompletionRewarded, which also counts as paid here.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public bool HalfwayRewarded { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime Updated { get; set; }

        public static string MakeKey(string characterId, ushort zoneId) => $"{characterId}:{zoneId}";

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBCharacterMapRegions));
        }
    }
}
