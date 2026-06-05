using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	[DataTable(TableName = "account_social_recommendation_dismissal")]
	public class DbAccountSocialRecommendationDismissal : DataObject
	{
		private int m_id;
		private string m_accountName;
		private string m_dismissedAccountName;
		private DateTime m_dismissedAt;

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
		public string DismissedAccountName
		{
			get { return m_dismissedAccountName; }
			set { Dirty = true; m_dismissedAccountName = value; }
		}

		[DataElement(AllowDbNull = false)]
		public DateTime DismissedAt
		{
			get { return m_dismissedAt; }
			set { Dirty = true; m_dismissedAt = value; }
		}
	}
}
