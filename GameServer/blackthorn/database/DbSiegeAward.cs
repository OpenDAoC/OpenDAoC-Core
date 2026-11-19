using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// A realm point award a character earned at a keep: the ten-hour siege participation award
    /// (<see cref="Kind"/> 0) or a one-off keep upgrade reward (1). Survives restarts; the RP a
    /// character earned while offline waits in <see cref="Accrued"/> until they next log in.
    /// </summary>
    [DataTable(TableName = "siege_award")]
    public class DbSiegeAward : DataObject
    {
        [PrimaryKey]
        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string AwardId { get; set; } = Guid.NewGuid().ToString("N");

        [DataElement(AllowDbNull = false, Varchar = 100, Index = true)]
        public string CharacterId { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string CharacterName { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 64, Index = true)]
        public string SiegeId { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Index = true)]
        public int KeepID { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Kind { get; set; }

        /// <summary>The character's realm when the award was made.</summary>
        [DataElement(AllowDbNull = false)]
        public int Realm { get; set; }

        [DataElement(AllowDbNull = false)]
        public int KeepLevel { get; set; }

        [DataElement(AllowDbNull = false)]
        public int BaseAmount { get; set; }

        /// <summary>The character's guild when they last took part, for the claim bonus while they are offline.</summary>
        [DataElement(AllowDbNull = false, Varchar = 100)]
        public string GuildID { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public bool HoldingRealmBonus { get; set; }

        [DataElement(AllowDbNull = false)]
        public bool GuildBonus { get; set; }

        [DataElement(AllowDbNull = false)]
        public bool AllianceBonus { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Total { get; set; }

        /// <summary>Everything earned so far, whether delivered or still waiting in <see cref="Accrued"/>.</summary>
        [DataElement(AllowDbNull = false)]
        public int Earned { get; set; }

        /// <summary>Earned while offline, delivered (without rested bonus) at the next login.</summary>
        [DataElement(AllowDbNull = false)]
        public int Accrued { get; set; }

        [DataElement(AllowDbNull = false)]
        public int InstallmentsPaid { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime NextPayAt { get; set; }

        /// <summary>See <see cref="SiegeAwardState"/>.</summary>
        [DataElement(AllowDbNull = false, Index = true)]
        public int State { get; set; }

        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string SuspendedBySiegeId { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// A detached copy for <see cref="SiegeAwardWriter"/> to write on its own thread, so the game
        /// thread can keep changing this row while the write is in flight. Marked dirty: the
        /// properties here are plain auto-properties and never set <see cref="DataObject.Dirty"/>.
        /// </summary>
        public DbSiegeAward CopyForWrite()
        {
            _ = ObjectId;
            DbSiegeAward copy = (DbSiegeAward) MemberwiseClone();
            copy.Dirty = true;
            return copy;
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DbSiegeAward));
            GameServer.Database.RegisterDataObject(typeof(DbSiegeRecord));
        }
    }

    /// <summary>
    /// One finished siege of a keep: who held it at the end, which guild claimed it afterwards, and
    /// how far upgrade rewards for it have been paid, so cycling the keep's level cannot pay twice.
    /// </summary>
    [DataTable(TableName = "siege_record")]
    public class DbSiegeRecord : DataObject
    {
        [PrimaryKey]
        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string SiegeId { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Index = true)]
        public int KeepID { get; set; }

        [DataElement(AllowDbNull = false, Varchar = 100)]
        public string KeepName { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int StartLevel { get; set; }

        [DataElement(AllowDbNull = false)]
        public int HoldingRealm { get; set; }

        [DataElement(AllowDbNull = false)]
        public bool InnerBreached { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Participants { get; set; }

        [DataElement(AllowDbNull = false, Varchar = 100)]
        public string ClaimGuildId { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 100)]
        public string ClaimGuildName { get; set; } = string.Empty;

        /// <summary>The highest keep level upgrade rewards have been paid up to for this siege.</summary>
        [DataElement(AllowDbNull = false)]
        public int HighestRewardedLevel { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime StartedAt { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime EndedAt { get; set; }

        /// <inheritdoc cref="DbSiegeAward.CopyForWrite"/>
        public DbSiegeRecord CopyForWrite()
        {
            _ = ObjectId;
            DbSiegeRecord copy = (DbSiegeRecord) MemberwiseClone();
            copy.Dirty = true;
            return copy;
        }
    }
}
