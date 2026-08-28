using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// The player character. Stores GamePlayer in DB
	/// </summary>
	[DataTable(TableName = "DOLCharacters")]
	public class DbCoreCharacter : DataObject
	{
		private string m_accountName;
		private int m_accountSlot;
		private byte m_specSwapId;

		private DateTime m_creationDate;
		private DateTime m_lastPlayed;

		//The following structure was directly taken
		//from the 0x57/0x55 Packets
		//
		private string m_name;			//24 Bytes
		//0x00					//24 bytes empty
		//Locationstring		//24 bytes empty when sent
		private string m_guildid;		//not sent in 0x55/0x57
		private string m_lastName;		//not sent in 0x55/0x57
		private int m_race;
		private int m_gender;
		private int m_level;				//01 byte
		private int m_class;				//01 byte
		private int m_realm;				//01 byte
		private int m_creationModel;		//02 byte
		private int m_region;				//01 byte
		private int m_maxEndurance;
		private int m_health;
		private int m_mana;
		private int m_concentration;
		private int m_endurance;
		private long m_exp;
		private long m_bntyPts;
		private long m_realmPts;
		private int m_realmLevel;
		//0x00					//01 byte
		//int mUnk2;			//04 byte
		//int mStr;				//01 byte
		//int mDex;				//01 byte
		//int mCon;				//01 byte
		//int mQui;				//01 byte
		//int mInt;				//01 byte
		//int mPie;				//01 byte
		//int mEmp;				//01 byte
		//int mChr;				//01 byte
		//0x00					//44 bytes for inventory and stuff

		private byte m_activeWeaponSlot;
		private bool m_isCloakHoodUp;
		private bool m_isCloakInvisible;
		private bool m_isHelmInvisible;
		private bool m_spellQueue;
		private int m_copper;
		private int m_silver;
		private int m_gold;
		private int m_platinum;
		private int m_mithril;
		private int m_currentModel;

		private int m_constitution;
		private int m_dexterity;
		private int m_strength;
		private int m_quickness;
		private int m_intelligence;
		private int m_piety;
		private int m_empathy;
		private int m_charisma;

		private int m_baseConstitution;
		private int m_baseDexterity;
		private int m_baseStrength;
		private int m_baseQuickness;
		private int m_baseIntelligence;
		private int m_basePiety;
		private int m_baseEmpathy;
		private int m_baseCharisma;

		//This needs to be uint and ushort!
		private int m_xpos;
		private int m_ypos;
		private int m_zpos;

		//bind position
		private int m_bindxpos;
		private int m_bindypos;
		private int m_bindzpos;
		private int m_bindregion;
		private int m_bindheading;
		//bind house
		private int m_bindhousexpos;
		private int m_bindhouseypos;
		private int m_bindhousezpos;
		private int m_bindhouseregion;
		private int m_bindhouseheading;

		private byte m_deathCount;
		private int m_conLostAtDeath;

		private int m_direction;
		private int m_maxSpeed;

		private bool m_isLevelSecondStage;
		private bool m_usedLevelCommand;

		// here are skills stored. loading and saving skills of player is done automatically and
		// these fields should NOT manipulated or used otherwise
		// instead use the skill access methods on GamePlayer
		private string m_abilities = string.Empty;	// comma separated string of ability keynames and pipe'd levels eg "sprint|0,evade|1"
		private string m_specs = string.Empty;			// comma separated string of spec keynames and pipe'd levels like "earth_magic|5,slash|10"
		private string m_realmAbilities = string.Empty; // comma separated string of realm ability keynames and pipe'd levels eg "purge|1,ignore pain|2"
		private string m_craftingSkills = string.Empty;// crafting skills
		private string m_disabledSpells = string.Empty;
		private string m_disabledAbilities = string.Empty;

		private string m_friendList = string.Empty; //comma seperated string of friends
		private string m_ignoreList = string.Empty; //comma seperated string of ignored Players
		private string m_playerTitleType = string.Empty;

		private bool m_flagClassName = true;
		private ushort m_guildRank;

		private long m_playedTime;  // character /played in seconds.
		private long m_deathTime; // character /played death time

		private int m_respecAmountAllSkill;  // full Respecs.
		private int m_respecAmountSingleSkill; // Single-Line Respecs
		private int m_respecAmountRealmSkill; //realm respecs
		private int m_respecAmountChampionSkill; // CL Respecs
		private bool m_isLevelRespecUsed;
		private int m_respecBought; // /respec buy
		private bool m_safetyFlag;
		private int m_craftingPrimarySkill;
		private DateTime m_lastPrimaryCraftingSkillChange;
		private bool m_cancelStyle;
		private bool m_isAnonymous;
		private byte m_anonymousMode;

		private byte m_customisationStep;

		private byte m_eyesize;
		private byte m_lipsize;
		private byte m_eyecolor;
		private byte m_hairColor;
		private byte m_facetype;
		private byte m_hairstyle;
		private byte m_moodtype;

		private bool m_gainXP;
		private bool m_gainRP;
		private bool m_roleplay;
		private bool m_autoloot;
		private int m_lastfreeLevel;
		private DateTime m_lastfreeleveled;
		private bool m_showXFireInfo;
		private bool m_showGuildLogins;

		private string m_guildNote = string.Empty;
		
		//CLs
		private bool m_cl;
		private long m_clExperience;
		private int m_clLevel;
		
		// MLs
		private byte m_ml;
		private long m_mlExperience;
		private int m_mlLevel;
		private bool m_mlGranted;

		// Should this player stats be ignored when tabulating statistics?
		private bool m_ignoreStatistics;
		
		// What should the Herald display of this character?
		private byte m_notDisplayedInHerald;
		
		// Should we hide the detailed specialization of this player in the APIs?
		private bool m_hideSpecializationAPI;

		private byte m_activeSaddleBags;

        private DateTime m_lastLevelUp;

        private long m_playedTimeSinceLevel;

        // Atlas
        private bool m_hardcore; // set to true if player is doing the hardcore challenge
        private bool m_hardcoreCompleted; // set to true if player has reached level 50 as hardcore
        private int m_characterModes;

        // json string of automatic backup styles
        private string m_automaticBackupStyles = string.Empty;

        // Herald Statistics
        private long m_lastWeekRps;
        private long m_currentWeekRps;

        private int m_currentWeekDeathsPvP;
        private int m_lastWeekDeathsPvP;

        private int m_currentWeekSoloKills;

        private long m_currentMonthRps;
        private long m_lastMonthRps;
        private int m_currentMonthDeathsPvP;
        private int m_lastMonthDeathsPvP;
        private DateTime m_btLootRollCooldownUntil;
        private DateTime m_btLootRollWindowStartedUtc;
        private int m_btLootRollWindowRollCount;

        /// <summary>
        /// Create the character row in table
        /// </summary>
        public DbCoreCharacter()
        {
            m_creationDate = DateTime.Now;
            m_concentration = 100;
            m_lastPlayed = DateTime.Now; // Prevent /played crash.
            m_deathTime = long.MinValue;
            m_isLevelRespecUsed = true;
            m_customisationStep = 1;
            m_safetyFlag = true;
            m_spellQueue = true;
            m_gainXP = true;
            m_gainRP = true;
            m_autoloot = true;
            m_lastLevelUp = DateTime.Now;
            m_specSwapId = 1;
            m_btLootRollCooldownUntil = DateTime.MinValue;
            m_btLootRollWindowStartedUtc = DateTime.MinValue;
            m_btLootRollWindowRollCount = 0;
        }

        [DataElement(AllowDbNull = false)]
        public DateTime BTLootRollCooldownUntil
        {
            get => m_btLootRollCooldownUntil;
            set
            {
                m_btLootRollCooldownUntil = value;
                Dirty = true;
            }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime BTLootRollWindowStartedUtc
        {
            get => m_btLootRollWindowStartedUtc;
            set
            {
                m_btLootRollWindowStartedUtc = value;
                Dirty = true;
            }
        }

        [DataElement(AllowDbNull = false)]
        public int BTLootRollWindowRollCount
        {
            get => m_btLootRollWindowRollCount;
            set
            {
                m_btLootRollWindowRollCount = value;
                Dirty = true;
            }
        }

		/// <summary>
		/// Gets/sets character constitution
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Constitution
		{
			get
			{
				return m_constitution;
			}
			set
			{
				m_constitution = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character dexterity
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Dexterity
		{
			get
			{
				return m_dexterity;
			}
			set
			{
				m_dexterity = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character strength
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Strength
		{
			get
			{
				return m_strength;
			}
			set
			{
				m_strength = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character quickness
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Quickness
		{
			get
			{
				return m_quickness;
			}
			set
			{
				m_quickness = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character intelligence
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Intelligence
		{
			get
			{
				return m_intelligence;
			}
			set
			{
				m_intelligence = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character piety
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Piety
		{
			get
			{
				return m_piety;
			}
			set
			{
				m_piety = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character empathy
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Empathy
		{
			get
			{
				return m_empathy;
			}
			set
			{
				m_empathy = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character charisma
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Charisma
		{
			get
			{
				return m_charisma;
			}
			set
			{
				m_charisma = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character creation/allocation constitution before level gains
		/// </summary>
		[DataElement]
		public int BaseConstitution
		{
			get { return m_baseConstitution; }
			set
			{
				m_baseConstitution = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character creation/allocation dexterity before level gains
		/// </summary>
		[DataElement]
		public int BaseDexterity
		{
			get { return m_baseDexterity; }
			set
			{
				m_baseDexterity = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character creation/allocation strength before level gains
		/// </summary>
		[DataElement]
		public int BaseStrength
		{
			get { return m_baseStrength; }
			set
			{
				m_baseStrength = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character creation/allocation quickness before level gains
		/// </summary>
		[DataElement]
		public int BaseQuickness
		{
			get { return m_baseQuickness; }
			set
			{
				m_baseQuickness = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character creation/allocation intelligence before level gains
		/// </summary>
		[DataElement]
		public int BaseIntelligence
		{
			get { return m_baseIntelligence; }
			set
			{
				m_baseIntelligence = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character creation/allocation piety before level gains
		/// </summary>
		[DataElement]
		public int BasePiety
		{
			get { return m_basePiety; }
			set
			{
				m_basePiety = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character creation/allocation empathy before level gains
		/// </summary>
		[DataElement]
		public int BaseEmpathy
		{
			get { return m_baseEmpathy; }
			set
			{
				m_baseEmpathy = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character creation/allocation charisma before level gains
		/// </summary>
		[DataElement]
		public int BaseCharisma
		{
			get { return m_baseCharisma; }
			set
			{
				m_baseCharisma = value;
				Dirty = true;
			}
		}

		public bool HasStoredBaseStats =>
			BaseStrength > 0 &&
			BaseDexterity > 0 &&
			BaseConstitution > 0 &&
			BaseQuickness > 0 &&
			BaseIntelligence > 0 &&
			BasePiety > 0 &&
			BaseEmpathy > 0 &&
			BaseCharisma > 0;

		public void StoreBaseStats(int strength, int dexterity, int constitution, int quickness, int intelligence, int piety, int empathy, int charisma)
		{
			BaseStrength = strength;
			BaseDexterity = dexterity;
			BaseConstitution = constitution;
			BaseQuickness = quickness;
			BaseIntelligence = intelligence;
			BasePiety = piety;
			BaseEmpathy = empathy;
			BaseCharisma = charisma;
		}

		/// <summary>
		/// Gets/sets chracter bounty points
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public long BountyPoints
		{
			get
			{
				return m_bntyPts;
			}
			set
			{
				m_bntyPts = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character realm points
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public long RealmPoints
		{
			get
			{
				return m_realmPts;
			}
			set
			{
				m_realmPts = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets realm rank
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int RealmLevel
		{
			get
			{
				return m_realmLevel;
			}
			set
			{
				m_realmLevel = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets experience
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public long Experience
		{
			get
			{
				return m_exp;
			}
			set
			{
				m_exp = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets max endurance
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int MaxEndurance
		{
			get
			{
				return m_maxEndurance;
			}
			set
			{
				m_maxEndurance = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets maximum health
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Health
		{
			get
			{
				return m_health;
			}
			set
			{
				m_health = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets max mana
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Mana
		{
			get
			{
				return m_mana;
			}
			set
			{
				m_mana = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets max endurance
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Endurance
		{
			get
			{
				return m_endurance;
			}
			set
			{
				m_endurance = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets the object concentration
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Concentration
		{
			get
			{
				return m_concentration;
			}
			set
			{
				m_concentration = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Account name of account which own this character
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public string AccountName
		{
			get
			{
				return m_accountName;
			}
			set
			{
				Dirty = true;
				m_accountName = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public byte SpecSwapId
		{
			get
			{
				if (m_specSwapId < 1 || m_specSwapId > 5)
					return 1;

				return m_specSwapId;
			}
			set
			{
				byte normalized = value < 1 ? (byte)1 : (value > 5 ? (byte)5 : value);
				Dirty = true;
				m_specSwapId = normalized;
			}
		}

		/// <summary>
		/// The slot of character in account
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int AccountSlot
		{
			get
			{
				return m_accountSlot;
			}
			set
			{
				Dirty = true;
				m_accountSlot = value;
			}
		}

		/// <summary>
		/// The creation date of this character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public DateTime CreationDate
		{
			get
			{
				return m_creationDate;
			}
			set
			{
				Dirty = true;
				m_creationDate = value;
			}
		}

		/// <summary>
		/// The last time this character have been played
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public DateTime LastPlayed
		{
			get
			{
				return m_lastPlayed;
			}
			set
			{
				Dirty = true;
				m_lastPlayed = value;
			}
		}

		/// <summary>
		/// Name of this character. all name of character is unique
		/// </summary>
		[DataElement(AllowDbNull = false, Unique = true)]
		public virtual string Name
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
		/// Lastname of this character. You can have family ;)
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string LastName
		{
			get
			{
				return m_lastName;
			}
			set
			{
				Dirty = true;
				m_lastName = value;
			}
		}

		/// <summary>
		/// ID of the guild this character is in
		/// </summary>
		[DataElement(AllowDbNull = true, Index = true)]
		public string GuildID
		{
			get
			{
				return m_guildid;
			}
			set
			{
				Dirty = true;
				m_guildid = value;
			}
		}

		/// <summary>
		/// Male or female character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Gender
		{
			get
			{
				return m_gender;
			}
			set
			{
				Dirty = true;
				m_gender = value;
			}
		}

		/// <summary>
		/// Race of character (viking,troll,...)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Race
		{
			get
			{
				return m_race;
			}
			set
			{
				Dirty = true;
				m_race = value;
			}
		}

		/// <summary>
		/// Level of this character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Level
		{
			get
			{
				return m_level;
			}
			set
			{
				Dirty = true;
				m_level = value;
			}
		}

		/// <summary>
		/// class of this character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Class
		{
			get
			{
				return m_class;
			}
			set
			{
				Dirty = true;
				m_class = value;
			}
		}

		/// <summary>
		/// Realm of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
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
		/// The model of character when created
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CreationModel
		{
			get
			{
				return m_creationModel;
			}
			set
			{
				Dirty = true;
				m_creationModel = value;
			}
		}

		/// <summary>
		/// The model used for the character's display (usually the same as CreationModel)
		/// </summary>
		[DataElement( AllowDbNull = false )]
		public int CurrentModel
		{
			get
			{
				return m_currentModel;
			}
			set
			{
				Dirty = true;
				m_currentModel = value;
			}
		}

		/// <summary>
		/// The region of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Region
		{
			get
			{
				return m_region;
			}
			set
			{
				Dirty = true;
				m_region = value;
			}
		}

		/// <summary>
		/// The character's active weapon slot and quiver slot - <see cref="T:DOL.GS.eActiveWeaponSlot" /> ORed with <see cref="T:DOL.GS.GameLiving.eActiveQuiverSlot" />
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte ActiveWeaponSlot
		{
			get
			{
				return m_activeWeaponSlot;
			}
			set
			{
				m_activeWeaponSlot = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// The X position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Xpos
		{
			get
			{
				return m_xpos;
			}
			set
			{
				Dirty = true;
				m_xpos = value;
			}
		}

		/// <summary>
		/// The Y position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Ypos
		{
			get
			{
				return m_ypos;
			}
			set
			{
				Dirty = true;
				m_ypos = value;
			}
		}

		/// <summary>
		/// The Z position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Zpos
		{
			get
			{
				return m_zpos;
			}
			set
			{
				Dirty = true;
				m_zpos = value;
			}
		}

		/// <summary>
		/// The bind X position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int BindXpos
		{
			get
			{
				return m_bindxpos;
			}
			set
			{
				Dirty = true;
				m_bindxpos = value;
			}
		}

		/// <summary>
		/// The bind Y position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int BindYpos
		{
			get
			{
				return m_bindypos;
			}
			set
			{
				Dirty = true;
				m_bindypos = value;
			}
		}

		/// <summary>
		/// The bind Z position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int BindZpos
		{
			get
			{
				return m_bindzpos;
			}
			set
			{
				Dirty = true;
				m_bindzpos = value;
			}
		}

		/// <summary>
		/// The bind region position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int BindRegion
		{
			get
			{
				return m_bindregion;
			}
			set
			{
				Dirty = true;
				m_bindregion = value;
			}
		}

		/// <summary>
		/// The bind heading position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int BindHeading
		{
			get
			{
				return m_bindheading;
			}
			set
			{
				Dirty = true;
				m_bindheading = value;
			}
		}

		/// <summary>
		/// The house bind X position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int BindHouseXpos
		{
			get
			{
				return m_bindhousexpos;
			}
			set
			{
				Dirty = true;
				m_bindhousexpos = value;
			}
		}

		/// <summary>
		/// The bind house Y position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int BindHouseYpos
		{
			get
			{
				return m_bindhouseypos;
			}
			set
			{
				Dirty = true;
				m_bindhouseypos = value;
			}
		}

		/// <summary>
		/// The bind house Z position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int BindHouseZpos
		{
			get
			{
				return m_bindhousezpos;
			}
			set
			{
				Dirty = true;
				m_bindhousezpos = value;
			}
		}

		/// <summary>
		/// The bind house region position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int BindHouseRegion
		{
			get
			{
				return m_bindhouseregion;
			}
			set
			{
				Dirty = true;
				m_bindhouseregion = value;
			}
		}

		/// <summary>
		/// The bind house heading position of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int BindHouseHeading
		{
			get
			{
				return m_bindhouseheading;
			}
			set
			{
				Dirty = true;
				m_bindhouseheading = value;
			}
		}

		/// <summary>
		/// The number of chacter is dead at this level
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte DeathCount
		{
			get
			{
				return m_deathCount;
			}
			set
			{
				Dirty = true;
				m_deathCount = value;
			}
		}

		/// <summary>
		/// Constitution lost at death
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int ConLostAtDeath
		{
			get
			{
				return m_conLostAtDeath;
			}
			set
			{
				Dirty = true;
				m_conLostAtDeath = value;
			}
		}

		/// <summary>
		/// Heading of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Direction
		{
			get
			{
				return m_direction;
			}
			set
			{
				Dirty = true;
				m_direction = value;
			}
		}

		/// <summary>
		/// The max speed of character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int MaxSpeed
		{
			get
			{
				return m_maxSpeed;
			}
			set
			{
				Dirty = true;
				m_maxSpeed = value;
			}
		}

		/// <summary>
		/// Money copper part player own
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Copper
		{
			get
			{
				return m_copper;
			}
			set
			{
				Dirty = true;
				m_copper = value;
			}
		}

		/// <summary>
		/// Money silver part player own
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Silver
		{
			get
			{
				return m_silver;
			}
			set
			{
				Dirty = true;
				m_silver = value;
			}
		}

		/// <summary>
		/// Money gold part player own
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Gold
		{
			get
			{
				return m_gold;
			}
			set
			{
				Dirty = true;
				m_gold = value;
			}
		}

		/// <summary>
		/// Money platinum part player own
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Platinum
		{
			get
			{
				return m_platinum;
			}
			set
			{
				Dirty = true;
				m_platinum = value;
			}
		}

		/// <summary>
		/// Money mithril part player own
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Mithril
		{
			get
			{
				return m_mithril;
			}
			set
			{
				Dirty = true;
				m_mithril = value;
			}
		}

		/// <summary>
		/// The crafting skills of character
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string SerializedCraftingSkills
		{
			get { return m_craftingSkills; }
			set
			{
				Dirty = true;
				m_craftingSkills = value;
			}
		}

		/// <summary>
		/// The abilities of character
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string SerializedAbilities
		{
			get { return m_abilities; }
			set
			{
				Dirty = true;
				m_abilities = value;
			}
		}

		/// <summary>
		/// The specs of character
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string SerializedSpecs
		{
			get { return m_specs; }
			set
			{
				Dirty = true;
				m_specs = value;
			}
		}

		/// <summary>
		/// the realm abilities of character
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string SerializedRealmAbilities
		{
			get { return m_realmAbilities; }
			set
			{
				Dirty = true;
				m_realmAbilities = value;
			}
		}

		/// <summary>
		/// The spells unallowed to character
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string DisabledSpells
		{
			get { return m_disabledSpells; }
			set { m_disabledSpells = value; }
		}

		/// <summary>
		/// The abilities unallowed to character
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string DisabledAbilities
		{
			get { return m_disabledAbilities; }
			set { m_disabledAbilities = value; }
		}

		/// <summary>
		/// The Friend list
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string SerializedFriendsList
		{
			get { return m_friendList; }
			set
			{
				Dirty = true;
				m_friendList = value;
			}
		}

		/// <summary>
		/// The Ignore list
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string SerializedIgnoreList
		{
			get { return m_ignoreList; }
			set
			{
				Dirty = true;
				m_ignoreList = value;
			}
		}

		/// <summary>
		/// Is cloak hood up
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsCloakHoodUp
		{
			get { return m_isCloakHoodUp; }
			set
			{
				m_isCloakHoodUp = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Is cloak hood up
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsCloakInvisible
		{
			get { return m_isCloakInvisible; }
			set
			{
				m_isCloakInvisible = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Is cloak hood up
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsHelmInvisible
		{
			get { return m_isHelmInvisible; }
			set
			{
				m_isHelmInvisible = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Spell queue flag
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool SpellQueue
		{
			get { return m_spellQueue; }
			set
			{
				m_spellQueue = value;
				Dirty = true;
			}
		}

		[DataElement(AllowDbNull = false)]
		public bool HideGraves
		{
			get;
			set
			{
				field = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets half-level flag
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsLevelSecondStage
		{
			get
			{
				return m_isLevelSecondStage;
			}
			set
			{
				m_isLevelSecondStage = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets guildname flag to print guildname or crafting title
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool FlagClassName
		{
			get
			{
				return m_flagClassName;
			}
			set
			{
				m_flagClassName = value;
				Dirty = true;
			}
		}

		private bool m_advisor = false;
		/// <summary>
		/// Is the character an advisor
		/// </summary>
		[DataElement(AllowDbNull= false)]
		public bool Advisor
		{
			get { return m_advisor; }
			set { Dirty = true; m_advisor = value; }
		}

		/// <summary>
		/// Gets/sets guild rank in the guild
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public ushort GuildRank
		{
			get
			{
				return m_guildRank;
			}
			set
			{
				m_guildRank = value;
				Dirty = true;
			}
		}
		/// <summary>
		/// Gets/sets the characters /played time
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public long PlayedTime
		{
			get
			{
				return m_playedTime;
			}
			set
			{
				Dirty = true;
				m_playedTime = value;
			}
		}
		/// <summary>
		/// Gets/sets the characters death /played time
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public long DeathTime
		{
			get { return m_deathTime; }
			set
			{
				Dirty = true;
				m_deathTime = value;
			}
		}
		/// <summary>
		/// Gets/sets the characters full skill respecs available
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int RespecAmountAllSkill
		{
			get
			{
				return m_respecAmountAllSkill;
			}
			set
			{
				Dirty = true;
				m_respecAmountAllSkill = value;
			}
		}
		/// <summary>
		/// Gets/sets the characters single-line respecs available
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int RespecAmountSingleSkill
		{
			get
			{
				return m_respecAmountSingleSkill;
			}
			set
			{
				Dirty = true;
				m_respecAmountSingleSkill = value;
			}
		}

		/// <summary>
		/// Gets/Sets the characters realm respecs available
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int RespecAmountRealmSkill
		{
			get
			{
				return m_respecAmountRealmSkill;
			}
			set
			{
				Dirty = true;
				m_respecAmountRealmSkill = value;
			}
		}

		/// <summary>
		/// Gets/sets the characters single-line respecs available
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int RespecAmountChampionSkill
		{
			get
			{
				return m_respecAmountChampionSkill;
			}
			set
			{
				Dirty = true;
				m_respecAmountChampionSkill = value;
			}
		}
		/// <summary>
		/// Gets/Sets level respec flag
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsLevelRespecUsed
		{
			get { return m_isLevelRespecUsed; }
			set
			{
				Dirty = true;
				m_isLevelRespecUsed = value;
			}
		}
		/// <summary>
		/// Gets/Sets level respec bought
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int RespecBought
		{
			get { return m_respecBought; }
			set
			{
				Dirty = true;
				m_respecBought = value;
			}
		}
		/// <summary>
		/// Gets/sets the characters safety flag
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool SafetyFlag
		{
			get { return m_safetyFlag; }
			set
			{
				Dirty = true;
				m_safetyFlag = value;
			}
		}

		/// <summary>
		/// Gets/sets the characters safety flag
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CraftingPrimarySkill
		{
			get { return m_craftingPrimarySkill; }
			set
			{
				Dirty = true;
				m_craftingPrimarySkill = value;
			}
		}

		/// <summary>
		/// Gets/sets the last time this character changed primary crafting skill
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public DateTime LastPrimaryCraftingSkillChange
		{
			get { return m_lastPrimaryCraftingSkillChange; }
			set
			{
				Dirty = true;
				m_lastPrimaryCraftingSkillChange = value;
			}
		}

		/// <summary>
		/// the cancel style
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool CancelStyle
		{
			get { return m_cancelStyle; }
			set
			{
				Dirty = true;
				m_cancelStyle = value;
			}
		}

		/// <summary>
		/// is anonymous( can not seen him in /who and some other things
		/// /anon to toggle
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsAnonymous
		{
			get { return m_isAnonymous; }
			set
			{
				Dirty = true;
				m_isAnonymous = value;
			}
		}

		/// <summary>
		/// Scope of anonymity, matching eAnonymousMode. 0 = off, 1 = full,
		/// 3 = listed but with the location withheld.
		/// <see cref="IsAnonymous"/> stays in sync so older readers keep working.
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte AnonymousMode
		{
			get { return m_anonymousMode; }
			set
			{
				Dirty = true;
				m_anonymousMode = value;
			}
		}

		/// <summary>
		/// the face customisation step
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte CustomisationStep
		{
			get { return m_customisationStep; }
			set
			{
				Dirty = true;
				m_customisationStep = value;
			}
		}

		/// <summary>
		/// Gets/sets character EyeSize
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte EyeSize
		{
			get
			{
				return m_eyesize;
			}
			set
			{
				m_eyesize = value;
				Dirty = true;
			}
		}
		/// <summary>
		/// Gets/sets character LipSize
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte LipSize
		{
			get
			{
				return m_lipsize;
			}
			set
			{
				m_lipsize = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character EyeColor
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte EyeColor
		{
			get
			{
				return m_eyecolor;
			}
			set
			{
				m_eyecolor = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character HairColor
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte HairColor
		{
			get
			{
				return m_hairColor;
			}
			set
			{
				m_hairColor = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character FaceType
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte FaceType
		{
			get
			{
				return m_facetype;
			}
			set
			{
				m_facetype = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character HairStyle
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte HairStyle
		{
			get
			{
				return m_hairstyle;
			}
			set
			{
				m_hairstyle = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets character MoodType
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte MoodType
		{
			get
			{
				return m_moodtype;
			}
			set
			{
				m_moodtype = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets weather a character has used /level
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool UsedLevelCommand
		{
			get
			{
				return m_usedLevelCommand;
			}
			set
			{
				m_usedLevelCommand = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Gets/sets selected player title type
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string CurrentTitleType
		{
			get { return m_playerTitleType; }
			set { m_playerTitleType = value; Dirty = true; }
		}

		#region Statistics

		private int m_killsAlbionPlayers;
		private int m_killsMidgardPlayers;
		private int m_killsHiberniaPlayers;
		private int m_killsAlbionDeathBlows;
		private int m_killsMidgardDeathBlows;
		private int m_killsHiberniaDeathBlows;
		private int m_killsAlbionSolo;
		private int m_killsMidgardSolo;
		private int m_killsHiberniaSolo;
		private int m_againstOddsWins;
		private int m_capturedKeeps;
		private int m_capturedTowers;
		private int m_capturedRelics;
		private int m_killsDragon;
		private int m_deathsPvP;

		/// <summary>
		/// Amount of Albion Players Killed
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillsAlbionPlayers
		{
			get { return m_killsAlbionPlayers; }
			set { m_killsAlbionPlayers = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of Midgard Players Killed
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillsMidgardPlayers
		{
			get { return m_killsMidgardPlayers; }
			set { m_killsMidgardPlayers = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of Hibernia Players Killed
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillsHiberniaPlayers
		{
			get { return m_killsHiberniaPlayers; }
			set { m_killsHiberniaPlayers = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of Death Blows on Albion Players
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillsAlbionDeathBlows
		{
			get { return m_killsAlbionDeathBlows; }
			set { m_killsAlbionDeathBlows = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of Death Blows on Midgard Players
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillsMidgardDeathBlows
		{
			get { return m_killsMidgardDeathBlows; }
			set { m_killsMidgardDeathBlows = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of Death Blows on Hibernia Players
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillsHiberniaDeathBlows
		{
			get { return m_killsHiberniaDeathBlows; }
			set { m_killsHiberniaDeathBlows = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of Solo Albion Kills
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillsAlbionSolo
		{
			get { return m_killsAlbionSolo; }
			set { m_killsAlbionSolo = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of Solo Midgard Kills
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillsMidgardSolo
		{
			get { return m_killsMidgardSolo; }
			set { m_killsMidgardSolo = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of Solo Hibernia Kills
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillsHiberniaSolo
		{
			get { return m_killsHiberniaSolo; }
			set { m_killsHiberniaSolo = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of Against the Odds victories
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int AgainstOddsWins
		{
			get { return m_againstOddsWins; }
			set { m_againstOddsWins = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of Keeps Captured
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CapturedKeeps
		{
			get { return m_capturedKeeps; }
			set { m_capturedKeeps = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of Towers Captured
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CapturedTowers
		{
			get { return m_capturedTowers; }
			set { m_capturedTowers = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of Relics Captured
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CapturedRelics
		{
			get { return m_capturedRelics; }
			set { m_capturedRelics = value; Dirty = true; }
		}
		
		/// <summary>
		/// Amount of Dragons Killed
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillsDragon
		{
			get { return m_killsDragon; }
			set { m_killsDragon = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of PvP deaths
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int DeathsPvP
		{
			get { return m_deathsPvP; }
			set { m_deathsPvP = value; Dirty = true; }
		}

		private int m_killsLegion;
		private int m_killsEpicBoss;


		/// <summary>
		/// Amount of killed Legions
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillsLegion
		{
			get { return m_killsLegion; }
			set { m_killsLegion = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of killed EpicDungeon Boss
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KillsEpicBoss
		{
			get { return m_killsEpicBoss; }
			set { m_killsEpicBoss = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of PvP deaths this week
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CurrentWeekDeathsPvP
		{
			get { return m_currentWeekDeathsPvP; }
			set { m_currentWeekDeathsPvP = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of PvP deaths last week
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int LastWeekDeathsPvP
		{
			get { return m_lastWeekDeathsPvP; }
			set { m_lastWeekDeathsPvP = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of solo kills this week
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CurrentWeekSoloKills
		{
			get { return m_currentWeekSoloKills; }
			set { m_currentWeekSoloKills = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of realm points this month
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public long CurrentMonthRps
		{
			get { return m_currentMonthRps; }
			set { m_currentMonthRps = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of realm points last month
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public long LastMonthRps
		{
			get { return m_lastMonthRps; }
			set { m_lastMonthRps = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of PvP deaths this month
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CurrentMonthDeathsPvP
		{
			get { return m_currentMonthDeathsPvP; }
			set { m_currentMonthDeathsPvP = value; Dirty = true; }
		}

		/// <summary>
		/// Amount of PvP deaths last month
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int LastMonthDeathsPvP
		{
			get { return m_lastMonthDeathsPvP; }
			set { m_lastMonthDeathsPvP = value; Dirty = true; }
		}

		#endregion

		/// <summary>
		/// can gain experience points
		/// /xp to toggle
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool GainXP
		{
			get { return m_gainXP; }
			set
			{
				Dirty = true;
				m_gainXP = value;
			}
		}

		/// <summary>
		/// can gain realm points
		/// /rp to toggle
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool GainRP
		{
			get { return m_gainRP; }
			set
			{
				Dirty = true;
				m_gainRP = value;
			}
		}
		/// <summary>
		/// autoloot
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool Autoloot
		{
			get { return m_autoloot; }
			set
			{
				Dirty = true;
				m_autoloot = value;
			}
		}
		/// <summary>
		/// Last Date for FreeLevel
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public DateTime LastFreeLeveled
		{
			get
			{
				if (m_lastfreeleveled == DateTime.MinValue)
					m_lastfreeleveled = DateTime.Now;
				return m_lastfreeleveled;
			}
			set
			{
				Dirty = true;
				m_lastfreeleveled = value;

			}
		}

		/// <summary>
		/// Last Level for FreeLevel
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int LastFreeLevel
		{
			get
			{
				return m_lastfreeLevel;

			}
			set
			{
				Dirty = true;
				m_lastfreeLevel = value;

			}
		}

		[DataElement(AllowDbNull = true)]
		public string GuildNote
		{
			get
			{
				return m_guildNote;
			}
			set
			{
				Dirty = true;
				m_guildNote = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public bool ShowXFireInfo
		{
			get
			{
				return m_showXFireInfo;
			}
			set
			{
				Dirty = true;
				m_showXFireInfo = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public bool ShowGuildLogins
		{
			get { return m_showGuildLogins; }
			set { Dirty = true; m_showGuildLogins = value; }
		}

		/// <summary>
		/// Is Champion level activated
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool Champion
		{
			get
			{
				return m_cl;
			}
			set
			{
				m_cl = value;
				Dirty = true;
			}
		}
		/// <summary>
		/// Champion level
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int ChampionLevel
		{
			get
			{
				return m_clLevel;
			}
			set
			{
				m_clLevel = value;
				Dirty = true;
			}
		}

		/// <summary>
		/// Champion Experience
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public long ChampionExperience
		{
			get
			{
				return m_clExperience;
			}
			set
			{
				m_clExperience = value;
				Dirty = true;
			}
		}
		/// <summary>
		/// ML Line
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte ML
		{
			get
			{
				return m_ml;
			}
			set
			{
				Dirty = true;
				m_ml = value;
			}
		}
		/// <summary>
		/// ML Experience of this character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public long MLExperience
		{
			get
			{
				return m_mlExperience;
			}
			set
			{
				Dirty = true;
				m_mlExperience = value;
			}
		}
		/// <summary>
		/// ML Level of this character
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int MLLevel
		{
			get
			{
				return m_mlLevel;
			}
			set
			{
				Dirty = true;
				m_mlLevel = value;
			}
		}
		/// <summary>
		/// ML can be validated to next level
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool MLGranted
		{
			get
			{
				return m_mlGranted;
			}
			set
			{
				Dirty = true;
				m_mlGranted = value;
			}
		}

		/// <summary>
		/// is the player a roleplayer
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool RPFlag
		{
			get { return m_roleplay; }
			set
			{
				Dirty = true;
				m_roleplay = value;
			}
		}
		
		/// <summary>
		/// is the player flagged hardcore
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool HCFlag
		{
			get { return m_hardcore; }
			set
			{
				Dirty = true;
				m_hardcore = value;
			}
		}
		
		/// <summary>
		/// has the player reached 50 in hardcore mode
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool HCCompleted
		{
			get { return m_hardcoreCompleted; }
			set
			{
				Dirty = true;
				m_hardcoreCompleted = value;
			}
		}

		/// <summary>
		/// Bitfield of active character modes.
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CharacterModes
		{
			get { return m_characterModes; }
			set
			{
				Dirty = true;
				m_characterModes = value;
			}
		}

        /// <summary>
        /// The automatic backup styles of a character.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string AutomaticBackupStyles
        {
            get { return m_automaticBackupStyles; }
            set
            {
                Dirty = true;
                m_automaticBackupStyles = value;
            }
        }

        /// <summary>
        /// Do we ignore all statistics for this player?
        /// </summary>
        [DataElement(AllowDbNull = false)]
		public bool IgnoreStatistics
		{
			get { return m_ignoreStatistics; }
			set
			{
				Dirty = true;
				m_ignoreStatistics = value;
			}
		}
		
		/// <summary>
		/// what should we not display in Herald ?
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte NotDisplayedInHerald 
		{
			get { return m_notDisplayedInHerald; }
			set 
			{
				Dirty = true;
				m_notDisplayedInHerald = value;
			}
		}

		/// <summary>
		/// Should we hide the detailed specialization of this player in the APIs?
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool HideSpecializationAPI 
		{
			get { return m_hideSpecializationAPI; }
			set 
			{
				Dirty = true;
				m_hideSpecializationAPI = value;
			}
		}

		[DataElement(AllowDbNull = false)]
		public byte ActiveSaddleBags
		{
			get { return m_activeSaddleBags; }
			set
			{
				Dirty = true;
				m_activeSaddleBags = value;
			}
		}

        [DataElement(AllowDbNull = false)]
        public DateTime LastLevelUp
        {
            get { return m_lastLevelUp; }
            set
            {
                Dirty = true;
                m_lastLevelUp = value;
            }
        }

        /// <summary>
		/// Gets/sets the characters /played level time
		/// </summary>
		[DataElement(AllowDbNull = false)]
        public long PlayedTimeSinceLevel
        {
            get
            {
                return m_playedTimeSinceLevel;
            }
            set
            {
                Dirty = true;
                m_playedTimeSinceLevel = value;
            }
        }

        /// <summary>
        /// Gets/sets the characters last week's realm points
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public long LastWeekRps
        {
            get { return m_lastWeekRps; }
            set { m_lastWeekRps = value; Dirty = true; }
        }

        /// <summary>
        /// Gets/sets the characters current week's realm points
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public long CurrentWeekRps
        {
            get { return m_currentWeekRps; }
            set { m_currentWeekRps = value; Dirty = true; }
        }

        /// <summary>
        /// List of Custom Params for this Character
        /// </summary>
        [Relation(LocalField = "DOLCharacters_ID", RemoteField = "DOLCharactersObjectId", AutoLoad = true, AutoDelete = true)]
        public DbCoreCharacterXCustomParam[] CustomParams;
    }
}
