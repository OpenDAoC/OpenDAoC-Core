using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// A companion bot a player owns. The bot's body (gear, specs) is rebuilt from this row every
    /// time it is summoned; only who it is and what it does are kept.
    /// </summary>
    [DataTable(TableName = "botprofile")]
    public class DBBotProfile : DataObject
    {
        [PrimaryKey]
        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string BotProfileId { get; set; } = Guid.NewGuid().ToString("N");

        [DataElement(AllowDbNull = false, Varchar = 255, Index = true)]
        public string OwnerCharacterId { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string Name { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int ClassId { get; set; }

        /// <summary>A <see cref="BotRole"/> name.</summary>
        [DataElement(AllowDbNull = false, Varchar = 16)]
        public string Role { get; set; } = string.Empty;

        /// <summary>Summoned when the owner logs in.</summary>
        [DataElement(AllowDbNull = false)]
        public bool Active { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBBotProfile));
        }
    }
}
