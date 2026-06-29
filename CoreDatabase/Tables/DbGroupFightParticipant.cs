using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	[DataTable(TableName = "GroupFightParticipant")]
	public class DbGroupFightParticipant : DataObject
	{
		private int m_participantID;
		private string m_fightGuid;
		private string m_playerName;
		private int m_realm;
		private int m_classID;
		private int m_level;
		private int m_levelToUse;
		private string m_realmRank;
		private string m_serializedSpecs;
		private double m_damageDealt;
		private double m_damageTaken;
		private double m_healingDone;
		private int m_crowdControlCount;
		private int m_peelCount;
		private int m_interruptCount;
		private string m_realmAbilities;
		private bool m_survived;
		private long m_deathTimestamp;
		private long m_rezTimestamp;
		private int m_healthRemaining;
		private int m_maxHealth;
		private int m_powerRemaining;
		private int m_maxPower;
		private double m_templateScore;

		[PrimaryKey(AutoIncrement = true)]
		public int ParticipantID
		{
			get { return m_participantID; }
			set
			{
				Dirty = true;
				m_participantID = value;
			}
		}

		[DataElement(AllowDbNull = false, Index = true, Varchar = 36)]
		public string FightGuid
		{
			get { return m_fightGuid; }
			set
			{
				Dirty = true;
				m_fightGuid = value;
			}
		}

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

		[DataElement(AllowDbNull = false)]
		public int Realm
		{
			get { return m_realm; }
			set
			{
				Dirty = true;
				m_realm = value;
			}
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public int ClassID
		{
			get { return m_classID; }
			set
			{
				Dirty = true;
				m_classID = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int Level
		{
			get { return m_level; }
			set
			{
				Dirty = true;
				m_level = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int LevelToUse
		{
			get { return m_levelToUse; }
			set
			{
				Dirty = true;
				m_levelToUse = value;
			}
		}

		[DataElement(AllowDbNull = true, Varchar = 10)]
		public string RealmRank
		{
			get { return m_realmRank; }
			set
			{
				Dirty = true;
				m_realmRank = value;
			}
		}

		[DataElement(AllowDbNull = true, Varchar = 0)]
		public string SerializedSpecs
		{
			get { return m_serializedSpecs; }
			set
			{
				Dirty = true;
				m_serializedSpecs = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public double DamageDealt
		{
			get { return m_damageDealt; }
			set
			{
				Dirty = true;
				m_damageDealt = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public double DamageTaken
		{
			get { return m_damageTaken; }
			set
			{
				Dirty = true;
				m_damageTaken = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public double HealingDone
		{
			get { return m_healingDone; }
			set
			{
				Dirty = true;
				m_healingDone = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int CrowdControlCount
		{
			get { return m_crowdControlCount; }
			set
			{
				Dirty = true;
				m_crowdControlCount = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int PeelCount
		{
			get { return m_peelCount; }
			set
			{
				Dirty = true;
				m_peelCount = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int InterruptCount
		{
			get { return m_interruptCount; }
			set
			{
				Dirty = true;
				m_interruptCount = value;
			}
		}

		[DataElement(AllowDbNull = true, Varchar = 0)]
		public string RealmAbilities
		{
			get { return m_realmAbilities; }
			set
			{
				Dirty = true;
				m_realmAbilities = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public bool Survived
		{
			get { return m_survived; }
			set
			{
				Dirty = true;
				m_survived = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public long DeathTimestamp
		{
			get { return m_deathTimestamp; }
			set
			{
				Dirty = true;
				m_deathTimestamp = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public long RezTimestamp
		{
			get { return m_rezTimestamp; }
			set
			{
				Dirty = true;
				m_rezTimestamp = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int HealthRemaining
		{
			get { return m_healthRemaining; }
			set
			{
				Dirty = true;
				m_healthRemaining = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int MaxHealth
		{
			get { return m_maxHealth; }
			set
			{
				Dirty = true;
				m_maxHealth = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int PowerRemaining
		{
			get { return m_powerRemaining; }
			set
			{
				Dirty = true;
				m_powerRemaining = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int MaxPower
		{
			get { return m_maxPower; }
			set
			{
				Dirty = true;
				m_maxPower = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public double TemplateScore
		{
			get { return m_templateScore; }
			set
			{
				Dirty = true;
				m_templateScore = value;
			}
		}

		public DbGroupFightParticipant()
		{
			m_fightGuid = string.Empty;
			m_playerName = string.Empty;
			m_realmRank = string.Empty;
			m_serializedSpecs = string.Empty;
			m_realmAbilities = string.Empty;
			m_survived = true;
		}
	}
}
