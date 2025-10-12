using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Table that holds Predator system progression data for players
	/// Tracks kills, deaths, streaks, and rank progression across sessions
	/// </summary>
	[DataTable(TableName = "PredatorProgression")]
	public class DbPredatorProgression : DataObject
	{
		// Primary key
		private int m_predatorProgression_ID;

		// Player identification
		private string m_playerName;
		private int m_realm;

		// Combat statistics
		private int m_successfulHunts;
		private int m_defensiveVictories;
		private int m_currentStreak;
		private int m_bestStreak;
		private int m_totalKills;
		private int m_totalDeaths;

		// Calling card system
		private string m_callingCardMessages; // JSON serialized List<string>
		private string m_selectedCallingCard;

		// Tracking
		private long m_lastActiveTime;

		public DbPredatorProgression()
		{
			m_lastActiveTime = 0;
			m_successfulHunts = 0;
			m_defensiveVictories = 0;
			m_currentStreak = 0;
			m_bestStreak = 0;
			m_totalKills = 0;
			m_totalDeaths = 0;
			m_callingCardMessages = "[]"; // Empty JSON array
			m_selectedCallingCard = "";
		}

		/// <summary>
		/// Primary Key Auto Increment
		/// </summary>
		[PrimaryKey(AutoIncrement = true)]
		public int PredatorProgression_ID
		{
			get { return m_predatorProgression_ID; }
			set
			{
				Dirty = true;
				m_predatorProgression_ID = value;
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
		/// Number of successful hunts as predator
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
		/// Number of defensive victories as prey
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int DefensiveVictories
		{
			get { return m_defensiveVictories; }
			set
			{
				Dirty = true;
				m_defensiveVictories = value;
			}
		}

		/// <summary>
		/// Current kill streak
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CurrentStreak
		{
			get { return m_currentStreak; }
			set
			{
				Dirty = true;
				m_currentStreak = value;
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
		/// Total deaths in predator system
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
		/// JSON serialized list of unlocked calling card messages
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string CallingCardMessages
		{
			get { return m_callingCardMessages; }
			set
			{
				Dirty = true;
				m_callingCardMessages = value;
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
		/// Last time player was active in predator system (GameLoopTime)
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
