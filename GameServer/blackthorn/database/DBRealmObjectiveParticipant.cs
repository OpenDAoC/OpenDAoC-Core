using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// An account's stake in one objective: the first of its characters to contribute, the character
    /// that called for or voted for it, or both. One row per account per objective, so an account is
    /// paid once however many of its characters take part.
    /// </summary>
    [DataTable(TableName = "realm_objective_participant")]
    public class DBRealmObjectiveParticipant : DataObject
    {
        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public int ObjectiveId { get; set; }

        [DataElement(AllowDbNull = false, Varchar = 100)]
        public string AccountName { get; set; }

        /// <summary>The first character of the account to contribute, or null while none has.</summary>
        [DataElement(AllowDbNull = true, Varchar = 100)]
        public string ContributorCharacterId { get; set; }

        [DataElement(AllowDbNull = true)]
        public DateTime ContributedAt { get; set; }

        /// <summary>
        /// For an objective that asks each account to kill a whole roster, one bit per roster target
        /// any of the account's characters shared in killing. 0 for everything else.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public long ProgressMask { get; set; }

        /// <summary>The character that called for or voted for the objective, or null when the account did neither.</summary>
        [DataElement(AllowDbNull = true, Varchar = 100)]
        public string SponsorCharacterId { get; set; }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBRealmObjectiveParticipant));
        }
    }
}
