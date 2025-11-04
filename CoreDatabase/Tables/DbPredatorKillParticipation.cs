using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Tracks ONLY suspicious predator kills (non-1v1) to detect group ganking abuse
	/// Records all friendly players involved in outnumbered kills for pattern analysis
	/// Only created when a kill was NOT a valid 1v1 fight
	/// </summary>
	[DataTable(TableName = "PredatorKillParticipation")]
	public class DbPredatorKillParticipation : DataObject
	{
		// Primary key
		private int m_killParticipation_ID;

		// Kill identification
		private string m_predatorName;
		private int m_predatorRealm;
		private string m_preyName;
		private int m_preyRealm;
		private long m_killTimestamp;

		// Participation tracking (friendly players on predator's side)
		private string m_friendlyParticipants; // Comma-separated list of friendly player names involved in the kill
		private int m_friendlyCount; // Total number of friendly participants (including predator)

		// Enemy participation (players who helped the prey)
		private string m_enemyParticipants; // Comma-separated list of enemy player names who helped prey
		private int m_enemyCount; // Total number of enemy participants (including prey)

		// Location data
		private int m_zoneID;
		private int m_regionID;
		private int m_positionX;
		private int m_positionY;
		private int m_positionZ;

		// Abuse severity
		private int m_outnumberRatio; // How much did friendlies outnumber enemies? (friendlyCount - enemyCount)
		private string m_notes; // Additional context for admins

		public DbPredatorKillParticipation()
		{
			m_killTimestamp = 0;
			m_friendlyParticipants = "";
			m_friendlyCount = 0;
			m_enemyParticipants = "";
			m_enemyCount = 0;
			m_outnumberRatio = 0;
			m_notes = "";
		}

		/// <summary>
		/// Primary Key Auto Increment
		/// </summary>
		[PrimaryKey(AutoIncrement = true)]
		public int KillParticipation_ID
		{
			get { return m_killParticipation_ID; }
			set
			{
				Dirty = true;
				m_killParticipation_ID = value;
			}
		}

		/// <summary>
		/// Predator Name - indexed for fast lookups
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
		public string PredatorName
		{
			get { return m_predatorName; }
			set
			{
				Dirty = true;
				m_predatorName = value;
			}
		}

		/// <summary>
		/// Predator Realm (1=Albion, 2=Midgard, 3=Hibernia)
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public int PredatorRealm
		{
			get { return m_predatorRealm; }
			set
			{
				Dirty = true;
				m_predatorRealm = value;
			}
		}

		/// <summary>
		/// Prey Name - indexed for fast lookups
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
		public string PreyName
		{
			get { return m_preyName; }
			set
			{
				Dirty = true;
				m_preyName = value;
			}
		}

		/// <summary>
		/// Prey Realm (1=Albion, 2=Midgard, 3=Hibernia)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int PreyRealm
		{
			get { return m_preyRealm; }
			set
			{
				Dirty = true;
				m_preyRealm = value;
			}
		}

		/// <summary>
		/// Kill timestamp (Unix timestamp - seconds since epoch) - indexed for time-based queries
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public long KillTimestamp
		{
			get { return m_killTimestamp; }
			set
			{
				Dirty = true;
				m_killTimestamp = value;
			}
		}

		/// <summary>
		/// Comma-separated list of friendly participant names (predator's allies)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public string FriendlyParticipants
		{
			get { return m_friendlyParticipants; }
			set
			{
				Dirty = true;
				m_friendlyParticipants = value;
			}
		}

		/// <summary>
		/// Total number of friendly participants (including predator)
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public int FriendlyCount
		{
			get { return m_friendlyCount; }
			set
			{
				Dirty = true;
				m_friendlyCount = value;
			}
		}

		/// <summary>
		/// Comma-separated list of enemy participant names (prey's allies)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public string EnemyParticipants
		{
			get { return m_enemyParticipants; }
			set
			{
				Dirty = true;
				m_enemyParticipants = value;
			}
		}

		/// <summary>
		/// Total number of enemy participants (including prey)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int EnemyCount
		{
			get { return m_enemyCount; }
			set
			{
				Dirty = true;
				m_enemyCount = value;
			}
		}

		/// <summary>
		/// Zone ID where kill occurred
		/// </summary>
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

		/// <summary>
		/// Region ID where kill occurred
		/// </summary>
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

		/// <summary>
		/// X Position of kill
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int PositionX
		{
			get { return m_positionX; }
			set
			{
				Dirty = true;
				m_positionX = value;
			}
		}

		/// <summary>
		/// Y Position of kill
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int PositionY
		{
			get { return m_positionY; }
			set
			{
				Dirty = true;
				m_positionY = value;
			}
		}

		/// <summary>
		/// Z Position of kill
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int PositionZ
		{
			get { return m_positionZ; }
			set
			{
				Dirty = true;
				m_positionZ = value;
			}
		}

		/// <summary>
		/// How much did friendlies outnumber enemies? (friendlyCount - enemyCount)
		/// Higher numbers indicate more severe abuse
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public int OutnumberRatio
		{
			get { return m_outnumberRatio; }
			set
			{
				Dirty = true;
				m_outnumberRatio = value;
			}
		}

		/// <summary>
		/// Additional notes/context for admins reviewing this kill
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string Notes
		{
			get { return m_notes; }
			set
			{
				Dirty = true;
				m_notes = value;
			}
		}
	}
}
