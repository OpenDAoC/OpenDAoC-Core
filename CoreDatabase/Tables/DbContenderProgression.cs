using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Table that holds Contender system progression data for players
	/// Tracks kills, deaths, streaks, and rank progression across sessions
	/// </summary>
	[DataTable(TableName = "ContenderProgression")]
	public class DbContenderProgression : DataObject
	{
		// Primary key
		private int m_contenderProgression_ID;

		// Player identification
		private string m_playerName;
		private int m_realm;

		// Combat statistics
		private int m_successfulHunts;
		private int m_killStreak;
		private int m_bestStreak;
		private int m_totalKills;
		private int m_totalDeaths;

		// OpenSkill rating
		private double m_skillMu;
		private double m_skillSigma;

		// Calling card system
		private string m_selectedCallingCard;

		// Tracking
		private long m_lastActiveTime;

		public DbContenderProgression()
		{
			m_lastActiveTime = 0;
			m_successfulHunts = 0;
			m_killStreak = 0;
			m_bestStreak = 0;
			m_totalKills = 0;
			m_totalDeaths = 0;
			m_skillMu = 0;
			m_skillSigma = 0;
			m_selectedCallingCard = "";
		}

		/// <summary>
		/// Primary Key Auto Increment
		/// </summary>
		[PrimaryKey(AutoIncrement = true)]
		public int ContenderProgression_ID
		{
			get { return m_contenderProgression_ID; }
			set
			{
				Dirty = true;
				m_contenderProgression_ID = value;
			}
		}

		/// <summary>
		/// Player Name - indexed for fast lookups
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
		public string PlayerName
		{
			get { return m_playerName; }
			set
			{
				Dirty = true;
				m_playerName = value;
			}
		}

		/// <summary>
		/// Realm (1=Albion, 2=Midgard, 3=Hibernia)
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public int Realm
		{
			get { return m_realm; }
			set
			{
				Dirty = true;
				m_realm = value;
			}
		}

		/// <summary>
		/// Number of successful hunts as contender
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int SuccessfulHunts
		{
			get { return m_successfulHunts; }
			set
			{
				Dirty = true;
				m_successfulHunts = value;
			}
		}

		/// <summary>
		/// Current kill streak (resets on death)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillStreak
		{
			get { return m_killStreak; }
			set
			{
				Dirty = true;
				m_killStreak = value;
			}
		}

		/// <summary>
		/// Best kill streak achieved
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int BestStreak
		{
			get { return m_bestStreak; }
			set
			{
				Dirty = true;
				m_bestStreak = value;
			}
		}

		/// <summary>
		/// Total valid 1v1 kills (used for rank progression)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int TotalKills
		{
			get { return m_totalKills; }
			set
			{
				Dirty = true;
				m_totalKills = value;
			}
		}

		/// <summary>
		/// Total deaths in contender system
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int TotalDeaths
		{
			get { return m_totalDeaths; }
			set
			{
				Dirty = true;
				m_totalDeaths = value;
			}
		}

		/// <summary>
		/// OpenSkill rating mean. A SkillSigma of 0 means no rating has been stored yet.
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public double SkillMu
		{
			get { return m_skillMu; }
			set
			{
				Dirty = true;
				m_skillMu = value;
			}
		}

		/// <summary>
		/// OpenSkill rating standard deviation
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public double SkillSigma
		{
			get { return m_skillSigma; }
			set
			{
				Dirty = true;
				m_skillSigma = value;
			}
		}

		/// <summary>
		/// Currently selected calling card message
		/// </summary>
		[DataElement(AllowDbNull = true, Varchar = 255)]
		public string SelectedCallingCard
		{
			get { return m_selectedCallingCard; }
			set
			{
				Dirty = true;
				m_selectedCallingCard = value;
			}
		}

		/// <summary>
		/// Last time player was active in contender system (GameLoopTime)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public long LastActiveTime
		{
			get { return m_lastActiveTime; }
			set
			{
				Dirty = true;
				m_lastActiveTime = value;
			}
		}
	}
}
