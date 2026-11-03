using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Account-level friend request between two launcher accounts.
	/// </summary>
	[DataTable(TableName = "friend_request")]
	public class DbFriendRequest : DataObject
	{
		private string m_fromAccountName;
		private string m_toAccountName;
		private string m_requestCharacterName;
		private DateTime m_createdAt;
		private DateTime m_acceptedAt;
		private DateTime m_declinedAt;

		[DataElement(AllowDbNull = false, Index = true)]
		public string FromAccountName
		{
			get { return m_fromAccountName; }
			set { Dirty = true; m_fromAccountName = value; }
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public string ToAccountName
		{
			get { return m_toAccountName; }
			set { Dirty = true; m_toAccountName = value; }
		}

		[DataElement(AllowDbNull = false)]
		public string RequestCharacterName
		{
			get { return m_requestCharacterName; }
			set { Dirty = true; m_requestCharacterName = value; }
		}

		[DataElement(AllowDbNull = false)]
		public DateTime CreatedAt
		{
			get { return m_createdAt; }
			set { Dirty = true; m_createdAt = value; }
		}

		[DataElement(AllowDbNull = true)]
		public DateTime AcceptedAt
		{
			get { return m_acceptedAt; }
			set { Dirty = true; m_acceptedAt = value; }
		}

		[DataElement(AllowDbNull = true)]
		public DateTime DeclinedAt
		{
			get { return m_declinedAt; }
			set { Dirty = true; m_declinedAt = value; }
		}

		public bool IsAccepted => AcceptedAt != default(DateTime);
		public bool IsDeclined => DeclinedAt != default(DateTime);
		public bool IsPending => !IsAccepted && !IsDeclined;
	}
}