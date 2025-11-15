using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database table for tracking spawned supply camp guard instances
	/// Used to prevent guards from respawning until camp is re-upgraded
	/// Critical for the "permanent death" mechanic
	/// </summary>
	[DataTable(TableName = "SupplyCampGuardInstance")]
	public class DbSupplyCampGuardInstance : DataObject
	{
		private int m_guardInstanceID;
		private int m_campID;
		private byte m_guardIndex;
		private string m_internalID;
		private bool m_isAlive;
		private DateTime m_spawnedAt;

		public DbSupplyCampGuardInstance()
		{
			m_internalID = string.Empty;
			m_isAlive = true;
			m_spawnedAt = DateTime.Now;
		}

		/// <summary>
		/// Primary key - unique guard instance identifier
		/// </summary>
		[PrimaryKey(AutoIncrement = true)]
		public int GuardInstanceID
		{
			get { return m_guardInstanceID; }
			set { Dirty = true; m_guardInstanceID = value; }
		}

		/// <summary>
		/// Foreign key - references the supply camp this guard belongs to
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public int CampID
		{
			get { return m_campID; }
			set { Dirty = true; m_campID = value; }
		}

		/// <summary>
		/// Which guard slot this instance occupies (0, 1, or 2)
		/// Corresponds to the tier that spawned it
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte GuardIndex
		{
			get { return m_guardIndex; }
			set { Dirty = true; m_guardIndex = value; }
		}

		/// <summary>
		/// GameObject.InternalID of the spawned guard
		/// Used to track the actual in-game entity
		/// </summary>
		[DataElement(AllowDbNull = false, Varchar = 100, Index = true)]
		public string InternalID
		{
			get { return m_internalID; }
			set { Dirty = true; m_internalID = value; }
		}

		/// <summary>
		/// Whether this guard is currently alive
		/// False = guard has been killed and will NOT respawn until camp re-upgraded
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsAlive
		{
			get { return m_isAlive; }
			set { Dirty = true; m_isAlive = value; }
		}

		/// <summary>
		/// When this guard instance was spawned
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public DateTime SpawnedAt
		{
			get { return m_spawnedAt; }
			set { Dirty = true; m_spawnedAt = value; }
		}
	}
}