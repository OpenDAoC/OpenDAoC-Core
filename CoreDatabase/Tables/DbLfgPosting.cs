using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database table for LFG (Looking For Group) postings
	/// </summary>
	[DataTable(TableName = "lfg_posting")]
	public class DbLfgPosting : DataObject
	{
		private string m_postingId;
		private string m_creatorCharacterId;
		private string m_creatorName;
		private int m_activityType;
		private int m_groupSize;
		private int m_GroupType;
		private int m_timeType;
		private string m_objective;
		private string m_neededRoles;
		private int  m_minLevel;
		private int  m_maxLevel;
		private bool m_autosplitCoins;
		private bool m_autosplitLoot;
		private DateTime m_createdAt;
		private DateTime m_expiresAt;
		private DateTime m_startTime;
		private int m_realm;
		private bool m_hasRefreshed;
		private string m_groupMemberIds;
		private string m_PromoteMessage;
		private string m_ExternalCode;
		private string m_GroupingMode;

        /// <summary>
        /// Create a new LFG posting
        /// </summary>
        public DbLfgPosting()
		{
			m_createdAt = DateTime.Now;
			m_autosplitCoins = true;
			m_autosplitLoot = true;
			m_hasRefreshed = false;
			m_PromoteMessage = string.Empty;
			m_ExternalCode = GenerateExternalCode();
			m_GroupingMode = "roles";
		}

		private string GenerateExternalCode()
		{
			var random = new Random();
			return random.Next(10000, 99999).ToString();
		}
		 
		/// <summary>
		/// Character ID of the posting creator
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public string CreatorCharacterId
		{
			get { return m_creatorCharacterId; }
			set { Dirty = true; m_creatorCharacterId = value; }
		}

		[DataElement(AllowDbNull = false, Index = true, Varchar = 5)]
		public string ExternalCode
		{
			get { return m_ExternalCode; }
			set { Dirty = true; m_ExternalCode = value; }
		}

		/// <summary>
		/// Name of the posting creator (cached for display)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public string CreatorName
		{
			get { return m_creatorName; }
			set { Dirty = true; m_creatorName = value; }
		}

		/// <summary>
		/// Activity type (enum stored as int)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int ActivityType
		{
			get { return m_activityType; }
			set { Dirty = true; m_activityType = value; }
		}

        [DataElement(AllowDbNull = false)]
		public int GroupType
		{
			get { return m_GroupType; }
			set { Dirty = true; m_GroupType = value; }
		}

		/// <summary>
		/// How players join this posting: roles, open-approval, or open.
		/// </summary>
		[DataElement(AllowDbNull = true, Varchar = 20)]
		public string GroupingMode
		{
			get { return m_GroupingMode; }
			set { Dirty = true; m_GroupingMode = value; }
		}

		/// <summary>
		/// Time type - Live or Scheduled (enum stored as int)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int TimeType
		{
			get { return m_timeType; }
			set { Dirty = true; m_timeType = value; }
		}
        

		/// <summary>
		/// Objective/description of the posting
		/// </summary>
		[DataElement(AllowDbNull = true, Varchar = 100)]
		public string Objective
		{
			get { return m_objective; }
			set { Dirty = true; m_objective = value; }
		}
		 

		/// <summary>
		/// Minimum level requirement
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public int MinLevel
		{
			get { return m_minLevel; }
			set { Dirty = true; m_minLevel = value; }
		}

		/// <summary>
		/// Maximum level requirement
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public int MaxLevel
		{
			get { return m_maxLevel; }
			set { Dirty = true; m_maxLevel = value; }
		}

		/// <summary>
		/// Whether coins should be auto-split
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool AutosplitCoins
		{
			get { return m_autosplitCoins; }
			set { Dirty = true; m_autosplitCoins = value; }
		}

		/// <summary>
		/// Whether loot should be auto-split
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool AutosplitLoot
		{
			get { return m_autosplitLoot; }
			set { Dirty = true; m_autosplitLoot = value; }
		}

		/// <summary>
		/// When the posting was created
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public DateTime CreatedAt
		{
			get { return m_createdAt; }
			set { Dirty = true; m_createdAt = value; }
		}

		/// <summary>
		/// When the posting expires
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public DateTime ExpiresAt
		{
			get { return m_expiresAt; }
			set { Dirty = true; m_expiresAt = value; }
		}

		/// <summary>
		/// When the activity is scheduled to start
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public DateTime StartTime
		{
			get { return m_startTime; }
			set { Dirty = true; m_startTime = value; }
		}

		/// <summary>
		/// Realm of the posting
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public int Realm
		{
			get { return m_realm; }
			set { Dirty = true; m_realm = value; }
		}

		/// <summary>
		/// Whether the posting has been refreshed
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool HasRefreshed
		{
			get { return m_hasRefreshed; }
			set { Dirty = true; m_hasRefreshed = value; }
        }
        private string m_creatorAccountName;
        private int m_creatorClass;
        private int m_creatorLevel;

        // Account that created the posting. Always set for planner groups (and required for
        // typed-in leaders, which have no character row); older postings may leave it empty.
        [DataElement(AllowDbNull = true, Varchar = 255, Index = true)]
        public string CreatorAccountName
        {
            get => m_creatorAccountName;
            set { Dirty = true; m_creatorAccountName = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int CreatorClass
        {
            get => m_creatorClass;
            set { Dirty = true; m_creatorClass = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int CreatorLevel
        {
            get => m_creatorLevel;
            set { Dirty = true; m_creatorLevel = value; }
        }

        private DateTime m_endTime;
        private string m_notes;
        private string m_discordName;

        // Planned finish; DateTime.MinValue when the leader gave none.
        [DataElement(AllowDbNull = true)]
        public DateTime EndTime
        {
            get => m_endTime;
            set { Dirty = true; m_endTime = value; }
        }

        // Longer free text from the leader, e.g. the setup they are looking for.
        [DataElement(AllowDbNull = true)]
        public string Notes
        {
            get => m_notes;
            set { Dirty = true; m_notes = value; }
        }

        // Discord username the leader chose to share so players can contact them.
        [DataElement(AllowDbNull = true, Varchar = 40)]
        public string DiscordName
        {
            get => m_discordName;
            set { Dirty = true; m_discordName = value; }
        }

        private int m_visibility;
        private string m_visibilityGuildId;

        // LfgVisibility flags: 0 = everyone, otherwise only friends / guild / alliance may see and apply.
        [DataElement(AllowDbNull = false)]
        public int Visibility
        {
            get => m_visibility;
            set { Dirty = true; m_visibility = value; }
        }

        // Leader's guild when the posting was made; the alliance is looked up live from it.
        [DataElement(AllowDbNull = true, Varchar = 255)]
        public string VisibilityGuildId
        {
            get => m_visibilityGuildId;
            set { Dirty = true; m_visibilityGuildId = value; }
        }

        [DataElement(AllowDbNull = false)]
        public string PromoteMessage
        {
            get { return m_PromoteMessage; }
			set { Dirty = true; m_PromoteMessage = value ?? string.Empty; }
        }


        /// <summary>
        /// Join requests for this posting
        /// </summary>
        [Relation(LocalField = "lfg_posting_ID", RemoteField = "PostingId", AutoLoad = true, AutoDelete = true)]
	public DbLfgJoinRequest[] JoinRequests;

	/// <summary>
	/// Posting roles defining what classes are needed
	/// </summary>
	[Relation(LocalField = "lfg_posting_ID", RemoteField = "PostingId", AutoLoad = true, AutoDelete = true)]
	public DbLfgPostingRole[] PostingRoles;
}
}

