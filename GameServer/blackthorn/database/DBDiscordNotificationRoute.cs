using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// Stores the Discord channel selected for a notification group in a guild.
    /// </summary>
    [DataTable(TableName = "discord_notification_route")]
    public sealed class DBDiscordNotificationRoute : DataObject
    {
        [DataElement(AllowDbNull = false, Index = true)]
        public string GuildId { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public string NotificationGroup { get; set; }

        [DataElement(AllowDbNull = false)]
        public string ChannelId { get; set; }

        [DataElement(AllowDbNull = true, Index = true)]
        public string Realm { get; set; }

        [DataElement(AllowDbNull = false)]
        public bool Enabled { get; set; }

        [DataElement(AllowDbNull = false)]
        public string UpdatedBy { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime UpdatedAt { get; set; }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBDiscordNotificationRoute));
        }
    }
}
