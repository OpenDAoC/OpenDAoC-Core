using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// An account's vote for the objective its realm should pursue next in one category. There is at
    /// most one per account, realm and category, and every vote of a realm and category is cleared
    /// whenever the objective running there changes.
    /// </summary>
    [DataTable(TableName = "realm_objective_vote")]
    public class DBRealmObjectiveVote : DataObject
    {
        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
        public string AccountName { get; set; }

        [DataElement(AllowDbNull = false)]
        public byte Realm { get; set; }

        /// <summary>An <see cref="ERealmObjectiveCategory"/>.</summary>
        [DataElement(AllowDbNull = false)]
        public byte Category { get; set; }

        /// <summary>An <see cref="ERealmObjectiveKind"/>.</summary>
        [DataElement(AllowDbNull = false)]
        public int Kind { get; set; }

        [DataElement(AllowDbNull = false)]
        public int TargetId { get; set; }

        /// <summary>The character that cast the vote, which is paid if the account never takes part.</summary>
        [DataElement(AllowDbNull = false, Varchar = 100)]
        public string CharacterId { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime VotedAt { get; set; }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBRealmObjectiveVote));
        }
    }
}
