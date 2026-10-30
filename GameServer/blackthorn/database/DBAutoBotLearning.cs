using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// Something that went wrong for an autonomous party (a death, a wipe, a stall, adds...), with what
    /// was going on at the time: what the bots learn from, and what /autobot report summarises.
    /// </summary>
    [DataTable(TableName = "autobotincident")]
    public class DBAutoBotIncident : DataObject
    {
        [PrimaryKey(AutoIncrement = true)]
        public int ID { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public DateTime At { get; set; } = DateTime.UtcNow;

        /// <summary>A <see cref="DOL.GS.Bots.IncidentKind"/> name.</summary>
        [DataElement(AllowDbNull = false, Varchar = 24, Index = true)]
        public string Kind { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string PartyId { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 16)]
        public string PartyKind { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int PartyLevel { get; set; }

        [DataElement(AllowDbNull = false)]
        public int PartySize { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Realm { get; set; }

        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string BotName { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 32)]
        public string ClassName { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int BotLevel { get; set; }

        [DataElement(AllowDbNull = false, Varchar = 16)]
        public string Role { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 24)]
        public string Activity { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int Region { get; set; }

        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string Zone { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int X { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Y { get; set; }

        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string MobName { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int MobLevel { get; set; }

        /// <summary>Con of the monster to the party: -3 grey .. 3 purple.</summary>
        [DataElement(AllowDbNull = false)]
        public int MobCon { get; set; }

        [DataElement(AllowDbNull = false)]
        public bool MobNamed { get; set; }

        /// <summary>The rest of the picture: health and power, what was about, last tactics and messages.</summary>
        [DataElement(AllowDbNull = false)]
        public string Detail { get; set; } = string.Empty;

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBAutoBotIncident));
            GameServer.Database.RegisterDataObject(typeof(DBAutoBotCamp));
            GameServer.Database.RegisterDataObject(typeof(DBAutoBotMob));
        }
    }

    /// <summary>What autonomous parties of a level band found at a camp: kills, time, deaths, empties.</summary>
    [DataTable(TableName = "autobotcamp")]
    public class DBAutoBotCamp : DataObject
    {
        /// <summary>"region:cellX:cellY:band".</summary>
        [PrimaryKey]
        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string CampKey { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int Region { get; set; }

        [DataElement(AllowDbNull = false)]
        public int CellX { get; set; }

        [DataElement(AllowDbNull = false)]
        public int CellY { get; set; }

        /// <summary>Party level / 5.</summary>
        [DataElement(AllowDbNull = false)]
        public int LevelBand { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Kills { get; set; }

        /// <summary>Time spent hunting there.</summary>
        [DataElement(AllowDbNull = false)]
        public long HuntMilliseconds { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Deaths { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Wipes { get; set; }

        /// <summary>Times a party gave it up as empty.</summary>
        [DataElement(AllowDbNull = false)]
        public int Empties { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Visits { get; set; }

        /// <summary>Time spent getting there, over all visits.</summary>
        [DataElement(AllowDbNull = false)]
        public long TravelMilliseconds { get; set; }
    }

    /// <summary>How a kind of monster has gone for autonomous parties of a level band and size.</summary>
    [DataTable(TableName = "autobotmob")]
    public class DBAutoBotMob : DataObject
    {
        /// <summary>"name|band|size".</summary>
        [PrimaryKey]
        [DataElement(AllowDbNull = false, Varchar = 128)]
        public string MobKey { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string Name { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int LevelBand { get; set; }

        /// <summary>Solo, Duo or Group.</summary>
        [DataElement(AllowDbNull = false, Varchar = 16)]
        public string SizeKind { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int Kills { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Deaths { get; set; }
    }
}
