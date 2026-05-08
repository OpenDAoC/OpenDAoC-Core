using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	[DataTable(TableName = "friend_activity")]
	public class DbFriendActivity : DataObject
	{
		private int m_id;
		private string m_accountName;
		private string m_friendAccountName;
		private string m_eventType;
		private string m_message;
		private string m_characterName;
		private string m_zoneName;
		private string m_className;
		private DateTime m_createdAt;

		[PrimaryKey(AutoIncrement = true)]
		public int Id
		{
			get { return m_id; }
			set { Dirty = true; m_id = value; }
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public string AccountName
		{
			get { return m_accountName; }
			set { Dirty = true; m_accountName = value; }
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public string FriendAccountName
		{
			get { return m_friendAccountName; }
			set { Dirty = true; m_friendAccountName = value; }
		}

		[DataElement(AllowDbNull = false)]
		public string EventType
		{
			get { return m_eventType; }
			set { Dirty = true; m_eventType = value; }
		}

		[DataElement(AllowDbNull = false)]
		public string Message
		{
			get { return m_message; }
			set { Dirty = true; m_message = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string CharacterName
		{
			get { return m_characterName; }
			set { Dirty = true; m_characterName = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string ZoneName
		{
			get { return m_zoneName; }
			set { Dirty = true; m_zoneName = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string ClassName
		{
			get { return m_className; }
			set { Dirty = true; m_className = value; }
		}

		[DataElement(AllowDbNull = false)]
		public DateTime CreatedAt
		{
			get { return m_createdAt; }
			set { Dirty = true; m_createdAt = value; }
		}
	}
}