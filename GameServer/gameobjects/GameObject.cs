using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.Language;
using System.Threading.Tasks;
using DOL.GS.Keeps;
using System.Diagnostics;
using Blackthorn.GS;
using System.IO;

namespace DOL.GS
{
	/// <summary>
	/// This class holds all information that
	/// EVERY object in the game world needs!
	/// </summary>
	public abstract class GameObject : Point3D
	{
		/// <summary>
		/// Defines a logger for this class.
		/// </summary>
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

		#region State/Random/Type

		/// <summary>
		/// Holds the current state of the object
		/// </summary>
		public enum eObjectState : byte
		{
			/// <summary>
			/// Active, visibly in world
			/// </summary>
			Active,
			/// <summary>
			/// Inactive, currently being moved or stuff
			/// </summary>
			Inactive,
			/// <summary>
			/// Deleted, waiting to be cleaned up
			/// </summary>
			Deleted
		}

		/// <summary>
		/// The Object's state! This is needed because
		/// when we remove an object it isn't instantly
		/// deleted but the state is merely set to "Deleted"
		/// This prevents the object from vanishing when
		/// there still might be enumerations running over it.
		/// A timer will collect the deleted objects and free
		/// them at certain intervals.
		/// </summary>
		protected volatile eObjectState m_ObjectState;

		/// <summary>
		/// Returns the current state of the object.
		/// Object's with state "Deleted" should not be used!
		/// </summary>
		public virtual eObjectState ObjectState
		{
			get { return m_ObjectState; }
			set { m_ObjectState = value; }
		}

		public abstract eGameObjectType GameObjectType { get; }

		#endregion

		#region Position

		private ushort _rawHeading;

		public virtual string OwnerID { get; set; }
		public virtual eRealm Realm { get; set; }
		public virtual Region CurrentRegion { get; set; }
		public virtual ushort CurrentRegionID
		{
			get => CurrentRegion == null ? (ushort) 0 : CurrentRegion.ID;
			set => CurrentRegion = WorldMgr.GetRegion(value);
		}
		public Zone CurrentZone => CurrentRegion?.GetZone(X, Y);
		public SubZoneObject SubZoneObject { get; set; } // Used for subzone management.
		public virtual ushort Heading
		{
			get => (ushort) (_rawHeading & 0xFFF);
			set => _rawHeading = value;
		}
		public ushort RawHeading => _rawHeading; // Includes extra bits that clients send.

		/// <summary>
		/// Returns the angle towards a target spot in degrees, clockwise
		/// </summary>
		/// <param name="tx">target x</param>
		/// <param name="ty">target y</param>
		/// <returns>the angle towards the spot</returns>
		public float GetAngle( IPoint2D point )
		{
			float headingDifference = GetHeading(point) - Heading;

			if (headingDifference < 0)
				headingDifference += 4096.0f;

			return headingDifference * 360.0f / 4096.0f;
		}

        /// <summary>
        /// Get distance to a point
        /// </summary>
        /// <param name="point">Target point</param>
        /// <returns>Distance or int.MaxValue if distance cannot be calculated</returns>
        public override int GetDistanceTo( IPoint3D point )
        {
            if (point is not GameObject obj || (obj.ObjectState == eObjectState.Active && CurrentRegionID == obj.CurrentRegionID))
                return base.GetDistanceTo(point);
            else
                return int.MaxValue;
        }

        /// <summary>
        /// Get distance to a point (with z-axis adjustment)
        /// </summary>
        /// <param name="point">Target point</param>
        /// <param name="zfactor">Z-axis factor - use values between 0 and 1 to decrease the influence of Z-axis</param>
        /// <returns>Adjusted distance or int.MaxValue if distance cannot be calculated</returns>
        public override int GetDistanceTo( IPoint3D point, double zfactor )
        {
            if (point is not GameObject obj || (obj.ObjectState == eObjectState.Active && CurrentRegionID == obj.CurrentRegionID))
                return base.GetDistanceTo(point);
            else
                return int.MaxValue;
        }

		/// <summary>
		/// Checks if an object is within a given radius, optionally ignoring z values
		/// </summary>
		/// <param name="obj">Target object</param>
		/// <param name="radius">Radius</param>
		/// <param name="ignoreZ">Ignore Z values</param>
		/// <returns>False if the object is null, in a different region, or outside the radius; otherwise true</returns>
		public virtual bool IsWithinRadius(GameObject obj, int radius)
		{
			if (obj == null)
				return false;

			if (this.CurrentRegionID != obj.CurrentRegionID)
				return false;

			return base.IsWithinRadius(obj, radius, false);
		}

		public virtual bool IsObjectInFront(GameObject target, double heading, int alwaysTrueRange = 32)
		{
			if (target == null)
				return false;

			float angle = GetAngle(target);

			if (angle >= 360 - heading / 2 || angle < heading / 2)
				return true;

			// If the target is closer than 32 units, it is considered always in view.
			// Tested and works this way for normal evade, parry, block (in 1.69).
			return IsWithinRadius(target, alwaysTrueRange);
		}

		/// <summary>
		/// Checks if object is underwater
		/// </summary>
		public virtual bool IsUnderwater => CurrentZone?.IsUnderwater(X, Y, Z) == true;

		/// <summary>
		/// Holds all areas this object is currently within
		/// </summary>
		public virtual List<IArea> CurrentAreas
		{
			//get => CurrentZone?.GetAreasOfSpot(this);
			get
			{
				if (CurrentZone == null) return new List<IArea>();
				return CurrentZone.GetAreasOfSpot(this);
			}
			set { }
		}

		protected House m_currentHouse;
		/// <summary>
		/// Either the house an object is in or working on (player editing a house)
		/// </summary>
		public virtual House CurrentHouse
		{
			get { return m_currentHouse; }
			set { m_currentHouse = value; }
		}

		/// <summary>
		/// Is this object in a house
		/// </summary>
		protected bool m_inHouse;
		public virtual bool InHouse
		{
			get { return m_inHouse; }
			set { m_inHouse = value; }
		}

		/// <summary>
		/// Is this object visible to another?
		/// This does not check for stealth.
		/// </summary>
		/// <param name="checkObject"></param>
		/// <returns></returns>
		public virtual bool IsVisibleTo(GameObject checkObject)
		{
			return checkObject != null &&
				CurrentRegion == checkObject.CurrentRegion &&
				InHouse == checkObject.InHouse &&
				(!InHouse || !checkObject.InHouse || CurrentHouse == checkObject.CurrentHouse) &&
				ObjectState is eObjectState.Active;
		}

		#endregion

		#region Level/Name/Model/GetName/GetPronoun/GetExamineMessage

		/// <summary>
		/// The level of the Object
		/// </summary>
		protected byte m_level = 0; // Default to 0 to force AutoSetStats() to be called when level set

		/// <summary>
		/// The name of the Object
		/// </summary>
		protected string m_name;
		
		/// <summary>
		/// The guild name of the Object
		/// </summary>
		protected string m_guildName;

		/// <summary>
		/// The model of the Object
		/// </summary>
		protected ushort m_model;
		
		
		/// <summary>
		/// Gets or Sets the current level of the Object
		/// </summary>
		public virtual byte Level
		{
			get { return m_level; }
			set { m_level = value; }
		}

		/// <summary>
		/// Gets or Sets the effective level of the Object
		/// </summary>
		public virtual int EffectiveLevel
		{
			get { return Level; }
			set { }
		}

