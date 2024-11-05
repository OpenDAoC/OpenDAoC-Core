using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Table that holds the different characters that gives permissions to unlock teleport locations.
	/// </summary>
	[DataTable(TableName = "DOLCharactersXUnlockTeleport")]
	public class DbCoreCharacterXUnlockTeleport : DataObject
	{
		//important data
		private String m_dOLCharactersXUnlockTeleportID;
		private string m_unlockTeleportName;
		private string m_dOLCharactersObjectId;
		private DateTime m_lastModifiedTime;
        
		public DbCoreCharacterXUnlockTeleport()
		{
			m_lastModifiedTime = DateTime.Now;
		}
        
        [DataElement(AllowDbNull = false)]
        public string Type
        {
            get;
            set;
        }
        
		/// <summary>
		/// DOLCharacters Table ObjectId Reference
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
		public string DOLCharactersObjectId
		{
			get { return m_dOLCharactersObjectId; }
			set
			{
				Dirty = true;
				m_dOLCharactersObjectId = value;
			}
		}

		/// <summary>
		/// DOLCharacters Table Teleport Reference
		/// </summary>
		[DataElement(AllowDbNull = false, Index = false, Varchar = 0)]
		public string UnlockedTeleportName
		{
			get { return m_unlockTeleportName; }
			set
			{
				Dirty = true;
                m_unlockTeleportName = value;
			}
		}

		/// <summary>
		/// Primary Key Auto Increment.
		/// </summary>
		[PrimaryKey(AutoIncrement = true)]
		public String DOLCharactersXUnlockTeleport_ID
		{
			get { return m_dOLCharactersXUnlockTeleportID; }
			set
			{
				Dirty = true;
                m_dOLCharactersXUnlockTeleportID = value;
			}
		}

		/// <summary>
		/// Gets or sets the the time this mapping was created.
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public DateTime LastModifiedTime
		{
			get { return m_lastModifiedTime; }
			set 
			{
				Dirty = true;
				m_lastModifiedTime = value;
			}
		}
	}
}