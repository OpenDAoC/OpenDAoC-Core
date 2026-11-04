using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// An autonomous bot: one that belongs to no player and plays on its own, alone or in a
    /// <see cref="DBAutoBotParty"/>. Unlike companion bots, its progress (level, experience,
    /// money, position) is kept, so it carries on where it was after a restart.
    /// </summary>
    [DataTable(TableName = "autobot")]
    public class DBAutoBot : DataObject
    {
        [PrimaryKey]
        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string AutoBotId { get; set; } = Guid.NewGuid().ToString("N");

        [DataElement(AllowDbNull = false, Varchar = 64, Index = true)]
        public string PartyId { get; set; } = string.Empty;

        /// <summary>Position in the party; the first member leads.</summary>
        [DataElement(AllowDbNull = false)]
        public int PartySlot { get; set; }

        [DataElement(AllowDbNull = false, Varchar = 64, Index = true)]
        public string Name { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int ClassId { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Realm { get; set; }

        /// <summary>Race and model are picked at random on first spawn and kept from then on.</summary>
        [DataElement(AllowDbNull = false)]
        public int Race { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Model { get; set; }

        /// <summary>A <see cref="DOL.GS.Bots.BotRole"/> name.</summary>
        [DataElement(AllowDbNull = false, Varchar = 16)]
        public string Role { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int Level { get; set; } = 1;

        [DataElement(AllowDbNull = false)]
        public long Experience { get; set; }

        /// <summary>Copper carried.</summary>
        [DataElement(AllowDbNull = false)]
        public long Money { get; set; }

        /// <summary>The level its gear was last made for, at a merchant.</summary>
        [DataElement(AllowDbNull = false)]
        public int GearLevel { get; set; } = 1;

        [DataElement(AllowDbNull = false)]
        public int Region { get; set; }

        [DataElement(AllowDbNull = false)]
        public int X { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Y { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Z { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Heading { get; set; }

        /// <summary>Total time in the world, as /played counts it.</summary>
        [DataElement(AllowDbNull = false)]
        public long PlayedSeconds { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Kills { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Deaths { get; set; }

        /// <summary>Monsters killed, each counted once for the first bot told of the kill (Kills counts every bot that shared it).</summary>
        [DataElement(AllowDbNull = false)]
        public int MobKills { get; set; }

        /// <summary>Enemy-realm players killed, each counted once like <see cref="MobKills"/>.</summary>
        [DataElement(AllowDbNull = false)]
        public int PvpKills { get; set; }

        /// <summary>Stable master horse rides taken.</summary>
        [DataElement(AllowDbNull = false)]
        public int HorseRides { get; set; }

        /// <summary>A wanderer that joined another party: it leaves again when their levels drift apart.</summary>
        [DataElement(AllowDbNull = false)]
        public bool Wanderer { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBAutoBot));
            GameServer.Database.RegisterDataObject(typeof(DBAutoBotParty));
        }
    }

    /// <summary>
    /// A band of autonomous bots: a solo bot, a wanderer, a duo or a group of 3-8. Holds what they share:
    /// their home town (bind point), what they are doing and where they hunt.
    /// </summary>
    [DataTable(TableName = "autobotparty")]
    public class DBAutoBotParty : DataObject
    {
        [PrimaryKey]
        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string PartyId { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>A <see cref="DOL.GS.Bots.BotPartyKind"/> name.</summary>
        [DataElement(AllowDbNull = false, Varchar = 16)]
        public string Kind { get; set; } = string.Empty;

        /// <summary>The profession of a dedicated Crafter party; zero for ordinary parties.</summary>
        [DataElement(AllowDbNull = false)]
        public int CrafterProfession { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Realm { get; set; }

        /// <summary>In the world. Inactive parties are kept but not spawned at startup.</summary>
        [DataElement(AllowDbNull = false)]
        public bool Active { get; set; } = true;

        [DataElement(AllowDbNull = false)]
        public int TownRegion { get; set; }

        [DataElement(AllowDbNull = false)]
        public int TownX { get; set; }

        [DataElement(AllowDbNull = false)]
        public int TownY { get; set; }

        [DataElement(AllowDbNull = false)]
        public int TownZ { get; set; }

        [DataElement(AllowDbNull = false)]
        public int TownHeading { get; set; }

        /// <summary>The level the party was spawned at; 0 for parties made before this was recorded.</summary>
        [DataElement(AllowDbNull = false)]
        public int StartLevel { get; set; }

        /// <summary>The settings the party tunes for itself (<see cref="DOL.GS.Bots.BotPolicy"/>), "key=value;...".</summary>
        [DataElement(AllowDbNull = false, Varchar = 255)]
        public string Policy { get; set; } = string.Empty;

        /// <summary>The party level when it last went to town to train and shop.</summary>
        [DataElement(AllowDbNull = false)]
        public int LevelAtLastTown { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime LastTrialAt { get; set; } = DateTime.MinValue;

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