		/// <summary>
		/// What level is displayed to another player
		/// </summary>
		public virtual byte GetDisplayLevel(GamePlayer player)
		{
			return Level;
		}

		/// <summary>
		/// Gets or Sets the current Name of the Object
		/// </summary>
		public virtual string Name
		{
			get { return m_name; }
			set { m_name = value; }
		}

		public virtual string GuildName
		{
			get { return m_guildName; }
			set { m_guildName = value; }
		}

		/// <summary>
		/// Gets or Sets the current Model of the Object
		/// </summary>
		public virtual ushort Model
		{
			get { return m_model; }
			set { m_model = value; }
		}

        /// <summary>
        /// Whether or not the object can be attacked.
        /// </summary>
        public virtual bool IsAttackable
        {
            get
            {
                return false;
            }
        }

        public virtual bool IsAttackableDoor
        {
            get
            {
                if (this.Realm == eRealm.None)
                    return true;

                return false;
            }
        }

        protected int m_health;
        public virtual int Health
        {
            get => m_health;
            set
            {
                int maxHealth = MaxHealth;

                if (value >= maxHealth)
                    m_health = maxHealth;
                else
                    m_health = value > 0 ? value : 0;
            }
        }

        protected int m_maxHealth;
        public virtual int MaxHealth
        {
            get => m_maxHealth;
            set => m_maxHealth = value;
        }

        public virtual byte HealthPercent
        {
            get
            {
                int maxHealth = MaxHealth;
                return (byte) (maxHealth <= 0 ? 0 : Math.Clamp(Health * 100 / maxHealth, 0, 100));
            }
        }

        public virtual byte HealthPercentGroupWindow => HealthPercent;

        public virtual string GetName(int article, bool firstLetterUppercase, string lang, ITranslatableObject obj)
        {
            switch (lang)
            {
                case "EN":
                    {
                        return GetName(article, firstLetterUppercase);
                    }
                default:
                    {
                        if (obj is GameNPC)
                        {
                            var translation = (DbLanguageGameNpc)LanguageMgr.GetTranslation(lang, obj);
                            if (translation != null) return translation.Name;
                        }

						return GetName(article, firstLetterUppercase);;
                    }
            }
        }

		private const string m_vowels = "aeuio";

		/// <summary>
		/// Returns name with article for nouns
		/// </summary>
		/// <param name="article">0=definite, 1=indefinite</param>
		/// <param name="firstLetterUppercase">Forces the first letter of the returned string to be upper case</param>
		/// <returns>name of this object (includes article if needed)</returns>
		public virtual string GetName(int article, bool firstLetterUppercase)
		{
			/*
			 * http://www.camelotherald.com/more/888.shtml
			 * - All monsters names whose names begin with a vowel should now use the article 'an' instead of 'a'.
			 * 
			 * http://www.camelotherald.com/more/865.shtml
			 * - Instances where objects that began with a vowel but were prefixed by the article "a" (a orb of animation) have been corrected.
			 */

			if (Name.Length < 1)
				return string.Empty;

			// actually this should be only for Named mobs (like dragon, legion) but there is no way to find that out
			if (char.IsUpper(Name[0]) && this is GameLiving) // proper noun
			{
				return Name;
			}

			if (article == 0)
			{
				if (firstLetterUppercase)
					return LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameObject.GetName.Article1", Name);
				else
					return LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameObject.GetName.Article2", Name);
			}
			else
			{
				// if first letter is a vowel
				if (m_vowels.IndexOf(Name[0]) != -1)
				{
					if (firstLetterUppercase)
						return LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameObject.GetName.Article3", Name);
					else
						return LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameObject.GetName.Article4", Name);
				}
				else
				{
					if (firstLetterUppercase)
						return LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameObject.GetName.Article5", Name);
					else
						return LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameObject.GetName.Article6", Name);
				}
			}
		}

        public String Capitalize(bool capitalize, String text)
        {
            if (!capitalize) return text;

            string result = string.Empty;
            if (text == null || text.Length <= 0) return result;
            result = text[0].ToString().ToUpper();
            if (text.Length > 1) result += text.Substring(1);
            return result;
        }

		/// <summary>
		/// Pronoun of this object in case you need to refer it in 3rd person
		/// http://webster.commnet.edu/grammar/cases.htm
		/// </summary>
		/// <param name="firstLetterUppercase"></param>
		/// <param name="form">0=Subjective, 1=Possessive, 2=Objective</param>
		/// <returns>pronoun of this object</returns>
		public virtual string GetPronoun(int form, bool firstLetterUppercase)
		{
			switch (form)
			{
				default: // Subjective
					if (firstLetterUppercase)
						return LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameObject.GetPronoun.Pronoun1");
					else
						return LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameObject.GetPronoun.Pronoun2");
				case 1: // Possessive
					if (firstLetterUppercase)
						return LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameObject.GetPronoun.Pronoun3");
					else
						return LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameObject.GetPronoun.Pronoun4");
				case 2: // Objective
					if (firstLetterUppercase)
						return LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameObject.GetPronoun.Pronoun5");
					else
						return LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameObject.GetPronoun.Pronoun6");
			}
		}

		/// <summary>
		/// Creates an array list of examine messages to return to the player upon targeting the object
		/// </summary>
		/// <param name="player">The GamePlayer examining/targeting this object</param>
		/// <returns>Multiple translated string messages</returns>
		public virtual IList GetExamineMessages(GamePlayer player)
		{
			IList list = new ArrayList(4);
			// Message: You target [{0}].
			list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameObject.GetExamineMessages.YouTarget", GetName(0, false)));
			return list;
		}

		public virtual bool IsStealthed => false;

		#endregion

		#region IDs/Database

		/// <summary>
		/// True if this object is saved in the DB
		/// </summary>
		protected bool m_saveInDB;

		/// <summary>
		/// The objectID. This is 0 as long as the object is not added to a region
		/// </summary>
		protected ushort m_ObjectID;

		/// <summary>
		/// The internalID. This is the unique ID of the object in the DB
		/// </summary>
		protected string m_InternalID;

		/// <summary>
		/// Gets or Sets the current ObjectID of the Object
		/// This is done automatically by the Region and should
		/// not be done manually!!!
		/// </summary>
		public ushort ObjectID
		{
			get { return m_ObjectID; }
			set { m_ObjectID = value; }
		}

		/// <summary>
		/// Gets or Sets the internal ID (DB ID) of the Object
		/// </summary>
		public virtual string InternalID
		{
			get { return m_InternalID; }
			set
			{
				string oldInternalId = m_InternalID;
				m_InternalID = value;

				if (ObjectState == eObjectState.Active && oldInternalId != value)
				{
					if (this is GameNPC npc)
						NpcMgr.UpdateNPCInternalID(npc, oldInternalId, value);
				}
			}
		}

		/// <summary>
		/// Sets the state for this object on whether or not it is saved in the database
		/// </summary>
		public bool SaveInDB
		{
			get { return m_saveInDB; }
			set { m_saveInDB = value; }
		}

		/// <summary>
		/// Saves an object into the database
		/// </summary>
		public virtual void SaveIntoDatabase()
		{
		}

		/// <summary>
		/// 
		/// </summary>
		/// <param name="obj"></param>
		public virtual void LoadFromDatabase(DataObject obj)
		{
			InternalID = obj.ObjectId;
		}

