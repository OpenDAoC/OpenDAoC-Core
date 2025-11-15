using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	[DataTable(TableName = "SupplyCampGuard")]
	public class DbSupplyCampGuard : DataObject
	{
		private int m_guardID;
		private int m_campID;
		private byte m_requiredTier;
		private byte m_guardIndex;
		private int m_spawnX;
		private int m_spawnY;
		private int m_spawnZ;
		private ushort m_spawnHeading;
		private bool m_isAlive;
		private string m_internalID;
		private DateTime m_spawnedAt;

		public DbSupplyCampGuard()
		{
			m_internalID = string.Empty;
			m_isAlive = false;
			m_spawnedAt = DateTime.Now;
		}

		[PrimaryKey(AutoIncrement = true)]
		public int GuardID
		{
			get { return m_guardID; }
			set { Dirty = true; m_guardID = value; }
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public int CampID
		{
			get { return m_campID; }
			set { Dirty = true; m_campID = value; }
		}

		[DataElement(AllowDbNull = false)]
		public byte RequiredTier
		{
			get { return m_requiredTier; }
			set { Dirty = true; m_requiredTier = value; }
		}

		[DataElement(AllowDbNull = false)]
		public byte GuardIndex
		{
			get { return m_guardIndex; }
			set { Dirty = true; m_guardIndex = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int SpawnX
		{
			get { return m_spawnX; }
			set { Dirty = true; m_spawnX = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int SpawnY
		{
			get { return m_spawnY; }
			set { Dirty = true; m_spawnY = value; }
		}

		[DataElement(AllowDbNull = false)]
		public int SpawnZ
		{
			get { return m_spawnZ; }
			set { Dirty = true; m_spawnZ = value; }
		}

		[DataElement(AllowDbNull = false)]
		public ushort SpawnHeading
		{
			get { return m_spawnHeading; }
			set { Dirty = true; m_spawnHeading = value; }
		}

		[DataElement(AllowDbNull = false)]
		public bool IsAlive
		{
			get { return m_isAlive; }
			set { Dirty = true; m_isAlive = value; }
		}

		[DataElement(AllowDbNull = true, Varchar = 100)]
		public string InternalID
		{
			get { return m_internalID; }
			set { Dirty = true; m_internalID = value; }
		}

		[DataElement(AllowDbNull = false)]
		public DateTime SpawnedAt
		{
			get { return m_spawnedAt; }
			set { Dirty = true; m_spawnedAt = value; }
		}
	}
}