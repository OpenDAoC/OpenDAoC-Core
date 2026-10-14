using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	[DataTable(TableName = "guild_finder_listing")]
	public class DbGuildFinderListing : DataObject
	{
		private string m_guildId;
		private string m_guildName;
		private string m_leaderCharacterId;
		private string m_leaderName;
		private string m_bio;
		private string m_access;
		private string m_tags;
		private string m_rvrStyle;
		private string m_timezone;
		private string m_archetype;
		private string m_activeHoursUtc;
		private string m_activeDays;
		private DateTime m_createdAt;
		private DateTime m_updatedAt;

		[DataElement(AllowDbNull = false, Unique = true, Index = true)]
		public string GuildId
		{
			get { return m_guildId; }
			set { Dirty = true; m_guildId = value; }
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public string GuildName
		{
			get { return m_guildName; }
			set { Dirty = true; m_guildName = value; }
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public string LeaderCharacterId
		{
			get { return m_leaderCharacterId; }
			set { Dirty = true; m_leaderCharacterId = value; }
		}

		[DataElement(AllowDbNull = false)]
		public string LeaderName
		{
			get { return m_leaderName; }
			set { Dirty = true; m_leaderName = value; }
		}

		[DataElement(AllowDbNull = false, Varchar = 255)]
		public string Bio
		{
			get { return m_bio; }
			set { Dirty = true; m_bio = value; }
		}

		[DataElement(AllowDbNull = false, Varchar = 16)]
		public string Access
		{
			get { return m_access; }
			set { Dirty = true; m_access = value; }
		}

		[DataElement(AllowDbNull = true, Varchar = 200)]
		public string Tags
		{
			get { return m_tags; }
			set { Dirty = true; m_tags = value; }
		}

		[DataElement(AllowDbNull = true, Varchar = 16)]
		public string RvrStyle
		{
			get { return m_rvrStyle; }
			set { Dirty = true; m_rvrStyle = value; }
		}

		[DataElement(AllowDbNull = true, Varchar = 8)]
		public string Timezone
		{
			get { return m_timezone; }
			set { Dirty = true; m_timezone = value; }
		}

		[DataElement(AllowDbNull = true, Varchar = 16)]
		public string Archetype
		{
			get { return m_archetype; }
			set { Dirty = true; m_archetype = value; }
		}

		/// <summary>Comma separated UTC hours of the day (0-23) the guild is active, e.g. "18,19,20".</summary>
		[DataElement(AllowDbNull = true, Varchar = 80)]
		public string ActiveHoursUtc
		{
			get { return m_activeHoursUtc; }
			set { Dirty = true; m_activeHoursUtc = value; }
		}

		/// <summary>Comma separated list of Weekdays and/or Weekends.</summary>
		[DataElement(AllowDbNull = true, Varchar = 24)]
		public string ActiveDays
		{
			get { return m_activeDays; }
			set { Dirty = true; m_activeDays = value; }
		}

		[DataElement(AllowDbNull = false)]
		public DateTime CreatedAt
		{
			get { return m_createdAt; }
			set { Dirty = true; m_createdAt = value; }
		}

		[DataElement(AllowDbNull = false)]
		public DateTime UpdatedAt
		{
			get { return m_updatedAt; }
			set { Dirty = true; m_updatedAt = value; }
		}
	}
}
