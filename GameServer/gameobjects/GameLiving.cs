using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.API.Realtime;
using DOL.GS.PropertyCalc;
using DOL.GS.RealmAbilities;
using DOL.GS.ServerProperties;
using DOL.GS.SkillHandler;
using DOL.GS.Spells;
using DOL.Language;
using static DOL.GS.AttackData;

namespace DOL.GS
{
	/// <summary>
	/// This class holds all information that each
	/// living object in the world uses
	/// </summary>
	public abstract class GameLiving : GameObject, ITickPooledList<GameLiving>
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
		public static int IN_COMBAT_DURATION = 10000;

		public ConcurrentDictionary<eSpellType, Spell> ActivePulseSpells { get; } = new();

		#region Combat

		private bool _isBeingHandledByReaperService;
		public bool IsBeingHandledByReaperService => Volatile.Read(ref _isBeingHandledByReaperService);

		protected string m_lastInterruptMessage;
		public string LastInterruptMessage
		{
			get { return m_lastInterruptMessage; }
			set { m_lastInterruptMessage = value; }
		}

		// Both represent what percentage of this entity's target's defenses should be used, not how much is removed.
		public virtual double DualWieldDefensePenetrationFactor => 1.0;
		public virtual double TwoHandedDefensePenetrationFactor => 1.0;

		public virtual bool BenefitsFromRelics => false;

		/// <summary>
		/// Can this living accept any item regardless of tradable or droppable?
		/// </summary>
		public virtual bool CanTradeAnyItem
		{
			get { return false; }
		}

		protected short m_race;
		public virtual short Race
		{
			get { return m_race; }
			set { m_race = value; }
		}

		/// <summary>
		/// say if player is stunned or not
		/// </summary>
		protected bool m_stunned;
		/// <summary>
		/// Gets the stunned flag of this living
		/// </summary>
		public bool IsStunned
		{
			get { return m_stunned; }
			set { m_stunned = value; }
		}
		/// <summary>
		/// say if player is mezzed or not
		/// </summary>
		protected bool m_mezzed;
		/// <summary>
		/// Gets the mesmerized flag of this living
		/// </summary>
		public bool IsMezzed
		{
			get
			{
				return m_mezzed;
			}
			set { m_mezzed = value; }
		}

		protected bool m_disarmed = false;
		protected long m_disarmedTime = 0;

		/// <summary>
		/// Is the living disarmed
		/// </summary>
		public bool IsDisarmed
		{
			get { return (m_disarmedTime > 0 && m_disarmedTime > CurrentRegion.Time); }
		}

		/// <summary>
		/// How long is this living disarmed for?
		/// </summary>
		public long DisarmedTime
		{
			get { return m_disarmedTime; }
			set { m_disarmedTime = value; }
		}

		protected bool m_isSilenced = false;
		protected long m_silencedTime = 0;

		/// <summary>
		/// Has this living been silenced?
		/// </summary>
		public bool IsSilenced
		{
			get { return (m_silencedTime > 0 && m_silencedTime > CurrentRegion.Time); }
		}

		/// <summary>
		/// How long is this living silenced for?
		/// </summary>
		public long SilencedTime
		{
			get { return m_silencedTime; }
			set { m_silencedTime = value; }
		}

		/// <summary>
		/// Gets the current strafing mode
		/// </summary>
		public virtual bool IsStrafing
		{
			get { return false; }
			set { }
		}

		/// <summary>
		/// Holds disease counter
		/// </summary>
		protected int m_diseasedCount;

		/// <summary>
		/// Sets disease state
		/// </summary>
		/// <param name="add">true if disease counter should be increased</param>
		public virtual void Disease(bool active)
		{
			if (active)
				Interlocked.Increment(ref m_diseasedCount);
			else
				Interlocked.Decrement(ref m_diseasedCount);
		}

		/// <summary>
		/// Gets diseased state
		/// </summary>
		public virtual bool IsDiseased => m_diseasedCount > 0;
		public virtual bool IsPoisoned => effectListComponent.ContainsEffectForEffectType(eEffect.DamageOverTime);

		protected bool m_isEngaging = false;
		public virtual bool IsEngaging
		{
			get { return m_isEngaging; }
			set { m_isEngaging = value; }
		}

		/// <summary>
		/// List of objects that will gain XP after this living dies.
		/// </summary>
		protected readonly Dictionary<GameLiving, double> m_xpGainers = new();
		public readonly Lock XpGainersLock = new();
		public Dictionary<GameLiving, double> XPGainers => m_xpGainers;

		// Combat session tracking - tracks GamePlayers in current fight, clears 30s after leaving combat
		protected readonly HashSet<GamePlayer> m_combatSessionParticipants = new();
		public readonly Lock CombatSessionLock = new();
		private long m_lastCombatSessionActivity = 0;
		private const int COMBAT_SESSION_TIMEOUT = 30000;

		public List<GamePlayer> GetCombatSessionParticipants()
		{
			lock (CombatSessionLock)
			{
				return new List<GamePlayer>(m_combatSessionParticipants);
			}
		}

		protected void AddCombatSessionParticipant(GameLiving participant)
		{
			if (participant is not GamePlayer player)
				return;

			lock (CombatSessionLock)
			{
				m_combatSessionParticipants.Add(player);
				m_lastCombatSessionActivity = GameLoop.GameLoopTime;
			}
		}

		protected void CheckCombatSessionTimeout()
		{
			lock (CombatSessionLock)
			{
				if (m_combatSessionParticipants.Count > 0 &&
				    !InCombat &&
				    m_lastCombatSessionActivity + COMBAT_SESSION_TIMEOUT <= GameLoop.GameLoopTime)
				{
					m_combatSessionParticipants.Clear();
				}
			}
		}

		protected double m_AoEDotDamageReceived = 0;
        //public readonly Lock m_AoEDotDamageReceivedLock = new();
        public double AoEDotDamageReceived => m_AoEDotDamageReceived;

        /// <summary>
        /// Holds the weaponslot to be used
        /// </summary>
        protected eActiveWeaponSlot m_activeWeaponSlot;
		/// <summary>
		/// AttackAction used for making an attack every weapon speed intervals
		/// </summary>
		//protected AttackAction m_attackAction;
		///// <summary>
		///// The objects currently attacking this living
		///// To be more exact, the objects that are in combat
		///// and have this living as target.
		///// </summary>
		//protected readonly List<GameObject> m_attackers;

        /// <summary>
        /// Returns the current active weapon slot of this living
        /// </summary>
        public virtual eActiveWeaponSlot ActiveWeaponSlot
		{
			get { return m_activeWeaponSlot; }
		}

		/// <summary>
		/// Create a pet for this living
		/// </summary>
		/// <param name="template"></param>
		/// <returns></returns>
		public virtual GameSummonedPet CreateGamePet(INpcTemplate template)
		{
			return new GameSummonedPet(template);
		}

		public virtual long LastAttackTickPvE { get; set; }
		public virtual long LastAttackTickPvP { get; set; }
		public virtual long LastAttackedByEnemyTickPvE { get; set; }
		public virtual long LastAttackedByEnemyTickPvP { get; set; }
		public virtual long CombatStartTickPvE { get; protected set; }

		public long LastAttackTick => Math.Max(LastAttackTickPvE, LastAttackTickPvP);
		public long LastAttackedByEnemyTick => Math.Max(LastAttackedByEnemyTickPvE, LastAttackedByEnemyTickPvP);
		public long LastCombatTickPvP => Math.Max(LastAttackTickPvP, LastAttackedByEnemyTickPvP);
		public long LastCombatTickPvE => Math.Max(LastAttackTickPvE, LastAttackedByEnemyTickPvE);

		public virtual bool InCombatPvE => LastCombatTickPvE > 0 && LastCombatTickPvE + IN_COMBAT_DURATION >= GameLoop.GameLoopTime;
		public virtual bool InCombatPvP => LastCombatTickPvP > 0 && LastCombatTickPvP + IN_COMBAT_DURATION >= GameLoop.GameLoopTime;
		public virtual bool InCombat => InCombatInLast(IN_COMBAT_DURATION) || IsCrowdControlled;

		public virtual bool InCombatInLast(int milliseconds)
		{
			return InCombatPvEInLast(milliseconds) || InCombatPvPInLast(milliseconds);
		}

		public virtual bool InCombatPvPInLast(int milliseconds)
		{
			return LastCombatTickPvP > 0 && LastCombatTickPvP + milliseconds >= GameLoop.GameLoopTime;
		}

		public virtual bool InCombatPvEInLast(int milliseconds)
		{
			return LastCombatTickPvE > 0 && LastCombatTickPvE + milliseconds >= GameLoop.GameLoopTime;
		}

        /// <summary>
        /// Gets the current attackspeed of this living in milliseconds
        /// </summary>
        /// <returns>effective speed of the attack. average if more than one weapon.</returns>
        public virtual int AttackSpeed(DbInventoryItem mainWeapon, DbInventoryItem leftWeapon = null)
        {
			return attackComponent.AttackSpeed(mainWeapon, leftWeapon);
        }

		/// <summary>
		/// Can this living cast while attacking?
		/// </summary>
		public virtual bool CanCastWhileAttacking()
		{
			return false;
		}

        public virtual int CalculateCastingTime(SpellHandler spellHandler)
        {
            Spell spell = spellHandler.Spell;
            SpellLine spellLine = spellHandler.SpellLine;

            if (spell.InstrumentRequirement != 0 ||
                spellLine.KeyName is GlobalSpellsLines.Item_Spells ||
                spellLine.KeyName.StartsWith(GlobalSpellsLines.Champion_Lines_StartWith))
            {
                return spell.CastTime;
            }

            if (spellHandler.IsQuickCasting)
            {
                // Most casters have access to the Quickcast ability (or the Necromancer equivalent, Facilitate Painworking).
                // This ability will allow you to cast a spell without interruption.
                // http://support.darkageofcamelot.com/kb/article.php?id=022

                // A: You're right. The answer I should have given was that Quick Cast reduces the time needed to cast to a flat two seconds,
                // and that a spell that has been quick casted cannot be interrupted. ...
                // http://www.camelotherald.com/news/news_article.php?storyid=1383

                return 2000;
            }

            // Q: Would you please give more detail as to how dex affects a caster?
            // For instance, I understand that when I have my dex maxed I will cast 25% faster.
            // How does this work incrementally? And will a lurikeen be able to cast faster in the end than another race?
            // A: From a dex of 50 to a dex of 250, the formula lets you cast 1% faster for each ten points.
            // From a dex of 250 to the maximum possible (which as you know depends on your starting total),
            // your speed increases 1% for every twenty points.

            // The grab bag was proven to be wrong. We're using Phoenix's formula.
            // https://playphoenix.online/forum/bug-tracker/resolved-issues/casting-speed-formula-is-wrong-01CHWTCXSGYS4TZ96DEF7FM55F#p01CHWTCXSGX4057FQ9VF0DSM6K
            // https://docs.google.com/spreadsheets/d/1BFbHYz_smxP8KPGoytb4SqQnEOoPqUc8SIKmSqQF4BI

            double castTime = spell.CastTime;
            double dexterityModifier = 1 - (GetModified(eProperty.Dexterity) - 60) / 600.0;
            double bonusModifier = GetModified(eProperty.CastingSpeed) * 0.001;
            castTime *= dexterityModifier * bonusModifier;
            return (int) Math.Max(castTime, spell.CastTime * 0.4); // Capped at 40% of the delve speed.
        }

        public virtual int MeleeAttackRange => 200;

        /// <summary>
        /// calculates weapon stat
        /// </summary>
        /// <param name="weapon"></param>
        /// <returns></returns>
        public virtual int GetWeaponStat(DbInventoryItem weapon)
		{
			return GetModified(eProperty.Strength);
		}

		public virtual double GetArmorAF(eArmorSlot slot)
		{
			return Math.Max(0, GetModified(eProperty.ArmorFactor) / 5.0);
		}

		public virtual double GetArmorAbsorb(eArmorSlot slot)
		{
			// Combine base and stats using multiplicative stacking for diminishing returns.
			// This doesn't apply to eProperty.ArmorAbsorption (normally used as debuffs).
			// This method doesn't handle eProperty.PhysicalAbsorption (handled by AttackComponent),
			// and thus doesn't reflect the final absorb.
			double absorb = 1 - (1 - GetBaseAbsorb()) * (1 - GetStatContributionToArmorAbsorb());
			absorb *= 1 + GetModified(eProperty.ArmorAbsorption) * 0.01;
			return Math.Clamp(absorb, 0, 1);
		}

		private double GetBaseAbsorb()
		{
			const double NECRO_ABSORB_PER_LEVEL = 0.0068; // 34% at lvl 50
			const double NPC_ABSORB_PER_LEVEL = 0.0054;   // 27% at lvl 50

			// Use owner level for necromancer pets.
			if (this is NecromancerPet necromancerPet)
				return necromancerPet.Owner.LevelToUse * NECRO_ABSORB_PER_LEVEL;

			return Level * NPC_ABSORB_PER_LEVEL;
		}

		private double GetStatContributionToArmorAbsorb()
		{
			const double DIVISOR = 6.0;
			double conPart = StatCalculator.CalculateBuffContributionToAbsorbOrResist(this, eProperty.Constitution) / DIVISOR;
			double dexPart = StatCalculator.CalculateBuffContributionToAbsorbOrResist(this, eProperty.Dexterity) / DIVISOR;
			return 1 - (1 - conPart) * (1 - dexPart);
		}

		public virtual int GetClassBaseWeaponSkill(DbInventoryItem weapon)
		{
			return 0;
		}

		public virtual double GetWeaponSkill(int weaponStat, int classBaseWeaponSkill)
		{
			return 0;
		}

		private DbInventoryItem _activeWeapon;
		private DbInventoryItem _activeLeftWeapon;

		/// <summary>
		/// Returns the currently active weapon, null=natural
		/// </summary>
		public virtual DbInventoryItem ActiveWeapon => _activeWeapon;
		public virtual DbInventoryItem ActiveLeftWeapon => _activeLeftWeapon;

		/// <summary>
		/// Re-resolves the cached active weapons from the inventory, keeping the active weapon slot as it is.
		/// Must be called whenever the item object occupying an equipped weapon slot is replaced (enhancement,
		/// reforge, pattern application, ...), otherwise combat keeps using the discarded item.
		/// </summary>
		public virtual void RefreshActiveWeapons()
		{
			if (Inventory == null)
				return;

			switch (m_activeWeaponSlot)
			{
				case eActiveWeaponSlot.Standard:
				{
					_activeWeapon = Inventory.GetItem(eInventorySlot.RightHandWeapon);
					_activeLeftWeapon = Inventory.GetItem(eInventorySlot.LeftHandWeapon);
					break;
				}
				case eActiveWeaponSlot.TwoHanded:
				{
					DbInventoryItem twoHandSlot = Inventory.GetItem(eInventorySlot.TwoHandWeapon);
					_activeWeapon = twoHandSlot;

					if (twoHandSlot != null && (twoHandSlot.Hand == 1 || this is GameNPC))
						_activeLeftWeapon = null;
					else
						_activeLeftWeapon = Inventory.GetItem(eInventorySlot.LeftHandWeapon);

					break;
				}
				case eActiveWeaponSlot.Distance:
				{
					_activeWeapon = Inventory.GetItem(eInventorySlot.DistanceWeapon);
					_activeLeftWeapon = null;
					break;
				}
			}
		}

		/// <summary>
		/// Returns the chance for a critical hit with a spell
		/// </summary>
		public virtual int SpellCriticalChance
		{
			get { return GetModified(eProperty.CriticalSpellHitChance); }
			set { }
		}

		/// <summary>
		/// Returns the chance for a critical hit with a spell
		/// </summary>
		public virtual int DebuffCriticalChance
		{
			get { return GetModified(eProperty.CriticalDebuffHitChance); }
			set { }
		}

        /// <summary>
        /// Whether or not the living can be attacked.
        /// </summary>
        public override bool IsAttackable
		{
			get
			{
				return (IsAlive &&
				        !IsStealthed &&
				        EffectList.GetOfType<NecromancerShadeEffect>() == null &&
				        ObjectState == GameObject.eObjectState.Active);
			}
		}

        /// <summary>
        /// Whether the living is actually attacking something.
        /// </summary>
        public virtual bool IsAttacking
        {
            get { return attackComponent.AttackState; }
        }

        /// <summary>
        /// Gets the effective AF of this living
        /// </summary>
        public virtual int EffectiveOverallAF
		{
			get { return 0; }
		}

		public virtual int WeaponSpecLevel(eObjectType objectType, int slotPosition)
		{
			return 0;
		}

		/// <summary>
		/// determines the spec level for current AttackWeapon
		/// </summary>
		public virtual int WeaponSpecLevel(DbInventoryItem weapon)
		{
			return 0;
		}

		/// <summary>
		/// Gets the weapondamage of currently used weapon
		/// </summary>
		/// <param name="weapon">the weapon used for attack</param>
		public virtual double WeaponDamage(DbInventoryItem weapon)
		{
			return 0;
		}

		/// <summary>
		/// Whether this living is crowd controlled.
		/// </summary>
		public virtual bool IsCrowdControlled => IsStunned || IsMezzed;

		/// <summary>
		/// returns if this living is alive
		/// </summary>
		public virtual bool IsAlive => ObjectState is eObjectState.Active && Health > 0 && !IsBeingHandledByReaperService;

		/// <summary>
		/// Whether this living can actually do anything.
		/// </summary>
		public virtual bool IsIncapacitated => !IsAlive || IsCrowdControlled;

		/// <summary>
		/// True if living is low on health, else false.
		/// </summary>
		public virtual bool IsLowHealth
		{
			get
			{
				return (Health < 0.1 * MaxHealth);
			}
		}

		protected bool m_isMuted = false;
		/// <summary>
		/// returns if this living is muted
		/// </summary>
		public virtual bool IsMuted
		{
			get { return m_isMuted; }
			set
			{
				m_isMuted = value;
			}
		}

		/// <summary>
		/// Returns the amount of experience this living is worth
		/// </summary>
		public virtual long ExperienceValue
		{
			get
			{
				return GetExperienceValueForLevel(Level);
			}
		}

