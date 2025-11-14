using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database table for supply camp guard templates
	/// Defines which guards spawn at which tiers and their positions
	/// </summary>
	[DataTable(TableName = "SupplyCampGuardTemplate")]
	public class DbSupplyCampGuardTemplate : DataObject
	{
		private int m_templateID;
		private int m_campID;
		private byte m_requiredTier;
		private byte m_guardIndex;
		private string m_npcTemplateID;
		private int m_spawnX;
		private int m_spawnY;
		private int m_spawnZ;
		private ushort m_spawnHeading;
		private string m_patrolPathID;

		public DbSupplyCampGuardTemplate()
		{
			m_npcTemplateID = string.Empty;
			m_patrolPathID = string.Empty;
		}

		/// <summary>
		/// Primary key - unique template identifier
		/// </summary>
		[PrimaryKey(AutoIncrement = true)]
		public int TemplateID
		{
			get { return m_templateID; }
			set { Dirty = true; m_templateID = value; }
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
		/// Which tier this guard spawns at (1, 2, or 3)
		/// Tier 1 spawns guard index 0, Tier 2 spawns index 1, Tier 3 spawns index 2
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte RequiredTier
		{
			get { return m_requiredTier; }
			set { Dirty = true; m_requiredTier = value; }
		}

		/// <summary>
		/// Guard slot index (0, 1, or 2)
		/// Used to track which guard this is when multiple guards exist
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte GuardIndex
		{
			get { return m_guardIndex; }
			set { Dirty = true; m_guardIndex = value; }
		}

		/// <summary>
		/// Reference to the NPC template ID to use for this guard
		/// </summary>
		[DataElement(AllowDbNull = false, Varchar = 100)]
		public string NpcTemplateID
		{
			get { return m_npcTemplateID; }
			set { Dirty = true; m_npcTemplateID = value; }
		}

		/// <summary>
		/// X coordinate where this guard spawns
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int SpawnX
		{
			get { return m_spawnX; }
			set { Dirty = true; m_spawnX = value; }
		}

		/// <summary>
		/// Y coordinate where this guard spawns
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int SpawnY
		{
			get { return m_spawnY; }
			set { Dirty = true; m_spawnY = value; }
		}

		/// <summary>
		/// Z coordinate where this guard spawns
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int SpawnZ
		{
			get { return m_spawnZ; }
			set { Dirty = true; m_spawnZ = value; }
		}

		/// <summary>
		/// Heading/rotation where this guard spawns
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public ushort SpawnHeading
		{
			get { return m_spawnHeading; }
			set { Dirty = true; m_spawnHeading = value; }
		}

		/// <summary>
		/// Optional patrol path ID for this guard
		/// Null/empty if the guard is stationary
		/// </summary>
		[DataElement(AllowDbNull = true, Varchar = 100)]
		public string PatrolPathID
		{
			get { return m_patrolPathID; }
			set { Dirty = true; m_patrolPathID = value; }
		}
	}
}