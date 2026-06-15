using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	[DataTable(TableName = "auditlog")]
	public class DbAuditLog : DataObject
	{
		private long m_id;
		private string m_ownerID = string.Empty;
		private string m_ownerName = string.Empty;
		private string m_type = string.Empty;
		private DateTime m_date = DateTime.Now;
		private string m_details = "{}";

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

		[DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
		public string OwnerID
		{
			get { return m_ownerID; }
			set
			{
				Dirty = true;
				m_ownerID = value ?? string.Empty;
			}
		}

		[DataElement(AllowDbNull = false, Varchar = 255)]
		public string OwnerName
		{
			get { return m_ownerName; }
			set
			{
				Dirty = true;
				m_ownerName = value ?? string.Empty;
			}
		}

		[DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
		public string Type
		{
			get { return m_type; }
			set
			{
				Dirty = true;
				m_type = value ?? string.Empty;
			}
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public DateTime Date
		{
			get { return m_date; }
			set
			{
				Dirty = true;
				m_date = value;
			}
		}

		[DataElement(AllowDbNull = false, Varchar = 0)]
		public string Details
		{
			get { return m_details; }
			set
			{
				Dirty = true;
				m_details = value ?? "{}";
			}
		}
	}
}