		/// <summary>
		/// Realm point value of this living
		/// </summary>
		public virtual int RealmPointsValue
		{
			get { return 0; }
		}

		/// <summary>
		/// Bounty point value of this living
		/// </summary>
		public virtual int BountyPointsValue
		{
			get { return 0; }
		}

		/// <summary>
		/// Money value of this living
		/// </summary>
		public virtual long MoneyValue
		{
			get { return 0; }
		}

		/// <summary>
		/// How much over the XP cap can this living reward.
		/// 1.0 = none
		/// 2.0 = twice cap
		/// etc.
		/// </summary>
		public virtual double ExceedXPCapAmount
		{
			get { return 1.0; }
		}

		#region XP array

		/// <summary>
		/// Holds pre calculated experience values of the living for special levels
		/// </summary>
		public static readonly long[] XPForLiving =
		{
			// noret: first 52 are from exp table, think mythic has changed some values
			// cause they don't fit the formula; rest are calculated.
			// with this formula group with 8 lv50 players should hit cap on lv67 mobs what looks about correct
			// http://www.daocweave.com/daoc/general/experience_table.htm
			5,					// xp for level 0
			10,					// xp for level 1
			20,					// xp for level 2
			40,					// xp for level 3
			80,					// xp for level 4
			160,				// xp for level 5
			320,				// xp for level 6
			640,				// xp for level 7
			1280,				// xp for level 8
			2560,				// xp for level 9
			5120,				// xp for level 10
			7240,				// xp for level 11
			10240,				// xp for level 12
			14480,				// xp for level 13
			20480,				// xp for level 14
			28980,				// xp for level 15
			40960,				// xp for level 16
			57930,				// xp for level 17
			81920,				// xp for level 18
			115850,				// xp for level 19
			163840,				// xp for level 20
			206435,				// xp for level 21
			231705,				// xp for level 22
			327680,				// xp for level 23
			412850,				// xp for level 24
			520160,				// xp for level 25
			655360,				// xp for level 26
			825702,				// xp for level 27
			1040319,			// xp for level 28
			1310720,			// xp for level 29
			1651404,			// xp for level 30
			2080638,			// xp for level 31
			2621440,			// xp for level 32
			3302807,			// xp for level 33
			4161277,			// xp for level 34
			5242880,			// xp for level 35
			6022488,			// xp for level 36
			6918022,			// xp for level 37
			7946720,			// xp for level 38
			9128384,			// xp for level 39
			10485760,			// xp for level 40
			12044975,			// xp for level 41
			13836043,			// xp for level 42
			15893440,			// xp for level 43
			18258769,			// xp for level 44
			20971520,			// xp for level 45
			24089951,			// xp for level 46
			27672087,			// xp for level 47
			31625241,			// xp for level 48; sshot505.tga
			36513537,			// xp for level 49
			41943040,			// xp for level 50
			48179911,			// xp for level 51
			52428800,			// xp for level 52
			63573760,			// xp for level 53
			73027074,			// xp for level 54
			83886080,			// xp for level 55
			96359802,			// xp for level 56
			110688346,			// xp for level 57
			127147521,			// xp for level 58
			146054148,			// xp for level 59
			167772160,			// xp for level 60
			192719604,			// xp for level 61
			221376692,			// xp for level 62
			254295042,			// xp for level 63
			292108296,			// xp for level 64
			335544320,			// xp for level 65
			385439208,			// xp for level 66
			442753384,			// xp for level 67
			508590084,			// xp for level 68
			584216593,			// xp for level 69
			671088640,			// xp for level 70
			770878416,			// xp for level 71
			885506769,			// xp for level 72
			1017180169,			// xp for level 73
			1168433187,			// xp for level 74
			1342177280,			// xp for level 75
			1541756833,			// xp for level 76
			1771013538,			// xp for level 77
			2034360338,			// xp for level 78
			2336866374,			// xp for level 79
			2684354560,			// xp for level 80
			3083513667,			// xp for level 81
			3542027077,			// xp for level 82
			4068720676,			// xp for level 83
			4673732748,			// xp for level 84
			5368709120,			// xp for level 85
			6167027334,			// xp for level 86
			7084054154,			// xp for level 87
			8137441353,			// xp for level 88
			9347465497,			// xp for level 89
			10737418240,		// xp for level 90
			12334054669,		// xp for level 91
			14168108308,		// xp for level 92
			16274882707,		// xp for level 93
			18694930994,		// xp for level 94
			21474836480,		// xp for level 95
			24668109338,		// xp for level 96
			28336216617,		// xp for level 97
			32549765415,		// xp for level 98
			37389861988,		// xp for level 99
			42949672960			// xp for level 100
		};

		#endregion

		/// <summary>
		/// Checks whether object is grey con to this living
		/// </summary>
		/// <param name="obj"></param>
		/// <returns></returns>
		public virtual bool IsObjectGreyCon(GameObject obj)
		{
			return (ConColor) GetConLevel(obj) <= ConColor.Grey;
		}

		/// <summary>
		/// Calculates the experience value of this living for special levels
		/// </summary>
		/// <param name="level"></param>
		/// <returns></returns>
		public virtual long GetExperienceValueForLevel(int level)
		{
			return GameServer.ServerRules.GetExperienceForLiving(level);
		}

		/// <summary>
		/// Gets/sets the targetObject's visibility
		/// </summary>
		public virtual bool TargetInView
		{
			get => !ServerLineOfSight.IsAuthoritative(this, TargetObject) || ServerLineOfSight.HasLineOfSight(this, TargetObject);
			set { }
		}

		public virtual int TargetInViewAlwaysTrueMinRange => 0;

		/// <summary>
		/// Gets or sets the GroundTargetObject's visibility
		/// </summary>
		public virtual bool GroundTargetInView
		{
			get => !ServerLineOfSight.IsAuthoritative(this, GroundTarget) || ServerLineOfSight.HasLineOfSight(this, GroundTarget);
			set { }
		}

		private readonly Lock _interruptCallbackLock = new();

		/// <summary>
		/// Starts the interrupt timer on this living.
		/// </summary>
		public virtual void StartInterruptTimer(int duration, eAttackType attackType, GameLiving attacker)
		{
			long interruptExpireTime = GameLoop.GameLoopTime + duration;

			if (attacker == this)
			{
				attackComponent.AttackerTracker.SetSelfInterrupt(interruptExpireTime);
				return;
			}

			if (rangeAttackComponent.RangedAttackType is eRangedAttackType.SureShot)
			{
				if (attackType is not eAttackType.MeleeOneHand and
					not eAttackType.MeleeTwoHand and
					not eAttackType.MeleeDualWield)
				{
					return;
				}
			}

			// 5% reduced interrupt chance per level difference.
			if (!Util.Chance(100 + (attacker.EffectiveLevel - EffectiveLevel) * 5))
				return;

			attackComponent.AttackerTracker.SetInterrupt(attacker, interruptExpireTime);

			if (_interruptCallbackLock.TryEnter())
			{
				try
				{
					// [BT]
					if (Properties.ENABLE_GROUP_FIGHT_TRACKING
						&& attacker is GamePlayer interruptingPlayer
						&& this is GamePlayer interruptedPlayer
						&& interruptingPlayer.Realm != interruptedPlayer.Realm)
					{
						Services.PvPFightTrackingService.OnGroupPvPInterrupt(interruptingPlayer, interruptedPlayer);
					}

					if (castingComponent.SpellHandler?.PerformOnAttackedInterruptCheck(attacker) == true)
						return;

					if (ActiveWeaponSlot is eActiveWeaponSlot.Distance)
					{
						if (attackComponent.AttackState)
							attackComponent.attackAction.PerformOnAttackedInterruptCheck(attacker);
						else
						{
							AtlasOF_VolleyECSEffect volley = EffectListService.GetEffectOnTarget(this, eEffect.Volley) as AtlasOF_VolleyECSEffect;
							volley?.OnAttacked();
						}
					}
				}
				finally
				{
					_interruptCallbackLock.Exit();
				}
			}
		}

		public virtual bool SelfInterruptsOnMeleeAttack => true;
		public virtual int SpellInterruptDuration => Properties.SPELL_INTERRUPT_DURATION;
		public virtual int SpellSelfInterruptDuration => Properties.SPELL_SELF_INTERRUPT_DURATION;

		public bool IsInterrupted(out GameLiving lastInterrupter)
		{
			return attackComponent.AttackerTracker.IsInterrupted(out lastInterrupter);
		}

		public bool IsSelfInterrupted()
		{
			return attackComponent.AttackerTracker.IsSelfInterrupted();
		}

		public bool IsInterruptedOrSelfInterrupted()
		{
			return attackComponent.AttackerTracker.IsInterruptedOrSelfInterrupted();
		}

		public long GetInterruptRemainingDuration()
		{
			return attackComponent.AttackerTracker.GetInterruptRemainingDuration();
		}

        public virtual double CalculateRealProcChanceForWeapon(DbInventoryItem weapon)
        {
            return GetBaseProcChancePercent(weapon) * (weapon.SPD_ABS / 35.0) * 0.01;
        }

        /// <summary>
        /// The proc chance an item carries before a weapon's speed is taken into account, in percent.
        /// </summary>
        public double GetBaseProcChancePercent(DbInventoryItem item)
        {
            if (item == null)
                return 0.0;

            return item.ProcChance > 0 ? item.ProcChance : 10;
        }

        public const int BowWeaponProcRange = 1500;
        public const int ReactiveProcRange = 1500;

		/// <summary>
		/// Check if we can make a proc on a weapon go off.  Weapon Procs
		/// </summary>
		public virtual void CheckWeaponMagicalEffect(AttackData ad)
		{
			DbInventoryItem weapon = ad.Weapon;

			if (weapon == null || (ad.AttackResult != eAttackResult.HitStyle && ad.AttackResult != eAttackResult.HitUnstyled))
				return;

            // Proc chance is 2.5% per SPD, i.e. 10% for a 3.5 SPD weapon.

			double procChance = CalculateRealProcChanceForWeapon(weapon);
			TryWeaponProc(weapon, ad, weapon.ProcSpellID, procChance);
			TryWeaponProc(weapon, ad, weapon.ProcSpellID1, procChance);
			TryWeaponPoison(weapon, ad, weapon.PoisonSpellID);
		}

		private void TryWeaponProc(DbInventoryItem weapon, AttackData ad, int spellID, double procChance)
		{
			if (spellID == 0 || !RandomProvider.Chance(RandomContextFactory.OffensiveProcChance(), procChance))
				return;

			SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
			if (spellLine == null)
				return;

			StartWeaponMagicalEffect(weapon, ad, spellLine, spellID, false);
		}

		private void TryWeaponPoison(DbInventoryItem weapon, AttackData ad, int spellID)
		{
			if (spellID == 0)
				return;

			if (ad.Target.EffectList.GetOfType<RemedyEffect>() != null)
			{
				if (this is GamePlayer player)
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameLiving.CheckWeaponMagicalEffect.Protected"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);

				return;
			}

			SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Mundane_Poisons);
			if (spellLine == null)
				return;

			StartWeaponMagicalEffect(weapon, ad, spellLine, spellID, true);

			// Spymaster Enduring Poison has a 15% chance to preserve the charge.
			if (ad.Attacker is GamePlayer playerAttacker && playerAttacker.GetSpellLine("Spymaster") != null && Util.Chance(15))
				return;

