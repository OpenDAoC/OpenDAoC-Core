using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// A completed objective's reward waiting for a character who was not in the world to collect it.
    /// Paid and deleted the next time the character enters the world. Experience is held as bubbles
    /// so it is sized to the level the character has when it is paid.
    /// </summary>
    [DataTable(TableName = "realm_objective_reward")]
    public class DBRealmObjectiveReward : DataObject
    {
        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
        public string CharacterId { get; set; }

        [DataElement(AllowDbNull = false)]
        public int ObjectiveId { get; set; }

        /// <summary>The objective's name as it read when it was completed, for the message on payment.</summary>
        [DataElement(AllowDbNull = false, Varchar = 255)]
        public string ObjectiveName { get; set; }

        [DataElement(AllowDbNull = false)]
        public long RealmPoints { get; set; }

        [DataElement(AllowDbNull = false)]
        public long BountyPoints { get; set; }

        [DataElement(AllowDbNull = false)]
        public long Money { get; set; }

        [DataElement(AllowDbNull = false)]
        public double ExperienceBubbles { get; set; }

        /// <summary>The item the reward rolled, or null when it rolled none.</summary>
        [DataElement(AllowDbNull = true, Varchar = 100)]
        public string ItemTemplateId { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt { get; set; }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBRealmObjectiveReward));
        }
    }
}
