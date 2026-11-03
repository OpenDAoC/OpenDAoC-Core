using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	[DataTable(TableName = "GroupFight")]
	public class DbGroupFight : DataObject
	{
		private int m_groupFightID;
		private string m_fightGuid;
		private int m_side1Realm;
		private int m_side2Realm;
		private int m_side1Count;
		private int m_side2Count;
		private bool m_isFairFight;
		private long m_fightStartTimestamp;
		private long m_fightEndTimestamp;
		private int m_fightDurationMs;
		private int m_zoneID;
		private int m_regionID;
		private DateTime m_recordedDate;

		[PrimaryKey(AutoIncrement = true)]
		public int GroupFightID
		{
			get { return m_groupFightID; }
			set
			{
				Dirty = true;
				m_groupFightID = value;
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

		[DataElement(AllowDbNull = false)]
		public int Side1Realm
		{
			get { return m_side1Realm; }
			set
			{
				Dirty = true;
				m_side1Realm = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int Side2Realm
		{
			get { return m_side2Realm; }
			set
			{
				Dirty = true;
				m_side2Realm = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int Side1Count
		{
			get { return m_side1Count; }
			set
			{
				Dirty = true;
				m_side1Count = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int Side2Count
		{
			get { return m_side2Count; }
			set
			{
				Dirty = true;
				m_side2Count = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public bool IsFairFight
		{
			get { return m_isFairFight; }
			set
			{
				Dirty = true;
				m_isFairFight = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public long FightStartTimestamp
		{
			get { return m_fightStartTimestamp; }
			set
			{
				Dirty = true;
				m_fightStartTimestamp = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public long FightEndTimestamp
		{
			get { return m_fightEndTimestamp; }
			set
			{
				Dirty = true;
				m_fightEndTimestamp = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int FightDurationMs
		{
			get { return m_fightDurationMs; }
			set
			{
				Dirty = true;
				m_fightDurationMs = value;
			}
		}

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

		[DataElement(AllowDbNull = false, Index = true)]
		public DateTime RecordedDate
		{
			get { return m_recordedDate; }
			set
			{
				Dirty = true;
				m_recordedDate = value.Date;
			}
		}

		public DbGroupFight()
		{
			m_fightGuid = string.Empty;
			m_recordedDate = DateTime.UtcNow.Date;
		}
	}
}
