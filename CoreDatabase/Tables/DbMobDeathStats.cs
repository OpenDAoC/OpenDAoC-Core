using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database storage for daily mob death statistics
	/// Used for tracking mob rarity and controlling exploration item drops
	/// </summary>
	[DataTable(TableName = "MobDeathStats")]
	public class DbMobDeathStats : DataObject
	{
		private int m_id;
		private ushort m_zoneId;
		private string m_mobName;
		private DateTime m_date;
		private int m_deaths;
		private bool m_isNamed;

		[PrimaryKey(AutoIncrement = true)]
		public int Id
		{
			get { return m_id; }
			set
			{
				Dirty = true;
				m_id = value;
			}
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public ushort ZoneId
		{
			get { return m_zoneId; }
			set
			{
				Dirty = true;
				m_zoneId = value;
			}
		}

		[DataElement(AllowDbNull = false, Varchar = 255)]
		public string MobName
		{
			get { return m_mobName; }
			set
			{
				Dirty = true;
				m_mobName = value;
			}
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public DateTime Date
		{
			get { return m_date; }
			set
			{
				Dirty = true;
				m_date = value.Date; // Ensure we only store the date portion
			}
		}

		[DataElement(AllowDbNull = false)]
		public int Deaths
		{
			get { return m_deaths; }
			set
			{
				Dirty = true;
				m_deaths = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public bool IsNamed
		{
			get { return m_isNamed; }
			set
			{
				Dirty = true;
				m_isNamed = value;
			}
		}

		public DbMobDeathStats()
		{
			m_mobName = string.Empty;
			m_date = DateTime.UtcNow.Date;
			m_deaths = 0;
			m_isNamed = false;
		}
	}
}