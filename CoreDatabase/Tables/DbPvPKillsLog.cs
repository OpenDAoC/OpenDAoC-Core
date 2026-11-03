using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	[DataTable(TableName = "pvpkillslog")]
	public class DbPvPKillsLog : DataObject
	{
		private long m_id;
		private DateTime m_dateKilled = DateTime.Now;
		private string m_killedName = string.Empty;
		private string m_killerName = string.Empty;
		private string m_killerIP = string.Empty;
		private string m_killedIP = string.Empty;
		private string m_killedRealm = string.Empty;
		private string m_killerRealm = string.Empty;
		private int m_rpReward;
		private bool m_sameIP;
		private string m_regionName = string.Empty;
		private bool m_isInstance;

		[PrimaryKey(AutoIncrement = true)]
		public long ID
		{
			get { return m_id; }
			set
			{
				Dirty = true;
				m_id = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public DateTime DateKilled
		{
			get { return m_dateKilled; }
			set
			{
				Dirty = true;
				m_dateKilled = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public string KilledName
		{
			get { return m_killedName; }
			set
			{
				Dirty = true;
				m_killedName = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public string KillerName
		{
			get { return m_killerName; }
			set
			{
				Dirty = true;
				m_killerName = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public string KillerIP
		{
			get { return m_killerIP; }
			set
			{
				Dirty = true;
				m_killerIP = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public string KilledIP
		{
			get { return m_killedIP; }
			set
			{
				Dirty = true;
				m_killedIP = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public string KilledRealm
		{
			get { return m_killedRealm; }
			set
			{
				Dirty = true;
				m_killedRealm = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public string KillerRealm
		{
			get { return m_killerRealm; }
			set
			{
				Dirty = true;
				m_killerRealm = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int RPReward
		{
			get { return m_rpReward; }
			set
			{
				Dirty = true;
				m_rpReward = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public bool SameIP
		{
			get { return m_sameIP; }
			set
			{
				Dirty = true;
				m_sameIP = value;
			}
		}

		[DataElement]
		public string RegionName
		{
			get { return m_regionName; }
			set
			{
				Dirty = true;
				m_regionName = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public bool IsInstance
		{
			get { return m_isInstance; }
			set
			{
				Dirty = true;
				m_isInstance = value;
			}
		}

	}
}