		/// <summary>
		/// Deletes a character from the DB
		/// </summary>
		public virtual void DeleteFromDatabase()
		{
			GameBoat boat = BoatMgr.GetBoatByOwner(InternalID);
			if (boat != null)
				boat.DeleteFromDatabase();
		}

		#endregion

		#region Add-/Remove-/Create-/Move-

		/// <summary>
		/// Creates this object in the gameworld
		/// </summary>
		/// <param name="regionID">region target</param>
		/// <param name="x">x target</param>
		/// <param name="y">y target</param>
		/// <param name="z">z target</param>
		/// <param name="heading">heading</param>
		/// <returns>true if created successfully</returns>
		public virtual bool Create(ushort regionID, int x, int y, int z, ushort heading)
		{
			if (m_ObjectState == eObjectState.Active)
				return false;
			CurrentRegionID = regionID;
			m_x = x;
			m_y = y;
			m_z = z;
			Heading = heading;
			return AddToWorld();
		}

		/// <summary>
		/// Creates the item in the world
		/// </summary>
		/// <returns>true if object was created</returns>
		public virtual bool AddToWorld()
		{
			if (m_ObjectState == eObjectState.Active)
				return false;

			if (CurrentRegion == null)
			{
				if (log.IsWarnEnabled)
					log.Warn($"Invalid region for ({this})");

				return false;
			}

			Zone zone = CurrentRegion.GetZone(X, Y);

			if (zone == null)
			{
				if (log.IsWarnEnabled)
					log.Warn($"Couldn't find a zone for ({this})");

				return false;
			}

			if (!CurrentRegion.AddObject(this) || !zone.AddObject(this))
				return false;

			Notify(GameObjectEvent.AddToWorld, this);
			ObjectState = eObjectState.Active;
			m_spawnTick = GameLoop.GameLoopTime;


			return true;
		}

		/// <summary>
		/// Removes the item from the world
		/// </summary>
		public virtual bool RemoveFromWorld()
		{
			if (CurrentRegion == null || ObjectState != eObjectState.Active)
				return false;

			Notify(GameObjectEvent.RemoveFromWorld, this);
			ObjectState = eObjectState.Inactive;

			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
				player.Out.SendObjectRemove(this);

			if (CurrentZone != null)
				SubZoneObject?.InitiateSubZoneTransition(null, null);

			CurrentRegion.RemoveObject(this);
			ClearObjectsInRadiusCache();
			return true;
		}

		/// <summary>
		/// Move this object to a GameLocation
		/// </summary>
		/// <param name="loc"></param>
		/// <returns></returns>
		public virtual bool MoveTo(GameLocation loc)
		{
			return MoveTo(loc.RegionID, loc.X, loc.Y, loc.Z, loc.Heading);
		}

		/// <summary>
		/// Moves the item from one spot to another spot, possible even
		/// over region boundaries
		/// </summary>
		/// <param name="regionID">new regionid</param>
		/// <param name="x">new x</param>
		/// <param name="y">new y</param>
		/// <param name="z">new z</param>
		/// <param name="heading">new heading</param>
		/// <returns>true if moved</returns>
		public virtual bool MoveTo(ushort regionID, int x, int y, int z, ushort heading)
		{
			if (m_ObjectState != eObjectState.Active)
				return false;

			Region rgn = WorldMgr.GetRegion(regionID);

			if (rgn == null)
				return false;

			Zone newZone = rgn.GetZone(x, y);
			if (newZone == null)
				return false;

			Notify(GameObjectEvent.MoveTo, this, new MoveToEventArgs(regionID, x, y, z, heading));

			if (!RemoveFromWorld())
				return false;
			m_x = x;
			m_y = y;
			m_z = z;
			Heading = heading;
			CurrentRegionID = regionID;
			return AddToWorld();
		}

		/// <summary>
		/// Marks this object as deleted!
		/// </summary>
		public virtual void Delete()
		{
			Notify(GameObjectEvent.Delete, this);
			RemoveFromWorld();
			ObjectState = eObjectState.Deleted;
			ClearObjectsInRadiusCache();
			GameEventMgr.RemoveAllHandlersForObject(this);
		}

		/// <summary>
		/// Holds the GameTick of when this object was added to the world
		/// </summary>
		protected long m_spawnTick = 0;

		/// <summary>
		/// Gets the GameTick of when this object was added to the world
		/// </summary>
		public long SpawnTick
		{
			get { return m_spawnTick; }
			set { m_spawnTick = value; }
		}

        #endregion

        #region Quests

        protected static List<DQRewardQ> _dataQuestCache = new();
		private static DQRewardQ[] _dataQuestCacheSnapshot = Array.Empty<DQRewardQ>();
		protected static readonly Lock _dataQuestCacheLock = new();
		private static bool _isDataQuestCacheInitialized;
		protected static readonly Lock _dqRewardStepsCacheLock = new();
		protected static readonly Lock _questRewardCacheLock = new();
        protected readonly Lock _dataQuestsLock = new();
		private bool _isDataQuestsLoaded;
		protected static List<DBRewardQuestStep> m_dqRewardQStepsCache = null;
		private static DBRewardQuestStep[] _dqRewardStepsCacheSnapshot = Array.Empty<DBRewardQuestStep>();

		protected static List<DBRewardQuestReward> m_questRewardCache = null;
		private static DBRewardQuestReward[] _questRewardCacheSnapshot = Array.Empty<DBRewardQuestReward>();

