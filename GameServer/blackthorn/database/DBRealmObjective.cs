using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// One objective a realm pursued: the one running now, or a finished one kept as a record and as
    /// the key its participants and pending rewards hang off.
    /// </summary>
    [DataTable(TableName = "realm_objective")]
    public class DBRealmObjective : DataObject
    {
        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public byte Realm { get; set; }

        /// <summary>An <see cref="ERealmObjectiveCategory"/>.</summary>
        [DataElement(AllowDbNull = false)]
        public byte Category { get; set; }

        /// <summary>An <see cref="ERealmObjectiveKind"/>.</summary>
        [DataElement(AllowDbNull = false)]
        public int Kind { get; set; }

        /// <summary>The keep id for a keep objective, otherwise 0.</summary>
        [DataElement(AllowDbNull = false)]
        public int TargetId { get; set; }

        /// <summary>An <see cref="ERealmObjectiveStatus"/>.</summary>
        [DataElement(AllowDbNull = false, Index = true)]
        public byte Status { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime StartedAt { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime EndsAt { get; set; }

        [DataElement(AllowDbNull = true)]
        public DateTime EndedAt { get; set; }

        /// <summary>
        /// For an objective won by the realm killing a set of targets, one bit per target the realm
        /// has killed since it started. 0 for everything else.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public long ProgressMask { get; set; }

        /// <summary>The account that started it directly on an empty slot, or null when the vote promoted it.</summary>
        [DataElement(AllowDbNull = true, Varchar = 100)]
        public string StartedByAccount { get; set; }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBRealmObjective));
        }
    }
}
