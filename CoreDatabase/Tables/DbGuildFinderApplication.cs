using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	[DataTable(TableName = "guild_finder_application")]
	public class DbGuildFinderApplication : DataObject
	{
		private string m_guildId;
		private string m_characterId;
		private string m_characterName;
		private string m_accountName;
		private string m_note;
		private DateTime m_createdAt;
		private DateTime m_acceptedAt;
		private DateTime m_declinedAt;

		[DataElement(AllowDbNull = false, Index = true)]
		public string GuildId
		{
			get { return m_guildId; }
			set { Dirty = true; m_guildId = value; }
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public string CharacterId
		{
			get { return m_characterId; }
			set { Dirty = true; m_characterId = value; }
		}

		[DataElement(AllowDbNull = false)]
		public string CharacterName
		{
			get { return m_characterName; }
			set { Dirty = true; m_characterName = value; }
		}

		[DataElement(AllowDbNull = false, Index = true)]
		public string AccountName
		{
			get { return m_accountName; }
			set { Dirty = true; m_accountName = value; }
		}

		[DataElement(AllowDbNull = true, Varchar = 240)]
		public string Note
		{
			get { return m_note; }
			set { Dirty = true; m_note = value; }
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
