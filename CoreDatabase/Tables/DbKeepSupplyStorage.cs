using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database table for keep supply storage
	/// Tracks supply stockpiles at each keep
	/// </summary>
	[DataTable(TableName = "KeepSupplyStorage")]
	public class DbKeepSupplyStorage : DataObject
	{
		private int m_keepID;
		private int m_currentSupplies;
		private int m_maxSupplies;
		private DateTime m_lastUpdated;

		public DbKeepSupplyStorage()
		{
			m_currentSupplies = 0;
			m_maxSupplies = 500;
			m_lastUpdated = DateTime.Now;
		}

		/// <summary>
		/// Primary key - references the keep this storage belongs to
		/// Foreign key to the Keep table
		/// </summary>
		[PrimaryKey]
		public int KeepID
		{
			get { return m_keepID; }
			set { Dirty = true; m_keepID = value; }
		}

		/// <summary>
		/// Current supply stockpile at this keep
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CurrentSupplies
		{
			get { return m_currentSupplies; }
			set { Dirty = true; m_currentSupplies = value; }
		}

		/// <summary>
		/// Maximum supplies this keep can store
		/// Formula: 500 + (Keep.Level * 100)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int MaxSupplies
		{
			get { return m_maxSupplies; }
			set { Dirty = true; m_maxSupplies = value; }
		}

		/// <summary>
		/// Last time the supply storage was modified
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public DateTime LastUpdated
		{
			get { return m_lastUpdated; }
			set { Dirty = true; m_lastUpdated = value; }
		}
	}
}