		public static IReadOnlyList<DBRewardQuestReward> QuestRewardCache
		{
			get { return Volatile.Read(ref _questRewardCacheSnapshot); }
		}
        /// <summary>
        /// Fill the data quest cache with all DBDataQuest objects
        /// </summary>
        public static void FillDataQuestCache()
		{
			Stopwatch totalWatch = Stopwatch.StartNew();
			Stopwatch phaseWatch = Stopwatch.StartNew();
			log.Info("FillDataQuestCache started");
			HashSet<int> questIdsPresentAtLoadStart;
			DQRewardQ[] questsPresentAtLoadStart;
			lock (_dataQuestCacheLock)
			{
				Volatile.Write(ref _isDataQuestCacheInitialized, false);
				questsPresentAtLoadStart = _dataQuestCache
					.Where(quest => quest != null)
					.ToArray();
				questIdsPresentAtLoadStart = _dataQuestCache
					.Where(quest => quest != null)
					.Select(quest => quest.ID)
					.ToHashSet();
			}

			Dictionary<string, List<DBRewardQuest>> newCache = new();
			int count = 0;
			List<DQRewardQ> newDataQuestCache = new();

			List<DBRewardQuestStep> loadedSteps = GameServer.Database.SelectAllObjects<DBRewardQuestStep>().ToList();
			List<DBRewardQuestReward> loadedRewards = GameServer.Database.SelectAllObjects<DBRewardQuestReward>().ToList();
			List<DBRewardQuest> loadedQuests = GameServer.Database.SelectAllObjects<DBRewardQuest>().ToList();
			log.Info($"Data quest database snapshot loaded in {phaseWatch.ElapsedMilliseconds} ms: {loadedQuests.Count} quests, {loadedSteps.Count} steps, {loadedRewards.Count} rewards");
			phaseWatch.Restart();
			(HashSet<string> activeQuestCodes, HashSet<int> activeQuestIds) = LoadActiveRewardQuestIdentities();
			log.Info($"Active reward quest identities loaded in {phaseWatch.ElapsedMilliseconds} ms");
			phaseWatch.Restart();
			loadedQuests = loadedQuests
				.OrderByDescending(quest => IsActiveRewardQuestTemplate(quest, activeQuestCodes, activeQuestIds))
				.ThenBy(quest => quest.ID)
				.ToList();
			log.Info($"Ordered {loadedQuests.Count} quest templates in {phaseWatch.ElapsedMilliseconds} ms");
			DateTime expiredQuestCacheCutoff = DateTime.UtcNow.AddDays(-7);
			phaseWatch.Restart();
			List<JsonQuestLoader.ImportedQuestDefinition> importedQuests = JsonQuestLoader.LoadAllQuests(loadedQuests.Select(quest => quest.ID));
			loadedSteps.AddRange(importedQuests.SelectMany(quest => quest.Steps));
			loadedRewards.AddRange(importedQuests.SelectMany(quest => quest.Rewards));
			log.Info($"JSON quest import completed in {phaseWatch.ElapsedMilliseconds} ms: {importedQuests.Count} quests");

			lock (_dqRewardStepsCacheLock)
			{
				m_dqRewardQStepsCache = loadedSteps;
				PublishDQRewardStepsCacheSnapshotNoLock();
			}
		    log.Info($"FillDataQuestCache loaded {loadedSteps.Count} steps");
			lock (_questRewardCacheLock)
			{
				m_questRewardCache = loadedRewards;
				PublishQuestRewardCacheSnapshotNoLock();
			}
			Dictionary<string, List<DBRewardQuestStep>> stepsByQuestCode = loadedSteps
				.Where(step => step != null && !string.IsNullOrWhiteSpace(step.DataQuestCode))
				.GroupBy(step => step.DataQuestCode, StringComparer.Ordinal)
				.ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
			Dictionary<int, List<DBRewardQuestStep>> legacyStepsByQuestId = loadedSteps
				.Where(step => step != null && string.IsNullOrWhiteSpace(step.DataQuestCode))
				.GroupBy(step => step.QuestID)
				.ToDictionary(group => group.Key, group => group.ToList());
			phaseWatch.Restart();
		    foreach (DBRewardQuest quest in loadedQuests.Concat(importedQuests.Select(importedQuest => importedQuest.Quest)))
            {
                if (count == 0 || count % 100 == 0)
                {
                    log.Info($"Loading quest {quest.Name}... {count} loaded");
                }
				if ((EQuestType)quest.Type == EQuestType.DynamicTimed
					&& quest.EndTime.Year > 2025
					&& quest.EndTime < expiredQuestCacheCutoff)
				{
					continue;
				}
                //if (quest.Name.Contains("Riptide") == false) continue;
                // Since StartObject is now JSON, we need to extract potential InternalIDs for caching
                // We'll use a simplified approach and cache all quests globally for now
                string cacheKey = "global"; // All quests go in global cache now
				//if (quest.Name.Contains("Nature") == false) continue;

				if (!newCache.TryGetValue(cacheKey, out List<DBRewardQuest> list))
				{
					list = new();
					newCache[cacheKey] = list;
				}

				List<DBRewardQuestStep> steps = new();
				if (!string.IsNullOrWhiteSpace(quest.UUID)
					&& stepsByQuestCode.TryGetValue(quest.UUID, out List<DBRewardQuestStep> codedSteps))
				{
					steps.AddRange(codedSteps);
				}
				if (legacyStepsByQuestId.TryGetValue(quest.ID, out List<DBRewardQuestStep> legacySteps))
				{
					steps.AddRange(legacySteps);
				}

				if (string.IsNullOrEmpty(quest.ClassType))
				{
                    DQRewardQ dq = new DQRewardQ(quest, steps);
                    newDataQuestCache.Add(dq);
                } else
				{
					try
					{
						Type questType = Type.GetType(quest.ClassType);
						if (questType != null)
						{
							var questInstance = Activator.CreateInstance(questType, quest) as DQRewardQ;
							if (questInstance != null)
							{
								newDataQuestCache.Add(questInstance);
							}
						}
					}
					catch (Exception ex)
					{
						log.Error($"Failed to create quest {quest.Name} instance for ClassType '{quest.ClassType}': {ex.Message}");
						// Fallback to default quest type
						DQRewardQ dq = new DQRewardQ(quest, steps);
						newDataQuestCache.Add(dq);
					}
				}

				list.Add(quest);
				count++;
			} 
			if (log.IsInfoEnabled)
				log.Info($"Materialized {count} data quests in {phaseWatch.ElapsedMilliseconds} ms using indexed step association");

			lock (_dataQuestCacheLock)
			{
				// RefreshQuest/AddDataQuestToCache may publish quests while this slower database
				// snapshot is being assembled. Preserve only entries added after the load began;
				// otherwise assigning the snapshot here silently loses those new quests.
				HashSet<int> loadedQuestIds = newDataQuestCache
					.Where(quest => quest != null)
					.Select(quest => quest.ID)
					.ToHashSet();
				foreach (DQRewardQ quest in _dataQuestCache)
				{
					if (quest != null
						&& !questIdsPresentAtLoadStart.Contains(quest.ID)
						&& loadedQuestIds.Add(quest.ID))
					{
						newDataQuestCache.Add(quest);
					}
				}

				_dataQuestCache = newDataQuestCache;
				PublishDataQuestCacheSnapshotNoLock();
				Volatile.Write(ref _isDataQuestCacheInitialized, true);
			}

			HashSet<DQRewardQ> retainedQuestInstances = new(newDataQuestCache, ReferenceEqualityComparer.Instance);
			foreach (DQRewardQ oldQuest in questsPresentAtLoadStart)
			{
				if (!retainedQuestInstances.Contains(oldQuest))
					DetachDataQuestFromObjects(oldQuest);
			}

			phaseWatch.Restart();
			log.Info($"Loading static Blackthorn Quests");
            TaskmasterQuest.InitializeTaskmasterQuest();
			BackupStyleTutorialQuest.InitializeBackupStyleTutorialQuest();
			log.Info($"Loading crafting quests	");
            EnhancementTutorialQuest.InitializeEnhancementTutorialQuest();
            IntroductionToCraftingQuest.InitializeIntroductionToCraftingQuest();
            RestedExperienceTutorialQuest.InitializeRestedExperienceTutorialQuest();
            IntroductionToThidrankiQuest.InitializeIntroductionToThidrankiQuest();
            // Initialize the quest in database on first access
            // Epic Quests - Albion - Cleric and Paladin
			Quest_TW_ChurchAid.InitializeQuest();
			Quest_TW_ListOfDenial.InitializeQuest();
			Quest_TW_AbolishmentOfSacrifice.InitializeQuest();
			Quest_TW_DeserterAmano.InitializeQuest();
			Quest_TW_PointOfReason.InitializeQuest();
			Quest_TW_ChainsOfDeath.InitializeQuest();
			Quest_TW_DepartedFellowship.InitializeQuest();
			Quest_TW_PassageToEternity.InitializeQuest();
			Quest_TW_PassageToEternityIII.InitializeQuest();
			Quest_TW_PassageToEternityII.InitializeQuest();
			Quest_TW_PassageToEternityIV.InitializeQuest();
            RealmWideTask.InitializeRealmWideTask();
            log.Info($"Loaded static Blackthorn Quests in {phaseWatch.ElapsedMilliseconds} ms");


			phaseWatch.Restart();
			GameNPC[] npcs = NpcMgr.GetNPCs().ToArray();
			IReadOnlyList<DQRewardQ> questSnapshot = DataQuestCache;
			log.Info($"Loading {questSnapshot.Count} quests into {npcs.Length} NPCs using indexed start criteria");
			long npcQuestChecks = LoadDataQuestsIntoNpcs(npcs, questSnapshot);
			log.Info($"Loaded quests into NPCs in {phaseWatch.ElapsedMilliseconds} ms after {npcQuestChecks:N0} candidate checks");
            GetQuests.InvalidateAvailableQuestCatalog();
			log.Info($"FillDataQuestCache completed in {totalWatch.ElapsedMilliseconds} ms");
            //  if (!_isDataQuestsLoaded)
            //  LoadDataQuests();
        }

