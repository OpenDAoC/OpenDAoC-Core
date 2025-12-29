using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Tracks first-time mob kills for characters to award bonuses
	/// Provides persistent storage to survive server restarts
	/// </summary>
	[DataTable(TableName = "CharacterXMobKill")]
	public class DbCharacterXMobKill : DataObject
	{
		private string m_characterID;
		private string m_mobName;
		private DateTime m_killDate;

		public DbCharacterXMobKill()
		{
			m_characterID = string.Empty;
			m_mobName = string.Empty;
			m_killDate = DateTime.UtcNow;
		}

		/// <summary>
		/// The character's internal ID (DOLCharacters_ID)
		/// </summary>
		[DataElement(AllowDbNull = false, Varchar = 100, Index = true)]
		public string CharacterID
		{
			get { return m_characterID; }
			set
			{
				Dirty = true;
				m_characterID = value;
			}
		}

		/// <summary>
		/// The exact name of the mob that was killed
		/// Case-sensitive to match mob name exactly
		/// </summary>
		[DataElement(AllowDbNull = false, Varchar = 255, Index = true)]
		public string MobName
		{
			get { return m_mobName; }
			set
			{
				Dirty = true;
				m_mobName = value;
			}
		}

		/// <summary>
		/// UTC timestamp when the mob was first killed
		/// Useful for analytics and debugging
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public DateTime KillDate
		{
			get { return m_killDate; }
			set
			{
				Dirty = true;
				m_killDate = value;
			}
		}
	}
}