			weapon.PoisonCharges--;
			if (weapon.PoisonCharges <= 0)
			{
				weapon.PoisonMaxCharges = 0;
				weapon.PoisonSpellID = 0;
			}
		}

		/// <summary>
		/// Make a proc or poison on the weapon go off.
		/// Will assume spell is in GlobalSpellsLines.Item_Effects even if it's not and use the weapons LevelRequirement
		/// Item_Effects must be used here because various spell handlers recognize this line to alter variance and other spell parameters
		/// </summary>
		protected virtual void StartWeaponMagicalEffect(DbInventoryItem weapon, AttackData ad, SpellLine spellLine, int spellID, bool ignoreLevel)
		{
			if (weapon == null || ad == null)
				return;

			if (spellLine == null)
				spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);

			if (spellLine != null)
			{
				Spell procSpell = SkillBase.FindSpell(spellID, spellLine);
				if (procSpell == null)
				{
					if (spellID != 0 && log.IsWarnEnabled)
						log.Warn($"Spell ID {spellID} not found on item: {weapon.Template.Id_nb}");

					return;
				}

				procSpell = DarknessFallsMerchantDropService.GetLevelScaledProcSpell(weapon, procSpell);

				if (procSpell != null)
				{
					if (ignoreLevel == false)
					{
						if (ad.Attacker is GamePlayer attackerPlayer)
						{
							if (!GameInventoryItem.CanPlayerUseMagicalProperties(attackerPlayer, weapon))
							{
								attackerPlayer.Out.SendMessage(LanguageMgr.GetTranslation(attackerPlayer.Client.Account.Language, "GameLiving.StartWeaponMagicalEffect.NotPowerful"), eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);

								return;
							}

							if (GameInventoryItem.ExceedsBolsteredItemLevel(attackerPlayer, weapon))
							{
								attackerPlayer.Out.SendMessage("This item is too powerful to proc.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

								return;
							}
						}
					}

					// [BT] Bolster scales procs like it scales the rest of the player.
					if (ad.Attacker is GamePlayer procPlayer)
						procSpell = BolsterItemSpells.GetScaledSpell(procPlayer, weapon, procSpell);

					ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(ad.Attacker, procSpell, spellLine);

					if (spellHandler != null)
					{
						bool isBowProc = !ignoreLevel && ad.AttackType is AttackData.eAttackType.Ranged &&
							GlobalConstants.IsBowWeapon((eObjectType) weapon.Object_Type);
						bool rangeCheck = spellHandler.Spell.Target == eSpellTarget.ENEMY && (isBowProc || spellHandler.Spell.Range > 0);

						if (!rangeCheck || ad.Attacker.IsWithinRadius(ad.Target, CalculateWeaponProcRange(weapon, ad, procSpell, ignoreLevel)))
							spellHandler.StartSpell(ad.Target, weapon);
					}
				}
			}
		}

		private static int CalculateWeaponProcRange(DbInventoryItem weapon, AttackData ad, Spell procSpell, bool ignoreLevel)
		{
			int range = procSpell.Range;

			if (!ignoreLevel && ad.AttackType is AttackData.eAttackType.Ranged &&
				GlobalConstants.IsBowWeapon((eObjectType) weapon.Object_Type))
				return BowWeaponProcRange;

			return Math.Max(32, (int) (range * ad.Attacker.GetModified(eProperty.SpellRange) * 0.01));
		}

		public virtual void OnArmorHit(AttackData ad, DbInventoryItem armor)
		{
			if (ad == null || armor == null)
				return;

			(armor as GameInventoryItem)?.OnStruckByEnemy(this, ad.Attacker);
			CheckArmorMagicalEffect(ad, armor);
		}

		protected virtual void CheckArmorMagicalEffect(AttackData ad, DbInventoryItem armor)
		{
			if (this is GamePlayer armorOwner && !GameInventoryItem.CanPlayerUseMagicalProperties(armorOwner, armor))
				return;

			double chance = GetBaseProcChancePercent(armor) * 0.01;
			TryArmorProc(armor, ad, armor.ProcSpellID, chance);
			TryArmorProc(armor, ad, armor.ProcSpellID1, chance);
		}

		private void TryArmorProc(DbInventoryItem armor, AttackData ad, int spellID, double chance)
		{
			if (spellID == 0 || !RandomProvider.Chance(RandomContextFactory.DefensiveProcChance(), chance))
				return;

			SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
			if (spellLine == null)
				return;

			StartArmorMagicalEffect(armor, ad.Attacker, SkillBase.FindSpell(spellID, spellLine), spellLine);
		}

		protected virtual void StartArmorMagicalEffect(DbInventoryItem armor, GameLiving attacker, Spell spell, SpellLine spellLine)
		{
			if (armor == null || attacker == null || spell == null)
				return;

			if (this is GamePlayer armorOwner && GameInventoryItem.ExceedsBolsteredItemLevel(armorOwner, armor))
			{
				armorOwner.Out.SendMessage("This item is too powerful to proc.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (spellLine == null)
				spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);

			spell = DarknessFallsMerchantDropService.GetLevelScaledProcSpell(armor, spell);

			// [BT] Bolster scales reactive procs too.
			if (this is GamePlayer armorPlayer)
				spell = BolsterItemSpells.GetScaledSpell(armorPlayer, armor, spell);

			if (spell.Target is eSpellTarget.ENEMY && !IsWithinRadius(attacker, ReactiveProcRange))
				return;

			ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(this, spell, spellLine);
			spellHandler?.StartSpell(attacker, armor);
		}

		/// <summary>
		/// Remove engage effect on this living if it is present.
		/// </summary>
		public void CancelEngageEffect()
		{
			EngageECSGameEffect effect = (EngageECSGameEffect)EffectListService.GetEffectOnTarget(this, eEffect.Engage);

			if (effect != null)
				effect.Cancel(false, false);

			IsEngaging = false;
		}

		/// <summary>
		/// Our target is dead or we don't have a target
		/// </summary>
		public virtual void OnTargetDeadOrNoTarget()
		{
			if (ActiveWeaponSlot != eActiveWeaponSlot.Distance)
			{
				attackComponent.StopAttack();
			}

			if (this is GameNPC && ActiveWeaponSlot != eActiveWeaponSlot.Distance &&
			    ((GameNPC)this).Inventory != null &&
			    ((GameNPC)this).Inventory.GetItem(eInventorySlot.DistanceWeapon) != null)
			{
				SwitchWeapon(eActiveWeaponSlot.Distance);
			}
		}

		public virtual double TryEvade(AttackData ad, AttackData lastAD, int attackerCount)
		{
			// 1. A: It isn't possible to give a simple answer. The formula includes such elements
			// as your level, your target's level, your level of evade, your QUI, your DEX, your
			// buffs to QUI and DEX, the number of people attacking you, your target's weapon
			// level, your target's spec in the weapon he is wielding, the kind of attack (DW,
			// ranged, etc), attack radius, angle of attack, the style you used most recently,
			// target's offensive RA, debuffs, and a few others. (The type of weapon - large, 1H,
			// etc - doesn't matter.) ...."

			// 120 degrees angle according to https://www.chadwickgjohnson.com/data/20080715114516/index.html.

			// [BT] Added siege attack check.
			if (IsCrowdControlled || IsSitting || IsCasting || ad.AttackType == eAttackType.Siege)
				return 0;

			double evadeChance = 0;
			GamePlayer player = this as GamePlayer;

			if (player != null)
			{
				if (player.HasAbility(Abilities.Evade) || player.effectListComponent.ContainsEffectForEffectType(eEffect.EvadeBuff))
				{
					if (IsObjectInFront(ad.Attacker, 120) ||
						player.HasAbility(Abilities.Advanced_Evade) ||
						player.HasAbility(Abilities.Enhanced_Evade) ||
						player.EffectList.GetOfType<CombatAwarenessEffect>() != null ||
						player.EffectList.GetOfType<RuneOfUtterAgilityEffect>() != null)
					{
						evadeChance = GetModified(eProperty.EvadeChance);
					}
				}
			}
			else if (this is GameNPC && IsObjectInFront(ad.Attacker, 120))
				evadeChance = GetModified(eProperty.EvadeChance);

			if (evadeChance > 0)
			{
				evadeChance *= 0.001;

				// Evade chance is reduced by the number of attackers.
				// The reduction amount is believed to be relatively small compared to parry.
				// We use the same formula, but each additional attacker beyond the first contributes 1/3.
				if (player != null && attackerCount > 0)
				{
					double effectiveAttackers = 1 + (attackerCount - 1) / 3.0;
					evadeChance /= effectiveAttackers;
				}

				// Reduce chance by attacker's defense penetration.
				evadeChance *= 1 - ad.DefensePenetration;

				if (player != null && ad.AttackType is eAttackType.Ranged)
					evadeChance /= 5.0;

				if (ad.AttackType is eAttackType.MeleeDualWield)
					evadeChance *= ad.Attacker.DualWieldDefensePenetrationFactor;

				// Infiltrator RR5.
				// Outdated.
				/*if (player != null)
				{
					OverwhelmEffect Overwhelm = player.EffectList.GetOfType<OverwhelmEffect>();

					if (Overwhelm != null)
						evadeChance = Math.Max(evadeChance - OverwhelmAbility.BONUS, 0);
				}*/

				if (evadeChance > Properties.EVADE_CAP && player != null && ad.Target is GamePlayer)
					evadeChance = Properties.EVADE_CAP;
			}

			return evadeChance;
		}

		public virtual double TryParry(AttackData ad, AttackData lastAD, int attackerCount)
		{
			// 1. Dual wielding does not grant more chances to parry than a single weapon.  Grab Bag 9/12/03
			// 2. There is no hard cap on ability to Parry.  Grab Bag 8/13/02
			// 3. Your chances of doing so are best when you are solo, trying to block or parry a style from someone who is also solo. The chances of doing so decrease with grouped, simultaneous attackers.  Grab Bag 7/19/02
			// 4. The parry chance is divided up amongst the attackers, such that if you had a 50% chance to parry normally, and were under attack by two targets, you would get a 25% chance to parry one, and a 25% chance to parry the other. So, the more people or monsters attacking you, the lower your chances to parry any one attacker. -   Grab Bag 11/05/04
			// Your chance to parry is affected by the number of attackers, the size of the weapon youre using, and your spec in parry.

			// Parry % = (5% + 0.5% * Parry) / # of Attackers
			// Parry: (((Dex*2)-100)/40)+(Parry/2)+(Mastery of P*3)+5. < Possible relation to buffs
			// So, if you have parry of 20 you will have a chance of parrying 15% if there is one attacker. If you have parry of 20 you will have a chance of parrying 7.5%, if there are two attackers.
			// From Grab Bag: "Dual wielders throw an extra wrinkle in. You have half the chance of shield blocking a dual wielder as you do a player using only one weapon. Your chance to parry is halved if you are facing a two handed weapon, as opposed to a one handed weapon."
			// So, when facing a 2H weapon, you may see a penalty to your evade.

			// 120 degrees angle according to https://www.chadwickgjohnson.com/data/20080715114516/index.html.

			// [BT] Added siege attack check.
			if (IsCrowdControlled || IsSitting || IsCasting || ad.AttackType == eAttackType.Siege)
				return 0;

			double parryChance = 0;
			GamePlayer player = this as GamePlayer;

			if (ad.IsMeleeAttack)
			{
				if (player != null)
				{
					// BladeBarrier overwrites all parrying, 90% chance to parry any attack, does not consider other bonuses to parry.
					// They still need an active weapon to parry with BladeBarrier.
					// Outdated.
					/*if (player.EffectList.GetOfType<BladeBarrierEffect>() != null && ActiveWeapon != null)
						return 0.90;*/

					if (player.HasSpecialization(Specs.Parry) || player.effectListComponent.ContainsEffectForEffectType(eEffect.ParryBuff))
					{
						if (IsObjectInFront(ad.Attacker, 120) &&
							ActiveWeapon != null &&
							(eObjectType) ActiveWeapon.Object_Type is not eObjectType.RecurveBow &&
							(eObjectType) ActiveWeapon.Object_Type is not eObjectType.Longbow &&
							(eObjectType) ActiveWeapon.Object_Type is not eObjectType.CompositeBow &&
							(eObjectType) ActiveWeapon.Object_Type is not eObjectType.Crossbow &&
							(eObjectType) ActiveWeapon.Object_Type is not eObjectType.Fired)
						{
							parryChance = GetModified(eProperty.ParryChance);
						}
					}
				}
				else if (this is GameNPC && IsObjectInFront(ad.Attacker, 120))
					parryChance = GetModified(eProperty.ParryChance);

				if (parryChance > 0)
				{
					parryChance *= 0.001;

					// Parry chance is reduced by the number of attackers.
					// The penalty was reduced in 1.87.
					if (player != null && attackerCount > 0)
						parryChance /= attackerCount;

					// Reduce chance by attacker's defense penetration.
					parryChance *= 1 - ad.DefensePenetration;

					if (ad.AttackType is eAttackType.MeleeTwoHand)
						parryChance *= ad.Attacker.TwoHandedDefensePenetrationFactor;

					// Infiltrator RR5.
					// Outdated.
					/*if (player != null)
					{
						OverwhelmEffect Overwhelm = player.EffectList.GetOfType<OverwhelmEffect>();

						if (Overwhelm != null)
							parryChance = Math.Max(parryChance - OverwhelmAbility.BONUS, 0);
					}*/

					if (parryChance > Properties.PARRY_CAP && player != null && ad.Target is GamePlayer)
						parryChance = Properties.PARRY_CAP;
				}
			}

			return parryChance;
		}

		public virtual double TryBlock(AttackData ad, bool isGuard, out int shieldSize)
		{
			// 1.Quality does not affect the chance to block at this time.  Grab Bag 3/7/03
			// 2.Condition and enchantment increases the chance to block  Grab Bag 2/27/03
			// 3.There is currently no hard cap on chance to block  Grab Bag 2/27/03 and 8/16/02
			// 4.Dual Wielders (enemy) decrease the chance to block  Grab Bag 10/18/02
			// 5.Block formula: Shield = base 5% + .5% per spec point. Then modified by dex (.1% per point of dex above 60 and below 300?). Further modified by condition, bonus and shield level
			// 8.The shields size only makes a difference when multiple things are attacking you  a small shield can block one attacker, a medium shield can block two at once, and a large shield can block three.  Grab Bag 4/4/03

			/*
			 * Q: How do blocking and parrying work?
			 * 
			 * A: Both of these skills use dexterity, and the quality of your shield/weapon, to create a numerical value.
			 * That value is compared to your opponents weapon skill value to determine your chances to block or parry.
			 * If the numbers are equal, your base chance is determined entirely by your skill level.
			 * Also, before this comparison happens, the game looks to see if your opponent is in your forward arc.
			 * To determine that arc, make a 120 degree angle, and put yourself at the point.
			 * Dual wielders throw an extra wrinkle in. You have half the chance of shield blocking a dual wielder as you do a player using only one weapon.
			 * Your chance to parry is halved if you are facing a two handed weapon, as opposed to a one handed weapon.
			 * If you have multiple attackers, your chance to parry any one attack (which is determined in part by your skill in parry) will be divided by the number of attackers.
			 * Blocking is a little different. Your chances of blocking multiple opponents partly depends on the size of your shield. (One opponent for small, two for medium, three for large.)
			 * You will have no chance to shield block any more than that number in any given round of combat.
			*/

			// From Prima guide:
			// "Your chance to block arrows from a same-level
			// archer with your shield is 30%. This is modified
			// by Shield spec, quality and condition of the
			// shield, and the Engage skill."

			// From 1.34 patch notes:
			// The base chance to block a same-level archer is 30%, if your shield specialization is maxed for your level this can reach 60%.
			// Quality and condition act as modifiers to this chance, if your skill-based chance was 50%,
			// your Shield had a quality of 90% and a condition of 88%,then your actual chance to block would be 40%.

			// From 1.34 patch notes:
			// Using the Engage skill gives a base 95% chance to block arrows fired by your target.
			// How many archers you can block attacks from is determined by the size of the shield, the same as Melee targets.
			// You can Engage one archer and still get normal blocking chances against other archers you are facing, if you have a Medium or Large shield.
			// Essentially, Engage works exactly the same against arrows as it does against melee attacks.

			// "Visible arc" for block and guard according to https://www.chadwickgjohnson.com/data/20080715114502/index.html (2002)
			// Note: Visible angle might refer to the "Your target is not visible!" message when attacking something outside the 120 degrees arc.
			// 120 degrees angle for block (and maybe Guard) according to https://www.chadwickgjohnson.com/data/20080715114516/index.html (2002).
			// 120 for both block and Guard according to http://web.archive.org/web/20040210014020/http://guides.rpgaheris.com/paladin.htm#_Toc57081020 (2003~2004).
			// 180 for Guard according to https://www.chadwickgjohnson.com/data/20110518210634/index.html (2010).
			// 180 for block according to: https://www.darkageofcamelot.com/2017/03/09/friday-grab-bag-03102017/ (2017).
			// 180 on Live for both block and Guard (2026).
			// Based on this, it seems the angle for block and Guard was changed from 120 to 180 somewhere between 2002~2003 and ~2010.

			// Shield size isn't meant be used by Guard.
			shieldSize = 0;

			// [BT] Added siege attack check.
			if (IsCrowdControlled || IsSitting || IsCasting || ad.AttackType == eAttackType.Siege)
				return 0;

			if (!IsObjectInFront(ad.Attacker, 120))
				return 0;

			double blockChance;
			DbInventoryItem shield = ActiveLeftWeapon;
			GamePlayer player = this as GamePlayer;

			if (player != null)
			{
				if (shield == null || (eObjectType) shield.Object_Type is not eObjectType.Shield)
					return 0;

				// Only players require a shield size. NPCs don't use block rounds.
				shieldSize = Math.Max(shield.Type_Damage, 1);
			}

			if (player != null)
			{
				if (!player.HasAbility(Abilities.Shield))
					return 0;

				bool hasValidWeaponSetup = player.ActiveWeapon == null || player.ActiveWeapon.Item_Type is Slot.RIGHTHAND || player.ActiveWeapon.Item_Type is Slot.LEFTHAND;

				if (!hasValidWeaponSetup)
					return 0;

				blockChance = GetModified(eProperty.BlockChance) * 0.001;
				blockChance *= shield.Quality * 0.01 * shield.ConditionPercent * 0.01;

				// Increase block chance by 25% if the attack is ranged, which simulates a base of 30%.
				if (ad.AttackType is eAttackType.Ranged)
					blockChance += 0.25;
			}
			else
				blockChance = GetModified(eProperty.BlockChance) * 0.001;

			// 5% additional chance to guard with each Guard level.
			if (isGuard)
				blockChance += GetAbilityLevel(Abilities.Guard) * 0.05;

			// Engage mechanics are not fully known.
			// Traditionally, people would sometimes put only a few points in Shield to get it, hinting that it provided a good block chance even at low spec.
			// It is also apparently meant to work with Guard.
			if (IsEngaging)
			{
				EngageECSGameEffect engage = EffectListService.GetEffectOnTarget(this, eEffect.Engage) as EngageECSGameEffect;

				if (IsValidEngageState(engage, attackComponent, ad) && CanEngageTarget(engage, player))
				{
					if (!HasSufficientEndurance())
						engage.Cancel(false, true);
					else
					{
						// This is a guess, and is based on the patch notes stating that the base block chance against arrows is 30% (so +25% from the normal base), and is 95% with engage.
						// 65% is the difference between both, and gives a base block chance of 70% against melee attacks, before spec and stats.
						blockChance += 0.65;
						ConsumeEngageEndurance(player);
					}
				}
			}

			blockChance *= 1 - ad.DefensePenetration;

			if (ad.AttackType is eAttackType.MeleeDualWield)
				blockChance *= ad.Attacker.DualWieldDefensePenetrationFactor;

			// Outdated / irrelevant code for 1.65. Leaving it here for reference.
			/*if (!isGuard)
			{
				// Infiltrator RR5.
				if (player != null)
				{
					OverwhelmEffect Overwhelm = player.EffectList.GetOfType<OverwhelmEffect>();

					if (Overwhelm != null)
						blockChance = Math.Max(blockChance - OverwhelmAbility.BONUS, 0);
				}

				// This was added in 1.74, then superseded in 1.96 with a 60% cap.
				// Possibly intended to be applied in RvR or PvE only.
				if (shieldSize == 1 && blockChance > 0.8)
					blockChance = 0.8;
				else if (shieldSize == 2 && blockChance > 0.9)
					blockChance = 0.9;
				else if (shieldSize == 3 && blockChance > 0.99)
					blockChance = 0.99;
			}*/

			// RvR cap. Engage shouldn't be affected by it: https://darkageofcamelot.com/article/friday-grab-bag-11032017
			if (!IsEngaging && blockChance > Properties.BLOCK_CAP && player != null && ad.Target is GamePlayer)
				blockChance = Properties.BLOCK_CAP;

			return blockChance;
		}

		private static bool IsValidEngageState(EngageECSGameEffect engage, AttackComponent attackComponent, AttackData ad)
		{
			return engage != null && attackComponent.AttackState && engage.EngageTarget == ad.Attacker;
		}

		private static bool CanEngageTarget(EngageECSGameEffect engage, GamePlayer player)
		{
			if (engage.EngageTarget.LastAttackedByEnemyTick <= GameLoop.GameLoopTime - EngageAbilityHandler.ENGAGE_ATTACK_DELAY_TICK)
				return true;

			player?.Out.SendMessage($"{engage.EngageTarget.GetName(0, true)} has been attacked recently and you are unable to engage.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			return false;
		}

		private bool HasSufficientEndurance()
		{
			return Endurance >= EngageAbilityHandler.ENGAGE_ENDURANCE_COST;
		}

		private void ConsumeEngageEndurance(GamePlayer player)
		{
			Endurance -= EngageAbilityHandler.ENGAGE_ENDURANCE_COST;
			player?.Out.SendMessage("You concentrate on blocking the blow!", eChatType.CT_Items, eChatLoc.CL_SystemWindow);
		}

		/// <summary>
		/// Modify the attack done to this living.
		/// This method offers us a chance to modify the attack data prior to the living taking damage.
		/// </summary>
		/// <param name="attackData">The attack data for this attack</param>
		public virtual void ModifyAttack(AttackData attackData)
		{
			RvRLevelGapDamageAdjustment.Apply(attackData);
		}

		/// <summary>
		/// This method is called whenever this living
		/// should take damage from some source
		/// </summary>
		/// <param name="source">the damage source</param>
		/// <param name="damageType">the damage type</param>
		/// <param name="damageAmount">the amount of damage</param>
		/// <param name="criticalAmount">the amount of critical damage</param>
		public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
		{
			if (source is GamePlayer playerSource)
			{
				double damageMultiplier = playerSource.GMPowers.DamageMultiplier;
				damageAmount = ApplyDamageMultiplier(damageAmount, damageMultiplier);
				criticalAmount = ApplyDamageMultiplier(criticalAmount, damageMultiplier);
			}

			base.TakeDamage(source, damageType, damageAmount, criticalAmount);

			double damageDealt = damageAmount + criticalAmount;

			if (source is GameNPC npcSource && npcSource.Brain is IControlledBrain brain)
				source = brain.GetLivingOwner();

			if (source is GameLiving livingSource && source != this)
			{
				if (source is not GamePlayer attackerPlayer)
				{
					AddXPGainer(livingSource, damageDealt);

					if (livingSource is GameNPC npcAttacker && npcAttacker.Brain is AttackOwnerBrain attackOwnerBrain && attackOwnerBrain.m_sttCaster != null)
						AddXPGainer(attackOwnerBrain.m_sttCaster, damageDealt);
				}
				else
				{
					// Apply Mauler RA5L
					GiftOfPerizorEffect GiftOfPerizor = EffectList.GetOfType<GiftOfPerizorEffect>();
					if (GiftOfPerizor != null)
					{
						int difference = (int) (0.25 * damageDealt); // RA absorb 25% damage
						damageDealt -= difference;
						GamePlayer TheMauler = this.TempProperties.GetProperty<GamePlayer>("GiftOfPerizorOwner");
						if (TheMauler != null && TheMauler.IsAlive)
						{
							// Calculate mana using %. % is calculated with target maxhealth and damage difference, apply this % to mauler maxmana
							double manareturned = (difference / this.MaxHealth * TheMauler.MaxMana);
							TheMauler.ChangeMana(source, eManaChangeType.Spell, (int) manareturned);
						}
					}

					if (attackerPlayer.Group != null)
					{
						foreach (GameLiving living in attackerPlayer.Group.GetMembersInTheGroup())
						{
							if (IsWithinRadius(living, WorldMgr.MAX_EXPFORKILL_DISTANCE) && living.ObjectState is eObjectState.Active)
							{
								if (living == attackerPlayer)
									AddXPGainer(living, damageDealt);
								else
									AddXPGainer(living, 0);
							}
						}
					}
					else
						AddXPGainer(livingSource, damageDealt);
				}
			}

			/*
			//[Freya] Nidel: Use2's Flask
			if(this is GamePlayer)
			{
				bool isFatalBlow = (damageAmount + criticalAmount) >= Health;

				if (isFatalBlow)
				{
					GameSpellEffect deadFlask = SpellHandler.FindEffectOnTarget(this, "DeadFlask");
					if(deadFlask != null)
					{
						if(Util.Chance((int)deadFlask.Spell.Value))
						{
							if (IsLowHealth)
								Notify(GameLivingEvent.LowHealth, this, null);
							return;
						}
					}
				}
			}*/

			Health -= damageAmount + criticalAmount;

			// [BT] Track damage for keep siege activity
			if (source is GamePlayer damageDealer)
			{
				int totalDamage = damageAmount + criticalAmount;

				// Distinguish between siege damage (to siege equipment) and regular combat damage
				if (this is GameSiegeWeapon)
					KeepSiegeService.TrackSiegeDamage(damageDealer, totalDamage);
				else
					KeepSiegeService.TrackDamageDealt(damageDealer, this, totalDamage);
			}

			// Protect calls to Die, since most overrides aren't thread safe.
			if (!IsAlive && _dieLock.TryEnter())
			{
				try
				{
					if (!IsBeingHandledByReaperService)
						Die(source);
				}
				finally
				{
					_dieLock.Exit();
				}
			}
		}

        public override void TakeDamage(AttackData ad)
        {
            base.TakeDamage(ad);
			if (ad.Attacker != null && ad.SpellHandler != null && ad.SpellHandler.Spell.Radius > 0 && (ad.SpellHandler.Spell.SpellType == eSpellType.DamageOverTime || ad.SpellHandler.Spell.SpellType == eSpellType.DamageOverTimeNoVariance))
            {
                double damageDealt = ad.Damage + ad.CriticalDamage;

				/*lock (m_AoEDotDamageReceivedLock)
				{
					m_AoEDotDamageReceived[ad.Attacker] = m_AoEDotDamageReceived.TryGetValue(ad.Attacker, out double value) ? value + damageDealt : damageDealt;
				}*/
				m_AoEDotDamageReceived += damageDealt;
			}


        }
		public double AoEDoTDamageReceivedPercent
		{
			get
			{
				return AoEDotDamageReceived / MaxHealth;
			}
		}

		private static int ApplyDamageMultiplier(int damage, double multiplier)
		{
			if (damage <= 0 || multiplier == 1.0)
				return damage;

			return (int) Math.Min(int.MaxValue, damage * multiplier);
		}

		private readonly Lock _dieLock = new();

		/// <summary>
		/// Called on the attacker when attacking an enemy.
		/// </summary>
		public virtual void OnAttackEnemy(AttackData ad)
		{
			// Note that this function is called whenever an attack is made, regardless of whether that attack was successful.
			// i.e. missed melee swings and resisted spells still trigger this.

			if (ad == null)
				return;

			if (this is GamePlayer player)
				player.Stealth(false);

			TryCancelMovementSpeedBuffs(ad, true);
            
			var oProcEffects = effectListComponent.GetSpellEffects(eEffect.OffensiveProc);

			// Offensive procs.
			if (ad.Attacker == this && oProcEffects != null && ad.AttackType is not eAttackType.Spell and not eAttackType.Siege && ad.AttackResult != eAttackResult.Missed)
			{
				for (int i = 0; i < oProcEffects.Count; i++)
				{
					ECSGameSpellEffect oProcEffect = oProcEffects[i];
					(oProcEffect.SpellHandler as OffensiveProcSpellHandler).EventHandler(ad);
				}
			}

			DirtyTricksECSGameEffect dt = EffectListService.GetAbilityEffectOnTarget(this, eEffect.DirtyTricks) as DirtyTricksECSGameEffect;
			dt?.EventHandler(ad);

			TripleWieldECSGameEffect tw = EffectListService.GetAbilityEffectOnTarget(this, eEffect.TripleWield) as TripleWieldECSGameEffect;
			tw?.EventHandler(ad);

			if (ad.Target != this)
			{
				if (this is GameNPC || ad.Target is GameNPC || ad.Target.Realm is eRealm.None || Realm is eRealm.None)
					LastAttackTickPvE = GameLoop.GameLoopTime;
				else
					LastAttackTickPvP = GameLoop.GameLoopTime;
			}

			// Don't cancel offensive focus spell.
			if (ad.AttackType is not eAttackType.Spell)
				castingComponent.CancelFocusSpells(false);
		}

		/// <summary>
		/// This method is called at the end of the attack sequence to
		/// notify objects if they have been attacked/hit by an attack
		/// </summary>
		/// <param name="ad">information about the attack</param>
		public virtual void OnAttackedByEnemy(AttackData ad)
		{
			HandleControlledPetCombatMessageOnAttacked(ad);

			// Note that this function is called whenever an attack is received, regardless of whether that attack was successful.
			// i.e. missed melee swings and resisted spells still trigger this.

			if (ad == null)
				return;

			HandleCrowdControlOnAttacked(ad);

			if (!ad.IsHit || !ad.CausesCombat)
				return;

			TryCancelMovementSpeedBuffs(ad, false);

			if (ad.AttackType is not eAttackType.Spell || ad.Damage != 0)
			{
				// [BT] Shadow run check.
				if (IsStealthed && !effectListComponent.ContainsEffectForEffectType(eEffect.Vanish) && !effectListComponent.ContainsEffectForEffectType(eEffect.ShadowRun))
					Stealth(false);
			}

			if (this is GameNPC gameNpc && ActiveWeaponSlot is eActiveWeaponSlot.Distance && IsWithinRadius(ad.Attacker, 150))
				gameNpc.StartAttackWithMeleeWeapon(ad.Attacker);

			attackComponent.AddAttacker(ad);

			if (ad.Attacker != this)
			{
				if (this is GameNPC || ad.Attacker is GameNPC || ad.Attacker.Realm is eRealm.None || Realm is eRealm.None)
				{
					if (CombatStartTickPvE <= 0 || !InCombatPvE)
						CombatStartTickPvE = GameLoop.GameLoopTime;

					LastAttackedByEnemyTickPvE = GameLoop.GameLoopTime;
				}
				else
					LastAttackedByEnemyTickPvP = GameLoop.GameLoopTime;
			}

			// Melee attack that actually caused damage.
			if (ad.IsMeleeAttack && ad.Damage > 0)
			{
				// Handle ablatives.
				List<ECSGameSpellEffect> effects = effectListComponent.GetSpellEffects(eEffect.AblativeArmor);

				for (int i = 0; i < effects.Count; i++)
				{
					if (effects[i] is not AblativeArmorECSGameEffect effect)
						continue;

					AblativeArmorSpellHandler ablativeArmorSpellHandler = effect.SpellHandler as AblativeArmorSpellHandler;

					if (!ablativeArmorSpellHandler.MatchingDamageType(ref ad))
						continue;

					int ablativeHp = effect.RemainingValue;
					double absorbPercent = AblativeArmorSpellHandler.ValidateSpellDamage((int) effect.SpellHandler.Spell.Damage);
					int damageAbsorbed = (int) (0.01 * absorbPercent * (ad.Damage + ad.CriticalDamage));

					if (damageAbsorbed > ablativeHp)
						damageAbsorbed = ablativeHp;

					ablativeHp -= damageAbsorbed;
					ad.Damage -= damageAbsorbed;

					(effect.SpellHandler as AblativeArmorSpellHandler).OnDamageAbsorbed(ad, damageAbsorbed);

					if (ad.Target is GamePlayer playerTarget)
						playerTarget.Out.SendMessage(LanguageMgr.GetTranslation(playerTarget.Client, "AblativeArmor.Target", damageAbsorbed), eChatType.CT_Spell, eChatLoc.CL_SystemWindow);

					if (ad.Attacker is GamePlayer playerAttacker)
						playerAttacker.Out.SendMessage(LanguageMgr.GetTranslation(playerAttacker.Client, "AblativeArmor.Attacker", damageAbsorbed), eChatType.CT_Spell, eChatLoc.CL_SystemWindow);

					if (ablativeHp <= 0)
						effect.End();
					else
						effect.RemainingValue = ablativeHp;
				}
			}

			// Handle DefensiveProcs.
			List<ECSGameSpellEffect> dProcEffects = effectListComponent.GetSpellEffects(eEffect.DefensiveProc);

			// [BT] Siege check
			if (ad.Target == this && dProcEffects != null && ad.AttackType is not eAttackType.Spell and not eAttackType.Siege)
			{
				for (int i = 0; i < dProcEffects.Count; i++)
					(dProcEffects[i].SpellHandler as DefensiveProcSpellHandler).EventHandler(ad);
			}
		}

		private void HandleControlledPetCombatMessageOnAttacked(AttackData ad)
		{
			if (ad.AttackType is eAttackType.Spell)
			{
				if (ad.Damage > 0 && this is GameNPC npc && npc.Brain is IControlledBrain controlledBrain)
				{
					GamePlayer player = controlledBrain.GetPlayerOwner();

					if (player != null)
					{
						string modMessage = string.Empty;

						if (ad.Modifier > 0)
							modMessage = $" (+{ad.Modifier})";
						else if (ad.Modifier < 0)
							modMessage = $" ({ad.Modifier})";

						player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameLiving.AttackData.HitsForDamage"), ad.Attacker.GetName(0, true), ad.Target.Name, ad.Damage, modMessage), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);

						if (ad.CriticalDamage > 0)
							player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameLiving.AttackData.CriticallyHitsForDamage"), ad.Attacker.GetName(0, true), ad.Target.Name, ad.CriticalDamage), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
					}
				}
			}
			else
			{
				if (ad.Attacker is GameNPC npc && npc.Brain is IControlledBrain brain)
				{
					GamePlayer player = brain.GetPlayerOwner();

					if (player != null)
					{
						switch (ad.AttackResult)
						{
							case eAttackResult.HitStyle:
							case eAttackResult.HitUnstyled:
							{
								string modMessage;

								if (ad.Modifier > 0)
									modMessage = $" (+{ad.Modifier})";
								else if (ad.Modifier < 0)
									modMessage = $" ({ad.Modifier})";
								else
									modMessage = string.Empty;

								string attackTypeMsg;

								if (ad.AttackType is eAttackType.Ranged)
									attackTypeMsg = "shoots";
								else
									attackTypeMsg = "attacks";

								if (ad.AttackResult is eAttackResult.HitStyle)
								{
									string damageAmount = $" (+{ad.StyleDamage}, GR: {ad.Style.GrowthRate})";
									string message = LanguageMgr.GetTranslation(player.Client.Account.Language, "StyleProcessor.ExecuteStyle.PerformPerfectly", ad.Style.Name, damageAmount);
									player.Out.SendMessage(message, eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);
								}

								player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameLiving.AttackData.YourHits"),
									ad.Attacker.Name, attackTypeMsg, ad.Target.GetName(0, false), ad.Damage, modMessage),
									eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);

								if (ad.CriticalDamage > 0)
								{
									player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameLiving.AttackData.YourCriticallyHits"),
										ad.Attacker.Name, ad.Target.GetName(0, false), ad.CriticalDamage) + $" ({ad.CriticalChance}%)",
										eChatType.CT_YouHit,eChatLoc.CL_SystemWindow);
								}

								break;
							}
							case eAttackResult.Missed:
							{
								if (!string.IsNullOrEmpty(ad.BroadcastMessage))
									player.Out.SendMessage($"{ad.BroadcastMessage} ({ad.MissChance:0.##}%)", eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);

								break;
							}
							default:
							{
								if (!string.IsNullOrEmpty(ad.BroadcastMessage))
									player.Out.SendMessage(ad.BroadcastMessage, eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);

								break;
							}
						}
					}
				}

				if (ad.Target is GameNPC npcTarget && npcTarget.Brain is IControlledBrain targetBrain)
				{
					GamePlayer player = targetBrain.GetPlayerOwner();

					if (player != null)
					{
						switch (ad.AttackResult)
						{
							case eAttackResult.Blocked:
							{
								player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameLiving.AttackData.Blocked"), ad.Attacker.GetName(0, true), ad.Target.Name), eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                                if (player is BTPlayer defenderBtPlayer)
                                {
                                    defenderBtPlayer.WebSocket?.SendFloatingUiEvent(FloatingUiEventType.YouBlocked);
                                }
								break;
							}
							case eAttackResult.Parried:
							{
								player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameLiving.AttackData.Parried"), ad.Attacker.GetName(0, true), ad.Target.Name), eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                                if (player is BTPlayer defenderBtPlayer)
                                {
                                    defenderBtPlayer.WebSocket?.SendFloatingUiEvent(FloatingUiEventType.YouParried);
                                }
								break;
							}
							case eAttackResult.Evaded:
							{
								player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameLiving.AttackData.Evaded"), ad.Attacker.GetName(0, true), ad.Target.Name), eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                                if (player is BTPlayer defenderBtPlayer)
                                {
                                    defenderBtPlayer.WebSocket?.SendFloatingUiEvent(FloatingUiEventType.YouEvaded);
                                }
								break;
							}
							case eAttackResult.Fumbled:
							{
								player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameLiving.AttackData.Fumbled"), ad.Attacker.GetName(0, true)), eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                                if (player is BTPlayer defenderBtPlayer)
                                {
                                    defenderBtPlayer.WebSocket?.SendFloatingUiEvent(FloatingUiEventType.Fumbled);
                                }
								break;
							}
							case eAttackResult.Missed:
							{
								if (ad.AttackType is eAttackType.Spell)
									break;

								player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameLiving.AttackData.Misses"), ad.Attacker.GetName(0, true), ad.Target.Name), eChatType.CT_Action, eChatLoc.CL_SystemWindow);
                                if (player is BTPlayer defenderBtPlayer)
                                {
                                    defenderBtPlayer.WebSocket?.SendFloatingUiEvent(FloatingUiEventType.Missed);
                                }
								break;
							}
							case eAttackResult.HitStyle:
							case eAttackResult.HitUnstyled:
							{
								string modMessage;

								if (ad.Modifier > 0)
									modMessage = $" (+{ad.Modifier})";
								else if (ad.Modifier < 0)
									modMessage = $" ({ad.Modifier})";
								else
									modMessage = string.Empty;

								player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameLiving.AttackData.HitsForDamage"), ad.Attacker.GetName(0, true), ad.Target.Name, ad.Damage, modMessage), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);

								if (ad.CriticalDamage > 0)
									player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameLiving.AttackData.CriticallyHitsForDamage"), ad.Attacker.GetName(0, true), ad.Target.Name, ad.CriticalDamage), eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);

								break;
							}
							default:
								break;
						}
					}
				}
			}
		}

		/// <summary>
		/// Attempt to break/remove CC spells on this living. Returns true if any CC spells were removed.
		/// </summary>
		public virtual bool HandleCrowdControlOnAttacked(AttackData ad)
		{
			if (ad == null || !ad.IsHit)
				return false;

			bool removeMez = false;
			bool removeMovementSpeedDebuff = false;

			// Attack was Melee
			if (ad.AttackType is not eAttackType.Spell)
			{
				switch (ad.AttackResult)
				{
					case eAttackResult.HitStyle:
					case eAttackResult.HitUnstyled:
					{
						removeMez = true;
						removeMovementSpeedDebuff = true;
						break;
					}
					case eAttackResult.Blocked:
					case eAttackResult.Evaded:
					case eAttackResult.Fumbled:
					case eAttackResult.Missed:
					case eAttackResult.Parried:
					{
						// Missed melee swings still break mez.
						removeMez = true;
						break;
					}
				}
			}
			// Attack was a Spell. Note that a spell being resisted does not mean it does not break mez.
			else
			{
				if (ad.Damage > 0)
				{
					// Any damage breaks mez and snare/root.
					// [BT] Damage shield spells no longer break roots and snares.
					if (ad.SpellHandler is not DamageShieldSpellHandler)
					{
						removeMez = true;
						removeMovementSpeedDebuff = true;
					}
				}
				else if (ad.SpellHandler is
						NearsightSpellHandler or
						AmnesiaSpellHandler or
						DiseaseSpellHandler or
						SpeedDecreaseSpellHandler or
						StunSpellHandler or
						ConfusionSpellHandler or
						AbstractResistDebuff)
				{
					// Non-damaging spells that always break mez.
					removeMez = true;
				}
				else if (this is GameNPC npc && ad.SpellHandler is PropertyChangingSpell && !ad.SpellHandler.HasPositiveEffect && ad.Damage == 0 && ad.SpellHandler.Spell.IsInstantCast)
				{
					// Controlled pets should not lose mezz when a non-damaging stat debuff lands on them.
				}
				else if (ad.IsSpellResisted && ad.SpellHandler is not MesmerizeSpellHandler)
					removeMez = true;
			}

			foreach (ECSGameEffect effect in effectListComponent.GetEffects())
			{
				switch (effect.EffectType)
				{
					case eEffect.Mez:
					{
						if (removeMez)
							effect.End();

						break;
					}
					case eEffect.MovementSpeedDebuff:
					{
						if (removeMovementSpeedDebuff &&
							effect is ECSGameSpellEffect spellEffect &&
							spellEffect.SpellHandler.Spell.SpellType is not eSpellType.UnbreakableSpeedDecrease and not eSpellType.PreventFlight)
						{
							effect.End();
						}

						break;
					}
					case eEffect.Ichor:
					{
						if (removeMovementSpeedDebuff)
							effect.End();

						break;
					}
				}
			}

			return removeMez || removeMovementSpeedDebuff;
		}

		public virtual void TryCancelMovementSpeedBuffs(AttackData attackData, bool isAttacker)
		{
			// Cancel movement speed buffs on the attacker and the target of the attack.
			if (effectListComponent.ContainsEffectForEffectType(eEffect.MovementSpeedBuff))
			{
				var effects = effectListComponent.GetSpellEffects(eEffect.MovementSpeedBuff);

				foreach (ECSGameSpellEffect effect in effects)
				{
					// Ignore Whip of Encouragement; Tracker, Chaser, Pursuer Enhancement.
					// Relying on the `Spell.Target` property to identify these.
					if (effect.SpellHandler.Spell.Target is eSpellTarget.PET)
						continue;

					// [BT] Check if speed is from Charge, if so don't cancel.
					if (effect.SpellHandler.Spell.ID == ChargeAbility.SPELL_ID)
						continue;

					if (ShouldBeCancelled(attackData, effect))
					{
						if (effect.SpellHandler.Spell.SpellType is eSpellType.SpellcraftSpeedEnhancement)
							effect.Disable();
						else
							effect.End();
					}
				}
			}

			// [BT] No idea.
			if (isAttacker && effectListComponent.ContainsEffectForEffectType(eEffect.SpeedOfSound))
			{
				var sosEffect = effectListComponent.GetAbilityEffects(eEffect.SpeedOfSound);
                foreach (var sos in sosEffect)
                {
                    sos.End();
                }
            }

			// Cancel movement speed buffs on the owner of a controlled mob that is attacking.
			if (isAttacker && this is GameNPC npc && npc.Brain is ControlledMobBrain npcBrain)
			{
				var ownerEffects = npcBrain.Owner.effectListComponent.GetSpellEffects(eEffect.MovementSpeedBuff);

				foreach (ECSGameSpellEffect effect in ownerEffects)
				{
					if (ShouldBeCancelled(attackData, effect))
					{
						if (effect.SpellHandler.Spell.SpellType is eSpellType.SpellcraftSpeedEnhancement)
							effect.Disable();
						else
							effect.End();
					}
				}

				// Also cancel Speed of Sound on the owner if the pet attacks.
				if (npcBrain.Owner.effectListComponent.ContainsEffectForEffectType(eEffect.SpeedOfSound))
				{
					var sosEffect = npcBrain.Owner.effectListComponent.GetAbilityEffects(eEffect.SpeedOfSound);
					foreach (var sos in sosEffect)
						sos.End();
				}
			}

			static bool ShouldBeCancelled(AttackData attackData, ECSGameSpellEffect effect)
			{
				// Cancel movement speed buffs if the attack did any damage or is a taunt spell.
				// Non-pulsing movement speed buffs are always canceled.
				return attackData.Damage > 0 || !effect.SpellHandler.Spell.IsPulsing || attackData.SpellHandler?.Spell.SpellType is eSpellType.Taunt;
			}
		}

		/// <summary>
		/// This method is called whenever this living is dealing
		/// damage to some object
		/// </summary>
		/// <param name="ad">AttackData</param>
		public virtual void DealDamage(AttackData ad)
		{
			ad.Target.TakeDamage(ad);
		}

		/// <summary>
		/// Adds a object to the list of objects that will gain xp
		/// after this living dies
		/// </summary>
		/// <param name="xpGainer">the xp gaining object</param>
		/// <param name="damageAmount">the amount of damage, float because for groups it can be split</param>
		public virtual void AddXPGainer(GameLiving xpGainer, double damageAmount)
		{
			if (xpGainer is GamePlayer player)
			{
				// Keep an inverse index so a disconnect can remove this player from only the
				// living objects that reference it. The per-player lock makes cleanup atomic
				// with adding the XP entry, so a late hit cannot re-root a deleted player.
				if (!player.TryAddXPGainer(this, damageAmount))
					return;
			}
			else
				AddXPGainerEntry(xpGainer, damageAmount);

			// Track player participants in current combat session
			AddCombatSessionParticipant(xpGainer);

			// Track PvP fight start for fight metrics
			if (ServerProperties.Properties.ENABLE_1V1_FIGHT_TRACKING &&
			    xpGainer is GamePlayer attacker && this is GamePlayer defender && attacker.Realm != defender.Realm)
			{
				Services.PvPFightTrackingService.OnPlayerEnterPvPCombat(attacker, defender);
			}

			if (ServerProperties.Properties.ENABLE_GROUP_FIGHT_TRACKING &&
			    xpGainer is GamePlayer gfAttacker && this is GamePlayer gfDefender && gfAttacker.Realm != gfDefender.Realm)
			{
				Services.PvPFightTrackingService.OnGroupPvPDamage(gfAttacker, gfDefender, damageAmount);
			}
		}

		internal void AddXPGainerEntry(GameLiving xpGainer, double damageAmount)
		{
			lock (XpGainersLock)
			{
				m_xpGainers[xpGainer] = m_xpGainers.TryGetValue(xpGainer, out double value) ? value + damageAmount : damageAmount;
			}
		}

		internal void RemoveXPGainer(GameLiving xpGainer)
		{
			if (xpGainer == null)
				return;

			lock (XpGainersLock)
				m_xpGainers.Remove(xpGainer);

			if (xpGainer is GamePlayer player)
			{
				player.RemoveXPGainerSource(this);
				lock (CombatSessionLock)
					m_combatSessionParticipants.Remove(player);
			}
		}

		/// <summary>
		/// Clears XP and combat-session references while also releasing the inverse player index.
		/// </summary>
		public void ClearXPGainers()
		{
			if (this is GameNPC)
				CombatStartTickPvE = 0;

			List<GamePlayer> players = null;
			lock (XpGainersLock)
			{
				foreach (GameLiving xpGainer in m_xpGainers.Keys)
				{
					if (xpGainer is GamePlayer player)
						(players ??= new List<GamePlayer>()).Add(player);
				}

				m_xpGainers.Clear();
			}

			lock (CombatSessionLock)
				m_combatSessionParticipants.Clear();

			if (players == null)
				return;

			foreach (GamePlayer player in players)
				player.RemoveXPGainerSource(this);
		}

		// Temporary locks to help a little with the race condition mess around health, endurance, and power.
		// This is mainly helpful for concurrent heals / regen ticks. Attacks don't do damage via `ChangeHealth`.
		private Lock _changeHealthLock = new();
		private Lock _changeManaLock = new();
		private Lock _changeEnduranceLock = new();

		/// <summary>
		/// Changes the health
		/// </summary>
		/// <param name="changeSource">the source that inited the changes</param>
		/// <param name="healthChangeType">the change type</param>
		/// <param name="changeAmount">the change amount</param>
		/// <returns>the amount really changed</returns>
		public virtual int ChangeHealth(GameObject changeSource, eHealthChangeType healthChangeType, int changeAmount)
		{
			lock (_changeHealthLock)
			{
				int oldHealth = Health;

				if (oldHealth <= 0)
					return 0;

				Health += changeAmount;
				int healthChanged = Health - oldHealth;

				//Notify our enemies that we were healed by other means than
				//natural regeneration, this allows for aggro on healers!
				if (healthChanged > 0 && healthChangeType != eHealthChangeType.Regenerate)
				{
					EnemyHealedEventArgs args = new(this, changeSource, healthChangeType, healthChanged);

					foreach (GameLiving attacker in attackComponent.AttackerTracker.Attackers)
					{
						if (attacker is not GameLiving attackerLiving)
							continue;

						attackerLiving.Notify(GameLivingEvent.EnemyHealed, attacker, args);
					}
				}

				return healthChanged;
			}
		}

		/// <summary>
		/// Changes the mana
		/// </summary>
		/// <param name="changeSource">the source that inited the changes</param>
		/// <param name="manaChangeType">the change type</param>
		/// <param name="changeAmount">the change amount</param>
		/// <returns>the amount really changed</returns>
		public virtual int ChangeMana(GameObject changeSource, eManaChangeType manaChangeType, int changeAmount)
		{
			lock (_changeManaLock)
			{
				int oldMana = Mana;
				Mana += changeAmount;
				return Mana - oldMana;
			}
		}

		/// <summary>
		/// Changes the endurance
		/// </summary>
		/// <param name="changeSource">the source that inited the changes</param>
		/// <param name="enduranceChangeType">the change type</param>
		/// <param name="changeAmount">the change amount</param>
		/// <returns>the amount really changed</returns>
		public virtual int ChangeEndurance(GameObject changeSource, eEnduranceChangeType enduranceChangeType, int changeAmount)
		{
			lock (_changeEnduranceLock)
			{
				int oldEndurance = Endurance;
				Endurance += changeAmount;
				return Endurance - oldEndurance;
			}
		}

		/// <summary>
		/// Called when this living dies
		/// </summary>
		public virtual void Die(GameObject killer)
		{
			if (Interlocked.Exchange(ref _isBeingHandledByReaperService, true) == false)
			{
				ReaperService.KillLiving(this, killer);

				// [BT] Shouldn't this be in ProcessDeath?
				if (killer is GamePlayer playerKiller)
				{
					if (this is GamePlayer playerVictim)
						TaskmasterService.HandlePlayerKilled(playerKiller, playerVictim);
					else if (this is GameNPC npcVictim)
						TaskmasterService.HandleNpcKilled(playerKiller, npcVictim);
				}
			}
		}

		public void OnReaperServiceHandlingComplete()
		{
			Volatile.Write(ref _isBeingHandledByReaperService, false);
		}

		public virtual void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
		{
			attackComponent.StopAttack();

			if (this is not GamePlayer)
			{
				lock (CombatSessionLock)
					m_combatSessionParticipants.Clear();
			}

			List<GamePlayer> playerAttackers = new();

			foreach (GameObject attacker in attackComponent.AttackerTracker.Attackers)
			{
				if (attacker is not GameLiving livingAttacker)
					continue;

				GamePlayer player = attacker as GamePlayer;

				if (attacker is GameNPC npcAttacker && npcAttacker.Brain is IControlledBrain npcAttackerBrain)
				{
					// Ok, we're a pet - if our Player owner isn't in the attacker list, let's make them a 'virtual' attacker
					player = npcAttackerBrain.GetPlayerOwner();

					if (player != null)
					{
						if (!attackComponent.AttackerTracker.ContainsAttacker(player))
						{
							if (!playerAttackers.Contains(player))
								playerAttackers.Add(player);
						}
						// Pet gets the killed message as well
						livingAttacker.EnemyKilled(this);
					}
				}

				if (player != null)
				{
					if (!playerAttackers.Contains(player))
						playerAttackers.Add(player);

					if (player.Group != null)
					{
						foreach (GamePlayer groupPlayer in player.Group.GetPlayersInTheGroup())
						{
							if (groupPlayer.IsWithinRadius(this, WorldMgr.MAX_EXPFORKILL_DISTANCE) && playerAttackers.Contains(groupPlayer) == false)
								playerAttackers.Add(groupPlayer);
						}
					}
				}
				else
					livingAttacker.EnemyKilled(this);
			}
			measure?.Start("player.EnemyKilled");

			if (killer is GamePlayer killerP && !playerAttackers.Contains(killerP))
			{
				playerAttackers.Add(killerP);
			}
			bool damagedByGuardian = this is GameNPC killedNpc && killedNpc.WasDamagedByGuardian;

			if (!damagedByGuardian)
			{
				foreach (GamePlayer player in playerAttackers)
				{

					player.EnemyKilled(this, measure);
				}
			}
			measure?.End("player.EnemyKilled");

			foreach (var q in RewardQuestTemplates)
				q.Notify(GameLivingEvent.Dying, this, new DyingEventArgs(killer, playerAttackers));

			attackComponent.AttackerTracker.Clear();

			// clear all of our targets
			rangeAttackComponent.AutoFireTarget = null;
			TargetObject = null;

			// Cancel all effects except downlevel: a corpse keeps its effective level for resurrection.
			EffectList.CancelAll();
			foreach (ECSGameEffect effect in effectListComponent.GetEffects())
			{
				if (effect.EffectType != eEffect.DownLevel)
					effect.End();
			}

			// Stop the regeneration timers
			StopHealthRegeneration();
			StopPowerRegeneration();
			StopEnduranceRegeneration();

			//Reduce health to zero
			Health = 0;

			// Remove all last attacked times
			LastAttackedByEnemyTickPvE = 0;
			LastAttackedByEnemyTickPvP = 0;

			//Let's send the notification at the end
			Notify(GameLivingEvent.Dying, this, new DyingEventArgs(killer));
		}

		public void GainExperience(eXPSource xpSource, long exp, bool allowMultiply = false)
		{
			GainExperience(new(null, exp, 0, 0, 0, 0, 0, true, allowMultiply, xpSource));
		}

		public virtual void GainExperience(GainedExperienceEventArgs arguments, bool notify = true) { }

		public virtual void GainRealmPoints(long amount)
		{
			Notify(GameLivingEvent.GainedRealmPoints, this, new GainedRealmPointsEventArgs(amount));
		}

		public virtual void GainBountyPoints(long amount)
		{
			Notify(GameLivingEvent.GainedBountyPoints, this, new GainedBountyPointsEventArgs(amount));
		}

		/// <summary>
		/// Called when an enemy of this living is killed
		/// </summary>
		/// <param name="enemy">enemy killed</param>
		public virtual void EnemyKilled(GameLiving enemy, PerformanceMeasurer measure = null)
        {
			Notify(GameLivingEvent.EnemyKilled, this, new EnemyKilledEventArgs(enemy));
		}

		/// <summary>
		/// Holds visible active weapon slots
		/// </summary>
		protected byte m_visibleActiveWeaponSlots = 0xFF; // none by default

		/// <summary>
		/// Gets visible active weapon slots
		/// </summary>
		public byte VisibleActiveWeaponSlots
		{
			get { return m_visibleActiveWeaponSlots; }
			set { m_visibleActiveWeaponSlots=value; }
		}

		/// <summary>
		/// Holds the living's cloak hood state
		/// </summary>
		protected bool m_isCloakHoodUp;

		/// <summary>
		/// Sets/gets the living's cloak hood state
		/// </summary>
		public virtual bool IsCloakHoodUp
		{
			get { return m_isCloakHoodUp; }
			set { m_isCloakHoodUp = value; }
		}

		/// <summary>
		/// Holds the living's cloak hood state
		/// </summary>
		protected bool m_IsCloakInvisible = false;

		/// <summary>
		/// Sets/gets the living's cloak visible state
		/// </summary>
		public virtual bool IsCloakInvisible
		{
			get { return m_IsCloakInvisible; }
			set { m_IsCloakInvisible = value; }
		}

		/// <summary>
		/// Holds the living's helm visible state
		/// </summary>
		protected bool m_IsHelmInvisible = false;

		/// <summary>
		/// Sets/gets the living's cloak hood state
		/// </summary>
		public virtual bool IsHelmInvisible
		{
			get { return m_IsHelmInvisible; }
			set { m_IsHelmInvisible = value; }
		}

		/// <summary>
		/// Switches the active weapon to another one
		/// </summary>
		/// <param name="slot">the new eActiveWeaponSlot</param>
		public virtual void SwitchWeapon(eActiveWeaponSlot slot)
		{
			if (Inventory == null)
				return;

			rangeAttackComponent.RangedAttackState = eRangedAttackState.None;
			rangeAttackComponent.RangedAttackType = eRangedAttackType.Normal;

			DbInventoryItem rightHandSlot = Inventory.GetItem(eInventorySlot.RightHandWeapon);
			DbInventoryItem leftHandSlot = Inventory.GetItem(eInventorySlot.LeftHandWeapon);
			DbInventoryItem twoHandSlot = Inventory.GetItem(eInventorySlot.TwoHandWeapon);
			DbInventoryItem distanceSlot = Inventory.GetItem(eInventorySlot.DistanceWeapon);

			// simple active slot logic:
			// 0=right hand, 1=left hand, 2=two-hand, 3=range, F=none
			int rightHand = VisibleActiveWeaponSlots & 0x0F;
			int leftHand = (VisibleActiveWeaponSlots & 0xF0) >> 4;

			// set new active weapon slot
			switch (slot)
			{
				case eActiveWeaponSlot.Standard:
				{
					if (rightHandSlot == null)
					{
						rightHand = 0xFF;
						_activeWeapon = null;
					}
					else
					{
						rightHand = 0x00;
						_activeWeapon = rightHandSlot;
					}

					if (leftHandSlot == null)
					{
						leftHand = 0xFF;
						_activeLeftWeapon = null;
					}
					else
					{
						leftHand = 0x01;
						_activeLeftWeapon = leftHandSlot;
					}

					break;
				}

				case eActiveWeaponSlot.TwoHanded:
				{
					if (twoHandSlot != null && (twoHandSlot.Hand == 1 || this is GameNPC)) // 2h
					{
						rightHand = leftHand = 0x02;
						_activeWeapon = twoHandSlot;
						_activeLeftWeapon = null;
						break;
					}

					// 1h weapon in 2h slot
					if (twoHandSlot == null)
					{
						rightHand = 0xFF;
						_activeWeapon = null;
					}
					else
					{
						rightHand = 0x02;
						_activeWeapon = twoHandSlot;
					}

					if (leftHandSlot == null)
					{
						leftHand = 0xFF;
						_activeLeftWeapon = null;
					}
					else
					{
						leftHand = 0x01;
						_activeLeftWeapon = leftHandSlot;
					}

					break;
				}

				case eActiveWeaponSlot.Distance:
				{
					leftHand = 0xFF; // cannot use left-handed weapons if ranged slot active
					_activeLeftWeapon = null;

					if (distanceSlot == null)
					{
						rightHand = 0xFF;
						_activeWeapon = null;
					}
					else if (distanceSlot.Hand == 1 || this is GameNPC) // NPC equipment does not have hand so always assume 2 handed bow
						rightHand = leftHand = 0x03; // bows use 2 hands, throwing axes 1h
					else
						rightHand = 0x03;

					_activeWeapon = distanceSlot;
					break;
				}
			}

			m_activeWeaponSlot = slot;

			// pack active weapon slots value back
			m_visibleActiveWeaponSlots = (byte)(((leftHand & 0x0F) << 4) | (rightHand & 0x0F));
		}

		#endregion

		#region Property/Bonus/Buff/PropertyCalculator fields

		public PropertyIndexer BaseBuffBonusCategory { get; } = new();
		public PropertyIndexer SpecBuffBonusCategory { get; } = new();
		public virtual IPropertyIndexer ItemBonus { get; } = new PropertyIndexer(); // [BT] Made virtual for `BTPlayer`.
		public PropertyIndexer AbilityBonus { get; } = new();
		public PropertyIndexer OtherBonus { get; } = new();
		public MultiplicativePropertiesHybrid BuffBonusMultCategory1 { get; } = new();
		public PropertyIndexer DebuffCategory { get; } = new();
		public PropertyIndexer SpecDebuffCategory { get; } = new();
		public IPropertyIndexer BlackthornCategory { get; } = new PropertyIndexer(); // [BT] Custom category.

		/// <summary>
		/// property calculators for each property
		/// look at PropertyCalculator class for more description
		/// </summary>
		internal static readonly IPropertyCalculator[] m_propertyCalc = new IPropertyCalculator[(int) eProperty.MaxProperty + 1];

		/// <summary>
		/// retrieve a property value of that living
		/// this value is modified/capped and ready to use
		/// </summary>
		/// <param name="property"></param>
		/// <returns></returns>
		public virtual int GetModified(eProperty property)
		{
			if (m_propertyCalc != null && m_propertyCalc[(int)property] != null)
			{
				return m_propertyCalc[(int)property].CalcValue(this, property);
			}
			else
			{
				log.ErrorFormat("{0} did not find property calculator for property ID {1}.", Name, (int)property);
			}
			return 0;
		}

		public virtual int GetModifiedBase(eProperty property)
		{
			if (m_propertyCalc != null && m_propertyCalc[(int)property] != null)
			{
				return m_propertyCalc[(int)property].CalcValueBase(this, property);
			}
			else
			{
				log.ErrorFormat("{0} did not find base property calculator for property ID {1}.", Name, (int)property);
			}
			return 0;
		}

		/// <summary>
		/// Retrieve a property value of this living's buff bonuses only;
		/// caps and cap increases apply.
		/// </summary>
		/// <param name="property"></param>
		/// <returns></returns>
		public virtual int GetModifiedFromBuffs(eProperty property)
		{
			if (m_propertyCalc != null && m_propertyCalc[(int)property] != null)
			{
				return m_propertyCalc[(int)property].CalcValueFromBuffs(this, property);
			}
			else
			{
				log.ErrorFormat("{0} did not find buff property calculator for property ID {1}.", Name, (int)property);
			}
			return 0;
		}

		/// <summary>
		/// Retrieve a property value of this living's item bonuses only;
		/// caps and cap increases apply.
		/// </summary>
		/// <param name="property"></param>
		/// <returns></returns>
		public virtual int GetModifiedFromItems(eProperty property)
		{
			if (m_propertyCalc != null && m_propertyCalc[(int)property] != null)
			{
				return m_propertyCalc[(int)property].CalcValueFromItems(this, property);
			}
			else
			{
				log.ErrorFormat("{0} did not find item property calculator for property ID {1}.", Name, (int)property);
			}
			return 0;
		}

		/// <summary>
		/// has to be called after properties were changed and updates are needed
		/// TODO: not sure about property change detection, has to be reviewed
		/// </summary>
		public virtual void PropertiesChanged()
		{
			//			// take last changes as old ones now
			//			for (int i=0; i<m_oldTempProps.Length; i++)
			//			{
			//				m_oldTempProps[i] = m_newTempProps[i];
			//			}
			//
			//			// recalc new array to detect changes later
			//			for (int i=0; i<m_propertyCalc.Length; i++)
			//			{
			//				if (m_propertyCalc[i]!=null)
			//				{
			//					m_newTempProps[i] = m_propertyCalc[i].CalcValue(this, (eProperty)i);
			//				}
			//				else
			//				{
			//					m_newTempProps[i] = 0;
			//				}
			//			}
		}

		#endregion
		#region Stats, Resists
		/// <summary>
		/// The name of the states
		/// </summary>
		public static readonly string[] STAT_NAMES = new string[]{"Unknown Stat","Strength", "Dexterity", "Constitution", "Quickness", "Intelligence",
			"Piety", "Empathy", "Charisma"};

		/// <summary>
		/// base values for char stats
		/// </summary>
		protected readonly short[] m_charStat = new short[8];
		/// <summary>
		/// get a unmodified char stat value
		/// </summary>
		/// <param name="stat"></param>
		/// <returns></returns>
		public virtual int GetBaseStat(eStat stat)
		{
			return m_charStat[stat - eStat._First];
		}
		/// <summary>
		/// changes a base stat value
		/// </summary>
		/// <param name="stat"></param>
		/// <param name="amount"></param>
		public virtual void ChangeBaseStat(eStat stat, short amount)
		{
			m_charStat[stat - eStat._First] += amount;
		}

		/// <summary>
		/// this field is just for convinience and speed purposes
		/// converts the damage types to resist fields
		/// </summary>
		protected static readonly eProperty[] m_damageTypeToResistBonusConversion = new eProperty[] {
			eProperty.Resist_Natural, //0,
			eProperty.Resist_Crush,
			eProperty.Resist_Slash,
			eProperty.Resist_Thrust,
			0, 0, 0, 0, 0, 0,
			eProperty.Resist_Body,
			eProperty.Resist_Cold,
			eProperty.Resist_Energy,
			eProperty.Resist_Heat,
			eProperty.Resist_Matter,
			eProperty.Resist_Spirit
		};

		/// <summary>
		/// gets the resistance value by damage type, refer to eDamageType for constants
		/// </summary>
		/// <param name="damageType"></param>
		/// <returns></returns>
		public static eProperty GetResistTypeForDamage(eDamageType damageType)
		{
			if ((int) damageType < m_damageTypeToResistBonusConversion.Length)
				return m_damageTypeToResistBonusConversion[(int)damageType];
			else
			{
				if (log.IsErrorEnabled)
					log.ErrorFormat($"No resist found for damage type {damageType}");

				return 0;
			}
		}

		/// <summary>
		/// gets the resistance value by damage types
		/// </summary>
		/// <param name="damageType">the damag etype</param>
		/// <returns>the resist value</returns>
		public virtual int GetResist(eDamageType damageType)
		{
			return GetModified(GetResistTypeForDamage(damageType));
		}

		public virtual int GetResistBase(eDamageType damageType)
		{
			// Allows some resistance to not affect crowd control duration. See `ResistCalculator`.
			return GetModifiedBase(GetResistTypeForDamage(damageType));
		}

		/// <summary>
		/// Stores temporary properties on this living.
		/// Beware to use unique keys so they do not interfere
		/// </summary>
		public PropertyCollection TempProperties { get; } = new();

		/// <summary>
		/// Gets or Sets the effective level of the Object
		/// </summary>
		public override int EffectiveLevel
		{
			get { return GetModified(eProperty.LivingEffectiveLevel); }
		}

		/// <summary>
		/// returns the level of a specialization
		/// if 0 is returned, the spec is non existent on living
		/// </summary>
		/// <param name="keyName"></param>
		/// <returns></returns>
		public virtual int GetBaseSpecLevel(string keyName)
		{
			return Level;
		}

		/// <summary>
		/// returns the level of a specialization + bonuses from RR and Items
		/// if 0 is returned, the spec is non existent on the living
		/// </summary>
		/// <param name="keyName"></param>
		/// <returns></returns>
		public virtual int GetModifiedSpecLevel(string keyName)
		{
			return Level;
		}

		#endregion
		#region Regeneration
		/// <summary>
		/// GameTimer used for restoring hp
		/// </summary>
		protected ECSGameTimer m_healthRegenerationTimer;
		/// <summary>
		/// GameTimer used for restoring mana
		/// </summary>
		protected ECSGameTimer m_powerRegenerationTimer;
		/// <summary>
		/// GameTimer used for restoring endurance
		/// </summary>
		protected ECSGameTimer m_enduRegenerationTimer;

		/// <summary>
		/// The default frequency of regenerating health in milliseconds
		/// </summary>
		protected const ushort m_healthRegenerationPeriod = 6000;

		/// <summary>
		/// Interval for health regeneration tics
		/// </summary>
		protected virtual ushort HealthRegenerationPeriod
		{
			get { return m_healthRegenerationPeriod; }
		}

		/// <summary>
		/// The default frequency of regenerating endurance in milliseconds
		/// </summary>
		protected const ushort m_enduranceRegenerationPeriod = 1000;

		/// <summary>
		/// Interval for endurance regeneration tics
		/// </summary>
		protected virtual ushort EnduranceRegenerationPeriod
		{
			get { return m_enduranceRegenerationPeriod; }
		}

		/// <summary>
		/// Starts the health regeneration
		/// </summary>
		public virtual void StartHealthRegeneration()
		{
			if (m_health == 0 || ObjectState is not eObjectState.Active || m_healthRegenerationTimer.IsAlive)
				return;

			m_healthRegenerationTimer.Start(m_healthRegenerationPeriod);
		}

		/// <summary>
		/// Starts the power regeneration
		/// </summary>
		public virtual void StartPowerRegeneration() { }

		/// <summary>
		/// Starts the endurance regeneration
		/// </summary>
		public virtual void StartEnduranceRegeneration() { }

		/// <summary>
		/// Stop the health regeneration
		/// </summary>
		public virtual void StopHealthRegeneration()
		{
			m_healthRegenerationTimer.Stop();
		}

		/// <summary>
		/// Stop the power regeneration
		/// </summary>
		public virtual void StopPowerRegeneration()
		{
			m_powerRegenerationTimer.Stop();
		}

		/// <summary>
		/// Stop the endurance regeneration
		/// </summary>
		public virtual void StopEnduranceRegeneration()
		{
			m_enduRegenerationTimer.Stop();
		}

		protected virtual int HealthRegenerationTimerCallback(ECSGameTimer callingTimer)
		{
			int maxHealth = MaxHealth;

			if (Health >= maxHealth)
			{
				Health = maxHealth;

				ClearXPGainers();

                m_AoEDotDamageReceived = 0;

                return 0;
			}

			ChangeHealth(this, eHealthChangeType.Regenerate, GetModified(eProperty.HealthRegenerationAmount));

            // Check if combat session should be cleared
            CheckCombatSessionTimeout();

			if (InCombat)
				return HealthRegenerationPeriod * 5;

			return HealthRegenerationPeriod;
		}

		protected virtual int PowerRegenerationTimerCallback(ECSGameTimer selfRegenerationTimer)
		{
			int maxMana = MaxMana;
			(this as GamePlayer)?.ObserveRvrPowerLevel(Mana, maxMana);

			if (IsVampiirOrMauler(this))
			{
				double onePercMana = Math.Ceiling(maxMana * 0.01);

				if (!InCombat)
				{
					ChangeMana(this, eManaChangeType.Regenerate, (int) -onePercMana);
					return 1000;
				}
			}
			else
			{
				if (Mana >= maxMana)
				{
					Mana = maxMana;
					return 0;
				}

						int manaBefore = Mana;
						GamePlayer player = this as GamePlayer;
						int campfirePowerRegen = 0;
						bool showCampfirePowerMessage = player != null &&
							DOL.GS.Spells.TinderboxCampfireEffect.TryGetActiveRestRegenAmount(player, eProperty.PowerRegenerationAmount, out campfirePowerRegen);

					ChangeMana(this, eManaChangeType.Regenerate, GetModified(eProperty.PowerRegenerationAmount));

					if (showCampfirePowerMessage)
						DOL.GS.Spells.TinderboxCampfireEffect.SendRestRegenMessage(player, eProperty.PowerRegenerationAmount, campfirePowerRegen, Mana - manaBefore);
				}

			int totalRegenPeriod = Properties.POWER_REGEN_TIMER;

            if (InCombat)
                totalRegenPeriod = Properties.POWER_REGEN_TIMER_COMBAT;

			if (IsSitting)
				totalRegenPeriod /= 2;

			return totalRegenPeriod;

			static bool IsVampiirOrMauler(GameLiving living)
			{
				if (living is not GamePlayer player)
					return false;

				eCharacterClass characterClass = (eCharacterClass) player.CharacterClass.ID;
				return characterClass is eCharacterClass.Vampiir || (characterClass >= eCharacterClass.MaulerAlb && characterClass <= eCharacterClass.MaulerHib);
			}
		}

		protected virtual int EnduranceRegenerationTimerCallback(ECSGameTimer selfRegenerationTimer)
		{
			int maxEndurance = MaxEndurance;
			(this as GamePlayer)?.ObserveRvrEnduranceLevel(Endurance, maxEndurance);

			if (Endurance >= maxEndurance)
			{
				Endurance = maxEndurance;
				return 0;
			}

			int regen = GetModified(eProperty.EnduranceRegenerationAmount);

			if (regen > 0)
				ChangeEndurance(this, eEnduranceChangeType.Regenerate, regen);

			return EnduranceRegenerationPeriod;
		}

		#endregion

		#region Components

		public AttackComponent attackComponent;
		public RangeAttackComponent rangeAttackComponent;
		public StyleComponent styleComponent;
		public CastingComponent castingComponent;
		public EffectListComponent effectListComponent;
		public MovementComponent movementComponent;
		public CraftComponent craftComponent;

		#endregion

		#region Mana/Health/Endurance/Concentration/Delete
		/// <summary>
		/// Amount of mana
		/// </summary>
		protected int m_mana;
		/// <summary>
		/// Amount of endurance
		/// </summary>
		protected int m_endurance;

		protected byte _cachedHealthPercent;
		protected byte _cachedManaPercent;
		protected byte _cachedEndurancePercent;
		protected byte _cachedConcentrationPercent;
		protected int _cachedMaxHealthAtPercentCalc = int.MinValue;
		protected int _cachedMaxManaAtPercentCalc = int.MinValue;
		protected int _cachedMaxEnduranceAtPercentCalc = int.MinValue;
		protected int _cachedMaxConcentrationAtPercentCalc = int.MinValue;

		protected byte UpdateCachedHealthPercent(int maxHealth)
		{
			_cachedMaxHealthAtPercentCalc = maxHealth;
			_cachedHealthPercent = (byte) (maxHealth <= 0 ? 0 : Math.Clamp(m_health * 100 / maxHealth, 0, 100));
			return _cachedHealthPercent;
		}

		protected byte UpdateCachedManaPercent(int maxMana)
		{
			_cachedMaxManaAtPercentCalc = maxMana;
			_cachedManaPercent = (byte) (maxMana <= 0 ? 0 : Math.Clamp(m_mana * 100 / maxMana, 0, 100));
			return _cachedManaPercent;
		}

		protected byte UpdateCachedEndurancePercent(int maxEndurance)
		{
			_cachedMaxEnduranceAtPercentCalc = maxEndurance;
			_cachedEndurancePercent = (byte) (maxEndurance <= 0 ? 0 : Math.Clamp(m_endurance * 100 / maxEndurance, 0, 100));
			return _cachedEndurancePercent;
		}

		protected byte UpdateCachedConcentrationPercent(int maxConcentration, int concentration)
		{
			_cachedMaxConcentrationAtPercentCalc = maxConcentration;
			_cachedConcentrationPercent = (byte) (maxConcentration <= 0 ? 0 : Math.Clamp(concentration * 100 / maxConcentration, 0, 100));
			return _cachedConcentrationPercent;
		}

		protected int ResolveMaxHealthAndUpdateCache(int computedMaxHealth)
		{
			if (computedMaxHealth == _cachedMaxHealthAtPercentCalc)
				return computedMaxHealth;

			byte oldPercent = _cachedHealthPercent;
			UpdateCachedHealthPercent(computedMaxHealth);

			if (oldPercent != _cachedHealthPercent)
				OnCachedHealthPercentChanged(oldPercent, _cachedHealthPercent);

			return computedMaxHealth;
		}

		protected int ResolveMaxManaAndUpdateCache(int computedMaxMana)
		{
			if (computedMaxMana == _cachedMaxManaAtPercentCalc)
				return computedMaxMana;

			byte oldPercent = _cachedManaPercent;
			UpdateCachedManaPercent(computedMaxMana);

			if (oldPercent != _cachedManaPercent)
				OnCachedManaPercentChanged(oldPercent, _cachedManaPercent);

			return computedMaxMana;
		}

		protected int ResolveMaxEnduranceAndUpdateCache(int computedMaxEndurance)
		{
			if (computedMaxEndurance == _cachedMaxEnduranceAtPercentCalc)
				return computedMaxEndurance;

			byte oldPercent = _cachedEndurancePercent;
			UpdateCachedEndurancePercent(computedMaxEndurance);

			if (oldPercent != _cachedEndurancePercent)
				OnCachedEndurancePercentChanged(oldPercent, _cachedEndurancePercent);

			return computedMaxEndurance;
		}

		protected int ResolveMaxConcentrationAndUpdateCache(int computedMaxConcentration)
		{
			if (computedMaxConcentration == _cachedMaxConcentrationAtPercentCalc)
				return computedMaxConcentration;

			byte oldPercent = _cachedConcentrationPercent;
			int concentration = Math.Max(0, computedMaxConcentration - effectListComponent.UsedConcentration);
			UpdateCachedConcentrationPercent(computedMaxConcentration, concentration);

			if (oldPercent != _cachedConcentrationPercent)
				OnCachedConcentrationPercentChanged(oldPercent, _cachedConcentrationPercent);

			return computedMaxConcentration;
		}

		protected virtual void OnCachedHealthPercentChanged(byte oldPercent, byte newPercent) { }

		protected virtual void OnCachedManaPercentChanged(byte oldPercent, byte newPercent) { }

		protected virtual void OnCachedEndurancePercentChanged(byte oldPercent, byte newPercent) { }

		protected virtual void OnCachedConcentrationPercentChanged(byte oldPercent, byte newPercent) { }

		public virtual void OnUsedConcentrationChanged() { }

		protected void RefreshAllCachedResourcePercents()
		{
			// This method is only meant to be called by AddToWorld.

			UpdateCachedHealthPercent(MaxHealth);
			UpdateCachedManaPercent(MaxMana);
			UpdateCachedEndurancePercent(MaxEndurance);

			int maxConcentration = MaxConcentration;
			UpdateCachedConcentrationPercent(maxConcentration, Math.Max(0, maxConcentration - effectListComponent.UsedConcentration));
		}

		public override byte HealthPercent => _cachedHealthPercent;

		/// <summary>
		/// Gets/sets the object health
		/// </summary>
		public override int Health
		{
			get => m_health;
			set
			{
				int maxHealth = MaxHealth;

				if (m_health > maxHealth)
					m_health = maxHealth;

				if (value >= maxHealth)
				{
					m_health = maxHealth;

					// We clean all damage dealers if we are fully healed, no special XP calculations need to be done.
					// May prevent players from gaining RPs after this living was healed to full?
					ClearXPGainers();
					m_AoEDotDamageReceived = 0;

                }
				else
					m_health = Math.Max(0, value);

				if (m_health < maxHealth)
					StartHealthRegeneration();

				UpdateCachedHealthPercent(maxHealth);
			}
		}

		public virtual double MaxHealthScalingFactor => 1.0;

		public override int MaxHealth => ResolveMaxHealthAndUpdateCache(GetModified(eProperty.MaxHealth));

		public virtual int Mana
		{
			get => m_mana;
			set
			{
				int maxMana = MaxMana;
				m_mana = Math.Clamp(value, 0, maxMana);

				if (m_mana < maxMana || IsSpecialClass(this as GamePlayer))
					StartPowerRegeneration();

				static bool IsSpecialClass(GamePlayer player)
				{
					if (player == null)
						return false;

					int classId = player.CharacterClass.ID;
					return (eCharacterClass) classId is eCharacterClass.Vampiir || (classId > 59 && classId < 63);
				}

				UpdateCachedManaPercent(maxMana);
			}
		}

		public virtual int MaxMana => ResolveMaxManaAndUpdateCache(GetModified(eProperty.MaxMana));
		public virtual byte ManaPercent => _cachedManaPercent;

		public virtual int Endurance
		{
			get => m_endurance;
			set
			{
				int maxEndurance = MaxEndurance;
				m_endurance = Math.Clamp(value, 0, maxEndurance);

				if (m_endurance < maxEndurance)
					StartEnduranceRegeneration();

				UpdateCachedEndurancePercent(maxEndurance);
			}
		}

		public virtual int MaxEndurance => ResolveMaxEnduranceAndUpdateCache(GetModified(eProperty.Fatigue));
		public virtual byte EndurancePercent => _cachedEndurancePercent;

		public virtual int Concentration => 0;
		public virtual int MaxConcentration => ResolveMaxConcentrationAndUpdateCache(GetModified(eProperty.MaxConcentration));
		public virtual byte ConcentrationPercent => _cachedConcentrationPercent;

		public void CancelAllConcentrationEffects()
		{
			// Cancel conc spells.
			effectListComponent.StopConcentrationEffects(false);

			// Cancel all active conc spell effects from other casters.
			foreach (ECSGameSpellEffect effect in effectListComponent.GetSpellEffects().Where(e => e.IsConcentrationEffect()))
				effect.End(false);
		}

		public override void Delete()
		{
			// Delete can be called after the living has already left its region. In
			// that case RemoveFromWorld() has already returned and cannot release
			// these reverse combat references.
			ClearXPGainers();
			lock (CombatSessionLock)
			{
				m_combatSessionParticipants.Clear();
				m_lastCombatSessionActivity = 0;
			}

			foreach (GameObject attacker in attackComponent.AttackerTracker.Attackers)
			{
				if (attacker is not GameLiving attackerLiving)
					continue;

				attackerLiving.attackComponent.AttackerTracker.Remove(this);
				if (attackerLiving is GameNPC attackerNpc &&
					attackerNpc.Brain is IOldAggressiveBrain aggressiveBrain)
					aggressiveBrain.RemoveFromAggroList(this);
			}

			attackComponent.AttackerTracker.Clear();
			// Remove forward target references as well. Delete can be called after
			// RemoveFromWorld, which normally clears these fields for us.
			rangeAttackComponent.AutoFireTarget = null;
			TargetObject = null;
			effectListComponent.CancelAll();
			TempProperties.RemoveAllProperties();
			base.Delete();
		}

		public override void OnZoneChanged(Zone oldZone, Zone newZone)
		{
			foreach (ECSGameEffect effect in effectListComponent.GetEffects())
			{
				if (effect is IZoneRestricted zoneRestrictedEffect)
					zoneRestrictedEffect.HandleZoneChange(oldZone, newZone);
			}
		}

		#endregion
		#region Speed/Heading/Target/GroundTarget/GuildName/SitState/Level

		/// <summary>
		/// Holds the Living's Coordinate inside the current Region
		/// </summary>
		public GroundTarget GroundTarget { get; } = new();

		/// <summary>
		/// Gets or sets the target of this living
		/// </summary>
		public virtual GameObject TargetObject { get; set; }

		public virtual bool IsSitting
		{
			get { return false; }
			set { }
		}

		public void SetGroundTarget(int x, int y, int z)
		{
			if (!CanSetGroundTarget())
				return;

			GroundTarget.Set(x, y, z);
		}

		protected virtual bool CanSetGroundTarget()
		{
			return true;
		}

		/// <summary>
		/// Gets or Sets the current level of the Object
		/// </summary>
		public override byte Level
		{
			get { return base.Level; }
			set
			{
				base.Level = value;
				if (ObjectState == eObjectState.Active)
				{
					foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
					{
						if (player == null)
							continue;
						player.Out.SendLivingDataUpdate(this, false);
					}
				}
			}
		}

		/// <summary>
		/// What is the base, unmodified level of this living
		/// </summary>
		public virtual byte BaseLevel
		{
			get { return Level; }
		}

		/// <summary>
		/// Calculates the level of a skill on this living.  Generally this is simply the level of the skill.
		/// </summary>
		public virtual int CalculateSkillLevel(Skill skill)
		{
			return skill.Level;
		}


		#endregion
		#region Movement
		public virtual void UpdateHealthManaEndu()
		{
			if (!IsAlive)
				return;

			int maxHealth = MaxHealth;

			if (Health < maxHealth)
				StartHealthRegeneration();
			else if (Health > maxHealth)
				Health = maxHealth;

			int maxMana = MaxMana;

			if (Mana < maxMana)
				StartPowerRegeneration();
			else if (Mana > maxMana)
				Mana = maxMana;

			int maxEndurance = MaxEndurance;

			if (Endurance < maxEndurance)
				StartEnduranceRegeneration();
			else if (Endurance > maxEndurance)
				Endurance = maxEndurance;
		}

		public virtual short CurrentSpeed
		{
			get => movementComponent.CurrentSpeed;
			set => movementComponent.CurrentSpeed = value;
		}

		public virtual bool IsTurningDisabled => movementComponent.IsTurningDisabled;

		public virtual short MaxSpeed => movementComponent.MaxSpeed;

		public virtual short MaxSpeedBase
		{
			get => movementComponent.MaxSpeedBase;
			set => movementComponent.MaxSpeedBase = value;
		}

		public virtual bool IsMoving => movementComponent.IsMoving;

		public virtual void DisableTurning(bool add)
		{
			movementComponent.DisableTurning(add);
		}

		public virtual void Stealth(bool goStealth)
		{
			// Not implemented.
		}

		public virtual void OnMaxSpeedChange() { }

		#endregion
		#region Say/Yell/Whisper/Emote/Messages

		private bool m_isSilent = false;

		/// <summary>
		/// Can this living say anything?
		/// </summary>
		public virtual bool IsSilent
		{
			get { return m_isSilent; }
			set { m_isSilent = value; }
		}


		/// <summary>
		/// This function is called when this object receives a Say
		/// </summary>
		/// <param name="source">Source of say</param>
		/// <param name="str">Text that was spoken</param>
		/// <returns>true if the text should be processed further, false if it should be discarded</returns>
		public virtual bool SayReceive(GameLiving source, string str)
		{
			if (source == null || str == null)
			{
				return false;
			}
			
			Notify(GameLivingEvent.SayReceive, this, new SayReceiveEventArgs(source, this, str));
			
			return true;
		}

		/// <summary>
		/// Broadcasts a message to all living beings around this object
		/// </summary>
		/// <param name="str">string to broadcast (without any "xxx says:" in front!!!)</param>
		/// <returns>true if text was said successfully</returns>
		public virtual bool Say(string str)
		{
			if (str == null || IsSilent)
			{
				return false;
			}

			SayEventArgs args = new SayEventArgs(this.TargetObject, this, str);

            Notify(GameLivingEvent.Say, this, args);
            if (this is BTPlayer btp)
            {
                btp.OnDoAction(EPlayerAction.Say, args);
            }

            foreach (GameNPC npc in GetNPCsInRadius(WorldMgr.SAY_DISTANCE))
			{
				GameNPC receiver = npc;
				// don't send say to the target, it will be whispered...
				if (receiver != this && receiver != TargetObject)
				{
					receiver.SayReceive(this, str);
				}
			}

			foreach (GameDoorBase door in GetDoorsInRadius(150))
			{
				if (door is GameKeepDoor && (str.Contains("enter") || str.Contains("exit")))
				{
					GameKeepDoor receiver = door as GameKeepDoor;
					if (this is GamePlayer)
					{
						receiver.SayReceive(this, str);
						break; //only want to Say to one door
					}
				}
			}
			
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.SAY_DISTANCE))
			{
				GamePlayer receiver = player;
				if (receiver != this)
				{
					receiver.SayReceive(this, str);
				}
			}
			
			// whisper to Targeted NPC.
			if (TargetObject != null && TargetObject is GameNPC)
			{
				GameNPC targetNPC = (GameNPC)TargetObject;
				targetNPC.WhisperReceive(this, str);
			}
			
			return true;
		}

		/// <summary>
		/// This function is called when the living receives a yell
		/// </summary>
		/// <param name="source">GameLiving that was yelling</param>
		/// <param name="str">string that was yelled</param>
		/// <returns>true if the string should be processed further, false if it should be discarded</returns>
		public virtual bool YellReceive(GameLiving source, string str)
		{
			if (source == null || str == null)
			{
				return false;
			}
			
			Notify(GameLivingEvent.YellReceive, this, new YellReceiveEventArgs(source, this, str));
			
			return true;
		}

		/// <summary>
		/// Broadcasts a message to all living beings around this object
		/// </summary>
		/// <param name="str">string to broadcast (without any "xxx yells:" in front!!!)</param>
		/// <returns>true if text was yelled successfully</returns>
		public virtual bool Yell(string str)
		{
			if (str == null || IsSilent)
			{
				return false;
			}
			
			Notify(GameLivingEvent.Yell, this, new YellEventArgs(TargetObject, this, str));
			
			foreach (GameNPC npc in GetNPCsInRadius(WorldMgr.YELL_DISTANCE))
			{
				GameNPC receiver = npc;
				if (receiver != this)
				{
					receiver.YellReceive(this, str);
				}
			}
			
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.YELL_DISTANCE))
			{
				GamePlayer receiver = player;
				if (receiver != this)
				{
					receiver.YellReceive(this, str);
				}
			}
			
			return true;
		}

		/// <summary>
		/// This function is called when the Living receives a whispered text
		/// </summary>
		/// <param name="source">GameLiving that was whispering</param>
		/// <param name="str">string that was whispered</param>
		/// <returns>true if the string should be processed further, false if it should be discarded</returns>
		public virtual bool WhisperReceive(GameLiving source, string str)
		{
			if (source == null || str == null)
			{
				return false;
			}

			GamePlayer player = null;
			if (source != null && source is GamePlayer)
			{
				player = source as GamePlayer;
				long whisperdelay = player.TempProperties.GetProperty<long>("WHISPERDELAY");
				if (whisperdelay > 0 && (GameLoop.GameLoopTime - 1500) < whisperdelay && player.Client.Account.PrivLevel == 1)
				{
					player.Out.SendMessage("Speak slower!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
					return false;
				}

				foreach (var q in RewardQuestTemplates)
				{
					q.Notify(GamePlayerEvent.WhisperReceive, this, new WhisperReceiveEventArgs(player, this, str));
				}
			}

			Notify(GameLivingEvent.WhisperReceive, this, new WhisperReceiveEventArgs(source, this, str));

			return true;
		}

		/// <summary>
		/// Sends a whisper to a target
		/// </summary>
		/// <param name="target">The target of the whisper</param>
		/// <param name="str">text to whisper (without any "xxx whispers:" in front!!!)</param>
		/// <returns>true if text was whispered successfully</returns>
		public virtual bool Whisper(GameObject target, string str)
		{
			if (target == null || str == null || IsSilent)
			{
				return false;
			}
			
			if (!this.IsWithinRadius(target, WorldMgr.WHISPER_DISTANCE))
			{
				return false;
			}

			WhisperEventArgs whisperArgs = new WhisperEventArgs(target,this, str);
			if (this is BTPlayer btp)
			{
				btp.OnDoAction(EPlayerAction.WhisperToNPC, whisperArgs);
			}

            Notify(GameLivingEvent.Whisper, this, whisperArgs);
			
			if (target is GameLiving living)
			{
				if (!living.WhisperReceive(this, str))
					return false;

				if (this is GamePlayer whisperer)
					whisperer.TempProperties.SetProperty("WHISPERDELAY", GameLoop.GameLoopTime);

				return true;
			}

			return false;
		}
		/// <summary>
		/// Makes this living do an emote-animation
		/// </summary>
		/// <param name="emote">the emote animation to show</param>
		public virtual void Emote(eEmote emote)
		{
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
			{
				player.Out.SendEmoteAnimation(this, emote);
			}
		}

		/// <summary>
		/// A message to this living
		/// </summary>
		/// <param name="message"></param>
		/// <param name="type"></param>
		public virtual void MessageToSelf(string message, eChatType chatType)
		{
			// livings can't talk to themselves
		}

		#endregion
		#region Item/Money

		/// <summary>
		/// Called when the living is about to get an item from someone
		/// else
		/// </summary>
		/// <param name="source">Source from where to get the item</param>
		/// <param name="item">Item to get</param>
		/// <returns>true if the item was successfully received</returns>
		public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
		{
			if (source == null || item == null) return false;

			Notify(GameLivingEvent.ReceiveItem, this, new ReceiveItemEventArgs(source, this, item));

			//If the item has been removed by the event handlers : return
			if (item == null || item.OwnerID == null)
			{
				return true;
			}

			if (base.ReceiveItem(source, item) == false)
			{
				if (source is GamePlayer)
				{
					((GamePlayer)source).Out.SendMessage(LanguageMgr.GetTranslation(((GamePlayer)source).Client.Account.Language, "GameLiving.ReceiveItem", Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}

				return false;
			}

			return true;
		}

		/// <summary>
		/// Called when the living is about to get money from someone
		/// else
		/// </summary>
		/// <param name="source">Source from where to get the money</param>
		/// <param name="money">array of money to get</param>
		/// <returns>true if the money was successfully received</returns>
		public override bool ReceiveMoney(GameLiving source, long money)
		{
			if (source == null || money <= 0) return false;

			Notify(GameLivingEvent.ReceiveMoney, this, new ReceiveMoneyEventArgs(source, this, money));

			if (source is GamePlayer)
				((GamePlayer)source).Out.SendMessage(LanguageMgr.GetTranslation(((GamePlayer)source).Client.Account.Language, "GameLiving.ReceiveMoney", Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);

			//call base
			return base.ReceiveMoney(source, money);
		}
		#endregion
		#region Inventory
		/// <summary>
		/// Represent the inventory of all living
		/// </summary>
		protected IGameInventory m_inventory;

		/// <summary>
		/// Get/Set inventory
		/// </summary>
		public IGameInventory Inventory
		{
			get
			{
				return m_inventory;
			}
			set
			{
				m_inventory = value;
			}
		}
		#endregion
		#region Effects
		/// <summary>
		/// currently applied effects
		/// </summary>
		protected readonly GameEffectList m_effects;

		/// <summary>
		/// gets a list of active effects
		/// </summary>
		/// <returns></returns>
		public GameEffectList EffectList
		{
			get { return m_effects; }
		}

		/// <summary>
		/// Creates new effects list for this living.
		/// </summary>
		/// <returns>New effects list instance</returns>
		protected virtual GameEffectList CreateEffectsList()
		{
			return new GameEffectList(this);
		}

        #endregion
        #region Abilities

        /// <summary>
        /// Holds all abilities of the living (KeyName -> Ability)
        /// </summary>
        protected Dictionary<string, Ability> m_abilities = [];
		protected readonly Lock _abilitiesLock = new();

		// One ability per concrete type, so type lookups (several per hit and per stat calculation) need no scan.
		// Kept in step with m_abilities by the helpers below; callers hold _abilitiesLock.
		private readonly Dictionary<Type, Ability> _abilitiesByType = [];

		protected void StoreAbilityUnlocked(Ability ability)
		{
			if (m_abilities.Remove(ability.KeyName, out Ability old))
				UnindexAbilityUnlocked(old);

			m_abilities[ability.KeyName] = ability;
			_abilitiesByType.TryAdd(ability.GetType(), ability);
		}

		protected bool RemoveAbilityUnlocked(string keyName, out Ability removed)
		{
			if (!m_abilities.Remove(keyName, out removed))
				return false;

			UnindexAbilityUnlocked(removed);
			return true;
		}

		protected void ClearAbilitiesUnlocked()
		{
			m_abilities.Clear();
			_abilitiesByType.Clear();
		}

		private void UnindexAbilityUnlocked(Ability ability)
		{
			Type type = ability.GetType();

			if (!_abilitiesByType.TryGetValue(type, out Ability indexed) || !ReferenceEquals(indexed, ability))
				return;

			_abilitiesByType.Remove(type);

			// Another key may hold an ability of the same type.
			foreach (Ability other in m_abilities.Values)
			{
				if (other.GetType() == type)
				{
					_abilitiesByType[type] = other;
					break;
				}
			}
		}

		/// <summary>
		/// Asks for existence of specific ability
		/// </summary>
		/// <param name="keyName">KeyName of ability</param>
		/// <returns>Does living have this ability</returns>
		public virtual bool HasAbility(string keyName)
		{
			bool hasit = false;
			
			lock (_abilitiesLock)
			{
				hasit = m_abilities.ContainsKey(keyName);
			}
			
			return hasit;
		}

		public bool HasAbility(Type type)
		{
			lock (_abilitiesLock)
			{
				return _abilitiesByType.ContainsKey(type);
			}
		}

		/// <summary>
		/// Add a new ability to a living
		/// </summary>
		/// <param name="ability"></param>
		public virtual void AddAbility(Ability ability)
		{
			AddAbility(ability, true);
		}

		/// <summary>
		/// Add or update an ability for this living
		/// </summary>
		/// <param name="ability"></param>
		/// <param name="sendUpdates"></param>
		public virtual void AddAbility(Ability ability, bool sendUpdates)
		{
			bool isNewAbility = false;
			lock (_abilitiesLock)
			{
				Ability oldAbility = null;
				m_abilities.TryGetValue(ability.KeyName, out oldAbility);
				
				if (oldAbility == null)
				{
					isNewAbility = true;
					StoreAbilityUnlocked(ability);
					ability.Activate(this, sendUpdates);
				}
				else
				{
					int oldLevel = oldAbility.Level;
					oldAbility.Level = ability.Level;
					
					isNewAbility |= oldAbility.Level > oldLevel;
				}
				
				if (sendUpdates && (isNewAbility && (this is GamePlayer)))
				{
					(this as GamePlayer).Out.SendMessage(LanguageMgr.GetTranslation((this as GamePlayer).Client.Account.Language, "GamePlayer.AddAbility.YouLearn", ability.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
			}
		}

		/// <summary>
		/// Remove an ability from this living
		/// </summary>
		/// <param name="abilityKeyName"></param>
		/// <returns></returns>
		public virtual bool RemoveAbility(string abilityKeyName)
		{
			return RemoveAbility(abilityKeyName, true);
		}

		public virtual bool RemoveAbility(string abilityKeyName, bool sendUpdates)
		{
			Ability ability = null;
			lock (_abilitiesLock)
			{
				m_abilities.TryGetValue(abilityKeyName, out ability);
				
				if (ability == null)
					return false;
				
				ability.Deactivate(this, sendUpdates);
				RemoveAbilityUnlocked(ability.KeyName, out _);
			}
			
			if (sendUpdates && this is GamePlayer)
				(this as GamePlayer).Out.SendMessage(LanguageMgr.GetTranslation((this as GamePlayer).Client.Account.Language, "GamePlayer.RemoveAbility.YouLose", ability.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
			return true;
		}

		/// <summary>
		/// returns ability of living or null if non existent
		/// </summary>
		/// <param name="abilityKey"></param>
		/// <returns></returns>
		public Ability GetAbility(string abilityKey)
		{
			Ability ab = null;
			lock (_abilitiesLock)
			{
				m_abilities.TryGetValue(abilityKey, out ab);
			}
			
			return ab;
		}

		/// <summary>
		/// returns ability of living or null if no existant
		/// </summary>
		/// <returns></returns>
		public T GetAbility<T>() where T : Ability
		{
			lock (_abilitiesLock)
			{
				return _abilitiesByType.TryGetValue(typeof(T), out Ability ability) ? (T) ability : default;
			}
		}

		/// <summary>
		/// returns the level of ability
		/// if 0 is returned, the ability is non existent on living
		/// </summary>
		/// <param name="keyName"></param>
		/// <returns></returns>
		public int GetAbilityLevel(string keyName)
		{
			Ability ab = null;
			
			lock (_abilitiesLock)
			{
				m_abilities.TryGetValue(keyName, out ab);
			}
			
			if (ab == null)
				return 0;

			return Math.Max(1, ab.Level);
		}

		public List<Ability> GetAbilities()
		{
			List<Ability> result = null;

			lock (_abilitiesLock)
			{
				if (m_abilities != null && m_abilities.Count > 0)
					result = [.. m_abilities.Values];
			}

			return result;
		}

		public bool HasAbilities(out int count)
		{
			count = 0;

			lock (_abilitiesLock)
			{
				if (m_abilities == null)
					return false;

				count = m_abilities.Count;
			}

			return count > 0;
		}

		#endregion Abilities

		/// <summary>
		/// Checks if living has ability to use items of this type
		/// </summary>
		/// <param name="item"></param>
		/// <returns>true if living has ability to use item</returns>
		public virtual bool HasAbilityToUseItem(DbItemTemplate item)
		{
			return GameServer.ServerRules.CheckAbilityToUseItem(this, item);
		}

		public bool InKeepArea
		{
			get
			{
				if (CurrentAreas == null) return false;
				foreach (var area in CurrentAreas)
				{
					if (area is KeepArea) return true;
				}
				return false;
			}
		}

		/// <summary>
		/// Table of skills currently disabled
		/// Key is a pair of skill ID and skill Type
		/// Value is a tuple of (disable timeout in ms, Skill, timestamp when skill was used)
		/// </summary>
		private readonly Dictionary<(int, Type), (long, Skill, long)> m_disabledSkills = new();
		private readonly Lock _disabledSkillsLock = new();

		/// <summary>
		/// Gets the time left for disabling this skill in milliseconds
		/// </summary>
		/// <param name="skill"></param>
		/// <returns>milliseconds left for disable</returns>
		public virtual int GetSkillDisabledDuration(Skill skill)
		{
			lock (_disabledSkillsLock)
			{
				(int, Type) key = new(skill.ID, skill.GetType());

				if (m_disabledSkills.TryGetValue(key, out var value))
				{
					long timeout = value.Item1;
					long left = timeout - GameLoop.GameLoopTime;

					if (left <= 0)
					{
						left = 0;
						m_disabledSkills.Remove(key);
					}
                    else if (value.Item3 != 0)
                    {
                        // If we still have a duration, and there is a timestamp, check if we are past RA_COOLDOWN_MAX minutes since the skill was used
                        // This allows a player to log off and not have to wait for RA cooldowns when they log back in, but is long enough not to be able to gain any benefit from being in another spec or respeccing.
                        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        if ((now - value.Item3) / 60 >= Properties.RA_COOLDOWN_MAX)
                        {
                            left = 0;
                            m_disabledSkills.Remove(key);
                        }
                    }

					return (int)left;
				}
			}

			return 0;
		}

        public virtual void UpdateDisabledSkillDuration(Ability ability)
        {
            lock (_disabledSkillsLock)
            {
                (int, Type) key = new(ability.ID, ability.GetType());

                if (this is GamePlayer player && m_disabledSkills.TryGetValue(key, out var oldValue))
                {
                    // We are gaining an ability that was disabled, so we need to restore the duration from the DB
                    string dbDisabledSkill = player.GetDisabledAbilityString(ability.KeyName);
                    if (string.IsNullOrEmpty(dbDisabledSkill) == false)
                    {
                        string[] values = dbDisabledSkill.Split('|');
                        bool parsedDuration = int.TryParse(values[1], out int duration);
                        if (parsedDuration)
                        {
                            (long, Skill, long) newValue = new(duration + GameLoop.GameLoopTime, oldValue.Item2, oldValue.Item3);
                            m_disabledSkills[key] = newValue;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Gets the timestamp when the skill was used (for RA cooldown tracking)
        /// </summary>
        /// <param name="skill"></param>
        /// <returns>The timestamp</returns>
        public virtual long GetDisabledSkillTimestamp(Skill skill)
        {
            lock (_disabledSkillsLock)
            {
                (int, Type) key = new(skill.ID, skill.GetType());

                if (m_disabledSkills.TryGetValue(key, out var value))
                {
                    return value.Item3;
                }
            }

            return 0;
        }

        /// <summary>
        /// Gets a copy of all disabled skills
        /// </summary>
        /// <returns></returns>
        public virtual ICollection<Skill> GetAllDisabledSkills()
		{
			lock (_disabledSkillsLock)
			{
				List<Skill> skillList = new List<Skill>();
				
				foreach((long, Skill, long) disabled in m_disabledSkills.Values)
					skillList.Add(disabled.Item2);
				
				return skillList;
			}
		}

        /// <summary>
        /// Grey out some skills on client for specified duration
        /// </summary>
        /// <param name="skill">the skill to disable</param>
        /// <param name="duration">duration of disable in milliseconds</param>
        /// <param name="timestamp">Time the skill was used. Used for letting RAs cooldown when players are offline.</param>
        public virtual void DisableSkill(Skill skill, int duration, long timestamp = 0)
		{
			lock (_disabledSkillsLock)
			{
				(int, Type) key = new(skill.ID, skill.GetType());

				if (duration > 0)
				{
					// [BT] Stuff
					// Why mixing system time and gameloop time? -bm01
					var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

					if (timestamp == 0)
						timestamp = now;
					else if ((now - timestamp) / 60 >= Properties.RA_COOLDOWN_MAX) // skill was used more than RA_COOLDOWN_MAX minutes ago, don't disable it
					{
						m_disabledSkills.Remove(key);
						return;
					}

					m_disabledSkills[key] = new(GameLoop.GameLoopTime + duration, skill, timestamp);
				}
				else
					m_disabledSkills.Remove(key);
			}
		}

		/// <summary>
		/// Grey out collection of skills on client for specified duration
		/// </summary>
		/// <param name="skill">the skill to disable</param>
		/// <param name="duration">duration of disable in milliseconds</param>
		public virtual void DisableSkills(List<(Skill, int)> skills)
		{
			if (skills.Count == 0)
				return;

			lock (_disabledSkillsLock)
			{
				foreach ((Skill, int) tuple in skills)
				{
					Skill skill = tuple.Item1;
					int duration = tuple.Item2;
					(int, Type) key = new(skill.ID, skill.GetType());

					if (duration > 0)
						m_disabledSkills[key] = new(GameLoop.GameLoopTime + duration, skill, 0); // no need to track timestamp here, this is used for disabling spells of the same group
					else
						m_disabledSkills.Remove(key);
				}
			}
		}

		/// <summary>
		/// Removes Greyed out skills
		/// </summary>
		/// <param name="skill">the skill to remove</param>
		public virtual void RemoveDisabledSkill(Skill skill)
		{
			lock (_disabledSkillsLock)
			{
				m_disabledSkills.Remove(new(skill.ID, skill.GetType()));
			}
		}

		#region Broadcasting utils

		/// <summary>
		/// Broadcasts the living equipment to all players around
		/// </summary>
		public virtual void BroadcastLivingEquipmentUpdate()
		{
			if (ObjectState != eObjectState.Active)
				return;
			
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
			{
				if (player == null)
					continue;
				
				player.Out.SendLivingEquipmentUpdate(this);
			}
		}
		
		#endregion
		
		#region Region

		/// <summary>
		/// Removes the item from the world
		/// </summary>
		public override bool RemoveFromWorld()
		{
			if (!base.RemoveFromWorld())
				return false;

			ClearXPGainers();
			attackComponent.StopAttack();

			foreach (GameObject attacker in attackComponent.AttackerTracker.Attackers)
			{
				if (attacker is not GameLiving attackerLiving)
					continue;

				attackerLiving.EnemyKilled(this);
				attackerLiving.attackComponent.AttackerTracker.Remove(this);

				if (attackerLiving is GameNPC attackerNpc && attackerNpc.Brain is IOldAggressiveBrain aggressiveBrain)
					aggressiveBrain.RemoveFromAggroList(this);
			}

			attackComponent.AttackerTracker.Clear();
			StopHealthRegeneration();
			StopPowerRegeneration();
			StopEnduranceRegeneration();
			TargetObject = null;
			return true;
		}

		#endregion
		#region Spell Cast
		/// <summary>
		/// Multiplier for melee and magic.
		/// </summary>
		public virtual double Effectiveness
		{
			get { return 1.0; }
			set { }
		}

		public virtual bool IsCasting => castingComponent.IsCasting;

		/// <summary>
		/// Returns true if the living has the spell effect, else false.
		/// </summary>
		public override bool HasEffect(Spell spell)
		{
			lock (EffectList.Lock)
			{
				foreach (IGameEffect effect in EffectList)
				{
					if (effect is GameSpellEffect)
					{
						GameSpellEffect spellEffect = effect as GameSpellEffect;

						if (spellEffect.Spell.SpellType == spell.SpellType &&
						    spellEffect.Spell.EffectGroup == spell.EffectGroup)
							return true;
					}
				}
			}

			return base.HasEffect(spell);
		}

		/// <summary>
		/// Checks if the target has a type of effect
		/// </summary>
		public override bool HasEffect(Type effectType)
		{
			lock (EffectList.Lock)
			{
				foreach (IGameEffect effect in EffectList)
					if (effect.GetType() == effectType)
						return true;
			}

			return base.HasEffect(effectType);
		}

		/// <summary>
		/// Active spellhandler or null
		/// </summary>
		public ISpellHandler CurrentSpellHandler => castingComponent.SpellHandler;

		/// <summary>
		/// Immediately stops currently casting spell
		/// </summary>
		public virtual void StopCurrentSpellcast()
		{
			castingComponent.InterruptCasting(IsMoving);
		}

		public virtual bool CastSpell(Spell spell, SpellLine line, ISpellCastingAbilityHandler spellCastingAbilityHandler = null, bool checkLos = true)
		{
			return castingComponent.RequestCastSpell(spell, line, spellCastingAbilityHandler, TargetObject as GameLiving, checkLos);
		}

		public virtual bool CastSpell(ISpellCastingAbilityHandler ab)
		{
			ISpellHandler spellhandler = ScriptMgr.CreateSpellHandler(this, ab.Spell, ab.SpellLine);

			if (spellhandler != null)
			{
				spellhandler.Ability = ab;
				return spellhandler.StartSpell(this);
			}

			return false;
		}

		#endregion
		#region LoadCalculators
		/// <summary>
		/// Load the property calculations
		/// </summary>
		/// <returns></returns>
		public static bool LoadCalculators()
		{
			try
			{
				foreach (Assembly asm in ScriptMgr.GameServerScripts)
				{
					foreach (Type t in asm.GetTypes())
					{
						try
						{
							if (!t.IsClass || t.IsAbstract) continue;
							if (!typeof(IPropertyCalculator).IsAssignableFrom(t)) continue;
							IPropertyCalculator calc = (IPropertyCalculator)Activator.CreateInstance(t);
							foreach (PropertyCalculatorAttribute attr in t.GetCustomAttributes(typeof(PropertyCalculatorAttribute), false))
							{
								for (int i = (int)attr.Min; i <= (int)attr.Max; i++)
								{
									m_propertyCalc[i] = calc;
								}
							}
						}
						catch (Exception e)
						{
							if (log.IsErrorEnabled)
								log.Error("Error while working with type " + t.FullName, e);
						}
					}
				}
				return true;
			}
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
					log.Error("GameLiving.LoadCalculators()", e);
				return false;
			}
		}
		#endregion
		#region ControlledNpc

		private int m_petCount;
		public int PetCount => m_petCount;

		public void UpdatePetCount(GameSummonedPet pet, bool add)
		{
			if (pet == null)
				return;

			if (add)
			{
				if (pet.CountsTowardsPetLimit)
					return;

				pet.CountsTowardsPetLimit = true;
				Interlocked.Increment(ref m_petCount);
			}
			else
			{
				if (!pet.CountsTowardsPetLimit)
					return;

				pet.CountsTowardsPetLimit = false;
				Interlocked.Decrement(ref m_petCount);
			}
		}

		/// <summary>
		/// Holds the controlled object
		/// </summary>
		protected IControlledBrain[] m_controlledBrain = null;

		/// <summary>
		/// Initializes the ControlledNpcs for the GameLiving class
		/// </summary>
		/// <param name="num">Number of places to allocate.  If negative, sets to null.</param>
		public virtual void InitControlledBrainArray(int num)
		{
			if (num > 0)
			{
				m_controlledBrain = new IControlledBrain[num];
			}
			else
			{
				m_controlledBrain = null;
			}
		}

		/// <summary>
		/// Get or set the ControlledBrain.  Set always uses m_controlledBrain[0]
		/// </summary>
		public virtual IControlledBrain ControlledBrain
		{
			get
			{
				if (m_controlledBrain == null)
					return null;

				return m_controlledBrain[0];
			}
			set
			{
				if (m_controlledBrain == null) return;

				m_controlledBrain[0] = value;
			}
		}

		public virtual bool IsControlledNPC(GameNPC npc)
		{
			if (npc == null)
			{
				return false;
			}
			IControlledBrain brain = npc.Brain as IControlledBrain;
			if (brain == null)
			{
				return false;
			}
			return brain.GetLivingOwner() == this;
		}

		public virtual bool AddControlledBrain(IControlledBrain controlledBrain)
		{
			return true;
		}

		public virtual bool RemoveControlledBrain(IControlledBrain controlledBrain)
		{
			return true;
		}

		#endregion
		#region Group
		/// <summary>
		/// Holds the group of this living
		/// </summary>
		protected Group m_group;
		/// <summary>
		/// Holds the index of this living inside of the group
		/// </summary>
		protected byte m_groupIndex;

		/// <summary>
		/// Gets or sets the living's group
		/// </summary>
		public Group Group
		{
			get { return m_group; }
			set { m_group = value; }
		}

		/// <summary>
		/// Gets or sets the index of this living inside of the group
		/// </summary>
		public byte GroupIndex
		{
			get { return m_groupIndex; }
			set { m_groupIndex = value; }
		}

        #endregion

        public override byte LevelToUse
        {
            get
            {
                return this.Level;
            }
        }


		public override bool AddToWorld()
		{
			if (!base.AddToWorld())
				return false;

			RefreshAllCachedResourcePercents();
			return true;
		}

		/// <summary>
		/// Constructor to create a new GameLiving
		/// </summary>
		public GameLiving() : base()
		{
			attackComponent = new AttackComponent(this);
			rangeAttackComponent = new RangeAttackComponent(this);
			styleComponent = StyleComponent.Create(this);
			castingComponent = CastingComponent.Create(this);
			effectListComponent = EffectListComponent.Create(this);
			movementComponent = MovementComponent.Create(this);

			m_guildName = string.Empty;

			//Set all combat properties
			m_activeWeaponSlot = eActiveWeaponSlot.Standard;
			rangeAttackComponent.ActiveQuiverSlot = eActiveQuiverSlot.None;
			rangeAttackComponent.RangedAttackState = eRangedAttackState.None;
			rangeAttackComponent.RangedAttackType = eRangedAttackType.Normal;
			m_effects = CreateEffectsList();

			m_health = 1;
			m_mana = 1;
			m_endurance = 1;

			m_healthRegenerationTimer = new(this, HealthRegenerationTimerCallback);
			m_powerRegenerationTimer = new(this, PowerRegenerationTimerCallback);
			m_enduRegenerationTimer = new(this, EnduranceRegenerationTimerCallback);
		}
	}
}