		private static (HashSet<string> QuestCodes, HashSet<int> QuestIds) LoadActiveRewardQuestIdentities()
		{
			HashSet<string> questCodes = new(StringComparer.Ordinal);
			HashSet<int> questIds = new();

			GameServer.Database.ExecuteReader(
				@"SELECT DataQuestCode, DataQuestID
				  FROM characterxrewardquest
				 WHERE Step > 0
				 GROUP BY DataQuestCode, DataQuestID",
				Array.Empty<QueryParameter>(),
				reader =>
				{
					while (reader.Read())
					{
						if (!reader.IsDBNull(0))
						{
							string questCode = reader.GetString(0)?.Trim();
							if (!string.IsNullOrWhiteSpace(questCode))
							{
								questCodes.Add(questCode);
							}
						}

						if (!reader.IsDBNull(1))
						{
							questIds.Add(Convert.ToInt32(reader.GetValue(1)));
						}
					}
				});

			log.Info($"Prioritizing {questCodes.Count} active quest codes and {questIds.Count} active quest IDs during cache initialization.");
			return (questCodes, questIds);
		}

		private static bool IsActiveRewardQuestTemplate(
			DBRewardQuest quest,
			ISet<string> activeQuestCodes,
			ISet<int> activeQuestIds)
		{
			if (quest == null)
			{
				return false;
			}

			return (!string.IsNullOrWhiteSpace(quest.UUID) && activeQuestCodes.Contains(quest.UUID.Trim()))
				|| activeQuestIds.Contains(quest.ID);
		}

        public static bool RefreshQuest(int id)
		{
			DQRewardQ existingQuest = null;
			lock (_dataQuestCacheLock)
			{
				existingQuest = _dataQuestCache.FirstOrDefault(a => a != null && a.ID == id);
			}

			var quest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("ID").IsEqualTo(id));
			if (quest == null)
			{
				log.Error($"Quest is null when refreshing {id}");
				return false;
			}

            var steps = !string.IsNullOrWhiteSpace(quest.UUID)
				? GameServer.Database.SelectObjects<DBRewardQuestStep>(DB.Column(nameof(DBRewardQuestStep.DataQuestCode)).IsEqualTo(quest.UUID)).ToList()
				: GameServer.Database.SelectObjects<DBRewardQuestStep>(DB.Column("QuestID").IsEqualTo(id)).ToList();
			if (steps.Count == 0)
			{
				steps = GameServer.Database.SelectObjects<DBRewardQuestStep>(DB.Column("QuestID").IsEqualTo(id)).ToList();
			}

			if (existingQuest != null)
			{
				Dictionary<int, DBRewardQuestStep> stepsById = steps.ToDictionary(step => step.ID, step => step);
				foreach (var goal in existingQuest.Goals)
				{
					if (stepsById.TryGetValue(goal.ID, out DBRewardQuestStep refreshedStep) && !string.IsNullOrWhiteSpace(refreshedStep.TriggersJson))
					{
						goal.Triggers = DQRewardQ.DeserializeStepTriggers(refreshedStep.ID, refreshedStep.TriggersJson);
					}
				}
            }
			lock (_questRewardCacheLock)
			{
				m_questRewardCache ??= new();
				m_questRewardCache.RemoveAll(a => a == null || IsRewardForQuest(a, quest));

				var rewards = !string.IsNullOrWhiteSpace(quest.UUID)
					? GameServer.Database.SelectObjects<DBRewardQuestReward>(DB.Column(nameof(DBRewardQuestReward.DataQuestCode)).IsEqualTo(quest.UUID))
					: GameServer.Database.SelectObjects<DBRewardQuestReward>(DB.Column("QuestID").IsEqualTo(id));
				if (rewards.Count == 0)
				{
					rewards = GameServer.Database.SelectObjects<DBRewardQuestReward>(DB.Column("QuestID").IsEqualTo(id));
				}

				m_questRewardCache.AddRange(rewards);
				PublishQuestRewardCacheSnapshotNoLock();
			}

			lock (_dqRewardStepsCacheLock)
			{
				m_dqRewardQStepsCache ??= new();
				m_dqRewardQStepsCache.RemoveAll(a => a == null || IsStepForQuest(a, quest));

				// Add the newly loaded steps to the cache so they're available for future lookups.
				m_dqRewardQStepsCache.AddRange(steps);
				PublishDQRewardStepsCacheSnapshotNoLock();
			}
			DQRewardQ dq = null;// new DQRewardQ(quest, steps);
            if (string.IsNullOrEmpty(quest.ClassType))
            {
                dq = new DQRewardQ(quest, steps);
            }
            else
            {
                try
                {
                    Type questType = Type.GetType(quest.ClassType);
                    if (questType != null)
                    {
                        var questInstance = Activator.CreateInstance(questType, quest) as DQRewardQ;
                        if (questInstance != null)
                        {
							dq = questInstance;
                        }
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"Failed to create quest instance for ClassType '{quest.ClassType}': {ex.Message}");
                    // Fallback to default quest type
                    dq = new DQRewardQ(quest, steps);
                }
            }

			if (dq == null)
				dq = new DQRewardQ(quest, steps);

			List<DQRewardQ> replacedQuests;
            lock (_dataQuestCacheLock)
			{
				replacedQuests = _dataQuestCache
					.Where(a => a != null && a.ID == id)
					.ToList();
				_dataQuestCache.RemoveAll(a => a.ID == id);
				_dataQuestCache.Add(dq);
				PublishDataQuestCacheSnapshotNoLock();
			}

			HashSet<GameObject> previousGivers = new(ReferenceEqualityComparer.Instance);
			foreach (DQRewardQ replacedQuest in replacedQuests)
			{
				if (replacedQuest.Givers != null)
				{
					foreach (GameObject giver in replacedQuest.Givers)
					{
						if (giver != null)
							previousGivers.Add(giver);
					}
				}

				DetachDataQuestFromObjects(replacedQuest);
			}

			foreach (GameObject giver in previousGivers)
				TryAttachDataQuest(giver, dq, null);

			GetQuests.InvalidateAvailableQuestCatalog();
			return true;
        }

		public static bool IsStepForQuest(DBRewardQuestStep step, DBRewardQuest quest)
		{
			if (step == null || quest == null)
			{
				return false;
			}

			if (!string.IsNullOrWhiteSpace(step.DataQuestCode))
			{
				return string.Equals(step.DataQuestCode, quest.UUID, StringComparison.Ordinal);
			}

			return step.QuestID == quest.ID;
		}

		public static bool IsRewardForQuest(DBRewardQuestReward reward, DBRewardQuest quest)
		{
			if (reward == null || quest == null)
			{
				return false;
			}

			if (!string.IsNullOrWhiteSpace(reward.DataQuestCode))
			{
				return string.Equals(reward.DataQuestCode, quest.UUID, StringComparison.Ordinal);
			}

			return reward.QuestID == quest.ID;
		}

