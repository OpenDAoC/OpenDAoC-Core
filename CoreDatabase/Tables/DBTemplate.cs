using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	[DataTable(TableName = "Template")]
	public class DBTemplate : DataObject
	{
		private string m_name;
		private string m_accountName;
		private string m_displayName;
		private string m_description;
		private bool m_isPublic;
		private int m_classID;
		private int m_level;
		private string m_templateData; // JSON string of the items

		public DBTemplate()
		{
		}

		[DataElement(AllowDbNull = false)]
		public string Name
		{
			get { return m_name; }
			set
			{
				Dirty = true;
				m_name = value;
			}
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public string AccountName
		{
			get { return m_accountName; }
			set
			{
				Dirty = true;
                m_accountName = value;
			}
		}

		[DataElement(AllowDbNull = true)]
		public string DisplayName
		{
			get { return m_displayName; }
			set
			{
				Dirty = true;
				m_displayName = value;
			}
		}

		[DataElement(AllowDbNull = true)]
		public string Description
		{
			get { return m_description; }
			set
			{
				Dirty = true;
				m_description = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public bool IsPublic
		{
			get { return m_isPublic; }
			set
			{
				Dirty = true;
				m_isPublic = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int ClassID
		{
			get { return m_classID; }
			set
			{
				Dirty = true;
				m_classID = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public int Level
		{
			get { return m_level; }
			set
			{
				Dirty = true;
				m_level = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public string TemplateData
		{
			get { return m_templateData; }
			set
			{
				Dirty = true;
				m_templateData = value;
			}
		}
	}
}
