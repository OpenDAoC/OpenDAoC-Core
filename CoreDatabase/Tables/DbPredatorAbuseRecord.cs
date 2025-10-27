using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Tracks predator system abuse violations for accounts
	/// Used to detect patterns, issue warnings, and automatically disqualify repeat offenders
	/// Account-level tracking prevents ban evasion via alt characters
	/// </summary>
	[DataTable(TableName = "PredatorAbuseRecord")]
	public class DbPredatorAbuseRecord : DataObject
	{
		// Primary key
		private int m_abuseRecord_ID;

		// Account identification (account-level tracking to prevent alt abuse)
		private string m_accountName;
		private int m_playerRealm;

		// Violation tracking
		private int m_totalViolations; // Total number of suspicious kills
		private int m_severeViolations; // Kills where they outnumbered 2+ vs 1
		private int m_extremeViolations; // Kills where they outnumbered 3+ vs 1

		// Pattern analysis
		private string m_frequentAccomplices; // Comma-separated list of players commonly involved (player:count,player:count)
		private int m_uniqueAccompliceCount; // How many different players have they ganked with?
		private long m_lastViolationTime; // GameLoopTime of most recent violation

		// Automated actions
		private int m_warningCount; // Number of warnings issued
		private int m_autoDisqualifyCount; // Number of times auto-disqualified
		private bool m_isBanned; // Permanently banned from predator system?
		private long m_banExpiryTime; // When does temp ban expire? (0 = permanent)

		// Admin review
		private bool m_adminReviewed; // Has an admin reviewed this case?
		private string m_adminNotes; // Admin comments on this case
		private long m_lastReviewTime; // When was this last reviewed by admin?

		public DbPredatorAbuseRecord()
		{
			m_totalViolations = 0;
			m_severeViolations = 0;
			m_extremeViolations = 0;
			m_frequentAccomplices = "";
			m_uniqueAccompliceCount = 0;
			m_lastViolationTime = 0;
			m_warningCount = 0;
			m_autoDisqualifyCount = 0;
			m_isBanned = false;
			m_banExpiryTime = 0;
			m_adminReviewed = false;
			m_adminNotes = "";
			m_lastReviewTime = 0;
		}

		/// <summary>
		/// Primary Key Auto Increment
		/// </summary>
		[PrimaryKey(AutoIncrement = true)]
		public int AbuseRecord_ID
		{
			get { return m_abuseRecord_ID; }
			set
			{
				Dirty = true;
				m_abuseRecord_ID = value;
			}
		}

		/// <summary>
		/// Account Name - indexed for fast lookups
		/// Tracks violations at account level to prevent ban evasion via alts
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
		public string AccountName
		{
			get { return m_accountName; }
			set
			{
				Dirty = true;
				m_accountName = value;
			}
		}

		/// <summary>
		/// Player Realm (1=Albion, 2=Midgard, 3=Hibernia)
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public int PlayerRealm
		{
			get { return m_playerRealm; }
			set
			{
				Dirty = true;
				m_playerRealm = value;
			}
		}

		/// <summary>
		/// Total number of suspicious kills (non-1v1)
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public int TotalViolations
		{
			get { return m_totalViolations; }
			set
			{
				Dirty = true;
				m_totalViolations = value;
			}
		}

		/// <summary>
		/// Number of kills where they outnumbered 2+ vs 1
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int SevereViolations
		{
			get { return m_severeViolations; }
			set
			{
				Dirty = true;
				m_severeViolations = value;
			}
		}

		/// <summary>
		/// Number of kills where they outnumbered 3+ vs 1
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int ExtremeViolations
		{
			get { return m_extremeViolations; }
			set
			{
				Dirty = true;
				m_extremeViolations = value;
			}
		}

		/// <summary>
		/// Comma-separated list of frequent accomplice accounts (accountname:count,accountname:count)
		/// Tracks which accounts this account frequently ganks with
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string FrequentAccomplices
		{
			get { return m_frequentAccomplices; }
			set
			{
				Dirty = true;
				m_frequentAccomplices = value;
			}
		}

		/// <summary>
		/// How many unique accounts have they ganked with?
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int UniqueAccompliceCount
		{
			get { return m_uniqueAccompliceCount; }
			set
			{
				Dirty = true;
				m_uniqueAccompliceCount = value;
			}
		}

		/// <summary>
		/// Unix timestamp (seconds since epoch) of most recent violation
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public long LastViolationTime
		{
			get { return m_lastViolationTime; }
			set
			{
				Dirty = true;
				m_lastViolationTime = value;
			}
		}

		/// <summary>
		/// Number of warnings issued to this player
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int WarningCount
		{
			get { return m_warningCount; }
			set
			{
				Dirty = true;
				m_warningCount = value;
			}
		}

		/// <summary>
		/// Number of times this player was auto-disqualified
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int AutoDisqualifyCount
		{
			get { return m_autoDisqualifyCount; }
			set
			{
				Dirty = true;
				m_autoDisqualifyCount = value;
			}
		}

		/// <summary>
		/// Is this player banned from the predator system?
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public bool IsBanned
		{
			get { return m_isBanned; }
			set
			{
				Dirty = true;
				m_isBanned = value;
			}
		}

		/// <summary>
		/// When does the ban expire? Unix timestamp (0 = permanent ban)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public long BanExpiryTime
		{
			get { return m_banExpiryTime; }
			set
			{
				Dirty = true;
				m_banExpiryTime = value;
			}
		}

		/// <summary>
		/// Has an admin reviewed this case?
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool AdminReviewed
		{
			get { return m_adminReviewed; }
			set
			{
				Dirty = true;
				m_adminReviewed = value;
			}
		}

		/// <summary>
		/// Admin comments/notes on this abuse case
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string AdminNotes
		{
			get { return m_adminNotes; }
			set
			{
				Dirty = true;
				m_adminNotes = value;
			}
		}

		/// <summary>
		/// When was this case last reviewed by an admin? Unix timestamp
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public long LastReviewTime
		{
			get { return m_lastReviewTime; }
			set
			{
				Dirty = true;
				m_lastReviewTime = value;
			}
		}
	}
}
