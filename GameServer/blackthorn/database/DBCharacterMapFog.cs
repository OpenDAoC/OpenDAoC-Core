using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// BT Map fog of war for one character in one zone. ObjectId is "{characterId}:{zoneId}".
    /// Cells is the packed 128 x 128 reveal grid (see MapFogGrid.Pack).
    /// </summary>
    [DataTable(TableName = "character_map_fog")]
    public class DBCharacterMapFog : DataObject
    {
        [DataElement(AllowDbNull = false, Varchar = 64, Index = true)]
        public string CharacterID { get; set; }

        [DataElement(AllowDbNull = false)]
        public ushort ZoneID { get; set; }

        [DataElement(AllowDbNull = false)]
        public string Cells { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime Updated { get; set; }

        public static string MakeKey(string characterId, ushort zoneId) => $"{characterId}:{zoneId}";

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBCharacterMapFog));
        }
    }
}
