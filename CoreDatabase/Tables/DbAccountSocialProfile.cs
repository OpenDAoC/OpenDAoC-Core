using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	[DataTable(TableName = "account_social_profile")]
	public class DbAccountSocialProfile : DataObject
	{
		private string m_accountName;
		private bool m_isDiscoverable;
		private string m_timezoneId;
		private string m_bio;
		private int m_primaryRealm;
		private string m_preferredRealmsJson;
		private string m_playStyleTagsJson;
		private string m_activityTagsJson;
		private string m_lookingForTagsJson;
		private string m_availabilityJson;
		private DateTime m_updatedAt;

		[PrimaryKey]
		[DataElement(AllowDbNull = false, Index = true)]
		public string AccountName
		{
			get { return m_accountName; }
			set { Dirty = true; m_accountName = value; }
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public bool IsDiscoverable
		{
			get { return m_isDiscoverable; }
			set { Dirty = true; m_isDiscoverable = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string TimezoneId
		{
			get { return m_timezoneId; }
			set { Dirty = true; m_timezoneId = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string Bio
		{
			get { return m_bio; }
			set { Dirty = true; m_bio = value; }
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public int PrimaryRealm
		{
			get { return m_primaryRealm; }
			set { Dirty = true; m_primaryRealm = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string PreferredRealmsJson
		{
			get { return m_preferredRealmsJson; }
			set { Dirty = true; m_preferredRealmsJson = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string PlayStyleTagsJson
		{
			get { return m_playStyleTagsJson; }
			set { Dirty = true; m_playStyleTagsJson = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string ActivityTagsJson
		{
			get { return m_activityTagsJson; }
			set { Dirty = true; m_activityTagsJson = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string LookingForTagsJson
		{
			get { return m_lookingForTagsJson; }
			set { Dirty = true; m_lookingForTagsJson = value; }
		}

		[DataElement(AllowDbNull = true)]
		public string AvailabilityJson
		{
			get { return m_availabilityJson; }
			set { Dirty = true; m_availabilityJson = value; }
		}

		[DataElement(AllowDbNull = false)]
		public DateTime UpdatedAt
		{
			get { return m_updatedAt; }
			set { Dirty = true; m_updatedAt = value; }
		}
	}
}
