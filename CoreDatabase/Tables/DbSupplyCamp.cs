using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database table for supply camps - capturable objectives that generate supply currency
	/// Part of the Supply System (Phase 1)
	/// </summary>
	[DataTable(TableName = "SupplyCamp")]
	public class DbSupplyCamp : DataObject
	{
		private int m_campID;
		private string m_name;
		private ushort m_region;
		private int m_x;
		private int m_y;
		private int m_z;
		private ushort m_heading;
		private byte m_realm;
		private byte m_originalRealm;
		private string m_guardSlots;
		private string m_barricadeSlots;
		private int m_totalGuardsUnlocked;
		private int m_totalBarricadesUnlocked;
		private int m_supplyCapacity;
		private int m_supplyGenerationRate;
		private int m_currentSupplies;
		private int m_captureRadius;
		private DateTime m_lastCaptureTime;
		private ushort m_model;

		public DbSupplyCamp()
		{
			m_name = string.Empty;
			m_guardSlots = "0,0,0";
			m_barricadeSlots = "0,0,0";
			m_supplyCapacity = 500;
			m_supplyGenerationRate = 10;
			m_currentSupplies = 0;
			m_captureRadius = 500;
			m_model = 665;
		}

		/// <summary>
		/// Primary key - unique camp identifier
		/// </summary>
		[PrimaryKey(AutoIncrement = true)]
		public int CampID
		{
			get { return m_campID; }
			set { Dirty = true; m_campID = value; }
		}

		/// <summary>
		/// Display name of the supply camp
		/// </summary>
		[DataElement(AllowDbNull = false, Varchar = 100)]
		public string Name
		{
			get { return m_name; }
			set { Dirty = true; m_name = value; }
		}

		/// <summary>
		/// Region ID where the camp is located
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public ushort Region
		{
			get { return m_region; }
			set { Dirty = true; m_region = value; }
		}

		/// <summary>
		/// X coordinate in the world
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int X
		{
			get { return m_x; }
			set { Dirty = true; m_x = value; }
		}

		/// <summary>
		/// Y coordinate in the world
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Y
		{
			get { return m_y; }
			set { Dirty = true; m_y = value; }
		}

		/// <summary>
		/// Z coordinate in the world
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Z
		{
			get { return m_z; }
			set { Dirty = true; m_z = value; }
		}

		/// <summary>
		/// Heading/rotation of the camp
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public ushort Heading
		{
			get { return m_heading; }
			set { Dirty = true; m_heading = value; }
		}

		/// <summary>
		/// Current controlling realm (0=None, 1=Albion, 2=Midgard, 3=Hibernia)
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public byte Realm
		{
			get { return m_realm; }
			set { Dirty = true; m_realm = value; }
		}

		/// <summary>
		/// Original/home realm of the camp
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte OriginalRealm
		{
			get { return m_originalRealm; }
			set { Dirty = true; m_originalRealm = value; }
		}

		/// <summary>
		/// Guard slots status (0=empty,1=unlocked) as comma-separated: "0,1,0"
		/// </summary>
		[DataElement(AllowDbNull = false, Varchar = 20)]
		public string GuardSlots
		{
			get { return m_guardSlots; }
			set { Dirty = true; m_guardSlots = value; }
		}

		/// <summary>
		/// Barricade slots status (0=empty,1+=upgrade level) as comma-separated: "0,2,1"
		/// </summary>
		[DataElement(AllowDbNull = false, Varchar = 20)]
		public string BarricadeSlots
		{
			get { return m_barricadeSlots; }
			set { Dirty = true; m_barricadeSlots = value; }
		}

		/// <summary>
		/// Total number of guards ever unlocked (for cost/capture time calculation)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int TotalGuardsUnlocked
		{
			get { return m_totalGuardsUnlocked; }
			set { Dirty = true; m_totalGuardsUnlocked = value; }
		}

		/// <summary>
		/// Total number of barricades ever unlocked (for cost calculation)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int TotalBarricadesUnlocked
		{
			get { return m_totalBarricadesUnlocked; }
			set { Dirty = true; m_totalBarricadesUnlocked = value; }
		}

		/// <summary>
		/// Maximum supplies the camp can store
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int SupplyCapacity
		{
			get { return m_supplyCapacity; }
			set { Dirty = true; m_supplyCapacity = value; }
		}

		/// <summary>
		/// Supplies generated per tick, before keep bonuses. Falls back to the server property when zero.
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int SupplyGenerationRate
		{
			get { return m_supplyGenerationRate; }
			set { Dirty = true; m_supplyGenerationRate = value; }
		}

		/// <summary>
		/// Current supplies available at the camp
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CurrentSupplies
		{
			get { return m_currentSupplies; }
			set { Dirty = true; m_currentSupplies = value; }
		}

		/// <summary>
		/// Radius in which players can capture the camp
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CaptureRadius
		{
			get { return m_captureRadius; }
			set { Dirty = true; m_captureRadius = value; }
		}

		/// <summary>
		/// Timestamp of the last time this camp was captured
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public DateTime LastCaptureTime
		{
			get { return m_lastCaptureTime; }
			set { Dirty = true; m_lastCaptureTime = value; }
		}

		/// <summary>
		/// Visual model ID for the camp object
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public ushort Model
		{
			get { return m_model; }
			set { Dirty = true; m_model = value; }
		}
	}
}