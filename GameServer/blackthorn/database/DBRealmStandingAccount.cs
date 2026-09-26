using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// One row per account. Holds the account level parts of realm standing: the single overflow
    /// bucket with its realm association, the pre-qualification bank, the same realm earning streak
    /// and the sworn oath.
    /// </summary>
    [DataTable(TableName = "realm_standing_account")]
    public class DBRealmStandingAccount : DataObject
    {
        private string m_accountName;
        private int m_overflowPoints;
        private byte m_overflowRealm;
        private int m_pendingPoints;
        private int m_earnDayStreak;
        private byte m_swornRealm;
        private byte m_standingMode;
        private DateTime m_modeChangedAt;
        private DateTime m_canChangeModeAt;
        private DateTime m_swornAt;
        private DateTime m_forsakenAt;
        private DateTime m_canSwearAgainAt;
        private int m_lastRolloverDay;
        private DateTime m_createdAt;
        private DateTime m_updatedAt;

        [DataElement(AllowDbNull = false, Index = true)]
        [PrimaryKey]
        public string AccountName
        {
            get { return m_accountName; }
            set { m_accountName = value; }
        }

        /// <summary>Points earned beyond the daily cap, or while standing was frozen. Never lost.</summary>
        [DataElement(AllowDbNull = false)]
        public int OverflowPoints
        {
            get { return m_overflowPoints; }
            set { m_overflowPoints = value; Dirty = true; }
        }

        /// <summary>The realm the overflow belongs to. Earning for a different realm clears the bucket.</summary>
        [DataElement(AllowDbNull = false)]
        public byte OverflowRealm
        {
            get { return m_overflowRealm; }
            set { m_overflowRealm = value; Dirty = true; }
        }

        /// <summary>Points banked while the account has not yet reached the same realm earning streak.</summary>
        [DataElement(AllowDbNull = false)]
        public int PendingPoints
        {
            get { return m_pendingPoints; }
            set { m_pendingPoints = value; Dirty = true; }
        }

        /// <summary>Consecutive days on which points were earned for <see cref="OverflowRealm"/>, capped at the qualifying count.</summary>
        [DataElement(AllowDbNull = false)]
        public int EarnDayStreak
        {
            get { return m_earnDayStreak; }
            set { m_earnDayStreak = value; Dirty = true; }
        }

        /// <summary>0 when no oath is sworn. Otherwise the realm that unlocked ranks above the unsworn ceiling.</summary>
        [DataElement(AllowDbNull = false, Index = true)]
        public byte SwornRealm
        {
            get { return m_swornRealm; }
            set { m_swornRealm = value; Dirty = true; }
        }

        /// <summary>
        /// <see cref="EStandingMode"/> as a byte: 0 for neutral, 2 for flexible. Sworn is 1 but is
        /// never written here, because it is read off <see cref="SwornRealm"/> instead, so the oath
        /// and the mode can never contradict each other.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public byte StandingMode
        {
            get { return m_standingMode; }
            set { m_standingMode = value; Dirty = true; }
        }

        /// <summary>When the account last moved between neutral and flexible.</summary>
        [DataElement(AllowDbNull = true)]
        public DateTime ModeChangedAt
        {
            get { return m_modeChangedAt; }
            set { m_modeChangedAt = value; Dirty = true; }
        }

        /// <summary>
        /// When the standing settles. Set by a mode change and by forsaking an oath, and gates the
        /// next mode change as well as the next oath.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public DateTime CanChangeModeAt
        {
            get { return m_canChangeModeAt; }
            set { m_canChangeModeAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public DateTime SwornAt
        {
            get { return m_swornAt; }
            set { m_swornAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public DateTime ForsakenAt
        {
            get { return m_forsakenAt; }
            set { m_forsakenAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public DateTime CanSwearAgainAt
        {
            get { return m_canSwearAgainAt; }
            set { m_canSwearAgainAt = value; Dirty = true; }
        }

        /// <summary>yyyyMMdd key of the last earning day applied by the rollover. Makes the rollover idempotent.</summary>
        [DataElement(AllowDbNull = false)]
        public int LastRolloverDay
        {
            get { return m_lastRolloverDay; }
            set { m_lastRolloverDay = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt
        {
            get { return m_createdAt; }
            set { m_createdAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime UpdatedAt
        {
            get { return m_updatedAt; }
            set { m_updatedAt = value; Dirty = true; }
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBRealmStandingAccount));
        }
    }
}