		/// <summary>
		/// Get a preloaded list of all data quests
		/// </summary>
		public static IReadOnlyList<DQRewardQ> DataQuestCache
		{
			get { return Volatile.Read(ref _dataQuestCacheSnapshot); }
		}

		public static bool IsDataQuestCacheInitialized => Volatile.Read(ref _isDataQuestCacheInitialized);

		public static void AddDataQuestToCache(DQRewardQ quest)
		{
			if (quest == null)
			{
				return;
			}

			lock (_dataQuestCacheLock)
			{
				_dataQuestCache.Add(quest);
				PublishDataQuestCacheSnapshotNoLock();
			}
			GetQuests.InvalidateAvailableQuestCatalog();
		}
        public static IReadOnlyList<DBRewardQuestStep> DQRewardStepsCache
        {
			get { return Volatile.Read(ref _dqRewardStepsCacheSnapshot); }
        }

		// These helpers are called only while holding the corresponding writer lock. Readers consume
		// an immutable-by-convention array and never allocate or contend with another cache reader.
		private static void PublishDataQuestCacheSnapshotNoLock()
		{
			Volatile.Write(ref _dataQuestCacheSnapshot, _dataQuestCache.ToArray());
		}

		private static void PublishDQRewardStepsCacheSnapshotNoLock()
		{
			Volatile.Write(ref _dqRewardStepsCacheSnapshot, m_dqRewardQStepsCache?.ToArray() ?? Array.Empty<DBRewardQuestStep>());
		}

		private static void PublishQuestRewardCacheSnapshotNoLock()
		{
			Volatile.Write(ref _questRewardCacheSnapshot, m_questRewardCache?.ToArray() ?? Array.Empty<DBRewardQuestReward>());
		}

		private static long LoadDataQuestsIntoNpcs(IReadOnlyCollection<GameNPC> npcs, IReadOnlyList<DQRewardQ> quests)
		{
			GameNPC[] validNpcs = npcs.Where(npc => npc != null).ToArray();
			Dictionary<string, List<GameNPC>> npcsByInternalId = BuildNpcIndex(validNpcs, npc => npc.InternalID);
			Dictionary<string, List<GameNPC>> npcsByName = BuildNpcIndex(validNpcs, npc => npc.Name);
			Dictionary<string, List<GameNPC>> npcsByClassType = BuildNpcIndex(validNpcs, npc => npc.GetType().FullName);
			Dictionary<int, List<GameNPC>> npcsByRegion = validNpcs
				.GroupBy(npc => npc.CurrentRegionID)
				.ToDictionary(group => (int)group.Key, group => group.ToList());

			foreach (GameNPC npc in validNpcs)
			{
				npc.m_dqRewardQs.Clear();
			}

			long candidateChecks = 0;
			foreach (DQRewardQ quest in quests)
			{
				IEnumerable<GameNPC> candidates = GetNpcCandidates(
					quest,
					validNpcs,
					npcsByInternalId,
					npcsByName,
					npcsByClassType,
					npcsByRegion);

				foreach (GameNPC npc in candidates)
				{
					candidateChecks++;
					TryAttachDataQuest(npc, quest, null);
				}
			}

			foreach (GameNPC npc in validNpcs)
			{
				npc._isDataQuestsLoaded = true;
			}

			return candidateChecks;

			static Dictionary<string, List<GameNPC>> BuildNpcIndex(IEnumerable<GameNPC> source, Func<GameNPC, string> keySelector)
			{
				return source
					.Select(npc => (Npc: npc, Key: keySelector(npc)))
					.Where(entry => !string.IsNullOrWhiteSpace(entry.Key))
					.GroupBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
					.ToDictionary(group => group.Key, group => group.Select(entry => entry.Npc).ToList(), StringComparer.OrdinalIgnoreCase);
			}
		}

		private static IEnumerable<GameNPC> GetNpcCandidates(
			DQRewardQ quest,
			GameNPC[] allNpcs,
			IReadOnlyDictionary<string, List<GameNPC>> npcsByInternalId,
			IReadOnlyDictionary<string, List<GameNPC>> npcsByName,
			IReadOnlyDictionary<string, List<GameNPC>> npcsByClassType,
			IReadOnlyDictionary<int, List<GameNPC>> npcsByRegion)
		{
			// Custom Blackthorn quests can override CanObjectStartQuest with arbitrary logic,
			// so only data-driven quests are narrowed by their declarative start criteria.
			if (quest is BlackthornQuest)
			{
				return allNpcs;
			}

			Dictionary<string, object> criteria = quest.StartCriteria;
			if (criteria == null || criteria.Count == 0)
			{
				return Array.Empty<GameNPC>();
			}

			if (BTUtils.TryGetStartCriteriaValue(criteria, "InternalID", out object internalIdValue)
				&& !string.IsNullOrWhiteSpace(internalIdValue?.ToString()))
			{
				HashSet<GameNPC> matches = new();
				foreach (string internalId in internalIdValue.ToString()
					.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
				{
					if (npcsByInternalId.TryGetValue(internalId, out List<GameNPC> indexedNpcs))
					{
						matches.UnionWith(indexedNpcs);
					}
				}
				return matches;
			}

			if (criteria.TryGetValue("Name", out object nameValue) && !string.IsNullOrWhiteSpace(nameValue?.ToString()))
			{
				return npcsByName.TryGetValue(nameValue.ToString(), out List<GameNPC> matches)
					? matches
					: Array.Empty<GameNPC>();
			}

			if (criteria.TryGetValue("ClassType", out object classTypeValue) && !string.IsNullOrWhiteSpace(classTypeValue?.ToString()))
			{
				return npcsByClassType.TryGetValue(classTypeValue.ToString(), out List<GameNPC> matches)
					? matches
					: Array.Empty<GameNPC>();
			}

			if (criteria.TryGetValue("RegionID", out object regionValue)
				&& int.TryParse(regionValue?.ToString(), out int regionId))
			{
				return npcsByRegion.TryGetValue(regionId, out List<GameNPC> matches)
					? matches
					: Array.Empty<GameNPC>();
			}

			// AssignableClassType and custom/legacy criteria still require the authoritative matcher.
			return allNpcs;
		}

        /// <summary>
        /// Load any data driven quests for this object
        /// </summary>
        public void LoadDataQuests(GamePlayer loader = null)
		{
            m_dqRewardQs.Clear(); 
			 IReadOnlyList<DQRewardQ> cacheSnapshot = DataQuestCache;

			/*// Check global cache for all quests since StartObject is now JSON
			if (cacheSnapshot.TryGetValue("global", out var allQuests))
			{
				foreach (DBRewardQuest quest in allQuests)
					LoadQuest(this, quest, loader);
			}
			*/
			foreach (var quest in cacheSnapshot)
			{
				TryAttachDataQuest(this, quest, loader);
			}

            _isDataQuestsLoaded = true;
		}

		private static void TryAttachDataQuest(GameObject obj, DQRewardQ quest, GamePlayer loader)
		{
			// Check if this object matches the StartObject criteria
			if (quest is BlackthornQuest btQuest && btQuest.CanObjectStartQuest(obj))
			{
				obj.AddDQRewardq(quest);

				if (obj != null && !quest.Givers.Contains(obj))
				{
					quest.Givers.Add(obj);
				}
			}
			else if (obj is GameNPC npc && BTUtils.DoesNPCMatchStartCriteria(quest.StartCriteria, npc.Name, npc.InternalID, npc.GetType().FullName, npc.CurrentRegionID, quest.ID.ToString()))
			{
				obj.AddDQRewardq(quest);

				if (obj != null && !quest.Givers.Contains(obj))
				{
					quest.Givers.Add(obj);
				}

				if (loader != null && !string.IsNullOrEmpty(quest.LastErrorText))
					ChatUtil.SendErrorMessage(loader, quest.LastErrorText);
			}
		}

		private static void DetachDataQuestFromObjects(DQRewardQ quest)
		{
			if (quest == null)
				return;

			quest.DetachFromNPCs();

			if (quest.Givers == null)
				return;

			foreach (GameObject giver in quest.Givers)
				giver?.RemoveDQRewardQ(quest);

			quest.Givers.Clear();
		}

		public void AddDataQuest(DQRewardQ quest)
		{
			if (m_dqRewardQs.Contains(quest) == false)
                m_dqRewardQs.Add(quest);
		}

		public void RemoveDataQuest(DQRewardQ quest)
		{
			if (m_dqRewardQs.Contains(quest))
                m_dqRewardQs.Remove(quest);
		}

		/// <summary>
		/// All the data driven quests for this object
		/// </summary>
		public List<DQRewardQ> RewardQuestList
		{
			get { return m_dqRewardQs; }
		}

		#endregion Quests

		#region Interact

        /// <summary>
        /// The distance this object can be interacted with
        /// </summary>
        public virtual int InteractDistance
        {
            get { return WorldMgr.INTERACT_DISTANCE; }
        }

		/// <summary>
		/// This function is called from the ObjectInteractRequestHandler
		/// </summary>
		/// <param name="player">GamePlayer that interacts with this object</param>
		/// <returns>false if interaction is prevented</returns>
		public virtual bool Interact(GamePlayer player)

        {
			if (player.Client.Account.PrivLevel == 1 && !this.IsWithinRadius(player, InteractDistance))
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameObject.Interact.TooFarAway", GetName(0, true)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				Notify(GameObjectEvent.InteractFailed, this, new InteractEventArgs(player));
				return false;
			}

			Notify(GameObjectEvent.Interact, this, new InteractEventArgs(player));
			player.Notify(GameObjectEvent.InteractWith, player, new InteractWithEventArgs(this, player));
			 
            foreach (DQRewardQ q in DQRewardQList)
            {
                // Notify all our potential quests of the interaction so we can check for quest offers
                q.Notify(GameObjectEvent.Interact, this, new InteractEventArgs(player));
            }

            return true;
		}

