using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database storage for 1v1 PvP fight metrics
	/// Tracks class matchups, fight outcomes, damage dealt, and realm abilities used
	/// </summary>
	[DataTable(TableName = "PlayerFightMetrics")]
	public class DbPlayerFightMetrics : DataObject
	{
		private int m_fightMetricsID;
		private string m_winnerName;
		private int m_winnerClass;
		private int m_winnerRealm;
		private string m_loserName;
		private int m_loserClass;
		private int m_loserRealm;
		private int m_winnerLevel;
		private int m_winnerLevelToUse;
		private string m_winnerRealmRank;
		private string m_winnerSerializedSpecs;
		private int m_loserLevel;
		private int m_loserLevelToUse;
		private string m_loserRealmRank;
		private string m_loserSerializedSpecs;
		private int m_winnerHealthRemaining;
		private int m_winnerMaxHealth;
		private int m_winnerPowerRemaining;
		private int m_winnerMaxPower;
		private int m_loserMaxHealth;
		private int m_loserMaxPower;
		private double m_winnerDamageDealt;
		private double m_loserDamageDealt;
		private long m_fightStartTimestamp;
		private long m_fightEndTimestamp;
		private int m_fightDurationMs;
		private string m_winnerRealmAbilities;
		private string m_loserRealmAbilities;
		private int m_zoneID;
		private int m_regionID;
		private DateTime m_recordedDate;

		// ELO Rating System fields
		private int m_winnerEloPreFight;
		private int m_winnerEloPostFight;
		private int m_winnerEloChange;
		private int m_loserEloPreFight;
		private int m_loserEloPostFight;
		private int m_loserEloChange;
		private double m_expectedWinProbability;
		private double m_matchupDifficultyMultiplier;

		// Template Scoring fields
		private double m_winnerTemplateScore;
		private double m_loserTemplateScore;

		[PrimaryKey(AutoIncrement = true)]
		public int FightMetricsID
		{
			get { return m_fightMetricsID; }
			set
			{
				Dirty = true;
				m_fightMetricsID = value;
			}
		}

		[DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
		public string WinnerName
		{
			get { return m_winnerName; }
			set
			{
				Dirty = true;
				m_winnerName = value;
			}
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public int WinnerClass
		{
			get { return m_winnerClass; }
			set
			{
				Dirty = true;
				m_winnerClass = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int WinnerRealm
		{
			get { return m_winnerRealm; }
			set
			{
				Dirty = true;
				m_winnerRealm = value;
			}
		}
        
        [DataElement(AllowDbNull = false)]
        public int WinnerLevel
        {
            get { return m_winnerLevel; }
            set
            {
                Dirty = true;
                m_winnerLevel = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public int WinnerLevelToUse
        {
            get { return m_winnerLevelToUse; }
            set
            {
                Dirty = true;
                m_winnerLevelToUse = value;
            }
        }

        [DataElement(AllowDbNull = true, Varchar = 10)]
        public string WinnerRealmRank
        {
            get { return m_winnerRealmRank; }
            set
            {
                Dirty = true;
                m_winnerRealmRank = value;
            }
        }

        [DataElement(AllowDbNull = true, Varchar = 0)]
        public string WinnerSerializedSpecs
        {
            get { return m_winnerSerializedSpecs; }
            set
            {
                Dirty = true;
                m_winnerSerializedSpecs = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public int WinnerHealthRemaining
        {
            get { return m_winnerHealthRemaining; }
            set
            {
                Dirty = true;
                m_winnerHealthRemaining = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public int WinnerMaxHealth
        {
            get { return m_winnerMaxHealth; }
            set
            {
                Dirty = true;
                m_winnerMaxHealth = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public int WinnerPowerRemaining
        {
            get { return m_winnerPowerRemaining; }
            set
            {
                Dirty = true;
                m_winnerPowerRemaining = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public int WinnerMaxPower
        {
            get { return m_winnerMaxPower; }
            set
            {
                Dirty = true;
                m_winnerMaxPower = value;
            }
        }
        
        [DataElement(AllowDbNull = false)]
        public double WinnerDamageDealt
        {
            get { return m_winnerDamageDealt; }
            set
            {
                Dirty = true;
                m_winnerDamageDealt = value;
            }
        }
        
        [DataElement(AllowDbNull = true, Varchar = 0)]
        public string WinnerRealmAbilities
        {
            get { return m_winnerRealmAbilities; }
            set
            {
                Dirty = true;
                m_winnerRealmAbilities = value;
            }
        }

		[DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
		public string LoserName
		{
			get { return m_loserName; }
			set
			{
				Dirty = true;
				m_loserName = value;
			}
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public int LoserClass
		{
			get { return m_loserClass; }
			set
			{
				Dirty = true;
				m_loserClass = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int LoserRealm
		{
			get { return m_loserRealm; }
			set
			{
				Dirty = true;
				m_loserRealm = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int LoserLevel
		{
			get { return m_loserLevel; }
			set
			{
				Dirty = true;
				m_loserLevel = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int LoserLevelToUse
		{
			get { return m_loserLevelToUse; }
			set
			{
				Dirty = true;
				m_loserLevelToUse = value;
			}
		}

		[DataElement(AllowDbNull = true, Varchar = 10)]
		public string LoserRealmRank
		{
			get { return m_loserRealmRank; }
			set
			{
				Dirty = true;
				m_loserRealmRank = value;
			}
		}

		[DataElement(AllowDbNull = true, Varchar = 0)]
		public string LoserSerializedSpecs
		{
			get { return m_loserSerializedSpecs; }
			set
			{
				Dirty = true;
				m_loserSerializedSpecs = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int LoserMaxHealth
		{
			get { return m_loserMaxHealth; }
			set
			{
				Dirty = true;
				m_loserMaxHealth = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int LoserMaxPower
		{
			get { return m_loserMaxPower; }
			set
			{
				Dirty = true;
				m_loserMaxPower = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public double LoserDamageDealt
		{
			get { return m_loserDamageDealt; }
			set
			{
				Dirty = true;
				m_loserDamageDealt = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public long FightStartTimestamp
		{
			get { return m_fightStartTimestamp; }
			set
			{
				Dirty = true;
				m_fightStartTimestamp = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public long FightEndTimestamp
		{
			get { return m_fightEndTimestamp; }
			set
			{
				Dirty = true;
				m_fightEndTimestamp = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int FightDurationMs
		{
			get { return m_fightDurationMs; }
			set
			{
				Dirty = true;
				m_fightDurationMs = value;
			}
		}

		[DataElement(AllowDbNull = true, Varchar = 0)]
		public string LoserRealmAbilities
		{
			get { return m_loserRealmAbilities; }
			set
			{
				Dirty = true;
				m_loserRealmAbilities = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int ZoneID
		{
			get { return m_zoneID; }
			set
			{
				Dirty = true;
				m_zoneID = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int RegionID
		{
			get { return m_regionID; }
			set
			{
				Dirty = true;
				m_regionID = value;
			}
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public DateTime RecordedDate
		{
			get { return m_recordedDate; }
			set
			{
				Dirty = true;
				m_recordedDate = value.Date; // Store only the date portion
			}
		}

		// ELO Rating System Properties

		[DataElement(AllowDbNull = false)]
		public int WinnerEloPreFight
		{
			get { return m_winnerEloPreFight; }
			set
			{
				Dirty = true;
				m_winnerEloPreFight = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int WinnerEloPostFight
		{
			get { return m_winnerEloPostFight; }
			set
			{
				Dirty = true;
				m_winnerEloPostFight = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int WinnerEloChange
		{
			get { return m_winnerEloChange; }
			set
			{
				Dirty = true;
				m_winnerEloChange = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int LoserEloPreFight
		{
			get { return m_loserEloPreFight; }
			set
			{
				Dirty = true;
				m_loserEloPreFight = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int LoserEloPostFight
		{
			get { return m_loserEloPostFight; }
			set
			{
				Dirty = true;
				m_loserEloPostFight = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int LoserEloChange
		{
			get { return m_loserEloChange; }
			set
			{
				Dirty = true;
				m_loserEloChange = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public double ExpectedWinProbability
		{
			get { return m_expectedWinProbability; }
			set
			{
				Dirty = true;
				m_expectedWinProbability = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public double MatchupDifficultyMultiplier
		{
			get { return m_matchupDifficultyMultiplier; }
			set
			{
				Dirty = true;
				m_matchupDifficultyMultiplier = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public double WinnerTemplateScore
		{
			get { return m_winnerTemplateScore; }
			set
			{
				Dirty = true;
				m_winnerTemplateScore = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public double LoserTemplateScore
		{
			get { return m_loserTemplateScore; }
			set
			{
				Dirty = true;
				m_loserTemplateScore = value;
			}
		}

		public DbPlayerFightMetrics()
		{
			m_winnerName = string.Empty;
			m_loserName = string.Empty;
			m_winnerRealmAbilities = string.Empty;
			m_loserRealmAbilities = string.Empty;
			m_winnerRealmRank = string.Empty;
			m_loserRealmRank = string.Empty;
			m_winnerSerializedSpecs = string.Empty;
			m_loserSerializedSpecs = string.Empty;
			m_recordedDate = DateTime.UtcNow.Date;

			// ELO fields default to 0
			m_winnerEloPreFight = 0;
			m_winnerEloPostFight = 0;
			m_winnerEloChange = 0;
			m_loserEloPreFight = 0;
			m_loserEloPostFight = 0;
			m_loserEloChange = 0;
			m_expectedWinProbability = 0.0;
			m_matchupDifficultyMultiplier = 1.0;

			// Template Scoring fields default to 0
			m_winnerTemplateScore = 0.0;
			m_loserTemplateScore = 0.0;
		}
	}
}
