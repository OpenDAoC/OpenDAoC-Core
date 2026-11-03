using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Account table
	/// </summary>
	[DataTable(TableName="Account")]
	public class DbAccount : DataObject
	{
		private string m_name;
		private string m_password;
		private DateTime m_creationDate;
		private DateTime m_lastLogin;
		private int m_realm;
		private uint m_plvl;
		private int m_state;
		private String m_mail;
		private string m_lastLoginIP;
		private string m_language;
		private string m_lastClientVersion;
		private bool m_isMuted;
		private String m_notes;
		private bool m_isWarned;
		private bool m_isTester;
		private int m_charactersTraded;
		private int m_soloCharactersTraded;
		private string m_discordID;
		private int m_realm_timer_realm; // [BT]
		private DateTime m_realm_timer_last_combat; // [BT]
		private DateTime m_lastDisconnected;
		private byte m_ActiveSpecId;
		private string m_accessToken;
		private string m_displayName;
		private string m_friendStatusText;
		private DateTime m_friendStatusUpdatedAt;
		private bool m_friendPrivacyMode;
		private bool m_tipsVeteran;
		private bool m_hideTips;
		private bool m_hideBtuiMenu;
		private bool m_hideGameEffectIcons;
		private bool m_hideScoutReportWindow;

        // Lock for thread-safe access to achievement and badge arrays.
        private readonly Lock m_achievementsLock = new();
		
		/// <summary>
		/// Create account row in DB
		/// </summary>
		public DbAccount()
		{
			m_name = null;
			m_password = null;
			m_creationDate = DateTime.Now;
			m_plvl = 1;
			m_realm = 0;
			m_isMuted = false;
			m_isTester = false;
		}

		/// <summary>
		/// The name of the account (login)
		/// </summary>
		[PrimaryKey]
		public string Name
		{
			get
			{
				return m_name;
			}
			set
			{
				Dirty = true;
				m_name = value;
			}
		}

		/// <summary>
		/// The password of this account encode in MD5 or clear when start with ##
		/// </summary>
		[DataElement(AllowDbNull=false)]
		public string Password
		{
			get
			{
				return m_password;
			}
			set
			{
				Dirty = true;
				m_password = value;
			}
		}

		/// <summary>
		/// The date of creation of this account
		/// </summary>
		[DataElement(AllowDbNull=false)]
		public DateTime CreationDate
		{
			get
			{
				return m_creationDate;
			}
			set
			{
				m_creationDate = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// The date of last login of this account
		/// </summary>
		[DataElement(AllowDbNull=true)]
		public DateTime LastLogin
		{
			get
			{
				return m_lastLogin;
			}
			set
			{
				Dirty = true;
				m_lastLogin = value;
			}
		}

		/// <summary>
		/// The realm of this account
		/// </summary>
		[DataElement(AllowDbNull=false)]
		public int Realm
		{
			get
			{
				return m_realm;
			}
			set
			{
				Dirty = true;
				m_realm = value;
			}
		}

		/// <summary>
		/// The private level of this account (admin=3, GM=2 or player=1)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public uint PrivLevel
		{
			get
			{
				return m_plvl;
			}
			set
			{
				m_plvl = value;
				Dirty = true;
			}
		}
		
		/// <summary>
		/// Status of this account
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Status {
			get { return m_state; }
			set { Dirty = true; m_state = value; }
		}

		/// <summary>
		/// The mail of this account
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string Mail {
			get { return m_mail; }
			set { Dirty = true; m_mail = value; }
		}

		/// <summary>
		/// The last IP logged onto this account
		/// </summary>
		[DataElement(AllowDbNull = true, Index = true)]
		public string LastLoginIP
		{
			get { return m_lastLoginIP; }
			set { m_lastLoginIP = value; }
		}

		/// <summary>
		/// The last Client Version used
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string LastClientVersion
		{
			get { return m_lastClientVersion; }
			set { m_lastClientVersion = value; }
		}

		/// <summary>
		/// The player language
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string Language
		{
			get { return m_language; }
			set { Dirty = true; m_language = value.ToUpper(); }
		}

		/// <summary>
		/// Is this account muted from public channels?
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsMuted
		{
			get { return m_isMuted; }
			set { Dirty = true; m_isMuted = value; }
		}
		
		/// <summary>
		/// Is this account warned
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsWarned
		{
			get { return m_isWarned; }
			set { Dirty = true; m_isWarned = value; }
		}
		
		/// <summary>
		/// Account notes
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string Notes {
			get { return m_notes; }
			set { Dirty = true; m_notes = value; }
		}
		
		/// <summary>
		/// Is this account allowed to connect to PTR
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsTester
		{
			get { return m_isTester; }
			set { Dirty = true; m_isTester = value; }
		}

		/// <summary>
		/// Number of characters turned in for the challenge titles
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CharactersTraded
		{
			get { return m_charactersTraded; }
			set { Dirty = true; m_charactersTraded = value; }
		}
		
		/// <summary>
		/// Number of characters turned in for the challenge titles
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int SoloCharactersTraded
		{
			get { return m_soloCharactersTraded; }
			set { Dirty = true; m_soloCharactersTraded = value; }
		}
		
		/// <summary>
		/// Gets the account DiscordID
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string DiscordID
		{
			get { return m_discordID; }
			set { m_discordID = value; }
		}

		/// <summary>
		/// The realm timer current realm of this account
		/// </summary>
		[DataElement(AllowDbNull=false)]
		public int Realm_Timer_Realm
		{
			get
			{
				return m_realm_timer_realm;
			}
			set
			{
				Dirty = true;
				m_realm_timer_realm = value;
			}
		}

		/// <summary>
		/// The date time of the last pvp combat of this account
		/// </summary>
		[DataElement(AllowDbNull=true)]
		public DateTime Realm_Timer_Last_Combat
		{
			get
			{
				return m_realm_timer_last_combat;
			}
			set
			{
				Dirty = true;
				m_realm_timer_last_combat = value;
			}
		}

		/// <summary>
		/// The date time of the last disconnection
		/// </summary>
		[DataElement(AllowDbNull=true)]
		public DateTime LastDisconnected
		{
			get
			{
				return m_lastDisconnected;
			}
			set
			{
				Dirty = true;
				m_lastDisconnected = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public byte ActiveSpecId
        {
            get
            {
                return m_ActiveSpecId;
            }
            set
            {
                Dirty = true;
                m_ActiveSpecId = value;
            }
        }

		/// <summary>
		/// JWT Access Token for auto-login
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string AccessToken
		{
			get { return m_accessToken; }
			set { Dirty = true; m_accessToken = value; }
		}

		/// <summary>
		/// Account display name shown in launcher friend lists.
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string DisplayName
		{
			get { return m_displayName; }
			set { Dirty = true; m_displayName = value; }
		}


		[DataElement(AllowDbNull = true)]
		public string FriendStatusText
		{
			get { return m_friendStatusText; }
			set { Dirty = true; m_friendStatusText = value; }
		}

		[DataElement(AllowDbNull = true)]
		public DateTime FriendStatusUpdatedAt
		{
			get { return m_friendStatusUpdatedAt; }
			set { Dirty = true; m_friendStatusUpdatedAt = value; }
		}

		[DataElement(AllowDbNull = false)]
		public bool FriendPrivacyMode
		{
			get { return m_friendPrivacyMode; }
			set { Dirty = true; m_friendPrivacyMode = value; }
		}

		/// <summary>
		/// Whether tips are tailored for veteran DAoC players (true) or new players (false)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool TipsVeteran
		{
			get { return m_tipsVeteran; }
			set { Dirty = true; m_tipsVeteran = value; }
		}

		/// <summary>
		/// Whether in-game tips are hidden for this account.
		/// Stored inverted so the SQL column's forced DEFAULT 0 means tips are shown.
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool HideTips
		{
			get { return m_hideTips; }
			set { Dirty = true; m_hideTips = value; }
		}

		/// <summary>
		/// Whether the Blackthorn UI menu is hidden on login for this account.
		/// Stored inverted so the SQL column's forced DEFAULT 0 means the menu is shown.
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool HideBtuiMenu
		{
			get { return m_hideBtuiMenu; }
			set { Dirty = true; m_hideBtuiMenu = value; }
		}

		/// <summary>
		/// Whether game effect (buff/debuff) icons are suppressed on the game client for this account.
		/// DEFAULT 0 means icons are shown.
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool HideGameEffectIcons
		{
			get { return m_hideGameEffectIcons; }
			set { Dirty = true; m_hideGameEffectIcons = value; }
		}

		/// <summary>
		/// Whether the scouting report window stays closed when new intel arrives for this account.
		/// Stored inverted so the SQL column's forced DEFAULT 0 means the window opens automatically.
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool HideScoutReportWindow
		{
			get { return m_hideScoutReportWindow; }
			set { Dirty = true; m_hideScoutReportWindow = value; }
		}

[Relation(LocalField = "Name", RemoteField = "AccountName", AutoLoad = true, AutoDelete = true)]
        public DbCoreCharacter[] Characters;

        /// <summary>
        /// List of bans on this account
        /// </summary>
        [Relation(LocalField = "Name", RemoteField = "Account", AutoLoad = true, AutoDelete = true)]
        public DbBans[] BannedAccount;
		
        /// <summary>
        /// List of Custom Params for this account
        /// </summary>
        [Relation(LocalField = "Name", RemoteField = "Name", AutoLoad = true, AutoDelete = true)]
        public DbAccountXCustomParam[] CustomParams;

        [Relation(LocalField = "Account_ID", RemoteField = "AccountId", AutoLoad = true, AutoDelete = true)]
        public DbAchievement[] Achievements;

        [Relation(LocalField = "Name", RemoteField = "AccountName", AutoLoad = true, AutoDelete = true)]
        public DbBadgeXAccount[] Badges;

        [Relation(LocalField = "Name", RemoteField = "AccountName", AutoLoad = true, AutoDelete = true)]
        public DbFriend[] Friends;

        [Relation(LocalField = "Name", RemoteField = "FromAccountName", AutoLoad = true, AutoDelete = true)]
        public DbFriendRequest[] OutgoingFriendRequests;

        [Relation(LocalField = "Name", RemoteField = "ToAccountName", AutoLoad = true, AutoDelete = true)]
        public DbFriendRequest[] IncomingFriendRequests;

        [Relation(LocalField = "Name", RemoteField = "AccountName", AutoLoad = true, AutoDelete = true)]
        public DbFriendActivity[] FriendActivities;

		public DbAchievement[] GetAchievementsSnapshot()
		{
			lock (m_achievementsLock)
			{
				if (Achievements == null)
					return Array.Empty<DbAchievement>();

				return Achievements.Where(a => a != null).ToArray();
			}
		}

		public DbAchievement FindAchievement(Func<DbAchievement, bool> predicate)
		{
			lock (m_achievementsLock)
			{
				if (Achievements == null)
					return null;

				return Achievements.Where(a => a != null).FirstOrDefault(predicate);
			}
		}

		public bool AnyAchievement(Func<DbAchievement, bool> predicate)
		{
			lock (m_achievementsLock)
			{
				if (Achievements == null)
					return false;

				return Achievements.Where(a => a != null).Any(predicate);
			}
		}

		public DbBadgeXAccount[] GetBadgesSnapshot()
		{
			lock (m_achievementsLock)
			{
				if (Badges == null)
					return Array.Empty<DbBadgeXAccount>();

				return Badges.Where(b => b != null).ToArray();
			}
		}

		public DbAchievement FindOrCreateAchievement(string accountId, int realm, string achievementName, int initialCount = 0)
		{
			lock (m_achievementsLock)
			{
				return FindOrCreateAchievementNoLock(accountId, realm, achievementName, initialCount);
			}
		}

		public (int PreviousCount, int NewCount, IReadOnlyDictionary<string, int> ProgressByName) AddAchievementProgressAndSnapshot(
			string accountId,
			int realm,
			string achievementName,
			int count)
		{
			lock (m_achievementsLock)
			{
				DbAchievement achievement = FindOrCreateAchievementNoLock(accountId, realm, achievementName);
				int previousCount = achievement.Count;
				achievement.Count = previousCount + count;

				return (
					previousCount,
					achievement.Count,
					BuildAchievementProgressSnapshotNoLock(accountId, realm));
			}
		}

		public void SetAchievementCount(string accountId, int realm, string achievementName, int value)
		{
			lock (m_achievementsLock)
			{
				DbAchievement achievement = FindOrCreateAchievementNoLock(accountId, realm, achievementName);
				achievement.Count = value;
			}
		}

		public int GetAchievementProgress(string accountId, int realm, string achievementName)
		{
			lock (m_achievementsLock)
			{
				DbAchievement achievement = FindAchievementNoLock(accountId, realm, achievementName);
				return achievement?.Count ?? 0;
			}
		}

		public void AddAchievementToArray(DbAchievement achievement)
		{
			if (achievement == null)
				return;

			lock (m_achievementsLock)
			{
				if (Achievements == null)
				{
					Achievements = new DbAchievement[1] { achievement };
				}
				else
				{
					if (Achievements.Any(a => a != null &&
						a.AccountId == achievement.AccountId &&
						a.Realm == achievement.Realm &&
						a.AchievementName == achievement.AchievementName))
						return;

					var newArray = new DbAchievement[Achievements.Length + 1];
					Array.Copy(Achievements, newArray, Achievements.Length);
					newArray[Achievements.Length] = achievement;
					Achievements = newArray;
				}
			}
		}

		public void AddBadgeToArray(DbBadgeXAccount badge)
		{
			if (badge == null)
				return;

			lock (m_achievementsLock)
			{
				if (Badges == null)
				{
					Badges = new DbBadgeXAccount[1] { badge };
				}
				else
				{
					if (Badges.Any(b => b != null &&
						b.AccountName == badge.AccountName &&
						b.BadgeKey == badge.BadgeKey))
						return;

					var newArray = new DbBadgeXAccount[Badges.Length + 1];
					Array.Copy(Badges, newArray, Badges.Length);
					newArray[Badges.Length] = badge;
					Badges = newArray;
				}
			}
		}

		private DbAchievement FindAchievementNoLock(string accountId, int realm, string achievementName)
		{
			if (Achievements == null)
				return null;

			for (int i = 0; i < Achievements.Length; i++)
			{
				DbAchievement achievement = Achievements[i];
				if (achievement != null &&
					achievement.AccountId == accountId &&
					achievement.Realm == realm &&
					achievement.AchievementName == achievementName)
					return achievement;
			}

			return null;
		}

		private DbAchievement FindOrCreateAchievementNoLock(string accountId, int realm, string achievementName, int initialCount = 0)
		{
			DbAchievement achievement = FindAchievementNoLock(accountId, realm, achievementName);
			if (achievement != null)
				return achievement;

			achievement = new DbAchievement
			{
				AccountId = accountId,
				AchievementName = achievementName,
				Realm = realm,
				Count = initialCount
			};

			if (Achievements == null)
				Achievements = new DbAchievement[1] { achievement };
			else
			{
				var newArray = new DbAchievement[Achievements.Length + 1];
				Array.Copy(Achievements, newArray, Achievements.Length);
				newArray[Achievements.Length] = achievement;
				Achievements = newArray;
			}

			return achievement;
		}

		private IReadOnlyDictionary<string, int> BuildAchievementProgressSnapshotNoLock(string accountId, int realm)
		{
			var progressByName = new Dictionary<string, int>(StringComparer.Ordinal);
			if (Achievements == null)
				return progressByName;

			for (int i = 0; i < Achievements.Length; i++)
			{
				DbAchievement achievement = Achievements[i];
				if (achievement == null ||
					achievement.AccountId != accountId ||
					achievement.Realm != realm ||
					achievement.AchievementName == null)
					continue;

				progressByName.TryGetValue(achievement.AchievementName, out int currentCount);
				progressByName[achievement.AchievementName] = currentCount + achievement.Count;
			}

			return progressByName;
		}
    }
}
