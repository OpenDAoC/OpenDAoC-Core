using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database table for supply camp barricades
	/// Defines visual fortifications that appear at each tier
	/// </summary>
	[DataTable(TableName = "SupplyCampBarricade")]
	public class DbSupplyCampBarricade : DataObject
	{
		private int m_barricadeID;
		private int m_campID;
		private byte m_requiredTier;
		private ushort m_modelID;
		private int m_x;
		private int m_y;
		private int m_z;
		private ushort m_heading;
		private string m_name;

		public DbSupplyCampBarricade()
		{
			m_name = string.Empty;
		}

		/// <summary>
		/// Primary key - unique barricade identifier
		/// </summary>
		[PrimaryKey(AutoIncrement = true)]
		public int BarricadeID
		{
			get { return m_barricadeID; }
			set { Dirty = true; m_barricadeID = value; }
		}

		/// <summary>
		/// Foreign key - references the supply camp this barricade belongs to
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public int CampID
		{
			get { return m_campID; }
			set { Dirty = true; m_campID = value; }
		}

		/// <summary>
		/// Which tier this barricade appears at (1, 2, or 3)
		/// Tier 1 = Light barricades (crates, basic barriers)
		/// Tier 2 = Medium barricades (wooden walls, sandbags)
		/// Tier 3 = Heavy barricades (fortified walls, stakes, spikes)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte RequiredTier
		{
			get { return m_requiredTier; }
			set { Dirty = true; m_requiredTier = value; }
		}

		/// <summary>
		/// Visual model ID for this barricade
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public ushort ModelID
		{
			get { return m_modelID; }
			set { Dirty = true; m_modelID = value; }
		}

		/// <summary>
		/// X coordinate where this barricade is positioned
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int X
		{
			get { return m_x; }
			set { Dirty = true; m_x = value; }
		}

		/// <summary>
		/// Y coordinate where this barricade is positioned
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Y
		{
			get { return m_y; }
			set { Dirty = true; m_y = value; }
		}

		/// <summary>
		/// Z coordinate where this barricade is positioned
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Z
		{
			get { return m_z; }
			set { Dirty = true; m_z = value; }
		}

		/// <summary>
		/// Heading/rotation of this barricade
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public ushort Heading
		{
			get { return m_heading; }
			set { Dirty = true; m_heading = value; }
		}

		/// <summary>
		/// Display name for this barricade
		/// </summary>
		[DataElement(AllowDbNull = true, Varchar = 100)]
		public string Name
		{
			get { return m_name; }
			set { Dirty = true; m_name = value; }
		}
	}
}