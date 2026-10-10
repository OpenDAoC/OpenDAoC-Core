using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// GM moderation record for the contender system: manual bans and admin notes, per account and realm.
	/// Account-level tracking prevents ban evasion via alt characters
	/// </summary>
	[DataTable(TableName = "ContenderAbuseRecord")]
	public class DbContenderAbuseRecord : DataObject
	{
		// Primary key
		private int m_abuseRecord_ID;

		// Account identification (account-level tracking to prevent alt abuse)
		private string m_accountName;
		private int m_playerRealm;

		// Ban state
		private bool m_isBanned; // Banned from contender system?
		private long m_banExpiryTime; // When does temp ban expire? (0 = permanent)

		// Admin review
		private bool m_adminReviewed; // Has an admin reviewed this case?
		private string m_adminNotes; // Admin comments on this case
		private long m_lastReviewTime; // When was this last reviewed by admin?

		public DbContenderAbuseRecord()
		{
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
		/// Is this player banned from the contender system?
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
		/// Admin comments/notes on this account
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