		#endregion

		#region Combat

		/// <summary>
		/// This living takes damage
		/// </summary>
		/// <param name="ad">AttackData containing damage details</param>
		public virtual void TakeDamage(AttackData ad)
		{
			TakeDamage(ad.Attacker, ad.DamageType, ad.Damage, ad.CriticalDamage);
		}

		/// <summary>
		/// This method is called whenever this living 
		/// should take damage from some source
		/// </summary>
		/// <param name="source">the damage source</param>
		/// <param name="damageType">the damage type</param>
		/// <param name="damageAmount">the amount of damage</param>
		/// <param name="criticalAmount">the amount of critical damage</param>
		public virtual void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
		{
			Notify(GameObjectEvent.TakeDamage, this, new TakeDamageEventArgs(source, damageType, damageAmount, criticalAmount));
		}

		#endregion

		#region ConLevel/DurLevel

		public virtual int GetConLevel(GameObject compare)
		{
			return CharacterConLevelGrid.GetConLevel(EffectiveLevel, compare.EffectiveLevel);
		}

		public static int GetConLevel(int level, int compareLevel)
		{
			return CharacterConLevelGrid.GetConLevel(level, compareLevel);
		}

		#endregion

		#region Notify

		public virtual void Notify(DOLEvent e, object sender, EventArgs args)
		{
			GameEventMgr.Notify(e, sender, args);
		}

		public virtual void Notify(DOLEvent e, object sender)
		{
			Notify(e, sender, null);
		}

		public virtual void Notify(DOLEvent e)
		{
			Notify(e, null, null);
		}

		public virtual void Notify(DOLEvent e, EventArgs args)
		{
			Notify(e, null, args);
		}

		#endregion

		#region ObjectsInRadius

		private readonly Lock _objectInRadiusCachesLock = new();
		private readonly Dictionary<eGameObjectType, ObjectsInRadiusCache> _objectsInRadiusCaches = new();

		public void ClearObjectsInRadiusCache()
		{
			lock (_objectInRadiusCachesLock)
			{
				_objectsInRadiusCaches.Clear();
			}
		}

    public List<T> GetObjectsInRadius<T>(eGameObjectType objectType, int radiusToCheck, bool ignoreCache = false) where T : GameObject, IPooledList<T>
        {
			if (CurrentRegion == null)
				return new(); // Should never happen.

			lock (_objectInRadiusCachesLock)
			{
				if (!_objectsInRadiusCaches.TryGetValue(objectType, out ObjectsInRadiusCache cache))
				{
					cache = new(new List<T>(), 0, 0);
					_objectsInRadiusCaches[objectType] = cache;
				}

				if (cache.ExpireTime >= GameLoop.GameLoopTime)
				{
					// If the radius being checked is smaller than the cached radius, build a filtered list.
					if (cache.Radius > radiusToCheck)
					{
						List<T> filtered = GameLoop.GetListForTick<T>();

						// While this saves a call to `CurrentRegion.GetInRadius<T>`, it could still be a bit slow.
						// The alternative would be to sort the cached list by distance and use binary search to find the first object within the radius.
						// But whether that would be faster or not is debatable, and would depend on how often the cache is hit with a smaller radius.
						for (int i = 0; i < cache.List.Count; i++)
						{
							T obj = (T) cache.List[i];

							if (IsWithinRadius(obj, radiusToCheck))
								filtered.Add(obj);
						}

						return filtered;
					}
					else if (cache.Radius == radiusToCheck)
					{
						List<T> copy = GameLoop.GetListForTick<T>();
						copy.AddRange((List<T>) cache.List);
						return copy;
					}
				}

				// If the cache is no longer valid or if the radius being checked is bigger than the cached radius, refresh the cache.
				List<T> cachedList = (List<T>) cache.List;
				cachedList.Clear();
				CurrentRegion.GetInRadius(this, objectType, (ushort) radiusToCheck, cachedList);
				cache.Set(cachedList, radiusToCheck, GameLoop.GameLoopTime + 500);
				List<T> result = GameLoop.GetListForTick<T>();
				result.AddRange(cachedList);
				return result;
			}
		}

		public List<GamePlayer> GetPlayersInRadius(ushort radiusToCheck, bool ignoreCache = false)
		{
			return GetObjectsInRadius<GamePlayer>(eGameObjectType.PLAYER, radiusToCheck, ignoreCache);
		}

		public List<GameNPC> GetNPCsInRadius(int radiusToCheck)
		{
			return GetObjectsInRadius<GameNPC>(eGameObjectType.NPC, radiusToCheck);
		}

		public List<GameStaticItem> GetItemsInRadius(ushort radiusToCheck)
		{
			return GetObjectsInRadius<GameStaticItem>(eGameObjectType.ITEM, radiusToCheck);
		}

		public List<GameDoorBase> GetDoorsInRadius(ushort radiusToCheck)
		{
			return GetObjectsInRadius<GameDoorBase>(eGameObjectType.DOOR, radiusToCheck);
		}

