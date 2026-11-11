using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database table for LFG join requests
	/// </summary>
	[DataTable(TableName = "lfg_join_request")]
	public class DbLfgJoinRequest : DataObject
	{
		private string m_id;
		private string m_postingId;
		private string m_characterId;
		private string m_characterName;
		private string m_accountName;
        private DateTime m_acceptedAt;
		private DateTime m_rejectedAt;
		private DateTime m_createdAt;
		private string m_postingRoleId;

		/// <summary>
		/// Create a new join request entry
		/// </summary>
		public DbLfgJoinRequest()
		{ 
		} 

		/// <summary>
		/// The LFG posting this request is for
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public string PostingId
		{
			get { return m_postingId; }
			set { Dirty = true; m_postingId = value; }
		}

		/// <summary>
		/// Character ID of the requesting player
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public string CharacterId
		{
			get { return m_characterId; }
			set { Dirty = true; m_characterId = value; }
		}

		/// <summary>
		/// Name of the requesting player (cached for display)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public string CharacterName
		{
			get { return m_characterName; }
			set { Dirty = true; m_characterName = value; }
		}
        [DataElement(AllowDbNull = false)]
        public string AccountName
        {
            get { return m_accountName; }
            set { Dirty = true; m_accountName = value; }
        }
        /// <summary>
        /// When the request was accepted
        /// </summary>
        [DataElement(AllowDbNull = false)]
		public DateTime AcceptedAt
		{
			get { return m_acceptedAt; }
			set { Dirty = true; m_acceptedAt = value; }
		}

		/// <summary>
		/// When the request was rejected (null if not rejected)
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public DateTime RejectedAt
		{
			get { return m_rejectedAt; }
			set { Dirty = true; m_rejectedAt = value; }
        }
        /// <summary>
        /// When the request was rejected (null if not rejected)
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public DateTime CreatedAt
        {
            get { return m_createdAt; }
            set { Dirty = true; m_createdAt = value; }
        }


        /// <summary>
        /// The posting role this player has been assigned to
        /// </summary>
        [DataElement(AllowDbNull = true, Index = true)]
		public string PostingRoleId
		{
			get { return m_postingRoleId; }
			set { Dirty = true; m_postingRoleId = value; }
		}


        private string m_discordUserId;

        // Discord-only requests do not claim a game account or character.
        [DataElement(AllowDbNull = true, Varchar = 20, Index = true)]
        public string DiscordUserId
        {
            get => m_discordUserId;
            set { Dirty = true; m_discordUserId = value; }
        }

        private int m_classId;
        private int m_level;

        // Typed class/level for applicants who did not pick one of their characters.
        [DataElement(AllowDbNull = false)]
        public int ClassId
        {
            get => m_classId;
            set { Dirty = true; m_classId = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int Level
        {
            get => m_level;
            set { Dirty = true; m_level = value; }
        }

        public bool IsAccepted => AcceptedAt != default(DateTime);
        public bool IsRejected => RejectedAt != default(DateTime);
		public bool IsPending => !IsAccepted && !IsRejected;

        [Relation(LocalField = "AccountName", RemoteField = "Name", AutoLoad = true, AutoDelete = false)]
        public DbAccount Account;
    }
}

