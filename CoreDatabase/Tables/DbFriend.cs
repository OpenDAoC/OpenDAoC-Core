using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Account-level friendship row.
	/// One row exists per account -> friend account edge.
	/// Mutual friendships are stored as two rows.
	/// </summary>
	[DataTable(TableName = "friend")]
	public class DbFriend : DataObject
	{
		private int m_id;
		private string m_accountName;
		private string m_friendAccountName;
		private DateTime m_createdAt;
		private bool m_isFavorite;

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
		public DateTime CreatedAt
		{
			get { return m_createdAt; }
			set { Dirty = true; m_createdAt = value; }
		}

		[DataElement(AllowDbNull = false)]
		public bool IsFavorite
		{
			get { return m_isFavorite; }
			set { Dirty = true; m_isFavorite = value; }
		}
	}
}