		private class ObjectsInRadiusCache
		{
			public IList List { get; set; }
			public int Radius { get; set; }
			public long ExpireTime { get; set; }

			public ObjectsInRadiusCache(IList list, int radius, long expireTime)
			{
				Set(list, radius, expireTime);
			}

			public void Set(IList list, int radius, long expireTime)
			{
				List = list;
				Radius = radius;
				ExpireTime = expireTime;
			}
		}

		#endregion

		#region Item/Money

		/// <summary>
		/// Called when the object is about to get an item from someone
		/// </summary>
		/// <param name="source">Source from where to get the item</param>
		/// <param name="item">Item to get</param>
		/// <returns>true if the item was successfully received</returns>
		public virtual bool ReceiveItem(GameLiving source, DbInventoryItem item)
		{
			/*
			foreach (DataQuest quest in DataQuestList)
			{
				quest.Notify(GameLivingEvent.ReceiveItem, this, new ReceiveItemEventArgs(source, this, item));
			}*/

            bool triggerResult = false;
            if (source is BTPlayer pl)
            {
                var eventArgs = new ReceiveItemEventArgs(source, this, item);
                triggerResult = pl.OnDoAction(EPlayerAction.GiveItemToNPC, eventArgs);
				
                bool secondResult = pl.OnDoAction(EPlayerAction.GiveItemToNPCAutoDestroy, eventArgs);
				if (!triggerResult && secondResult)
				{
					triggerResult = secondResult;
				}
            } 

            if (item == null || item.OwnerID == null)
			{
				// item was taken
				return true;
			}
			return triggerResult;
		}

		/// <summary>
		/// Called when the object is about to get an item from someone
		/// </summary>
		/// <param name="source">Source from where to get the item</param>
		/// <param name="templateID">templateID for item to add</param>
		/// <returns>true if the item was successfully received</returns>
		public virtual bool ReceiveItem(GameLiving source, string templateID)
		{
			DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>(templateID);
			if (template == null)
			{
				if (log.IsErrorEnabled)
					log.Error("Item Creation: DbItemTemplate not found ID=" + templateID);
				return false;
			}

			return ReceiveItem(source, GameInventoryItem.Create(template));
		}

		/// <summary>
		/// Receive an item from a living
		/// </summary>
		/// <param name="source"></param>
		/// <param name="item"></param>
		/// <returns>true if player took the item</returns>
		public virtual bool ReceiveItem(GameLiving source, WorldInventoryItem item)
		{
			return ReceiveItem(source, item.Item);
		}

		/// <summary>
		/// Called when the object is about to get money from someone
		/// </summary>
		/// <param name="source">Source from where to get the money</param>
		/// <param name="money">array of money to get</param>
		/// <returns>true if the money was successfully received</returns>
		public virtual bool ReceiveMoney(GameLiving source, long money)
		{
			return false;
		}

		#endregion

        #region Spell Cast

        /// <summary>
        /// Returns true if the object has the spell effect,
        /// else false.
        /// </summary>
        /// <param name="spell"></param>
        /// <returns></returns>
        public virtual bool HasEffect(Spell spell)
        {
            return false;
        }

        /// <summary>
        /// Returns true if the object has a spell effect of a
        /// given type, else false.
        /// </summary>
        /// <param name="spell"></param>
        /// <returns></returns>
        public virtual bool HasEffect(Type effectType)
        {
            return false;
        }

        #endregion


        public virtual byte LevelToUse
        {
            get
            {
                return this.Level;
            }
        }

        /// <summary>
        /// Returns the string representation of the GameObject
        /// </summary>
        /// <returns></returns>
        public override string ToString()
		{
			Region reg = CurrentRegion;
			return new StringBuilder(128)
				.Append(GetType().FullName)
				.Append(" name=").Append(Name)
				.Append(" DB_ID=").Append(InternalID)
				.Append(" oid=").Append(ObjectID.ToString())
				.Append(" state=").Append(ObjectState.ToString())
				.Append(" reg=").Append(reg == null ? "null" : reg.ID.ToString())
				.Append(" loc=").Append(X.ToString()).Append(',').Append(Y.ToString()).Append(',').Append(Z.ToString())
				.ToString();
		}

        /// <summary>
        /// All objects are neutral.
        /// </summary>
        public virtual eGender Gender
        {
            get { return eGender.Neutral; }
            set { }
        }

		static GameObject()
		{
		}

		/// <summary>
		/// Constructs a new empty GameObject
		/// </summary>
		public GameObject()
		{
			m_saveInDB = false;
			m_name = string.Empty;
			m_ObjectState = eObjectState.Inactive;
			m_boat_ownerid = string.Empty;
			SubZoneObject = new(this);
        }

		public static bool PlayerHasItem(GamePlayer player, string str)
		{
			DbInventoryItem item = player.Inventory.GetFirstItemByID(str, eInventorySlot.Min_Inv, eInventorySlot.Max_Inv);
			if (item != null)
				return true;
			return false;
		}
		private static string m_boat_ownerid;
		public static string ObjectHasOwner()
		{
			if (m_boat_ownerid == string.Empty)
				return string.Empty;
			else
				return m_boat_ownerid;
		}

        // some logic for new DQ reward quest system, needs refactoring
        /// <summary>
        /// A cache of every DBDataQuest object
        /// </summary>
      //  protected static ILookup<ushort, DBRewardQuest> m_dqRewardQCache = null;
     //   protected static Dictionary<string, List<DBRewardQuest>> m_dqRewardQCache = null;


        /// <summary>
        /// List of DataQuests available for this object
        /// </summary>
        protected List<DQRewardQ> m_dqRewardQs = new List<DQRewardQ>();

        /// <summary>
        /// Flag to prevent loading quests on every respawn
        /// </summary>
        protected bool m_isDQRewardQsLoaded = false;

        /// <summary>
        /// Fill the data quest cache with all DBDataQuest objects
        /// </summary>
		/// 

	
		 
        /// <summary>
        /// Load any data driven quests for this object
        /// </summary>

        public void AddDQRewardq(DQRewardQ quest)
        {
            if (!m_dqRewardQs.Contains(quest))
                m_dqRewardQs.Add(quest);
        }

        public void RemoveDQRewardQ(DQRewardQ quest)
        {
            if (m_dqRewardQs.Contains(quest))
                m_dqRewardQs.Remove(quest);
        }


        /// <summary>
        /// All the data driven quests for this object
        /// </summary>
        public List<DQRewardQ> DQRewardQList
        {
            get { return m_dqRewardQs; }
        }
		public int DQRewardQ_ActiveCount
		{
			get
			{
				int count = 0;
				foreach (var dq in m_dqRewardQs)
				{
					if (dq.IsActive) count += 1;
				}
				return count;
			}
		}

        public List<DQRewardQ> DataQuestList
        {
            get
            {
                return DQRewardQList;
            }
        }

		public string ClassType
		{
			get
			{
				return GetType().FullName;
			}
		}

		public virtual void OnUpdateOrCreateForPlayer() { }

		public virtual void OnZoneChanged(Zone oldZone, Zone newZone) { }

		public virtual IRandomProvider RandomProvider => RandomProviderFactory.GetDefaultRandomProvider();

		public void ClearChat(GamePlayer player)
		{
			GameObject obj = player.TargetObject;
			player.Out.SendChangeTarget(player);
			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_PopupWindow);
			player.Out.SendChangeTarget(obj);
		}
	}
}
