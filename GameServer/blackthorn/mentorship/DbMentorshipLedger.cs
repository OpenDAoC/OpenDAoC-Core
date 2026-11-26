using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// Paid mentorship minutes for one mentor account with one mentee account on one UTC day. The
    /// daily cap sums a mentor account's rows for today; the pair taper sums one pair's last 7 days.
    /// Keyed by account, so switching characters does not reset either.
    /// </summary>
    [DataTable(TableName = "mentorship_ledger")]
    public class DbMentorshipLedger : DataObject
    {
        [PrimaryKey]
        [DataElement(AllowDbNull = false, Varchar = 200)]
        public string LedgerId { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 64, Index = true)]
        public string MentorAccount { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 64, Index = true)]
        public string MenteeAccount { get; set; } = string.Empty;

        /// <summary>UTC day as yyyy-MM-dd.</summary>
        [DataElement(AllowDbNull = false, Varchar = 10, Index = true)]
        public string Day { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public int Minutes { get; set; }

        /// <summary>Copper paid for these minutes.</summary>
        [DataElement(AllowDbNull = false)]
        public long Copper { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public static string MakeId(string mentorAccount, string menteeAccount, string day) =>
            $"{mentorAccount.ToLowerInvariant()}|{menteeAccount.ToLowerInvariant()}|{day}";

        public DbMentorshipLedger CopyForWrite()
        {
            DbMentorshipLedger copy = (DbMentorshipLedger) MemberwiseClone();
            copy.Dirty = true;
            return copy;
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DbMentorshipLedger));
        }
    }
}
