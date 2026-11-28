using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Threading;
using Blackthorn.GS;
using Blackthorn.GS.Tasks;
using BlackthornLauncher;
using DOL.AI;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Finance;
using DOL.GS.Housing;
using DOL.GS.Keeps;
using DOL.GS.Movement;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.GS.Styles;
using DOL.Language;
using DOL.Logging;
using OpenDAoC.Pathing;
using static DOL.GS.EchoService;

namespace DOL.GS
{
	/// <summary>
	/// This class is the baseclass for all Non Player Characters like
	/// Monsters, Merchants, Guards, Steeds ...
	/// </summary>
	public class GameNPC : GameLiving, ITranslatableObject, ITickPooledList<GameNPC>
	{
		public static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
		private static ConcurrentDictionary<Type, Func<AbstractQuest>> _abstractQuestConstructorCache = new();
		private static ConcurrentDictionary<string, NPCEntityTag[]> _entityTagsByMobId = new(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<eInventorySlot> m_suppliedCraftedTownSlots = new();
		private readonly ConcurrentDictionary<string, TownCraftPromptEligibility> m_townCraftPromptEligibilityByPlayer = new(StringComparer.Ordinal);
		private readonly ConcurrentDictionary<string, TownCraftOrderCache> m_townCraftOrderCacheByPlayer = new(StringComparer.Ordinal);
		private List<GuardSupplyService.GuardSupplyEquipmentNeed> m_cachedTownCraftEquipmentNeeds;
		private bool m_cachedTownCraftEquipmentNeedsLoaded;
		private long m_nextTownCraftCacheTrimAt;
		private bool m_preserveStateOnRegionMove;

		private const int VISIBLE_TO_PLAYER_SPAN = 60000;
		public const int TownCraftPromptInterval = 15000;
		public const ushort TownCraftPromptRange = 3000;
		public const ushort TownCraftNeedEffect = 3422;
		private const int TownCraftPromptPositiveCacheMilliseconds = 60000;
		private const int TownCraftOrderCacheMilliseconds = 1800000;
		private const int TownCraftCacheTrimIntervalMilliseconds = 60000;

		/// <summary>
		/// Whether this NPC participates in the generic town crafting supply system.
		/// Specialized NPCs can opt out while retaining normal interaction behavior.
		/// </summary>
		protected virtual bool SupportsTownNpcCraftedSupply => false;

		public override eGameObjectType GameObjectType => eGameObjectType.NPC;

		#region Formations/Spacing

		//Space/Offsets used in formations
		// Normal = 1
		// Big = 2
		// Huge = 3
		private byte m_formationSpacing = 1;

		/// <summary>
		/// The Minions's x-offset from it's commander
		/// </summary>
		public byte FormationSpacing
		{
			get { return m_formationSpacing; }
			set
			{
				//BD range values vary from 1 to 3.  It is more appropriate to just ignore the
				//incorrect values than throw an error since this isn't a very important area.
				if (value > 0 && value < 4)
					m_formationSpacing = value;
			}
		}

		/// <summary>
		/// Used for that formation type if a GameNPC has a formation
		/// </summary>
		public enum eFormationType
		{
			// M = owner
			// x = following npcs
			//Line formation
			// M x x x
			Line,
			//Triangle formation
			//		x
			// M x
			//		x
			Triangle,
			//Protect formation
			//		 x
			// x  M
			//		 x
			Protect,
		}

		private eFormationType m_formation = eFormationType.Line;
		/// <summary>
		/// How the minions line up with the commander
		/// </summary>
		public eFormationType Formation
		{
			get { return m_formation; }
			set { m_formation = value; }
		}

		#endregion

		#region Sizes/Properties
		/// <summary>
		/// Holds the size of the NPC
		/// </summary>
		protected byte m_size;
		/// <summary>
		/// Gets or sets the size of the npc
		/// </summary>
		public byte Size
		{
			get 
			{ 
				return m_size; 
			}
			set
			{
				m_size = value;
				if (ObjectState == eObjectState.Active)
				{
					foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
						player.Out.SendModelAndSizeChange(this, Model, value);
					//					BroadcastUpdate();
				}
			}
		}

		public virtual LanguageDataObject.eTranslationIdentifier TranslationIdentifier
		{
			get { return LanguageDataObject.eTranslationIdentifier.eNPC; }
		}

		/// <summary>
		/// Holds the translation id.
		/// </summary>
		protected string m_translationId = string.Empty;

		/// <summary>
		/// Gets or sets the translation id.
		/// </summary>
		public string TranslationId
		{
			get { return m_translationId; }
			set { m_translationId = (value == null ? "" : value); }
		}

		/// <summary>
		/// Gets or sets the model of this npc
		/// </summary>
		public override ushort Model
		{
			get { return base.Model; }
			set
			{
				base.Model = value;
				if (ObjectState == eObjectState.Active)
				{
					foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
						player.Out.SendModelChange(this, Model);
				}
			}
		}

		public override ushort Heading
		{
			get => base.Heading;
			set
			{
				if (IsTurningDisabled)
					return;

				base.Heading = value;
			}
		}

		/// <summary>
		/// Gets or sets the level of this NPC
		/// </summary>
		public override byte Level
		{
			get => base.Level;
			set
			{
				base.Level = value;
				SetStats();

				if (m_health > MaxHealth)
					m_health = MaxHealth;
			}
		}

		public virtual void SetStats(DbMob dbMob = null)
		{
			bool autoSetStats = Properties.FORCE_MOB_AUTOSET_STATS;

			if (!autoSetStats)
			{
				// Use either the NPCTemplate or the DbMob to set stats.
				if (NPCTemplate != null && NPCTemplate.ReplaceMobValues)
				{
					Strength = NPCTemplate.Strength;
					Constitution = NPCTemplate.Constitution;
					Dexterity = NPCTemplate.Dexterity;
					Quickness = NPCTemplate.Quickness;
					Intelligence = NPCTemplate.Intelligence;
					Empathy = NPCTemplate.Empathy;
					Piety = NPCTemplate.Piety;
					Charisma = NPCTemplate.Charisma;
				}
				else
				{
					DbMob mob = dbMob;

					if (mob == null && !string.IsNullOrEmpty(InternalID))
						mob = GameServer.Database.FindObjectByKey<DbMob>(InternalID);

					if (mob != null)
					{
						Strength = mob.Strength;
						Constitution = mob.Constitution;
						Dexterity = mob.Dexterity;
						Quickness = mob.Quickness;
						Intelligence = mob.Intelligence;
						Empathy = mob.Empathy;
						Piety = mob.Piety;
						Charisma = mob.Charisma;
					}
				}
			}

			// Handle auto-setting stats for NPCs that don't have them set.
			int levelMinusOne = Level - 1;
			double martialStatPenaltyFactor = CalculateMartialStatPenaltyFactor();

			if (autoSetStats || Strength < 1)
				Strength = (short) Math.Max(1, (Properties.MOB_AUTOSET_STR_BASE + levelMinusOne * Properties.MOB_AUTOSET_STR_MULTIPLIER) * martialStatPenaltyFactor);

			if (autoSetStats || Constitution < 1)
				Constitution = (short) Math.Max(1, (Properties.MOB_AUTOSET_CON_BASE + levelMinusOne * Properties.MOB_AUTOSET_CON_MULTIPLIER) * martialStatPenaltyFactor);

			// NPCs only use their dexterity for casting speed, and thus doesn't count as a martial stat.
			if (autoSetStats || Dexterity < 1)
				Dexterity = (short) Math.Max(1, Properties.MOB_AUTOSET_DEX_BASE + levelMinusOne * Properties.MOB_AUTOSET_DEX_MULTIPLIER);

			if (autoSetStats || Quickness < 1)
				Quickness = (short) Math.Max(1, (Properties.MOB_AUTOSET_QUI_BASE + levelMinusOne * Properties.MOB_AUTOSET_QUI_MULTIPLIER) * martialStatPenaltyFactor);

			if (autoSetStats || Intelligence < 1)
				Intelligence = (short) Math.Max(1, Properties.MOB_AUTOSET_INT_BASE + levelMinusOne * Properties.MOB_AUTOSET_INT_MULTIPLIER);

			if (autoSetStats || Empathy < 1)
				Empathy = (short) (30 + levelMinusOne);

			if (autoSetStats || Piety < 1)
				Piety = (short) (30 + levelMinusOne);

			if (autoSetStats || Charisma < 1)
				Charisma = (short) (30 + levelMinusOne);

			double CalculateMartialStatPenaltyFactor()
			{
				// Intended to be used only when auto-setting stats for NPCs.
				int spellCount = 0;

				if (CanCastHarmfulSpells)
					spellCount += 2;

				if (CanCastInstantHarmfulSpells)
					spellCount += InstantHarmfulSpells.Count;

				if (CanCastHealSpells)
					spellCount += 1;

				if (CanCastInstantHealSpells)
					spellCount += InstantHealSpells.Count;

				if (CanCastMiscSpells)
					spellCount += MiscSpells.Count;

				if (CanCastInstantMiscSpells)
					spellCount += InstantMiscSpells.Count;

				if (spellCount == 1)
					return 1.0;

				return Math.Pow(0.85, spellCount);
			}
		}

		/*
		/// <summary>
		/// Gets or Sets the effective level of the Object
		/// </summary>
		public override int EffectiveLevel
		{
			get
			{
				IControlledBrain brain = Brain as IControlledBrain;
				if (brain != null)
					return brain.Owner.EffectiveLevel;
				return base.EffectiveLevel;
			}
		}*/

		/// <summary>
		/// Gets or sets the Realm of this NPC
		/// </summary>
		public override eRealm Realm
		{
			get
			{
				IControlledBrain brain = Brain as IControlledBrain;
				if (brain != null)
					return brain.Owner.Realm; // always realm of the owner
				return base.Realm;
			}
			set
			{
				base.Realm = value;

				if (ObjectState == eObjectState.Active)
					ClientService.CreateObjectForPlayers(this);
			}
		}

		/// <summary>
		/// Gets or sets the name of this npc
		/// </summary>
		public override string Name
		{
			get { return base.Name; }
			set
			{
				string oldName = base.Name;
				base.Name = value;

				if (ObjectState == eObjectState.Active)
				{
					NpcMgr.UpdateNPCName(this, oldName, value);
					ClientService.CreateObjectForPlayers(this);
				}
			}
		}

		/// <summary>
		/// Holds the suffix.
		/// </summary>
		private string m_suffix = string.Empty;
		/// <summary>
		/// Gets or sets the suffix.
		/// </summary>
		public string Suffix
		{
			get { return m_suffix; }
			set
			{
				if (value == null)
					m_suffix = string.Empty;
				else
				{
					if (value == m_suffix)
						return;
					else
						m_suffix = value;
				}
			}
		}

		/// <summary>
		/// Gets or sets the guild name
		/// </summary>
		public override string GuildName
		{
			get { return base.GuildName; }
			set
			{
				base.GuildName = value;

				if (ObjectState == eObjectState.Active)
					ClientService.CreateObjectForPlayers(this);
			}
		}

		/// <summary>
		/// Holds the examine article.
		/// </summary>
		private string m_examineArticle = string.Empty;
		/// <summary>
		/// Gets or sets the examine article.
		/// </summary>
		public string ExamineArticle
		{
			get { return m_examineArticle; }
			set
			{
				if (value == null)
					m_examineArticle = string.Empty;
				else
				{
					if (value == m_examineArticle)
						return;
					else
						m_examineArticle = value;
				}
			}
		}

		/// <summary>
		/// Holds the message article.
		/// </summary>
		private string m_messageArticle = string.Empty;
		/// <summary>
		/// Gets or sets the message article.
		/// </summary>
		public string MessageArticle
		{
			get { return m_messageArticle; }
			set
			{
				if (value == null)
					m_messageArticle = string.Empty;
				else
				{
					if (value == m_messageArticle)
						return;
					else
						m_messageArticle = value;
				}
			}
		}

		private Faction m_faction = null;
		/// <summary>
		/// Gets the Faction of the NPC
		/// </summary>
		public Faction Faction
		{
			get { return m_faction; }
			set
			{
				m_faction = value;
			}
		}

		private ArrayList m_linkedFactions;
		/// <summary>
		/// The linked factions for this NPC
		/// </summary>
		public ArrayList LinkedFactions
		{
			get { return m_linkedFactions; }
			set { m_linkedFactions = value; }
		}

		private bool m_isConfused;
		/// <summary>
		/// Is this NPC currently confused
		/// </summary>
		public bool IsConfused
		{
			get { return m_isConfused; }
			set { m_isConfused = value; }
		}

		private ushort m_bodyType;
		/// <summary>
		/// The NPC's body type
		/// </summary>
		public ushort BodyType
		{
			get { return m_bodyType; }
			set { m_bodyType = value; }
		}

		private ushort m_houseNumber;
		/// <summary>
		/// The NPC's current house
		/// </summary>
		public ushort HouseNumber
		{
			get { return m_houseNumber; }
			set { m_houseNumber = value; }
		}
		#endregion

		#region Stats


		/// <summary>
		/// Change a stat value
		/// (delegate to GameNPC)
		/// </summary>
		/// <param name="stat">The stat to change</param>
		/// <param name="val">The new value</param>
		public override void ChangeBaseStat(eStat stat, short val)
		{
			int oldstat = GetBaseStat(stat);
			base.ChangeBaseStat(stat, val);
			int newstat = GetBaseStat(stat);
			GameNPC npc = this;
			if (this != null && oldstat != newstat)
			{
				switch (stat)
				{
					case eStat.STR: npc.Strength = (short)newstat; break;
					case eStat.DEX: npc.Dexterity = (short)newstat; break;
					case eStat.CON: npc.Constitution = (short)newstat; break;
					case eStat.QUI: npc.Quickness = (short)newstat; break;
					case eStat.INT: npc.Intelligence = (short)newstat; break;
					case eStat.PIE: npc.Piety = (short)newstat; break;
					case eStat.EMP: npc.Empathy = (short)newstat; break;
					case eStat.CHR: npc.Charisma = (short)newstat; break;
				}
			}
		}

		/// <summary>
		/// Gets NPC's constitution
		/// </summary>
		public virtual short Constitution
		{
			get => m_charStat[eStat.CON - eStat._First];
			set
			{
				m_charStat[eStat.CON - eStat._First] = value;
				m_health = MaxHealth;
			}
		}

		/// <summary>
		/// Gets NPC's dexterity
		/// </summary>
		public virtual short Dexterity
		{
			get => m_charStat[eStat.DEX - eStat._First];
			set => m_charStat[eStat.DEX - eStat._First] = value;
		}

		/// <summary>
		/// Gets NPC's strength
		/// </summary>
		public virtual short Strength
		{
			get => m_charStat[eStat.STR - eStat._First];
			set => m_charStat[eStat.STR - eStat._First] = value;
		}

		/// <summary>
		/// Gets NPC's quickness
		/// </summary>
		public virtual short Quickness
		{
			get => m_charStat[eStat.QUI - eStat._First];
			set => m_charStat[eStat.QUI - eStat._First] = value;
		}

		/// <summary>
		/// Gets NPC's intelligence
		/// </summary>
		public virtual short Intelligence
		{
			get => m_charStat[eStat.INT - eStat._First];
			set => m_charStat[eStat.INT - eStat._First] = value;
		}

		/// <summary>
		/// Gets NPC's piety
		/// </summary>
		public virtual short Piety
		{
			get => m_charStat[eStat.PIE - eStat._First];
			set => m_charStat[eStat.PIE - eStat._First] = value;
		}

		/// <summary>
		/// Gets NPC's empathy
		/// </summary>
		public virtual short Empathy
		{
			get => m_charStat[eStat.EMP - eStat._First];
			set => m_charStat[eStat.EMP - eStat._First] = value;
		}

		/// <summary>
		/// Gets NPC's charisma
		/// </summary>
		public virtual short Charisma
		{
			get => m_charStat[eStat.CHR - eStat._First];
			set => m_charStat[eStat.CHR - eStat._First] = value;
		}
		#endregion

		#region Flags/Position/SpawnPosition/UpdateTick/Tether
		/// <summary>
		/// Various flags for this npc
		/// </summary>
		[Flags]
		public enum eFlags : uint
		{
			/// <summary>
			/// The npc is translucent (like a ghost)
			/// </summary>
			GHOST = 0x01,
			/// <summary>
			/// The npc is stealthed (nearly invisible, like a stealthed player; new since 1.71)
			/// </summary>
			STEALTH = 0x02,
			/// <summary>
			/// The npc doesn't show a name above its head but can be targeted
			/// </summary>
			DONTSHOWNAME = 0x04,
			/// <summary>
			/// The npc doesn't show a name above its head and can't be targeted
			/// </summary>
			CANTTARGET = 0x08,
			/// <summary>
			/// Not in nearest enemyes if different vs player realm, but can be targeted if model support this
			/// </summary>
			PEACE = 0x10,
			/// <summary>
			/// The npc is flying (z above ground permitted)
			/// </summary>
			FLYING = 0x20,
			/// <summary>
			/// npc's torch is lit
			/// </summary>
			TORCH = 0x40,
			/// <summary>
			/// npc is a statue (no idle animation, no target...)
			/// </summary>
			STATUE = 0x80,
			/// <summary>
			/// npc is swimming
			/// </summary>
			SWIMMING = 0x100,

			INVISIBLETOPLAYERS = 0x200
		}

		/// <summary>
		/// Holds various flags of this npc
		/// </summary>
		protected eFlags m_flags;
		/// <summary>
		/// Spawn point
		/// </summary>
		protected Point3D m_spawnPoint;
		/// <summary>
		/// Spawn Heading
		/// </summary>
		protected ushort m_spawnHeading;


		/// <summary>
		/// package ID defined form this NPC
		/// </summary>
		protected string m_packageID;

		public string PackageID
		{
			get { return m_packageID; }
			set { m_packageID = value; }
		}

		/// <summary>
		/// The last time this NPC was actually updated to at least one player
		/// </summary> 
		protected long m_lastVisibleToPlayerTick = -VISIBLE_TO_PLAYER_SPAN; // Prevents 'IsVisibleToPlayers' from returning true during the first server tick.

		/// <summary>
		/// Gets or Sets the flags of this npc
		/// </summary>
		public virtual eFlags Flags
		{
			get { return m_flags; }
			set
			{
				eFlags oldflags = m_flags;
				m_flags = value;

				if (ObjectState == eObjectState.Active)
				{
					if (oldflags != m_flags)
						ClientService.CreateObjectForPlayers(this);
				}
			}
		}

		/// <summary>
		/// Shows wether any player sees that mob
		/// we dont need to calculate things like AI if mob is in no way
		/// visible to at least one player
		/// </summary>
		public virtual bool IsVisibleToPlayers => GameLoop.GameLoopTime - LastSeenByPlayerTick < VISIBLE_TO_PLAYER_SPAN;

		/// <summary>
		/// Echo camp members share the camp's last sighting, so a camp wakes and sleeps as one and its
		/// orbit formation stays in step, but an unwatched camp no longer thinks or paths.
		/// </summary>
		private long LastSeenByPlayerTick => EchoCamp is { } camp ? Math.Max(m_lastVisibleToPlayerTick, camp.LastSeenByPlayerTick) : m_lastVisibleToPlayerTick;

		/// <summary>
		/// Gets or sets the spawnposition of this npc
		/// </summary>
		public virtual Point3D SpawnPoint
		{
			get { return m_spawnPoint; }
			set { m_spawnPoint = value; }
		}

		/// <summary>
		/// Gets or sets the spawnposition of this npc
		/// </summary>
		[Obsolete("Use GameNPC.SpawnPoint")]
		public virtual int SpawnX
		{
			get { return m_spawnPoint.X; }
			set { m_spawnPoint.X = value; }
		}
		/// <summary>
		/// Gets or sets the spawnposition of this npc
		/// </summary>
		[Obsolete("Use GameNPC.SpawnPoint")]
		public virtual int SpawnY
		{
			get { return m_spawnPoint.Y; }
			set { m_spawnPoint.Y = value; }
		}
		/// <summary>
		/// Gets or sets the spawnposition of this npc
		/// </summary>
		[Obsolete("Use GameNPC.SpawnPoint")]
		public virtual int SpawnZ
		{
			get { return m_spawnPoint.Z; }
			set { m_spawnPoint.Z = value; }
		}

		/// <summary>
		/// Gets or sets the spawnheading of this npc
		/// </summary>
		public virtual ushort SpawnHeading
		{
			get { return m_spawnHeading; }
			set { m_spawnHeading = value; }
		}

		/// <summary>
		/// The stealth state of this NPC
		/// </summary>
		public override bool IsStealthed => (Flags & eFlags.STEALTH) != 0;
		public bool WasStealthed { get; private set; } = false;

		public override void OnMaxSpeedChange()
		{
			base.OnMaxSpeedChange();
			movementComponent.RestartCurrentMovement();
		}

		protected int m_tetherRange;

		/// <summary>
		/// The mob's tether range; if mob is pulled farther than this distance
		/// it will return to its spawn point.
		/// if TetherRange > 0 ... the amount is the normal value
		/// if TetherRange less or equal 0 ... no tether check
		/// </summary>
		public int TetherRange
		{
			get { return m_tetherRange; }
			set { m_tetherRange = value; }
		}

		/// <summary>
		/// True, if NPC is out of tether range, false otherwise; if no tether
		/// range is specified, this will always return false.
		/// </summary>
		public bool IsOutOfTetherRange
		{
			get
			{
				if (TetherRange > 0)
				{
					if (this.IsWithinRadius(this.SpawnPoint, TetherRange))
						return false;
					else
						return true;
				}
				else
				{
					return false;
				}
			}
		}

		#endregion

		#region Movement

		public virtual int StickMinimumRange => (int) (MeleeAttackRange * 0.375);
		public virtual int StickMaximumRange => 5000;

		public ref Vector3 Destination => ref movementComponent.Destination;
		public GameObject FollowTarget => movementComponent.FollowTarget;
		public string PathID
		{
			get => movementComponent.PathId;
			set => movementComponent.PathId = value;
		}
		public PathPoint CurrentPathPoint
		{
			get => movementComponent.CurrentPathPoint;
			set => movementComponent.CurrentPathPoint = value;
		}
		public bool IsImmuneWalkingBack { get; set; }
		public int RoamingRange
		{
			get => movementComponent.RoamingRange;
			set => movementComponent.RoamingRange = value;
		}
		public bool IsMovingOnPath => movementComponent.IsMovingOnPath;
		public bool IsAtSpawn => IsWithinRadius(SpawnPoint, 0);
		public bool IsDestinationValid => movementComponent.IsDestinationValid;
		public bool IsAtDestination => movementComponent.IsAtDestination;
		public bool CanRoam => movementComponent.CanRoam;
		public bool CanMoveOnPath => movementComponent.CanMoveOnPath;

		public void WalkTo(Point3D target, short speed)
		{
			WalkTo(new Vector3(target.X, target.Y, target.Z), speed);
		}

		public virtual void WalkTo(Vector3 target, short speed)
		{
			movementComponent.WalkTo(target, speed);
		}

		public void PathTo(Point3D target, short speed)
		{
			PathTo(new Vector3(target.X, target.Y, target.Z), speed);
		}

		public virtual void PathTo(Vector3 target, short speed)
		{
			movementComponent.PathTo(target, speed);
		}

		public virtual void StopMoving()
		{
			movementComponent.StopMoving();
		}

		public virtual void Follow(GameObject target, long minDistance, long maxDistance)
		{
			movementComponent.Follow(target as GameLiving, minDistance, maxDistance);
		}

		public virtual void StopFollowing()
		{
			movementComponent.StopFollowing();
		}

		public virtual void MoveOnPath(short speed)
		{
			movementComponent.MoveOnPath(speed);
		}

		public virtual void StopMovingOnPath()
		{
			movementComponent.StopMovingOnPath();
		}

		public virtual void ReturnToSpawnPoint(short speed)
		{
			movementComponent.ReturnToSpawnPoint(speed);
		}

		public virtual void Roam(short speed)
		{
			movementComponent.Roam(speed);
		}

		public virtual bool FixedSpeed
		{
			set => movementComponent.FixedSpeed = value;
		}

		/// <summary>Lifts the speed limit the points of a path carry, so this NPC may run a route
		/// faster than the route itself allows. 1.0 keeps the path's own limit.</summary>
		public double PathSpeedMultiplier
		{
			get => movementComponent.PathSpeedMultiplier;
			set => movementComponent.PathSpeedMultiplier = value;
		}

		public long MovementElapsedTicks => movementComponent.MovementElapsedTicks;

		public long MovementStartTick
		{
			set => movementComponent.MovementStartTick = value;
		}

		public virtual void TurnTo(ushort heading, int duration = 0)
		{
			movementComponent.TurnTo(heading, duration);
		}

		public virtual void TurnTo(int x, int y, int duration = 0)
		{
			movementComponent.TurnTo(x, y, duration);
		}

		public virtual void TurnTo(GameObject target, int duration = 0)
		{
			movementComponent.TurnTo(target, duration);
		}

		public bool IsAllowedToFollow(GameObject target)
		{
			if (MaxSpeedBase <= 0)
				return false;

			if (this is not GuardArcher and not GuardCaster)
				return true;

			return target is GameLiving livingTarget &&
				livingTarget.ActiveWeaponSlot is not eActiveWeaponSlot.Distance &&
				livingTarget.IsWithinRadius(this, livingTarget.attackComponent.AttackRange);
		}

		#endregion

		#region Inventory/LoadfromDB
		private NpcTemplate m_npcTemplate;
		public NpcTemplate NPCTemplate
		{
			get { return m_npcTemplate; }
			set { m_npcTemplate = value; }
		}
		private string m_lootListID;
        public string LootListID
        {
            get {
				if (m_lootListID == null) m_lootListID = "";

                return m_lootListID; }
            set
            {
                m_lootListID = value;
            }

        }

        /// <summary>
        /// Loads the equipment template of this npc
        /// </summary>
        /// <param name="equipmentTemplateID">The template id</param>
        public virtual void LoadEquipmentTemplateFromDatabase(string equipmentTemplateID)
		{
			if (string.IsNullOrEmpty(equipmentTemplateID))
				return;

			// Only load the template if it's a new one.
			if (EquipmentTemplateID != equipmentTemplateID)
			{
				EquipmentTemplateID = equipmentTemplateID;
				GameNpcInventoryTemplate template = new();

				if (template.LoadFromDatabase(EquipmentTemplateID))
					Inventory = template.CloseTemplate();
			}

			InitializeActiveWeaponFromInventory();
		}

		public virtual void InitializeActiveWeaponFromInventory()
		{
			if (Inventory == null)
				return;

			if (Inventory.GetItem(eInventorySlot.DistanceWeapon) != null)
				SwitchWeapon(eActiveWeaponSlot.Distance);
			else
			{
				DbInventoryItem twoHand = Inventory.GetItem(eInventorySlot.TwoHandWeapon);
				DbInventoryItem oneHand = Inventory.GetItem(eInventorySlot.RightHandWeapon);

				if (twoHand != null && oneHand != null)
					SwitchWeapon(Util.Chance(50) ? eActiveWeaponSlot.TwoHanded : eActiveWeaponSlot.Standard);
				else if (twoHand != null)
					SwitchWeapon(eActiveWeaponSlot.TwoHanded);
				else if (oneHand != null)
					SwitchWeapon(eActiveWeaponSlot.Standard);
			}
		}

		private bool m_loadedFromScript = true;
		public bool LoadedFromScript
		{
			get { return m_loadedFromScript; }
			set { m_loadedFromScript = value; }
		}

		/// <summary>
		/// Load a npc from the npc template
		/// </summary>
		/// <param name="obj">template to load from</param>
		public override void LoadFromDatabase(DataObject obj)
		{
			if (obj is not DbMob)
				return;

			// Clear cached values in case this is a reload.
			NPCTemplate = null;
			EquipmentTemplateID = null;
			Inventory = null;
			_templateEquipmentIds = null;
			_templateLevels = null;
			_templateModels = null;
			_templateSizes = null;
			Spells = [];
			Styles = [];

			lock (_abilitiesLock)
			{
				ClearAbilitiesUnlocked();
			}

			Tags = [];

			base.LoadFromDatabase(obj);

			m_loadedFromScript = false;
			DbMob dbMob = (DbMob)obj;
			TranslationId = dbMob.TranslationId;
			Name = dbMob.Name;
			Suffix = dbMob.Suffix;
			GuildName = dbMob.Guild;
			ExamineArticle = dbMob.ExamineArticle;
			MessageArticle = dbMob.MessageArticle;
			m_x = dbMob.X;
			m_y = dbMob.Y;
			m_z = dbMob.Z;
			Heading = dbMob.Heading;
			MaxSpeedBase = (short) dbMob.Speed;
			CurrentRegionID = dbMob.Region;
			Realm = (eRealm)dbMob.Realm;
			Model = dbMob.Model;
			Size = dbMob.Size;
			Flags = (eFlags)dbMob.Flags;
			m_packageID = dbMob.PackageID;
			m_level = dbMob.Level;
			SetStats(); // Uses level and npctemplate (should be null at this point).
			LootListID = dbMob.LootListID; // [BT]
			

			MeleeDamageType = (eDamageType)dbMob.MeleeDamageType;

			if (MeleeDamageType == 0)
				MeleeDamageType = eDamageType.Slash;

			m_activeWeaponSlot = eActiveWeaponSlot.Standard;
			rangeAttackComponent.ActiveQuiverSlot = eActiveQuiverSlot.None;
			m_faction = FactionMgr.GetFactionByID(dbMob.FactionID);

			LoadEquipmentTemplateFromDatabase(dbMob.EquipmentTemplateID);

			if (dbMob.RespawnInterval == -1)
				dbMob.RespawnInterval = 0;

			m_respawnInterval = dbMob.RespawnInterval * 1000;
			// A database reload must not reuse a runtime waypoint from the previous
			// world instance. The assigned database path is restored below.
			PathID = null;
			CurrentPathPoint = null;
			PathID = dbMob.PathID;

			if (!string.IsNullOrEmpty(dbMob.Brain))
			{
				try
				{
					ABrain brain = null;
					foreach (Assembly asm in ScriptMgr.GameServerScripts)
					{
						brain = (ABrain) asm.CreateInstance(dbMob.Brain, false);

						if (brain != null)
							break;
					}

					if (brain != null)
						SetOwnBrain(brain);
				}
				catch
				{
					if (log.IsErrorEnabled)
						log.Error($"GameNPC error in LoadFromDatabase: can not instantiate brain of type {dbMob.Brain} for npc {dbMob.ClassType}, name {dbMob.Name}.");
				}
			}

			if (Brain is IOldAggressiveBrain aggroBrain)
			{
				aggroBrain.AggroLevel = dbMob.AggroLevel;
				aggroBrain.AggroRange = dbMob.AggroRange;

				if (aggroBrain.AggroRange == Constants.USE_AUTOVALUES)
				{
					if (Realm == eRealm.None)
					{
						aggroBrain.AggroRange = 400;

						if (!Name.Equals(Name, StringComparison.OrdinalIgnoreCase))
							aggroBrain.AggroRange = 500;

						if (CurrentRegion.IsDungeon)
							aggroBrain.AggroRange = 300;
					}
					else
						aggroBrain.AggroRange = 500;
				}

				if (aggroBrain.AggroLevel == Constants.USE_AUTOVALUES)
				{
					aggroBrain.AggroLevel = 0;

					if (Level > 5)
						aggroBrain.AggroLevel = 30;

					if (!Name.Equals(Name, StringComparison.OrdinalIgnoreCase))
						aggroBrain.AggroLevel = 30;

					if (Realm != eRealm.None)
						aggroBrain.AggroLevel = 60;
				}
			}

			m_race = (short)dbMob.Race;
			m_bodyType = (ushort)dbMob.BodyType;
			m_houseNumber = (ushort)dbMob.HouseNumber;
			RoamingRange = dbMob.RoamingRange;
			m_isCloakHoodUp = dbMob.IsCloakHoodUp;
			m_visibleActiveWeaponSlots = dbMob.VisibleWeaponSlots;
			Gender = (eGender)dbMob.Gender;
			OwnerID = dbMob.OwnerID;
            ExplorationChestEnabled = dbMob.ExplorationChestEnabled;
            ExplorationChestTag = dbMob.ExplorationChestTag ?? string.Empty;
			Tags = LoadEntityTags(dbMob.ObjectId);
			m_LastKilledTime = dbMob.LastKilledTime;
			IsNamed = dbMob.IsNamed;


            LoadTemplate(NpcTemplateMgr.GetTemplate(dbMob.NPCTemplateID)); // Returns a random template if multiple with the same ID exist.);
		}

		public bool HasTag(String tag)
		{
			return Tags.FirstOrDefault(a => a.Key == tag) != null;
		}
		private static List<NPCEntityTag> LoadEntityTags(String mobId)
		{
			if (String.IsNullOrWhiteSpace(mobId))
				return [];

			if (!_entityTagsByMobId.TryGetValue(mobId, out NPCEntityTag[] mobTags) || mobTags.Length == 0)
				return [];

			// Return a copy so per-NPC mutations do not alter the shared cache.
			return mobTags
				.Select(tag => new NPCEntityTag
				{
					Key = tag.Key,
					Value = tag.Value
				})
				.ToList();
		}

		public static void InitializeEntityTagCache(IList<DbEntityTagMob> allEntityTagMobs)
		{
			_entityTagsByMobId = BuildEntityTagsCache(allEntityTagMobs);
		}

		private static ConcurrentDictionary<String, NPCEntityTag[]> BuildEntityTagsCache(IList<DbEntityTagMob> allEntityTagMobs)
		{
			if (allEntityTagMobs == null || allEntityTagMobs.Count == 0)
				return new ConcurrentDictionary<String, NPCEntityTag[]>(StringComparer.OrdinalIgnoreCase);

			return new ConcurrentDictionary<String, NPCEntityTag[]>(allEntityTagMobs
				.Where(row => !String.IsNullOrWhiteSpace(row.MobID) && !String.IsNullOrWhiteSpace(row.TagID))
				.GroupBy(row => row.MobID, StringComparer.OrdinalIgnoreCase)
				.ToDictionary(
					group => group.Key,
					group => group.Select(row => new NPCEntityTag
					{
						Key = row.TagID,
						Value = row.Value ?? String.Empty
					}).ToArray(),
					StringComparer.OrdinalIgnoreCase));
		}

		public static void AddOrUpdateEntityTagCache(String mobId, String key, String value)
		{
			if (String.IsNullOrWhiteSpace(mobId) || String.IsNullOrWhiteSpace(key))
				return;

			String safeValue = value ?? String.Empty;
			_entityTagsByMobId.AddOrUpdate(
				mobId,
				_ => [new NPCEntityTag { Key = key, Value = safeValue }],
				(_, existing) =>
				{
					int existingIndex = Array.FindIndex(existing, tag => string.Equals(tag.Key, key, StringComparison.OrdinalIgnoreCase));
					if (existingIndex >= 0)
					{
						NPCEntityTag[] updated = (NPCEntityTag[])existing.Clone();
						updated[existingIndex] = new NPCEntityTag { Key = key, Value = safeValue };
						return updated;
					}

					return [.. existing, new NPCEntityTag { Key = key, Value = safeValue }];
				});
		}

		public static bool RemoveEntityTagFromCache(String mobId, String key)
		{
			if (String.IsNullOrWhiteSpace(mobId) || String.IsNullOrWhiteSpace(key))
				return false;

			while (_entityTagsByMobId.TryGetValue(mobId, out NPCEntityTag[] existing))
			{
				NPCEntityTag[] updated = existing.Where(tag => !string.Equals(tag.Key, key, StringComparison.OrdinalIgnoreCase)).ToArray();
				if (updated.Length == existing.Length)
					return false;

				if (updated.Length == 0)
				{
					if (_entityTagsByMobId.TryRemove(new KeyValuePair<String, NPCEntityTag[]>(mobId, existing)))
						return true;
				}
				else if (_entityTagsByMobId.TryUpdate(mobId, updated, existing))
				{
					return true;
				}
			}

			return false;
		}

		public void AddOrUpdateEntityTag(String key, String value)
		{
			if (String.IsNullOrWhiteSpace(key))
				return;

			String safeValue = value ?? String.Empty;
			int existingIndex = Tags.FindIndex(tag => string.Equals(tag.Key, key, StringComparison.OrdinalIgnoreCase));

			if (existingIndex >= 0)
				Tags[existingIndex] = new NPCEntityTag { Key = key, Value = safeValue };
			else
				Tags.Add(new NPCEntityTag { Key = key, Value = safeValue });

			AddOrUpdateEntityTagCache(InternalID, key, safeValue);
		}

		public bool RemoveEntityTag(String key)
		{
			if (String.IsNullOrWhiteSpace(key))
				return false;

			int removedCount = Tags.RemoveAll(tag => string.Equals(tag.Key, key, StringComparison.OrdinalIgnoreCase));
			bool cacheRemoved = RemoveEntityTagFromCache(InternalID, key);
			return removedCount > 0 || cacheRemoved;
		}

		/// <summary>
		/// Deletes the mob from the database
		/// </summary>
		public override void DeleteFromDatabase()
		{
			if (Brain != null && Brain is IControlledBrain)
			{
				return;
			}

			if (InternalID != null)
			{
				DbMob mob = GameServer.Database.FindObjectByKey<DbMob>(InternalID);
				if (mob != null)
					GameServer.Database.DeleteObject(mob);
			}

			// Permanent removal - unlike a normal death/respawn, this mob is never coming back to
			// self-clean via NpcMgr.AddNPC, so it must be forgotten outright here.
			NpcMgr.ForceRemoveNPC(this);
		}

        // saves LastKilledTime into db
        public void SaveBlackthornRelatedInfo()
		{

            // Do not allow saving of controlled NPCs.
            if (Brain is IControlledBrain)
                return;
            DbMob mob = null;

            if (InternalID != null)
                mob = GameServer.Database.FindObjectByKey<DbMob>(InternalID);

            if (mob == null)
            {
                Dirty = false;
                return;
            }

            mob.LastKilledTime = LastKilledTime;
            GameServer.Database.SaveObject(mob);
            Dirty = false;
        }

		/// <summary>
		/// Saves or updates a NPC in the DB.
		/// </summary>
		public override void SaveIntoDatabase()
		{
			// Do not allow saving in an instanced region.
			if (CurrentRegion.IsInstance)
			{
				LoadedFromScript = true;
				return;
			}

			// Do not allow saving of controlled NPCs.
			if (Brain is IControlledBrain)
				return;

			DbMob mob = null;

			if (InternalID != null)
				mob = GameServer.Database.FindObjectByKey<DbMob>(InternalID);

			if (mob == null)
			{
				if (LoadedFromScript == false)
					mob = new DbMob();
				else
					return;
			}

			mob.TranslationId = TranslationId;
			mob.Name = Name;
			mob.Suffix = Suffix;
			mob.Guild = GuildName;
			mob.ExamineArticle = ExamineArticle;
			mob.MessageArticle = MessageArticle;
			mob.X = m_x;
			mob.Y = m_y;
			mob.Z = m_z;
			mob.Heading = Heading;
			mob.Speed = MaxSpeedBase;
			mob.Region = CurrentRegionID;
			mob.Realm = (byte)Realm;
			mob.Model = m_model;
			mob.Size = Size;
			mob.Level = Level;

			// Stats
			mob.Constitution = Constitution;
			mob.Dexterity = Dexterity;
			mob.Strength = Strength;
			mob.Quickness = Quickness;
			mob.Intelligence = Intelligence;
			mob.Piety = Piety;
			mob.Empathy = Empathy;
			mob.Charisma = Charisma;

			mob.ClassType = GetType().ToString();
			mob.Flags = (uint) m_flags;
			mob.Speed = MaxSpeedBase;
			mob.RespawnInterval = m_respawnInterval / 1000;
			mob.HouseNumber = HouseNumber;
			mob.RoamingRange = RoamingRange;
			mob.LootListID = LootListID;

			// Director brains are rebound from XML after world loading.
			if (Brain is DOL.AI.Brain.NpcDirectorBrain)
				mob.Brain = string.Empty;
			else if (Brain.GetType().FullName != typeof(StandardMobBrain).FullName)
				mob.Brain = Brain.GetType().FullName;

			if (Brain is IOldAggressiveBrain aggroBrain)
			{
				mob.AggroLevel = aggroBrain.AggroLevel;
				mob.AggroRange = aggroBrain.AggroRange;
			}

			mob.EquipmentTemplateID = EquipmentTemplateID;

			if (m_faction != null)
				mob.FactionID = m_faction.Id;

			mob.MeleeDamageType = (int) MeleeDamageType;

			if (NPCTemplate != null)
				mob.NPCTemplateID = NPCTemplate.TemplateId;
			else
				mob.NPCTemplateID = -1;

			mob.Race = Race;
			mob.BodyType = BodyType;
			mob.PathID = PathID;
			mob.IsCloakHoodUp = m_isCloakHoodUp;
			mob.Gender = (byte)Gender;
			mob.VisibleWeaponSlots = m_visibleActiveWeaponSlots;
			mob.PackageID = PackageID;
			mob.OwnerID = OwnerID;
            mob.ExplorationChestEnabled = ExplorationChestEnabled;
            mob.ExplorationChestTag = ExplorationChestTag;
			mob.LastKilledTime = LastKilledTime;
			mob.IsNamed = IsNamed;

			if (InternalID == null)
			{
				GameServer.Database.AddObject(mob);
				InternalID = mob.ObjectId;
			}
			else
				GameServer.Database.SaveObject(mob);

			Dirty = false;
		}

		// Cached template data from the last call to `LoadTemplate`.
		private List<string> _templateLevels;
		private List<string> _templateModels;
		private List<string> _templateSizes;
		private List<string> _templateEquipmentIds;

		public virtual void LoadTemplate(INpcTemplate template, bool forceRefresh = false)
		{
			if (template == null)
				return;

			// Some properties don't have to be reloaded if we're reusing the same template.
			// Some properties are also randomized and will be changed even if the template doesn't change.
			bool isNewTemplate = NPCTemplate != template || forceRefresh; 

			// We need the level to be set before assigning spells to scale pet spells.
			if (isNewTemplate)
			{
				NPCTemplate = template as NpcTemplate;
				HandleTemplateOnlyProperties();
				HandleLevelFromNewTemplate();
				HandleSpells();
				HandleStyles();
				HandleAbilities();
				SetStats(); // Must be set after spells, in case auto set stats are used.
			}
			else
            {
				HandleLevelFromNewTemplate();
                if (HandleLevel())
				{
					// If the level has changed.
					HandleSpells();
					SetStats();
					// Styles and abilities currently don't need to be refreshed.
				}
			}

			// Everything below this point overwrites what is in the mob table.
			if (!template.ReplaceMobValues && !LoadedFromScript)
				return;

			if (isNewTemplate)
				HandleNewMobProperties();

			HandleModel();
			HandleSize();
			HandleInventory();
			HandleBrain();

			void HandleTemplateOnlyProperties()
			{
				TetherRange = template.TetherRange;
				ParryChance = template.ParryChance;
				EvadeChance = template.EvadeChance;
				BlockChance = template.BlockChance;
				LeftHandSwingChance = template.LeftHandSwingChance;
			}

			bool HandleLevelFromNewTemplate()
			{
				if (!string.IsNullOrEmpty(template.Level))
				{
					_templateLevels = Util.SplitCSV(template.Level, true);
					return HandleLevel();
				}

				return false;
			}

			bool HandleLevel()
			{
				if (template.ReplaceMobValues &&
					_templateLevels != null &&
					_templateLevels.Count > 0 &&
					byte.TryParse(_templateLevels[Util.Random(0, _templateLevels.Count - 1)], out byte newLevel))
				{
					if (Level != newLevel)
					{
						Level = newLevel;
						return true;
					}

					return false;
				}

				_templateLevels = null;
				return false;
			}

			void HandleSpells()
			{
				if (template.Spells != null)
					Spells = template.Spells;
			}

			void HandleStyles()
			{
				if (template.Styles != null)
					Styles = template.Styles;
			}

			void HandleAbilities()
			{
				if (template.Abilities != null)
				{
					lock (_abilitiesLock)
					{
						foreach (Ability ab in template.Abilities)
							StoreAbilityUnlocked(ab);
					}
				}
			}

			void HandleNewMobProperties()
			{
				TranslationId = template.TranslationId;
				Name = template.Name;
				Suffix = template.Suffix;
				GuildName = template.GuildName;
				ExamineArticle = template.ExamineArticle;
				MessageArticle = template.MessageArticle;
				Faction = FactionMgr.GetFactionByID(template.FactionId);
				Race = (short) template.Race;
				BodyType = template.BodyType;
				MaxSpeedBase = template.MaxSpeed;
				Flags = (eFlags) template.Flags;
				MeleeDamageType = template.MeleeDamageType;
				Gender = template.Gender switch
				{
					1 => eGender.Male,
					2 => eGender.Female,
					_ => eGender.Neutral,
				};

				if (!string.IsNullOrEmpty(template.Model))
					_templateModels = Util.SplitCSV(template.Model, true);
				else
					_templateModels = null;

				if (!string.IsNullOrEmpty(template.Size))
					_templateSizes = Util.SplitCSV(template.Size, true);
				else
					_templateSizes = null;

				if (!string.IsNullOrEmpty(template.Inventory))
					_templateEquipmentIds = Util.SplitCSV(template.Inventory);
				else
					_templateEquipmentIds = null;
			}

			void HandleBrain()
			{
				if (m_ownBrain != null)
				{
					if (m_ownBrain is StandardMobBrain brain)
					{
						brain.AggroLevel = template.AggroLevel;
						brain.AggroRange = template.AggroRange;
					}

					return;
				}

				SetOwnBrain(new StandardMobBrain()
				{
					AggroLevel = template.AggroLevel,
					AggroRange = template.AggroRange,
					Body = this
				});
			}

			void HandleModel()
			{
				if (_templateModels != null && _templateModels.Count > 0 && ushort.TryParse(_templateModels[Util.Random(0, _templateModels.Count - 1)], out ushort model))
					Model = model;
			}

			void HandleSize()
			{
				if (_templateSizes != null && _templateSizes.Count > 0 && byte.TryParse(_templateSizes[Util.Random(0, _templateSizes.Count - 1)], out byte size))
					Size = size;
				else
					Size = 50;
			}

			void HandleInventory()
			{
				if (_templateEquipmentIds == null || _templateEquipmentIds.Count <= 0)
					return;

				// Try to load from the npcequipment table.
				if (!template.Inventory.Contains(':'))
				{
					string equipmentId = _templateEquipmentIds[Util.Random(_templateEquipmentIds.Count - 1)];
					LoadEquipmentTemplateFromDatabase(equipmentId);
					return;
				}

				// Parse legacy slot:model entries.
				if (template.Inventory.Contains(':'))
				{
					GameNpcInventoryTemplate inventoryTemplate = new();
					bool foundEquipment = false;
					List<int> tempModels = [];

					foreach (string str in _templateEquipmentIds)
					{
						tempModels.Clear();
						string[] slotXModels = str.Split(':');

						if (slotXModels.Length == 2)
						{
							if (int.TryParse(slotXModels[0], out int slot))
							{
								foreach (string strModel in slotXModels[1].Split('|').ToList())
								{
									if (ushort.TryParse(strModel, out ushort model))
										tempModels.Add(model);
								}

								if (tempModels.Count > 0)
									foundEquipment |= inventoryTemplate.AddNPCEquipment((eInventorySlot) slot, tempModels[Util.Random(tempModels.Count - 1)]);
							}
						}
					}
					if (foundEquipment)
					{
						Inventory = new GameNPCInventory(inventoryTemplate);
						InitializeActiveWeaponFromInventory();
					}
				}
			}
		}

		public void UpdateNPCEquipmentAppearance()
		{
			if (ObjectState != eObjectState.Active) return;
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
				player.Out.SendLivingEquipmentUpdate(this);
		}

		/// <summary>
		/// Switches the active weapon to another one
		/// </summary>
		/// <param name="slot">the new eActiveWeaponSlot</param>
		public override void SwitchWeapon(eActiveWeaponSlot slot)
		{
			// `AttackState` is normally false here, unless `SwitchWeapon` was called directly. This is the case with scripted NPCs.
			// We use `wasInAttackState` and `OnForcedWeaponSwitch so that automatic weapon switch works as intended.
			// Eventually, this behavior should be able to be disabled for scripted NPCs. but for now, they must comply.

			bool wasInAttackState = attackComponent.AttackState;

			// Stop attack before changing weapon so that animations play correctly.
			if (wasInAttackState)
				attackComponent.StopAttack();

			eActiveWeaponSlot previousActiveWeaponSlot = ActiveWeaponSlot;
			base.SwitchWeapon(slot);

			if (wasInAttackState)
			{
				attackComponent.attackAction.OnForcedWeaponSwitch();
				attackComponent.RequestStartAttack();
			}

			if (previousActiveWeaponSlot != ActiveWeaponSlot)
				BroadcastLivingEquipmentUpdate();
		}

		/// <summary>
		/// Equipment templateID
		/// </summary>
		protected string m_equipmentTemplateID;
		/// <summary>
		/// The equipment template id of this npc
		/// </summary>
		public string EquipmentTemplateID
		{
			get { return m_equipmentTemplateID; }
			set { m_equipmentTemplateID = value; }
		}

		#endregion

		#region Quest
		/// <summary>
		/// Holds all the quests this npc can give to players
		/// </summary>
		protected readonly List<AbstractQuest> m_questListToGive = new();
		protected readonly Lock _questListToGiveLock = new();

		/// <summary>
		/// Gets the questlist of this player
		/// </summary>
		public List<AbstractQuest> QuestListToGive
		{
			get { return m_questListToGive; }
		}

		/// <summary>
		/// Adds a scripted quest type to the npc questlist
		/// </summary>
		/// <param name="questType">The quest type to add</param>
		/// <returns>true if added, false if the npc has already the quest!</returns>
		public void AddQuestToGive(Type questType)
		{
			lock (_questListToGiveLock)
			{
				if (HasQuest(questType) != null)
					return;

				AbstractQuest newQuest = null;

				try
				{
					newQuest = _abstractQuestConstructorCache.GetOrAdd(questType, key => CompiledConstructorFactory.CompileConstructor(key, []) as Func<AbstractQuest>)();
				}
				catch (Exception e)
				{
					if (log.IsErrorEnabled)
						log.Error(e);
				}

				if (newQuest != null)
					m_questListToGive.Add(newQuest);
			}
		}

		/// <summary>
		/// removes a scripted quest from this npc
		/// </summary>
		/// <param name="questType">The questType to remove</param>
		/// <returns>true if added, false if the npc has already the quest!</returns>
		public bool RemoveQuestToGive(Type questType)
		{
			lock (_questListToGiveLock)
			{
				foreach (AbstractQuest q in m_questListToGive)
				{
					if (q.GetType().Equals(questType))
					{
						m_questListToGive.Remove(q);
						return true;
					}
				}
			}
			return false;
		}

		/// <summary>
		/// Check if the npc can give the specified quest to a player
		/// Used for scripted quests
		/// </summary>
		/// <param name="questType">The type of the quest</param>
		/// <param name="player">The player who search a quest</param>
		/// <returns>the number of time the quest can be done again</returns>
		public int CanGiveQuest(Type questType, GamePlayer player)
		{
			lock (_questListToGiveLock)
			{
				foreach (AbstractQuest q in m_questListToGive)
				{
					if (q.GetType().Equals(questType) && q.CheckQuestQualification(this, player) && player.HasFinishedQuest(questType) < q.MaxQuestCount)
					{
						return q.MaxQuestCount - player.HasFinishedQuest(questType);
					}
				}
			}
			return 0;
		}

		/// <summary>
		/// Return the proper indicator for quest
		/// TODO: check when finish indicator is set
		/// * when you have done the NPC quest
		/// * when you are at the last step
		/// </summary>
		/// <param name="questType">Type of quest</param>
		/// <param name="player">player requesting the quest</param>
		/// <returns></returns>
		public eQuestIndicator SetQuestIndicator(Type questType, GamePlayer player)
		{
			eQuestIndicator availableIndicator = GetAvailableQuestIndicator(player);
			if (availableIndicator != eQuestIndicator.None) return availableIndicator;
			if (player.HasFinishedQuest(questType) > 0) return eQuestIndicator.Finish;
            return eQuestIndicator.None;
		}

		protected GameNPC m_teleporterIndicator = null;

		/// <summary>
		/// Should this NPC have an associated teleporter indicator
		/// </summary>
		public virtual bool ShowTeleporterIndicator
		{
			get { return false; }
		}

		/// <summary>
		/// Should the NPC show a quest indicator, this can be overriden for custom handling
		/// Checks both scripted and data quests
		/// </summary>
		/// <param name="player"></param>
		/// <returns>True if the NPC should show quest indicator, false otherwise</returns>
		public virtual eQuestIndicator GetQuestIndicator(GamePlayer player)
        {
			if (player != null && Realm != eRealm.None && Realm != player.Realm)
				return eQuestIndicator.None;

			if (player is BTPlayer btp && btp.FindNPC == this.Name && DateTime.UtcNow.Subtract(btp.FindNPCTime).TotalSeconds < 300)
			{
                return eQuestIndicator.Available;
            } 
            // Available one ?
            eQuestIndicator availableIndicator = GetAvailableQuestIndicator(player);
            if (availableIndicator != eQuestIndicator.None)
				return availableIndicator;

            // Interact goal?
            if (CanShowInteractIndicator(player))
            {
                return eQuestIndicator.Pending;
            }

			// Finishing one ?
			if (CanFinishOneQuest(player))
			{
				return eQuestIndicator.Finish;
			}

			return eQuestIndicator.None;
		}

		/// <summary>
		/// Check if the npc can show a quest indicator to a player
		/// Checks both scripted and data quests
		/// </summary>
		/// <param name="player">The player to check</param>
		/// <returns>true if yes, false if the npc can give any quest</returns>
		public bool CanShowOneQuest(GamePlayer player)
		{
			return GetAvailableQuestIndicator(player) != eQuestIndicator.None;
		}

		public bool HasQuestsToOffer()
		{
			lock (_questListToGiveLock)
			{
				if (m_questListToGive.Count > 0)
					return true;
			}

			lock (_dataQuestsLock)
			{
				foreach (RewardQuestTemplate questTemplate in RewardQuestTemplates)
				{
					if (questTemplate == null) return false;
					if (typeof(AreaQuest).IsAssignableFrom(questTemplate.ProgressType)) return false;
					if (HasQuestTemplateTarget(questTemplate)) return false;

					return true;
				}
			}

			return false;
		}

		private static bool UsesLoreQuestIndicator(RewardQuestBase quest)
		{
			return string.Equals(quest?.Category, "Introduction", StringComparison.OrdinalIgnoreCase);
		}

		private eQuestIndicator GetAvailableQuestIndicator(GamePlayer player)
		{
			if (player == null) return eQuestIndicator.None;
			if (global::Blackthorn.GS.QuestDirector.QuestDirectorOfferService.HasAvailableOffer(player, this))
				return eQuestIndicator.Available;
			// Scripted quests
			lock (_questListToGiveLock)
			{
				foreach (AbstractQuest q in m_questListToGive)
				{
					Type questType = q.GetType();
					int doingQuest = (player.IsDoingQuest(questType) != null ? 1 : 0);
					if (q.CheckQuestQualification(this, player) && player.HasFinishedQuest(questType) + doingQuest < q.MaxQuestCount)
						return eQuestIndicator.Available;
				}
			}

			bool hasLoreQuest = false;
            lock (_dataQuestsLock)
            {
                foreach (RewardQuestTemplate questTemplate in RewardQuestTemplates)
                {
					RewardQuestTemplate quest = questTemplate;
					if (quest == null) return eQuestIndicator.None;
					if (quest is AreaQuest) return eQuestIndicator.None;
					if (HasQuestTemplateTarget(quest)) return eQuestIndicator.None;
					
                    if (quest.CheckQuestQualification(this, player))
                    {
                        if (UsesLoreQuestIndicator(quest))
                        {
                            hasLoreQuest = true;
                            continue;
                        }

                        return eQuestIndicator.Available;
                    }
                }
            }

            return hasLoreQuest ? eQuestIndicator.Lore : eQuestIndicator.None;
		}

		/// <summary>
		/// Check if the npc can finish one of DataQuest/RewardQuest Player is doing
		/// This can't be check with AbstractQuest as they don't implement anyway of knowing who is the last target or last step !
		/// </summary>
		/// <param name="player">The player to check</param>
		/// <returns>true if this npc is the last step of one quest, false otherwise</returns>
		public bool CanFinishOneQuest(GamePlayer player)
		{
			return player.HasQuestToFinishAt(this);
		}

		/// <summary>
		/// Give a quest a to specific player
		/// used for scripted quests
		/// </summary>
		/// <param name="questType">The quest type</param>
		/// <param name="player">The player that gets the quest</param>
		/// <param name="startStep">The starting quest step</param>
		/// <returns>true if added, false if the player do already the quest!</returns>
		public bool GiveQuest(Type questType, GamePlayer player, int startStep)
		{
			AbstractQuest quest = HasQuest(questType);
			if (quest != null)
			{
				AbstractQuest newQuest = (AbstractQuest)Activator.CreateInstance(questType, new object[] { player, startStep });
				if (newQuest != null && player.AddQuest(newQuest))
				{
					player.Out.SendNPCsQuestEffect(this, GetQuestIndicator(player));
					return true;
				}
			}
			return false;
		}

		/// <summary>
		/// Checks if this npc already has a specified quest
		/// used for scripted quests
		/// </summary>
		/// <param name="questType">The quest type</param>
		/// <returns>the quest if the npc have the quest or null if not</returns>
		protected AbstractQuest HasQuest(Type questType)
		{
			lock (_questListToGiveLock)
			{
				foreach (AbstractQuest q in m_questListToGive)
				{
					if (q.GetType().Equals(questType))
						return q;
				}
			}
			return null;
		}

		#endregion

		#region Riding
		//NPC's can have riders :-)
		/// <summary>
		/// Holds the rider of this NPC as weak reference
		/// </summary>
		public GamePlayer[] Riders;

		/// <summary>
		/// This function is called when a rider mounts this npc
		/// Since only players can ride NPC's you should use the
		/// GamePlayer.MountSteed function instead to make sure all
		/// callbacks are called correctly
		/// </summary>
		/// <param name="rider">GamePlayer that is the rider</param>
		/// <param name="forced">if true, mounting can't be prevented by handlers</param>
		/// <returns>true if mounted successfully</returns>
		public virtual bool RiderMount(GamePlayer rider, bool forced)
		{
			int exists = RiderArrayLocation(rider);
			if (exists != -1)
				return false;

			rider.MoveTo(CurrentRegionID, X, Y, Z, Heading);
			int slot = GetFreeArrayLocation();

			if (slot == -1)
				return false; //full

			Riders[slot] = rider;
			rider.Steed = this;
			return true;
		}

		/// <summary>
		/// This function is called when a rider mounts this npc
		/// Since only players can ride NPC's you should use the
		/// GamePlayer.MountSteed function instead to make sure all
		/// callbacks are called correctly
		/// </summary>
		/// <param name="rider">GamePlayer that is the rider</param>
		/// <param name="forced">if true, mounting can't be prevented by handlers</param>
		/// <param name="slot">The desired slot to mount</param>
		/// <returns>true if mounted successfully</returns>
		public virtual bool RiderMount(GamePlayer rider, bool forced, int slot)
		{
			int exists = RiderArrayLocation(rider);
			if (exists != -1)
				return false;

			if (Riders[slot] != null)
				return false;

			Riders[slot] = rider;
			rider.Steed = this;
			return true;
		}

		/// <summary>
		/// Called to dismount a rider from this npc.
		/// Since only players can ride NPC's you should use the
		/// GamePlayer.MountSteed function instead to make sure all
		/// callbacks are called correctly
		/// </summary>
		/// <param name="forced">if true, the dismounting can't be prevented by handlers</param>
		/// <param name="player">the player that is dismounting</param>
		/// <returns>true if dismounted successfully</returns>
		public virtual bool RiderDismount(bool forced, GamePlayer player)
		{
			if (Riders.Length <= 0)
				return false;

			int slot = RiderArrayLocation(player);

			if (slot < 0)
				return false;

			Riders[slot] = null;
			player.Steed = null;
			return true;
		}

		/// <summary>
		/// Get a free array location on the NPC
		/// </summary>
		/// <returns></returns>
		public int GetFreeArrayLocation()
		{
			for (int i = 0; i < MAX_PASSENGERS; i++)
			{
				if (Riders[i] == null)
					return i;
			}
			return -1;
		}

		/// <summary>
		/// Get the riders array location
		/// </summary>
		/// <param name="player">the player to get location of</param>
		/// <returns></returns>
		public int RiderArrayLocation(GamePlayer player)
		{
			for (int i = 0; i < MAX_PASSENGERS; i++)
			{
				if (Riders[i] == player)
					return i;
			}
			return -1;
		}

		/// <summary>
		/// Get the riders slot on the npc
		/// </summary>
		/// <param name="player"></param>
		/// <returns></returns>
		public int RiderSlot(GamePlayer player)
		{
			int location = RiderArrayLocation(player);
			if (location == -1)
				return location;
			return location + SLOT_OFFSET;
		}

		/// <summary>
		/// The maximum passengers the NPC can take
		/// </summary>
		public virtual int MAX_PASSENGERS
		{
			get { return 1; }
		}

		/// <summary>
		/// The minimum number of passengers required to move
		/// </summary>
		public virtual int REQUIRED_PASSENGERS
		{
			get { return 1; }
		}

		/// <summary>
		/// The slot offset for this NPC
		/// </summary>
		public virtual int SLOT_OFFSET
		{
			get { return 0; }
		}

		/// <summary>
		/// Gets a list of the current riders
		/// </summary>
		public GamePlayer[] CurrentRiders
		{
			get
			{
				List<GamePlayer> list = new List<GamePlayer>(MAX_PASSENGERS);
				for (int i = 0; i < MAX_PASSENGERS; i++)
				{
					if (Riders == null || i >= Riders.Length)
						break;

					GamePlayer player = Riders[i];
					if (player != null)
						list.Add(player);
				}
				return list.ToArray();
			}
		}
		#endregion

		#region Add/Remove/Create/Remove/Update

		public override void OnUpdateOrCreateForPlayer()
		{
			m_lastVisibleToPlayerTick = GameLoop.GameLoopTime;
			if (EchoCamp is { } camp)
				camp.LastSeenByPlayerTick = m_lastVisibleToPlayerTick;

			Brain?.Start();
		}

		internal void EquipLootEquipment(LootListSet lootSet)
		{
			if (lootSet == null ||
				(NpcTemplateMgr.eBodyType)BodyType is not (NpcTemplateMgr.eBodyType.Humanoid or NpcTemplateMgr.eBodyType.Undead))
				return;

			BlackthornNpcInventory newInventory = null;
			bool addedEquipment = false;
			foreach (LootListSetItem drop in lootSet.Items)
			{
				DbItemTemplate item = drop.Item;
				// Loot can fill empty equipment slots, but must not add helmets or ranged weapons.
				if (item == null || item.Item_Type == (int)eInventorySlot.HeadArmor ||
					item.Item_Type == (int)eInventorySlot.DistanceWeapon ||
					!(GlobalConstants.IsWeapon(item.Object_Type) || GlobalConstants.IsArmor(item.Object_Type)))
					continue;

				eInventorySlot slot = (eInventorySlot)item.Item_Type;
				if ((newInventory ?? Inventory)?.GetItem(slot) != null)
					continue;

				if (newInventory == null)
				{
					newInventory = new BlackthornNpcInventory();
					if (Inventory != null)
					{
						foreach (DbInventoryItem equippedItem in Inventory.AllItems)
							newInventory.AddNPCEquipment((eInventorySlot)equippedItem.SlotPosition, equippedItem.Model, equippedItem.Color,
								equippedItem.Effect, equippedItem.Extension, equippedItem.Emblem, equippedItem.Object_Type);
					}
				}

				addedEquipment |= newInventory.AddNPCEquipment(slot, item.Model, item.Color, item.Effect, item.Extension, item.Emblem, item.Object_Type);
			}

			if (addedEquipment)
			{
				Inventory = newInventory;
				BroadcastLivingEquipmentUpdate();
			}
		}

		/// <summary>
		/// Adds the npc to the world
		/// </summary>
		/// <returns>true if the npc has been successfully added</returns>
		public override bool AddToWorld()
		{
			movementComponent.ForceUpdatePosition();

			if (!base.AddToWorld())
				return false;

			if (MAX_PASSENGERS > 0)
				Riders = new GamePlayer[MAX_PASSENGERS];

			m_spawnPoint.X = m_x;
			m_spawnPoint.Y = m_y;
			m_spawnPoint.Z = m_z;
			m_spawnHeading = Heading;

            if (string.IsNullOrEmpty(LootListID) && CurrentZone != null)
            {
				LootListID = Name.ToLower() + "_" + CurrentZone.ID;
            }

            // A normal death temporarily deletes the NPC before its respawn timer fires. Keep
            // this invariant at world-entry as a safety net for NPCs that were already deleted
            // by an older server build or by an incomplete cleanup path.
            if (Brain == null)
                SetOwnBrain(new StandardMobBrain());
            else
                Brain.Start();

            if (Brain is IEncounterGateOwner gateOwner)
                gateOwner.GateCounter?.Reset();

			if (Mana <= 0 && MaxMana > 0)
				Mana = MaxMana;
			else if (Mana > 0 && MaxMana > 0 && Mana < MaxMana)
				StartPowerRegeneration();

			if (m_houseNumber > 0 && this is not GameConsignmentMerchant)
			{
				if (log.IsInfoEnabled)
					log.Info("NPC '" + Name + "' added to house " + m_houseNumber);

				CurrentHouse = HouseMgr.GetHouse(m_houseNumber);

				if (CurrentHouse == null)
				{
					if (log.IsWarnEnabled)
						log.Warn("House " + CurrentHouse + " for NPC " + Name + " doesn't exist");
				}
				else if (log.IsInfoEnabled)
					log.Info("Confirmed number: " + CurrentHouse.HouseNumber.ToString());
			}

			if (!InCombat) // && IsAlive && base.Health < MaxHealth)
				base.Health = MaxHealth;

			BuildAmbientTexts();

			if (GameServer.Instance.ServerStatus == EGameServerStatus.GSS_Open)
				FireAmbientSentence(eAmbientTrigger.spawning, this);

			if (ShowTeleporterIndicator)
			{
				if (m_teleporterIndicator == null)
				{
					m_teleporterIndicator = new GameNPC
					{
						Name = string.Empty,
						Model = 1923,
						X = m_x,
						Y = m_y,
						Z = m_z + 1,
						CurrentRegionID = CurrentRegionID,
						Flags = eFlags.PEACE | eFlags.CANTTARGET | eFlags.DONTSHOWNAME | eFlags.FLYING
					};
				}

				m_teleporterIndicator.AddToWorld();
			}

			//[BT]
			this.m_IsEligibleQuestGiver = RoamingQuestManager.IsEligibleQuestGiver(this);


			EquipLootEquipment(LootGeneratorTemplateSets.GetSetForName(LootListID));

			if (IsStealthed)
				WasStealthed = true;

			// [BT] Dirty temporary fix for NPC not spawning on the mesh.
			// Exclude flying NPCs, pets and consignment merchant (they're not on a walkable surface).
			if (!Flags.HasFlag(eFlags.FLYING) && this is not GameSummonedPet && this is not GameConsignmentMerchant)
			{
				EDtPolyFlags[] filters = PathfindingProvider.Instance.DefaultFilters;
				Vector3 pos = new(m_x, m_y, m_z);
				Vector3? fixedPos = PathfindingProvider.Instance.GetFloorBeneath(CurrentZone, pos, 512f, filters);

				if (!fixedPos.HasValue)
					fixedPos = PathfindingProvider.Instance.GetRoofAbove(CurrentZone, pos, 512f, filters);

				if (fixedPos.HasValue)
				{
					m_x = (int) fixedPos.Value.X;
					m_y = (int) fixedPos.Value.Y;
					m_z = (int) fixedPos.Value.Z;
					movementComponent.ForceUpdatePosition();
				}
			}

			// Start database patrols after the optional navmesh snap. The vicinity
			// brain is intentionally dormant when no player is nearby, but a DB mob
			// with an assigned path must still begin its patrol on world entry.
			if (MaxSpeedBase > 0 && CurrentSpellHandler == null && !IsMoving &&
				!attackComponent.AttackState && !InCombat &&
				!string.IsNullOrEmpty(PathID) && !string.Equals(PathID, "NULL", StringComparison.OrdinalIgnoreCase))
			{
				if (IsMovingOnPath)
					StopMoving();

				MoveOnPath(MaxSpeed);
			}

			ClientService.CreateObjectForPlayers(this);

            RefreshBTBodyTypes();

            return true;
		}
		//[BT]
		List<string> m_BTBodyTypes = new List<string>();
        private int m_BTBodyTypesRuleCacheVersion = -1;

		//[BT]
        public void RefreshBTBodyTypes()
        {
            m_BTBodyTypes = MobCreatureTypeRuleManager.GetCreatureTypeNames(this);
            m_BTBodyTypesRuleCacheVersion = MobCreatureTypeRuleManager.CreatureTypeRuleCacheVersion;
        }

        //[BT]
        public List<string> BTBodyTypes
		{
			get
			{
                if (m_BTBodyTypesRuleCacheVersion != MobCreatureTypeRuleManager.CreatureTypeRuleCacheVersion)
                {
                    RefreshBTBodyTypes();
                }
				return m_BTBodyTypes;

            }
		}

		private bool m_IsEligibleQuestGiver = false;
		//[BT]
		public bool IsEligibleQuestGiver
		{
			get
			{
				return m_IsEligibleQuestGiver;
			}
		}


        public string logs;
		//[BT]
		public bool AfterAddToWorldHook = false;
		//[BT]
		public virtual void OnAfterAddToWorld()
		{
			if (AfterAddToWorldHook) return;

			
			// IsNamed is authored data loaded from Mob.IsNamed, not inferred here. The old proximity
			// heuristic only ran once a brain ticked near a player, so named-ness was undefined until
			// somebody walked past the mob, which left the exploration named roster short.
			if (!this.Flags.HasFlag(eFlags.PEACE) && this.Name != this.Name.ToLower())
			{
                this.Health = this.MaxHealth;
			}
			AfterAddToWorldHook = true;

        }

        /// <summary>
        /// Fill the ambient text list for this NPC
        /// </summary>
        protected virtual void BuildAmbientTexts()
		{
			// list of ambient texts
			if (!string.IsNullOrEmpty(Name))
				ambientTexts = GameServer.Instance.NpcManager.AmbientBehaviour[Name];
		}

		/// <summary>
		/// Removes the npc from the world
		/// </summary>
		/// <returns>true if the npc has been successfully removed</returns>
		public override bool RemoveFromWorld()
		{
			if (MAX_PASSENGERS > 0)
			{
				foreach (GamePlayer player in CurrentRiders)
					player.DismountSteed(true);
			}

		if (!base.RemoveFromWorld())
			return false;

		if (m_preserveStateOnRegionMove)
			return true;

		if (Brain != null)
			Brain.Stop();

		ClearBrainPlayerReferences();
		EffectList.CancelAll();

			if (ShowTeleporterIndicator && m_teleporterIndicator != null)
			{
				m_teleporterIndicator.RemoveFromWorld();
				m_teleporterIndicator = null;
			}

			return true;
		}

		internal bool MoveToRegionPreservingState(ushort regionID, int x, int y, int z, ushort heading)
		{
			m_preserveStateOnRegionMove = true;
			bool moved;
			try
			{
				moved = base.MoveTo(regionID, x, y, z, heading);
			}
			finally
			{
				m_preserveStateOnRegionMove = false;
			}

			if (!moved)
				return false;

			if (ControlledNpcList == null)
				return true;

			foreach (IControlledBrain controlledBrain in ControlledNpcList)
			{
				if (controlledBrain?.Body != null)
					controlledBrain.Body.MoveToRegionPreservingState(regionID, x, y, z, heading);
			}

			return true;
		}

		public virtual bool MoveInRegion(ushort regionID, int x, int y, int z, ushort heading)
		{
			if (m_ObjectState is not eObjectState.Active || regionID != CurrentRegionID)
				return false;

			Region region = WorldMgr.GetRegion(regionID);
			Zone newZone = region?.GetZone(x, y);

			if (newZone == null)
				return false;

			Notify(GameObjectEvent.MoveTo, this, new MoveToEventArgs(regionID, x, y, z, heading));
			List<GamePlayer> playersInRadius = GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE);

			m_x = x;
			m_y = y;
			m_z = z;
			Heading = heading;
			NpcMgr.UpdateNPCZone(this, newZone);

			// Previous position.
			foreach (GamePlayer player in playersInRadius)
				player.Out.SendObjectRemove(this);

			// New position.
			movementComponent.ForceUpdatePosition();
			ClientService.CreateObjectForPlayers(this);

			// Handle sub pets.
			if (ControlledNpcList == null)
				return true;

			foreach (IControlledBrain controlledBrain in ControlledNpcList)
			{
				if (controlledBrain != null && controlledBrain.Body != null)
				{
					GameNPC subPet = controlledBrain.Body;
					subPet.MoveInRegion(CurrentRegionID, m_x, m_y, m_z, Heading);
				}
			}

			return true;
		}

		private void DeleteForRespawn()
		{
			if (m_ownBrain is IControlledBrain)
			{
				Delete();
				return;
			}

			m_preserveOwnBrainOnDelete = true;
			try
			{
				Delete();
			}
			finally
			{
				m_preserveOwnBrainOnDelete = false;
			}
		}

		/// <summary>
		/// Marks this object as deleted!
		/// </summary>
		public override void Delete()
		{
			lock (_respawnTimerLock)
			{
				if (m_respawnTimer != null)
				{
					m_respawnTimer.Stop();
					m_respawnTimer = null;
				}
			}

			TempProperties.RemoveProperty(CHARMED_TICK_PROP);
			ClearBrainPlayerReferences();

			// A deleted NPC must not keep a player as a movement target or rider if
			// it was already inactive when Delete was called.
			StopFollowing();
			if (MAX_PASSENGERS > 0)
			{
				foreach (GamePlayer rider in CurrentRiders)
					rider.DismountSteed(true);

				Riders = null;
			}

			base.Delete();

			// Pet effects finish asynchronously. Release the owner while the pet's
			// own brain is still available, before the cleanup below clears it.
			if (m_ownBrain is IControlledBrain controlledBrain && controlledBrain.Owner is GameLiving owner)
			{
				if (this is GameSummonedPet summonedPet)
					owner.UpdatePetCount(summonedPet, false);

				owner.RemoveControlledBrain(controlledBrain);
			}

			foreach (ABrain npcBrain in m_brains)
				npcBrain.Stop();

			m_ownBrain?.Stop();
			m_brains.Clear();
			if (!m_preserveOwnBrainOnDelete)
				m_ownBrain = null;

			NpcMgr.ForceRemoveNPC(this);
		}

		private void ClearBrainPlayerReferences()
		{
			if (m_ownBrain is StandardMobBrain ownStandardMobBrain)
				ownStandardMobBrain.PlayersSeen.Clear();

			foreach (ABrain npcBrain in m_brains)
			{
				if (npcBrain is StandardMobBrain standardMobBrain)
					standardMobBrain.PlayersSeen.Clear();
			}
		}

		#endregion

		#region AI

		/// <summary>
		/// Holds the own NPC brain
		/// </summary>
		protected ABrain m_ownBrain;
		private bool m_preserveOwnBrainOnDelete;

		/// <summary>
		/// Holds the all added to this npc brains
		/// </summary>
		private ArrayList m_brains = new ArrayList(1);

		/// <summary>
		/// Gets the current brain of this NPC
		/// </summary>
		public ABrain Brain
		{
			get
			{
				ArrayList brains = m_brains;
				if (brains.Count > 0)
					return (ABrain)brains[brains.Count - 1];
				return m_ownBrain;
			}
		}

		/// <summary>
		/// Sets the NPC own brain
		/// </summary>
		/// <param name="brain">The new brain</param>
		/// <returns>The old own brain</returns>
		public virtual ABrain SetOwnBrain(ABrain brain)
		{
			if (brain == null)
				return null;

			if (brain.IsActive)
				throw new ArgumentException("The new brain is already active.", nameof(brain));

			ABrain oldBrain = m_ownBrain;

			oldBrain?.Stop();
			m_ownBrain = brain;
			m_ownBrain.Body = this;
			m_ownBrain.FSM?.SetCurrentState(eFSMStateType.WAKING_UP);
			m_ownBrain.Start();
			return oldBrain;
		}

		/// <summary>
		/// Adds a temporary brain to Npc, last added brain is active
		/// </summary>
		public virtual void AddBrain(ABrain newBrain)
		{
			if (newBrain == null)
				return;

			if (newBrain.IsActive)
				throw new ArgumentException("The new brain is already active.", nameof(newBrain));

			// Deleted/reused NPCs can have no own or temporary brain. In that
			// state there is nothing to pause before installing the new brain.
			Brain?.Pause();

			ArrayList brains = new(m_brains)
			{
				newBrain
			};

			m_brains = brains;
			newBrain.Body = this;
			newBrain.FSM?.SetCurrentState(eFSMStateType.WAKING_UP);
			newBrain.Start();
		}

		/// <summary>
		/// Removes a temporary brain from Npc
		/// </summary>
		/// <param name="removeBrain">The brain to remove</param>
		/// <returns>True if brain was found</returns>
		public virtual bool RemoveBrain(ABrain removeBrain)
		{
			if (removeBrain == null)
				return false;

			ArrayList brains = new ArrayList(m_brains);
			int index = brains.IndexOf(removeBrain);

			if (index < 0)
				return false;

			bool active = brains[index] == Brain;
			if (active)
				removeBrain.Stop();
			brains.RemoveAt(index);
			m_brains = brains;
			if (active)
				Brain.Start();

			return true;
		}
		#endregion

		#region GetAggroLevelString

		/// <summary>
		/// How friendly this NPC is to player
		/// </summary>
		/// <param name="player">GamePlayer that is examining this object</param>
		/// <param name="firstLetterUppercase"></param>
		/// <returns>aggro state as string</returns>
		public virtual string GetAggroLevelString(GamePlayer player, bool firstLetterUppercase)
		{
			string aggroLevelString;
			IOldAggressiveBrain aggroBrain = Brain as IOldAggressiveBrain;

			if (Faction != null && aggroBrain != null && aggroBrain.AggroLevel > 0 && aggroBrain.AggroRange > 0)
			{
				if (GameServer.ServerRules.IsSameRealm(this, player, true))
				{
					if (firstLetterUppercase)
						aggroLevelString = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.GetAggroLevelString.Friendly2");
					else
						aggroLevelString = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.GetAggroLevelString.Friendly1");
				}
				else
				{
					string translationString = string.Empty;

					switch (Faction.GetStandingToFaction(player))
					{
						case Faction.Standing.Aggressive:
						{
							translationString = "GameNPC.GetAggroLevelString.Aggressive1";
							break;
						}
						case Faction.Standing.Hostile:
						{
							translationString = "GameNPC.GetAggroLevelString.Hostile1";
							break;
						}
						case Faction.Standing.Neutral:
						{
							translationString = "GameNPC.GetAggroLevelString.Neutral1";
							break;
						}
						case Faction.Standing.Friendly:
						{
							translationString = "GameNPC.GetAggroLevelString.Friendly1";
							break;
						}
					}

					aggroLevelString = LanguageMgr.GetTranslation(player.Client.Account.Language, translationString);
				}
			}
			else
			{
				if (GameServer.ServerRules.IsSameRealm(this, player, true))
				{
					if (firstLetterUppercase)
						aggroLevelString = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.GetAggroLevelString.Friendly2");
					else
						aggroLevelString = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.GetAggroLevelString.Friendly1");
				}
				else if (aggroBrain != null && aggroBrain.AggroLevel > 0)
				{
					if (firstLetterUppercase)
						aggroLevelString = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.GetAggroLevelString.Aggressive2");
					else
						aggroLevelString = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.GetAggroLevelString.Aggressive1");
				}
				else
				{
					if (firstLetterUppercase)
						aggroLevelString = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.GetAggroLevelString.Neutral2");
					else
						aggroLevelString = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.GetAggroLevelString.Neutral1");
				}
			}

			return LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.GetAggroLevelString.TowardsYou", aggroLevelString);
		}

		public string GetPronoun(int form, bool capitalize, string lang)
		{
			switch (Gender)
			{
				case eGender.Male:
					switch (form)
					{
						case 1:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(lang, "GameLiving.Pronoun.Male.Possessive"));
						case 2:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(lang, "GameLiving.Pronoun.Male.Objective"));
						default:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(lang, "GameLiving.Pronoun.Male.Subjective"));
					}

				case eGender.Female:
					switch (form)
					{
						case 1:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(lang, "GameLiving.Pronoun.Female.Possessive"));
						case 2:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(lang, "GameLiving.Pronoun.Female.Objective"));
						default:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(lang, "GameLiving.Pronoun.Female.Subjective"));
					}
				default:
					switch (form)
					{
						case 1:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(lang, "GameLiving.Pronoun.Neutral.Possessive"));
						case 2:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(lang, "GameLiving.Pronoun.Neutral.Objective"));
						default:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(lang, "GameLiving.Pronoun.Neutral.Subjective"));
					}
			}
		}

		/// <summary>
		/// Gets the proper pronoun including capitalization.
		/// </summary>
		/// <param name="form">1=his; 2=him; 3=he</param>
		/// <param name="capitalize"></param>
		/// <returns></returns>
		public override string GetPronoun(int form, bool capitalize)
		{
			String language = ServerProperties.Properties.DB_LANGUAGE;

			switch (Gender)
			{
				case eGender.Male:
					switch (form)
					{
						case 1:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(language,
																					 "GameLiving.Pronoun.Male.Possessive"));
						case 2:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(language,
																					 "GameLiving.Pronoun.Male.Objective"));
						default:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(language,
																					 "GameLiving.Pronoun.Male.Subjective"));
					}

				case eGender.Female:
					switch (form)
					{
						case 1:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(language,
																					 "GameLiving.Pronoun.Female.Possessive"));
						case 2:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(language,
																					 "GameLiving.Pronoun.Female.Objective"));
						default:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(language,
																					 "GameLiving.Pronoun.Female.Subjective"));
					}
				default:
					switch (form)
					{
						case 1:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(language,
																					 "GameLiving.Pronoun.Neutral.Possessive"));
						case 2:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(language,
																					 "GameLiving.Pronoun.Neutral.Objective"));
						default:
							return Capitalize(capitalize, LanguageMgr.GetTranslation(language,
																					 "GameLiving.Pronoun.Neutral.Subjective"));
					}
			}
		}

		/// <summary>
		/// Adds messages to ArrayList which are sent when object is targeted
		/// </summary>
		/// <param name="player">GamePlayer that is examining this object</param>
		/// <returns>list with string messages</returns>
		public override IList GetExamineMessages(GamePlayer player)
		{
			ExplorationProgressService.MarkMobExamined(player, this);

			IList list;
			string message;
			string extra = Brain is ScoutMobBrain ? " and is a scout" : null;

			// Message: You examine {0}. {1} is {2}.
			switch (player.Client.Account.Language)
			{
				case "EN":
				{
					list = base.GetExamineMessages(player);
					string taskProgressLabel = MobTypeTaskHandler.GetTargetProgressLabel(player, this);
					if (!string.IsNullOrWhiteSpace(taskProgressLabel) && list.Count > 0)
					{
						string targetMessage = list[0]?.ToString();
						if (!string.IsNullOrWhiteSpace(targetMessage))
						{
							targetMessage = targetMessage.TrimEnd();
							if (targetMessage.EndsWith("."))
							{
								targetMessage = targetMessage.Substring(0, targetMessage.Length - 1);
							}

							list[0] = $"{targetMessage} ({taskProgressLabel}).";
						}
					}
					message = LanguageMgr.GetTranslation(player.Client.Account.Language,
						"GameNPC.GetExamineMessages.YouExamine",
						GetName(0, false),
						GetPronoun(0, true),
						GetAggroLevelString(player, false),
						extra);

						if (player.Level < GamePlayer.MAX_LEVEL &&
							this is not GameSummonedPet &&
							Brain is not IControlledBrain &&
							!player.HasPlayerKilledMob(GetFirstKillTrackingKey(player)) &&
							GameServer.ServerRules.IsAllowedToAttack(player, this, true) &&
							player.GetConLevel(this) >= (int)ConColor.Green)
						{
							message += $" This monster will grant First Kill experience.";
						}

						/*
                        var currentUnix = TimeProvider.System.GetUtcNow().ToUnixTimeSeconds();
						long timeSinceLastKillSeconds = currentUnix - LastKilledTime;
						if (timeSinceLastKillSeconds >= ())
                        message += $"\nHasn't been killed in {currentUnix - LastKilledTime} seconds";*/

                        break;
				}
				default:
				{
					list = new ArrayList(4);
					message = LanguageMgr.GetTranslation(player.Client.Account.Language,
						"GameNPC.GetExamineMessages.YouExamine",
						GetName(0, false, player.Client.Account.Language, this),
						GetPronoun(0, true, player.Client.Account.Language),
						GetAggroLevelString(player, false),
						extra);
					break;
				}
			}

			list.Add(message);
			//this is absolutely terrible lol
			if (!AfterAddToWorldHook)
			{
				this.OnAfterAddToWorld();
			}
			if (BlackthornUtils.IsTest)
			{
				string lootListId = LootListID;
				if (string.IsNullOrEmpty(lootListId))
				{
					lootListId = Name.ToLower();
				}


				var lootList = LootGeneratorTemplateSets.GetLootTemplatesForName(lootListId);
				if (lootList == null || lootList.Values.Count == 0)
				{
					list.Add($"This monster has no loot!");
                } else
				{
					list.Add($"This monster has {lootList.Values.Count} potential items to drop!");
				}
			}
			if (IsNamed && Realm == eRealm.None)
			{
				list.Add($"This is a named monster!");
			}
			if (!string.IsNullOrEmpty(logs))
			{
				list.Add($"Debug: {logs}");
			}
			string craftExamineHint = GetTownNpcCraftExamineHint(player);
			if (!string.IsNullOrEmpty(craftExamineHint))
				list.Add(craftExamineHint);

			if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
			{
				list.Add(XpChargeService.Instance.GetExamineDiagnostic(this));
				list.Add($"Mob loot list: {this.LootListID}");
				if (this.Brain is StandardMobBrain brain)
				{
					list.Add($"Mob brain state: {brain.FSM.GetCurrentState()}");
				}
				string gmTagText = Tags.Count == 0
					? "none"
					: string.Join(", ", Tags.Select(tag => string.IsNullOrWhiteSpace(tag.Value) ? tag.Key : $"{tag.Key}={tag.Value}"));
				list.Add($"Mob tags: {gmTagText}");
				list.Add($"QuestBodyTypes: {string.Join(',', BTBodyTypes)}");

			}
			if (!QuestTemplatesTargetingNpc.IsEmpty && player.GetConLevel(this) > (int)ConColor.Grey)
            {
				var activeQuests = QuestTemplatesTargetingNpc
					.Where(template => typeof(AreaQuest).IsAssignableFrom(template.ProgressType) && template.IsActive && template.CheckQuestQualification(this, player))
					.ToArray();
                if (activeQuests.Length == 1)
                {
                    list.Add($"Target of the quest: {activeQuests.FirstOrDefault().Name}");
                }
                else if (activeQuests.Length > 1)
                {
                    list.Add($"Target of the quests:");
                    foreach (var qq in activeQuests)
                    {
                        list.Add(qq.Name);
                    }
                }

            }

            return list;
		}
		private bool m_isNamed = false;
		private MonsterCorpse m_monsterCorpse;

		/// <summary>[BT] This monster died and this player sees its body lying in its place.</summary>
		public bool IsReplacedByMonsterCorpseFor(GamePlayer player) =>
			m_monsterCorpse is { ObjectState: eObjectState.Active } corpse && player != null && corpse.IsVisibleTo(player);
		public virtual string GetFirstKillTrackingKey(GamePlayer player) => Name;

		public virtual bool IsNamed
		{
			get
			{
				return m_isNamed;

            }
			set
			{
				m_isNamed = value;
            }
		}

        /*		/// <summary>
				/// Pronoun of this NPC in case you need to refer it in 3rd person
				/// http://webster.commnet.edu/grammar/cases.htm
				/// </summary>
				/// <param name="firstLetterUppercase"></param>
				/// <param name="form">0=Subjective, 1=Possessive, 2=Objective</param>
				/// <returns>pronoun of this object</returns>
				public override string GetPronoun(bool firstLetterUppercase, int form)
				{
					// TODO: when mobs will get gender
					if(PlayerCharacter.Gender == 0)
						// male
						switch(form)
						{
							default: // Subjective
								if(firstLetterUppercase) return "He"; else return "he";
							case 1:	// Possessive
								if(firstLetterUppercase) return "His"; else return "his";
							case 2:	// Objective
								if(firstLetterUppercase) return "Him"; else return "him";
						}
					else
						// female
						switch(form)
						{
							default: // Subjective
								if(firstLetterUppercase) return "She"; else return "she";
							case 1:	// Possessive
								if(firstLetterUppercase) return "Her"; else return "her";
							case 2:	// Objective
								if(firstLetterUppercase) return "Her"; else return "her";
						}

					// it
					switch(form)
					{
						// Subjective
						default: if(firstLetterUppercase) return "It"; else return "it";
						// Possessive
						case 1:	if(firstLetterUppercase) return "Its"; else return "its";
						// Objective
						case 2: if(firstLetterUppercase) return "It"; else return "it";
					}
				}*/
        #endregion

        #region Interact/WhisperReceive/SayTo

        /// <summary>
        /// The possible ambient triggers for GameNPC actions (e.g., killing, roaming, dying)
        /// </summary>
        public enum eAmbientTrigger
		{
			spawning,
			dying,
			aggroing,
			fighting,
			roaming,
			killing,
			moving,
			interact,
			seeing
		}

		/// <summary>
		/// The ambient texts
		/// </summary>
		public IList<DbMobXAmbientBehavior> ambientTexts;

		/// <summary>
		/// This function is called from the ObjectInteractRequestHandler
		/// </summary>
		/// <param name="player">GamePlayer that interacts with this object</param>
		/// <returns>false if interaction is prevented</returns>
		public override bool Interact(GamePlayer player)
        {
			using (var measure = BTUtils.MeasurePerformance($"GameNPC_Interact", 30))
			{
				if (!base.Interact(player))
					return false;

				global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.RunNpcInteractionDispatch(
					() => global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.HandleInteract(player, this),
					() => (Brain as DOL.AI.Brain.NpcDirectorBrain)?.HandleInteract(player));

				if (player is BTPlayer pp)
				{
					var args = new InteractWithEventArgs(this, player);
					if (CanEditNpcTemplateSkills(player))
					{
						SayTo(player, "GM template tools: [template skills]", false);
					}

					measure.Start("player.OnDoAction");
                    pp.OnDoAction(EPlayerAction.InteractWithNPC, args);
                    measure.End("player.OnDoAction");
                    measure.Start("this.OnDoAction");
                    this.OnDoAction(EPlayerAction.InteractWithNPC, args);
                    measure.End("this.OnDoAction");
                    ZoneTaskGen.TrySayObjectiveHintForInteractedNpc(pp, this);
                    ExplorationProgressService.TryRedeemNamedZoneTome(pp, this);
                    if (pp.FindNPC == this.Name)
					{
						pp.FindNPC = "";
						foreach (GameNPC npc in GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
						{
							player.Out.SendNPCsQuestEffect(npc, npc.GetQuestIndicator(player));
						}
					}
				}
				if (!GameServer.ServerRules.IsSameRealm(this, player, true) && Faction != null && Faction.GetStandingToFaction(player) >= Faction.Standing.Hostile)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.Interact.DirtyLook",
						GetName(0, true, player.Client.Account.Language, this)), eChatType.CT_System, eChatLoc.CL_SystemWindow);

					Notify(GameObjectEvent.InteractFailed, this, new InteractEventArgs(player));
					return false;
				}

				if (Brain is ControlledMobBrain == false)
				    OfferTownNpcCraftingNeed(player);

				if (MAX_PASSENGERS > 1)
				{
					string name;

					if (this is GameTaxiBoat)
						name = "boat";
					else if (this is GameSiegeRam)
						name = "ram";
					else
						name = string.Empty;

					if (this is GameSiegeRam && player.Realm != Realm)
					{
						player.Out.SendMessage($"This siege equipment is owned by an enemy realm!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return false;
					}

					if (RiderSlot(player) != -1)
					{
						player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.Interact.AlreadyRiding", name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return false;
					}

					if (GetFreeArrayLocation() == -1)
					{
						player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.Interact.IsFull", name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return false;
					}

					if (player.IsRiding)
						player.DismountSteed(true);

					if (player.IsOnHorse)
						player.IsOnHorse = false;

					player.MountSteed(this, true);
				}

				FireAmbientSentence(eAmbientTrigger.interact, player);
			}
			return true;
		}

		/// <summary>
		/// ToDo
		/// </summary>
		/// <param name="source"></param>
		/// <param name="text"></param>
		/// <returns></returns>
		public override bool WhisperReceive(GameLiving source, string text)
		{
			if (!base.WhisperReceive(source, text))
				return false;

			if (source is not GamePlayer player || source.TargetObject is not GameLiving targetLiving)
				return true;

			if (Brain is DOL.AI.Brain.NpcDirectorBrain npcDirectorBrain)
				npcDirectorBrain.HandleWhisper(player, text);
			global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.HandleWhisper(player, this, text);

			if (HandleTownCraftEquipmentNeedsWhisper(player, text))
				return true;

			if (CanEditNpcTemplateSkills(player) && HandleNpcTemplateSkillWhisper(player, text))
				return true;

			// //TODO: Guards in rvr areas doesn't need check
			 if (text == "task")
			 {
			 	if (source.TargetObject == null)
			 		return false;
				if (KillTask.CheckAvailability(player, (GameLiving)source.TargetObject))
				{
					KillTask.BuildTask(player, (GameLiving)source.TargetObject);
					return true;
				}
				else if (CraftTask.CheckAvailability(player, (GameLiving)source.TargetObject))
			 	{
			 		CraftTask.BuildTask(player, (GameLiving)source.TargetObject);
			 		return true;
				}
			}
			if (text == "craft")
			{
			 	if (source.TargetObject == null)
			 		return false;
				if (CraftTask.CheckAvailability(player, (GameLiving)source.TargetObject))
			 	{
			 		CraftTask.BuildTask(player, (GameLiving)source.TargetObject);
			 		return true;
				}
			}
			return true;
		}

		private bool CanEditNpcTemplateSkills(GamePlayer player)
		{
			return player?.Client?.Account != null &&
				player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM &&
				player.TargetObject == this &&
				NPCTemplate?.TemplateId > 0;
		}

		private bool HandleNpcTemplateSkillWhisper(GamePlayer player, string text)
		{
			string command = NormalizeNpcTemplateSkillCommand(text);

			if (command == "template skills" || command == "skills" || command == "npc skills")
			{
				ShowNpcTemplateSkillMenu(player);
				return true;
			}

			if (command.StartsWith("spell search ", StringComparison.OrdinalIgnoreCase))
			{
				ShowNpcTemplateSpellSearch(player, command.Substring("spell search ".Length).Trim());
				return true;
			}

			if (command.StartsWith("style search ", StringComparison.OrdinalIgnoreCase))
			{
				ShowNpcTemplateStyleSearch(player, command.Substring("style search ".Length).Trim());
				return true;
			}

			if (command.StartsWith("spell add ", StringComparison.OrdinalIgnoreCase))
			{
				AddSpellToNpcTemplateFromDialog(player, command.Substring("spell add ".Length).Trim());
				return true;
			}

			if (command.StartsWith("style add ", StringComparison.OrdinalIgnoreCase))
			{
				AddStyleToNpcTemplateFromDialog(player, command.Substring("style add ".Length).Trim());
				return true;
			}

			return false;
		}

		private void ShowNpcTemplateSkillMenu(GamePlayer player)
		{
			SayTo(player,
				$"Template {NPCTemplate.TemplateId} skill editor\n\n" +
				"Whisper spell search <type or name> to find spells.\n" +
				"Whisper style search <spec, weapon type, or name> to find styles.\n\n" +
				"Examples:\n" +
				"[spell search DirectDamage]\n" +
				"[spell search Heal]\n" +
				"[style search Slash]\n" +
				"[style search Sword]");
		}

		private void ShowNpcTemplateSpellSearch(GamePlayer player, string query)
		{
			if (string.IsNullOrWhiteSpace(query))
			{
				SayTo(player, "Whisper spell search <type or name>.");
				return;
			}

			string loweredQuery = query.ToLower();
			List<string> lines = GameServer.Database.SelectAllObjects<DbSpell>()
				.Where(spell => ContainsNpcTemplateSkillText(spell.Type, loweredQuery) || ContainsNpcTemplateSkillText(spell.Name, loweredQuery))
				.OrderBy(spell => spell.Type)
				.ThenBy(spell => spell.Name)
				.ThenBy(spell => spell.SpellID)
				.Take(12)
				.Select(spell => $"[{spell.SpellID}] {spell.Name} ({spell.Type}) damage={spell.Damage} value={spell.Value} - [spell add {spell.SpellID}]")
				.ToList();

			if (lines.Count == 0)
				lines.Add($"No spells found for '{query}'.");

			SayTo(player, string.Join("\n", lines));
		}

		private void ShowNpcTemplateStyleSearch(GamePlayer player, string query)
		{
			if (string.IsNullOrWhiteSpace(query))
			{
				SayTo(player, "Whisper style search <spec, weapon type, or name>.");
				return;
			}

			string loweredQuery = query.ToLower();
			List<string> lines = GameServer.Database.SelectAllObjects<DbStyle>()
				.Where(style => ContainsNpcTemplateSkillText(style.SpecKeyName, loweredQuery)
					|| ContainsNpcTemplateSkillText(style.Name, loweredQuery)
					|| ContainsNpcTemplateSkillText(((eObjectType)style.WeaponTypeRequirement).ToString(), loweredQuery)
					|| style.WeaponTypeRequirement.ToString() == query)
				.OrderBy(style => style.SpecKeyName)
				.ThenBy(style => style.SpecLevelRequirement)
				.ThenBy(style => style.Name)
				.Take(12)
				.Select(style => $"[{style.ID}|{style.ClassId}] {style.Name} ({style.SpecKeyName}) level={style.SpecLevelRequirement} weapon={(eObjectType)style.WeaponTypeRequirement} - [style add {style.ID} {style.ClassId}]")
				.ToList();

			if (lines.Count == 0)
				lines.Add($"No styles found for '{query}'.");

			SayTo(player, string.Join("\n", lines));
		}

		private void AddSpellToNpcTemplateFromDialog(GamePlayer player, string idText)
		{
			if (!int.TryParse(idText, out int spellId))
			{
				SayTo(player, "Whisper spell add <spellID>.");
				return;
			}

			Spell spell = SkillBase.GetSpellByID(spellId);
			if (spell == null)
			{
				SayTo(player, $"Spell {spellId} was not found.");
				return;
			}

			if (!TryGetNpcTemplateSkillRow(player, out DbNpcTemplate template))
				return;

			if (!AppendNpcTemplateSkillToken(template.Spells, spellId.ToString(), value => template.Spells = value, "spell", player))
				return;

			NPCTemplate.Spells.Add(spell);
			Spells = NPCTemplate.Spells;
			SaveNpcTemplateSkillRowAndRefresh(template);
			SayTo(player, $"Added spell {spell.ID}: {spell.Name} to template {template.TemplateId}.");
		}

		private void AddStyleToNpcTemplateFromDialog(GamePlayer player, string styleText)
		{
			string[] parts = styleText.Split(new[] { ' ', '|', ',' }, StringSplitOptions.RemoveEmptyEntries);
			if (parts.Length < 1 || !int.TryParse(parts[0], out int styleId))
			{
				SayTo(player, "Whisper style add <styleID> [classID].");
				return;
			}

			int classId = 0;
			if (parts.Length > 1 && !int.TryParse(parts[1], out classId))
			{
				SayTo(player, "Whisper style add <styleID> [classID].");
				return;
			}

			Style style = SkillBase.GetStyleByID(styleId, classId);
			if (style == null)
			{
				SayTo(player, $"Style {styleId}|{classId} was not found. Search first; some styles require a classID.");
				return;
			}

			if (!TryGetNpcTemplateSkillRow(player, out DbNpcTemplate template))
				return;

			string token = $"{style.ID}|{style.ClassID}";
			if (!AppendNpcTemplateSkillToken(template.Styles, token, value => template.Styles = value, "style", player))
				return;

			NPCTemplate.Styles.Add(style);
			Styles = NPCTemplate.Styles;
			SaveNpcTemplateSkillRowAndRefresh(template);
			SayTo(player, $"Added style {style.ID}|{style.ClassID}: {style.Name} to template {template.TemplateId}.");
		}

		private bool TryGetNpcTemplateSkillRow(GamePlayer player, out DbNpcTemplate template)
		{
			template = GameServer.Database.SelectObject<DbNpcTemplate>(DB.Column(nameof(DbNpcTemplate.TemplateId)).IsEqualTo(NPCTemplate.TemplateId));
			if (template == null)
			{
				SayTo(player, $"Template {NPCTemplate.TemplateId} was not found in the database.");
				return false;
			}

			return true;
		}

		private bool AppendNpcTemplateSkillToken(string currentValue, string token, Action<string> assignValue, string noun, GamePlayer player)
		{
			List<string> tokens = (currentValue ?? string.Empty)
				.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
				.Select(value => value.Trim())
				.Where(value => value.Length > 0)
				.ToList();

			if (tokens.Any(value => string.Equals(value, token, StringComparison.OrdinalIgnoreCase)))
			{
				SayTo(player, $"This template already has {noun} {token}.");
				return false;
			}

			tokens.Add(token);
			assignValue(string.Join(";", tokens));
			return true;
		}

		private void SaveNpcTemplateSkillRowAndRefresh(DbNpcTemplate template)
		{
			GameServer.Database.SaveObject(template);
			GameServer.Database.UpdateInCache<DbNpcTemplate>(template.ObjectId);
			LoadTemplate(NPCTemplate, true);
		}

		private static string NormalizeNpcTemplateSkillCommand(string text)
		{
			return (text ?? string.Empty).Trim().Trim('[', ']').Trim();
		}

		private static bool ContainsNpcTemplateSkillText(string value, string loweredQuery)
		{
			return !string.IsNullOrEmpty(value) && value.ToLower().Contains(loweredQuery);
		}

		public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
		{
			if (source is GamePlayer resourcePlayer && FrontierResourceStore.IsResource(item))
			{
				AbstractGameKeep keep = FrontierResourceStore.GetSupplyMasterDepositKeep(this, resourcePlayer);
				if (keep != null)
					return FrontierResourceStore.HandleKeepResourceDeposit(resourcePlayer, item, keep);
			}

			if (source is GamePlayer supplyPlayer && SupplyStore.IsSupply(item))
			{
				AbstractGameKeep keep = FrontierResourceStore.GetSupplyMasterDepositKeep(this, supplyPlayer);
				if (keep != null)
					return SupplyStore.HandleKeepDeposit(supplyPlayer, item, keep);
			}

			var eventArgs = new ReceiveItemEventArgs(source, this, item);
			if (source is GamePlayer eventPlayer && item != null)
			{
				if (TryHandleDirectorReceiveItem(eventPlayer, item))
					return true;

				if (QuestItemProtection.IsProtected(item))
					return false;
			}


            foreach (var quest in RewardQuestTemplates)
			{
				quest.Notify(GameLivingEvent.ReceiveItem, this, eventArgs);
			}

			return base.ReceiveItem(source, item);
		}

		/// <summary>
		/// Handles director item deliveries before NPC-specific ReceiveItem implementations.
		/// Custom NPC classes frequently override ReceiveItem and do not call this base method.
		/// </summary>
		public bool TryHandleDirectorReceiveItem(GamePlayer player, DbInventoryItem item)
		{
			if (player == null || item == null)
				return false;

			bool directorHandled = Brain is DOL.AI.Brain.NpcDirectorBrain npcDirectorBrain
				&& npcDirectorBrain.HandleReceiveItem(player, item.Id_nb);
			directorHandled |= global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.HandleReceiveItem(player, this, item);
			return directorHandled;
		}

		private void OfferTownNpcCraftingNeed(GamePlayer player)
		{
			if (!CanUseTownNpcCraftedSupply(player))
				return;

			List<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds = GetTownCraftEquipmentNeeds();
			if (equipmentNeeds.Count == 0)
				return;

			List<GuardSupplyService.GuardCraftNeed> craftNeeds = GetTownCraftOrderNeedsForPlayer(player, equipmentNeeds, out bool highCraftReferral, out string keepGuardReferral, 2);
			if (highCraftReferral)
			{
				SayTo(player, keepGuardReferral, false);
				return;
			}

			if (craftNeeds.Count > 0)
			{
				SayTo(player, "I have some [equipment needs] a crafter could help with, if you have a moment.", false);
				return;
			}

			string equipmentNeedText = GuardSupplyService.GetEquipmentNeedsDisplayText(equipmentNeeds);
			if (!string.IsNullOrEmpty(equipmentNeedText))
				SayTo(player, "I have some [equipment needs] a crafter could help with, if you have a moment.", false);
		}

		private bool HandleTownCraftEquipmentNeedsWhisper(GamePlayer player, string text)
		{
			string command = NormalizeNpcTemplateSkillCommand(text).ToLowerInvariant();
			if (command != "equipment needs" && command != "equipment need")
				return false;

			if (GetTownCraftOrderSummaryFor(player) == null)
			{
				SayTo(player, "I do not have any equipment needs you can help with right now.", false);
				return true;
			}

			TryOpenTownOrdersWindow(player);
			return true;
		}

		private void TryOpenTownOrdersWindow(GamePlayer player)
		{
			TownNpcCraftOrderSummary summary = GetTownCraftOrderSummaryFor(player);
			if (summary == null)
				return;

			string token = BlackthornWebSocket.GetPlayerToken(player);
			if (string.IsNullOrEmpty(token))
				return;

			BlackthornWebSocket.PushOpenWindow(token, new WebSocketMessageDto_OpenWindow
			{
				WindowName = "Craft",
				Scale = 100
			}, new
			{
				ordersTab = "town",
				targetNpcId = summary.npcId,
				npcId = summary.npcId,
				focusTownNpc = true
			});
		}

		public TownNpcCraftOrderSummary GetTownCraftOrderSummaryFor(GamePlayer player)
		{
			return GetTownCraftOrderSummaryFor(player, null);
		}

		public TownNpcCraftOrderSummary GetTownCraftOrderSummaryFor(GamePlayer player, eCraftingSkill? craftSkill)
		{
			if (!CanUseTownNpcCraftedSupply(player))
				return null;

			List<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds = GetTownCraftEquipmentNeeds();
			if (!HasUnsuppliedTownCraftEquipmentNeed(equipmentNeeds))
				return null;

			List<GuardSupplyService.GuardCraftNeed> craftNeeds = GetTownCraftOrderNeedsForPlayer(player, equipmentNeeds, out bool highCraftReferral, out string keepGuardReferral, 4, craftSkill);
			if (!highCraftReferral && craftNeeds.Count == 0)
				return null;

			TownNpcCraftOrderSummary summary = new()
			{
				npcId = GetTownCraftNpcId(),
				npcName = Name,
				guildName = GuildName,
				level = Level,
				regionId = CurrentRegionID,
				x = X,
				y = Y,
				z = Z,
				isHighCraftReferral = highCraftReferral,
				message = keepGuardReferral
			};

			foreach (GuardSupplyService.GuardCraftNeed need in craftNeeds)
			{
				if (need?.Recipe == null)
					continue;

				long rewardMoney = GuardSupplyService.GetTownReward(need.Recipe);
				DbItemTemplate item = need.Item;
				summary.needs.Add(new TownNpcCraftNeedSummary
				{
					orderId = GetTownCraftOrderId(need),
					recipeId = need.Recipe.Id_nb,
					displayName = GuardSupplyService.GetCraftNeedDisplayName(need),
					itemId = item?.Id_nb,
					itemName = item?.Name ?? GuardSupplyService.GetCraftNeedDisplayName(need),
					model = item?.Model ?? 0,
					objectType = item?.Object_Type ?? 0,
					itemLevel = item?.Level ?? need.MinimumItemLevel,
					slot = (int)need.Slot,
					slotName = GetTownNpcSupplySlotName(need.Slot),
					craftSkill = (int)need.Skill,
					craftSkillName = GuardSupplyService.GetCraftSkillDisplayName(need.Skill),
					craftSkillValue = need.SkillValue,
					recipeCraftLevel = need.Recipe.CraftingLevel,
					minimumItemLevel = need.MinimumItemLevel,
					rewardMoney = rewardMoney,
					rewardText = Money.GetString(rewardMoney),
					craftPointReward = GuardSupplyService.GetCraftPointReward(need.Recipe)
				});
			}

			return summary;
		}

		private string GetTownCraftNpcId()
		{
			if (!string.IsNullOrWhiteSpace(InternalID))
				return InternalID;

			return $"{CurrentRegionID}:{X}:{Y}:{Z}:{Name}";
		}

		private string GetTownCraftOrderId(GuardSupplyService.GuardCraftNeed need)
		{
			string recipeId = need?.Recipe?.Id_nb ?? need?.Item?.Id_nb ?? "crafted";
			return $"{GetTownCraftNpcId()}:{(int)(need?.Slot ?? eInventorySlot.Invalid)}:{recipeId}";
		}

		private string GetTownCraftSpecificNeedText(GuardSupplyService.GuardCraftNeed need)
		{
			string itemName = need?.Item?.Name ?? GuardSupplyService.GetCraftNeedDisplayName(need);
			string craftSkillName = need?.Recipe != null
				? GuardSupplyService.GetCraftSkillDisplayName((eCraftingSkill)need.Recipe.CraftingSkillType)
				: GuardSupplyService.GetCraftSkillDisplayName(need.Skill);
			int craftLevel = need?.Recipe?.CraftingLevel ?? 1;
			return $"a player-crafted {itemName} ({craftSkillName} {craftLevel}+)";
		}

		private List<GuardSupplyService.GuardCraftNeed> GetTownCraftOrderNeedsForPlayer(
			GamePlayer player,
			IReadOnlyList<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds,
			out bool highCraftReferral,
			out string keepGuardReferral,
			int count,
			eCraftingSkill? craftSkill = null)
		{
			highCraftReferral = false;
			keepGuardReferral = null;
			if (player == null || equipmentNeeds == null || equipmentNeeds.Count == 0)
				return new List<GuardSupplyService.GuardCraftNeed>();

			string playerKey = GetTownCraftPlayerKey(player, craftSkill);
			int craftProfileHash = GetTownCraftProfileHash(player, craftSkill);
			long now = GameLoop.GameLoopTime;
			TrimTownCraftCaches(now);
			if (!string.IsNullOrEmpty(playerKey)
				&& m_townCraftOrderCacheByPlayer.TryGetValue(playerKey, out TownCraftOrderCache cachedOrder)
				&& cachedOrder.ExpiresAt > now
				&& cachedOrder.CraftProfileHash == craftProfileHash)
			{
				highCraftReferral = cachedOrder.IsHighCraftReferral;
				keepGuardReferral = cachedOrder.Message;
				return cachedOrder.Needs.Take(count).ToList();
			}

			if (craftSkill.HasValue)
			{
				int selectedCraftValue = player.GetCraftingSkillValue(craftSkill.Value);
				if (selectedCraftValue >= GuardSupplyService.KeepCraftRequirement)
				{
					highCraftReferral = true;
					keepGuardReferral = $"Your {GuardSupplyService.GetCraftSkillDisplayName(craftSkill.Value)} is ready for keep work. Town orders are for lower-grade supplies; visit a keep guard for stronger requests.";
				}
			}
			else
			{
				highCraftReferral = GuardSupplyService.TryGetTownNpcKeepGuardReferral(player, equipmentNeeds, out keepGuardReferral);
			}

			List<GuardSupplyService.GuardCraftNeed> needs = highCraftReferral
				? new List<GuardSupplyService.GuardCraftNeed>()
				: craftSkill.HasValue
					? GuardSupplyService.GetCraftNeedsForPlayerCraftSkill(player, craftSkill.Value, GuardSupplyService.KeepCraftRequirement - 1, m_suppliedCraftedTownSlots, equipmentNeeds, Math.Max(4, count))
					: GuardSupplyService.GetCraftNeedsForPlayer(player, GuardSupplyService.KeepCraftRequirement - 1, m_suppliedCraftedTownSlots, equipmentNeeds, Math.Max(4, count));

			if (!string.IsNullOrEmpty(playerKey))
			{
				m_townCraftOrderCacheByPlayer[playerKey] = new TownCraftOrderCache
				{
					CraftProfileHash = craftProfileHash,
					ExpiresAt = now + TownCraftOrderCacheMilliseconds,
					IsHighCraftReferral = highCraftReferral,
					Message = keepGuardReferral,
					Needs = needs
				};
			}

			return needs.Take(count).ToList();
		}

		private string GetTownCraftPlayerKey(GamePlayer player, eCraftingSkill? craftSkill = null)
		{
			string playerKey = player?.InternalID ?? player?.Name;
			if (string.IsNullOrEmpty(playerKey) || !craftSkill.HasValue)
				return playerKey;

			return $"{playerKey}:{(int)craftSkill.Value}";
		}

		private int GetTownCraftProfileHash(GamePlayer player, eCraftingSkill? craftSkill = null)
		{
			if (player == null)
				return 0;

			HashCode hash = new();
			hash.Add(craftSkill.HasValue ? (int)craftSkill.Value : -1);
			hash.Add((int)player.CraftingPrimarySkill);
			hash.Add(player.GetCraftingSkillValue(eCraftingSkill.WeaponCrafting));
			hash.Add(player.GetCraftingSkillValue(eCraftingSkill.ArmorCrafting));
			hash.Add(player.GetCraftingSkillValue(eCraftingSkill.Fletching));
			hash.Add(player.GetCraftingSkillValue(eCraftingSkill.Alchemy));
			hash.Add(player.GetCraftingSkillValue(eCraftingSkill.SpellCrafting));
			hash.Add(player.GetCraftingSkillValue(eCraftingSkill.Tailoring));
			return hash.ToHashCode();
		}

		public bool TrySendTownCraftPromptTo(GamePlayer player)
		{
			if (!SupportsTownNpcCraftedSupply || ObjectState != eObjectState.Active || !IsAlive || this is GameKeepGuard)
				return false;

			if (player == null || player.ObjectState != eObjectState.Active || !CanUseTownNpcCraftedSupply(player))
				return false;

			if (!GuardSupplyService.PlayerHasCraftSkillForNeed(player, GuardSupplyService.KeepCraftRequirement - 1))
				return false;

			List<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds = GetTownCraftEquipmentNeeds();
			if (!HasUnsuppliedTownCraftEquipmentNeed(equipmentNeeds))
				return false;

			long now = GameLoop.GameLoopTime;
			TrimTownCraftCaches(now);
			string playerKey = player.InternalID ?? player.Name;
			if (!string.IsNullOrEmpty(playerKey)
				&& m_townCraftPromptEligibilityByPlayer.TryGetValue(playerKey, out TownCraftPromptEligibility cachedEligibility)
				&& cachedEligibility.ExpiresAt > now)
			{
				if (!cachedEligibility.CanPrompt)
					return false;

				player.Out.SendSpellEffectAnimation(this, this, TownCraftNeedEffect, 0, true, 1);
				return true;
			}

			bool canPrompt = GuardSupplyService.TryGetCraftNeedForPlayer(player, GuardSupplyService.KeepCraftRequirement - 1, m_suppliedCraftedTownSlots, equipmentNeeds, out GuardSupplyService.GuardCraftNeed craftNeed);
			if (!string.IsNullOrEmpty(playerKey))
			{
				m_townCraftPromptEligibilityByPlayer[playerKey] = new TownCraftPromptEligibility
				{
					CanPrompt = canPrompt,
					ExpiresAt = now + (canPrompt ? TownCraftPromptPositiveCacheMilliseconds : TownCraftPromptInterval)
				};

			}

			if (!canPrompt)
				return false;

			player.Out.SendSpellEffectAnimation(this, this, TownCraftNeedEffect, 0, true, 1);
			return true;
		}

		private string GetTownNpcCraftExamineHint(GamePlayer player)
		{
			if (!CanUseTownNpcCraftedSupply(player))
				return null;

			List<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds = GetTownCraftEquipmentNeeds();
			if (equipmentNeeds.Count == 0)
				return null;

			List<GuardSupplyService.GuardCraftNeed> craftNeeds = GetTownCraftOrderNeedsForPlayer(player, equipmentNeeds, out bool highCraftReferral, out _, 2);
			if (highCraftReferral)
				return null;

			string needText = craftNeeds.Count > 0
				? string.Join(" or ", craftNeeds.Select(need => need?.Item?.Name ?? GuardSupplyService.GetCraftNeedDisplayName(need)))
				: GuardSupplyService.GetEquipmentNeedsDisplayText(equipmentNeeds);
			if (string.IsNullOrEmpty(needText))
				return null;

			return $"{GetPronoun(0, true)} looks like {GetPronoun(0, false).ToLower()} could use crafted replacements: {needText}.";
		}

		public bool HandleTownNpcCraftedSupplyTurnIn(GameLiving source, DbInventoryItem item)
		{
			if (source is not GamePlayer player || !GuardSupplyService.IsPlayerCraftedItem(item))
				return false;

			if (!CanUseTownNpcCraftedSupply(player))
				return false;

			DbCraftedItem recipe = GuardSupplyService.GetCraftedRecipe(item);
			if (recipe == null || recipe.CraftingLevel >= GuardSupplyService.KeepCraftRequirement)
			{
				SayTo(player, $"That is fine work, but I cannot use it here. Take higher-grade supplies to a keep guard.");
				return true;
			}

			List<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds = GetTownCraftEquipmentNeeds();
			if (!TryGetMatchingTownCraftOrder(player, item, recipe, equipmentNeeds, out _, out bool highCraftReferral, out string keepGuardReferral))
			{
				if (highCraftReferral)
				{
					SayTo(player, keepGuardReferral ?? "Your craft has grown beyond my small need. Take your work to a keep guard.");
					return true;
				}

				string activeOrderText = GetActiveTownCraftOrderText(player, equipmentNeeds);
				if (!string.IsNullOrEmpty(activeOrderText))
				{
					SayTo(player, $"That is good work, but I asked for {activeOrderText}. Bring me that exact crafted item.");
					return true;
				}

				SayTo(player, $"I am not looking for {item.Name} right now. Ask me what I need, then bring back that exact crafted item.");
				return true;
			}

			if (!GuardSupplyService.MatchesEquipmentNeed(item, equipmentNeeds))
			{
				SayTo(player, $"I cannot use {item.Name}. I only need replacements for equipment I already wear or carry.");
				return true;
			}

			eInventorySlot slot = (eInventorySlot)item.Item_Type;
			if (m_suppliedCraftedTownSlots.Contains(slot))
			{
				SayTo(player, $"I already have crafted work for my {GetTownNpcSupplySlotName(slot)}. Thank you, but I need another piece now.");
				return true;
			}

			if (!TryEquipTownNpcCraftedSupply(item, out string equipMessage))
			{
				SayTo(player, equipMessage);
				return true;
			}

			RemoveTownNpcTurnInItem(player, item);
			m_suppliedCraftedTownSlots.Add(slot);
			InvalidateTownCraftPromptCaches();
			long rewardMoney = GuardSupplyService.GetCraftedItemReward(item, recipe);
			int craftPointReward = GuardSupplyService.GetCraftPointReward(recipe);
			player.AddMoney(EMoneySource.QuestReward, rewardMoney);
			AwardTownNpcCraftPoints(player, GuardSupplyService.GetRewardCraftSkills(item, recipe), craftPointReward);
			ReactToTownNpcCraftedSupply(player, slot, item.Name);
			SendTownNpcCraftRewardText(player, item, rewardMoney, craftPointReward, equipmentNeeds);
			return true;
		}

		private bool TryGetMatchingTownCraftOrder(
			GamePlayer player,
			DbInventoryItem item,
			DbCraftedItem recipe,
			IReadOnlyList<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds,
			out GuardSupplyService.GuardCraftNeed matchingNeed,
			out bool highCraftReferral,
			out string keepGuardReferral)
		{
			matchingNeed = null;
			List<GuardSupplyService.GuardCraftNeed> craftNeeds = GetTownCraftOrderNeedsForPlayer(player, equipmentNeeds, out highCraftReferral, out keepGuardReferral, 4);
			if (highCraftReferral || craftNeeds.Count == 0)
				return false;

			foreach (GuardSupplyService.GuardCraftNeed need in craftNeeds)
			{
				if (DoesItemMatchTownCraftOrder(item, recipe, need))
				{
					matchingNeed = need;
					return true;
				}
			}

			return false;
		}

		private bool DoesItemMatchTownCraftOrder(DbInventoryItem item, DbCraftedItem recipe, GuardSupplyService.GuardCraftNeed need)
		{
			if (item == null || recipe == null || need?.Recipe == null)
				return false;

			if (need.Slot != (eInventorySlot)item.Item_Type)
				return false;

			string requestedRecipeId = need.Recipe.Id_nb;
			string requestedItemId = need.Item?.Id_nb;
			string itemTemplateId = item.ITemplate_Id;
			string itemId = item.Id_nb;
			if (!string.IsNullOrEmpty(itemId) && itemId.Contains("#"))
				itemId = itemId.Split('#')[0];

			return StringEqualsIgnoreCase(requestedRecipeId, recipe.Id_nb)
				|| StringEqualsIgnoreCase(requestedRecipeId, itemTemplateId)
				|| StringEqualsIgnoreCase(requestedRecipeId, itemId)
				|| StringEqualsIgnoreCase(requestedItemId, itemTemplateId)
				|| StringEqualsIgnoreCase(requestedItemId, itemId);
		}

		private bool StringEqualsIgnoreCase(string left, string right)
		{
			return !string.IsNullOrWhiteSpace(left)
				&& !string.IsNullOrWhiteSpace(right)
				&& string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
		}

		private string GetActiveTownCraftOrderText(GamePlayer player, IReadOnlyList<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds)
		{
			List<GuardSupplyService.GuardCraftNeed> craftNeeds = GetTownCraftOrderNeedsForPlayer(player, equipmentNeeds, out bool highCraftReferral, out _, 2);
			if (highCraftReferral || craftNeeds.Count == 0)
				return null;

			return string.Join(" or ", craftNeeds.Select(need => $"a player-crafted {need?.Item?.Name ?? GuardSupplyService.GetCraftNeedDisplayName(need)}"));
		}

		public bool HasTownCraftPromptNeed()
		{
			if (!SupportsTownNpcCraftedSupply || ObjectState != eObjectState.Active || !IsAlive || this is GameKeepGuard)
				return false;

			return HasUnsuppliedTownCraftEquipmentNeed(GetTownCraftEquipmentNeeds());
		}

		private List<GuardSupplyService.GuardSupplyEquipmentNeed> GetTownCraftEquipmentNeeds()
		{
			if (m_cachedTownCraftEquipmentNeedsLoaded)
				return m_cachedTownCraftEquipmentNeeds;

			m_cachedTownCraftEquipmentNeeds = GuardSupplyService.GetEquipmentNeedsForNpc(this);
			m_cachedTownCraftEquipmentNeedsLoaded = true;
			return m_cachedTownCraftEquipmentNeeds;
		}

		private bool HasUnsuppliedTownCraftEquipmentNeed(IReadOnlyList<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds)
		{
			if (equipmentNeeds == null || equipmentNeeds.Count == 0)
				return false;

			foreach (GuardSupplyService.GuardSupplyEquipmentNeed need in equipmentNeeds)
			{
				if (need != null && !m_suppliedCraftedTownSlots.Contains(need.Slot))
					return true;
			}

			return false;
		}

		private void InvalidateTownCraftPromptCaches()
		{
			m_cachedTownCraftEquipmentNeeds = null;
			m_cachedTownCraftEquipmentNeedsLoaded = false;
			m_townCraftPromptEligibilityByPlayer.Clear();
			m_townCraftOrderCacheByPlayer.Clear();
		}

		private void TrimTownCraftCaches(long now)
		{
			if (now < m_nextTownCraftCacheTrimAt)
				return;

			m_nextTownCraftCacheTrimAt = now + TownCraftCacheTrimIntervalMilliseconds;

			foreach (KeyValuePair<string, TownCraftPromptEligibility> entry in m_townCraftPromptEligibilityByPlayer)
			{
				if (entry.Value.ExpiresAt <= now)
					m_townCraftPromptEligibilityByPlayer.TryRemove(entry.Key, out _);
			}

			foreach (KeyValuePair<string, TownCraftOrderCache> entry in m_townCraftOrderCacheByPlayer)
			{
				if (entry.Value.ExpiresAt <= now)
					m_townCraftOrderCacheByPlayer.TryRemove(entry.Key, out _);
			}
		}

		private sealed class TownCraftPromptEligibility
		{
			public bool CanPrompt { get; init; }
			public long ExpiresAt { get; init; }
		}

		private sealed class TownCraftOrderCache
		{
			public int CraftProfileHash { get; init; }
			public long ExpiresAt { get; init; }
			public bool IsHighCraftReferral { get; init; }
			public string Message { get; init; }
			public List<GuardSupplyService.GuardCraftNeed> Needs { get; init; } = new();
		}

		public sealed class TownNpcCraftOrderSummary
		{
			public string npcId { get; set; }
			public string npcName { get; set; }
			public string guildName { get; set; }
			public int level { get; set; }
			public ushort regionId { get; set; }
			public int x { get; set; }
			public int y { get; set; }
			public int z { get; set; }
			public int distance { get; set; }
			public bool isFocused { get; set; }
			public bool isHighCraftReferral { get; set; }
			public string message { get; set; }
			public List<TownNpcCraftNeedSummary> needs { get; set; } = new();
		}

		public sealed class TownNpcCraftNeedSummary
		{
			public string orderId { get; set; }
			public string recipeId { get; set; }
			public string displayName { get; set; }
			public string itemId { get; set; }
			public string itemName { get; set; }
			public int model { get; set; }
			public int objectType { get; set; }
			public int itemLevel { get; set; }
			public int slot { get; set; }
			public string slotName { get; set; }
			public int craftSkill { get; set; }
			public string craftSkillName { get; set; }
			public int craftSkillValue { get; set; }
			public int recipeCraftLevel { get; set; }
			public int minimumItemLevel { get; set; }
			public long rewardMoney { get; set; }
			public string rewardText { get; set; }
			public int craftPointReward { get; set; }
		}

		private bool CanUseTownNpcCraftedSupply(GamePlayer player)
		{
			if (!GuardSupplyService.IsEnabled || !SupportsTownNpcCraftedSupply || player == null || this is GameKeepGuard)
				return false;

			if (Realm != eRealm.None && player.Realm != Realm)
				return false;

			if (GameServer.ServerRules.IsAllowedToAttack(player, this, true))
				return false;

			if (!GameServer.ServerRules.IsSameRealm(this, player, true))
				return false;

			return Inventory != null || (NpcTemplateMgr.eBodyType)BodyType is NpcTemplateMgr.eBodyType.Humanoid or NpcTemplateMgr.eBodyType.Undead;
		}

		private bool TryEquipTownNpcCraftedSupply(DbInventoryItem item, out string message)
		{
			eInventorySlot slot = (eInventorySlot)item.Item_Type;
			BlackthornNpcInventory newInventory = new BlackthornNpcInventory();

			if (Inventory != null)
			{
				foreach (DbInventoryItem equippedItem in Inventory.AllItems)
				{
					if (equippedItem == null || equippedItem.SlotPosition == (int)slot)
						continue;

					newInventory.AddNPCEquipment((eInventorySlot)equippedItem.SlotPosition, equippedItem.Model, equippedItem.Color, equippedItem.Effect, equippedItem.Extension, equippedItem.Emblem, equippedItem.Object_Type);
				}
			}

			if (!newInventory.AddNPCEquipment(slot, item.Model, item.Color, item.Effect, item.Extension, item.Emblem, item.Object_Type))
			{
				message = "I can use that crafted work, but I cannot equip it where it can be displayed.";
				return false;
			}

			Inventory = newInventory;
			InitializeActiveWeaponFromInventory();
			BroadcastLivingEquipmentUpdate();
			message = "You can see it on me now.";
			return true;
		}

		private void ReactToTownNpcCraftedSupply(GamePlayer player, eInventorySlot slot, string itemName)
		{
			TurnTo(player.X, player.Y, 10000);

			if (!TryGetActiveWeaponSlotForTownNpcSupply(slot, out eActiveWeaponSlot activeWeaponSlot))
			{
				Emote(eEmote.Hug);
				return;
			}

			byte previousVisibleWeaponSlots = VisibleActiveWeaponSlots;
			eActiveWeaponSlot previousActiveWeaponSlot = ActiveWeaponSlot;

			SwitchWeapon(activeWeaponSlot);
			Say(GetTownNpcWeaponPraiseMessage(itemName));

			new ECSGameTimer(this, timer =>
			{
				if (ObjectState == eObjectState.Active)
				{
					VisibleActiveWeaponSlots = previousVisibleWeaponSlots;
					SwitchWeapon(previousActiveWeaponSlot);
					VisibleActiveWeaponSlots = previousVisibleWeaponSlots;
					BroadcastLivingEquipmentUpdate();
				}

				return 0;
			}, 4000);
		}

		private static bool TryGetActiveWeaponSlotForTownNpcSupply(eInventorySlot slot, out eActiveWeaponSlot activeWeaponSlot)
		{
			switch (slot)
			{
				case eInventorySlot.RightHandWeapon:
				case eInventorySlot.LeftHandWeapon:
					activeWeaponSlot = eActiveWeaponSlot.Standard;
					return true;
				case eInventorySlot.TwoHandWeapon:
					activeWeaponSlot = eActiveWeaponSlot.TwoHanded;
					return true;
				case eInventorySlot.DistanceWeapon:
					activeWeaponSlot = eActiveWeaponSlot.Distance;
					return true;
				default:
					activeWeaponSlot = eActiveWeaponSlot.Standard;
					return false;
			}
		}

		private static string GetTownNpcWeaponPraiseMessage(string itemName)
		{
			string[] messages =
			{
				"Now this feels right in the hand.",
				"That is fine work. I love it.",
				"I will carry this proudly.",
				"This is better than anything I had before.",
				"That balance is excellent.",
				"You have a real gift for this craft.",
				"This will serve me well.",
				"I can feel the care in this work.",
				"That is exactly what I needed.",
				"I will remember who made this."
			};

			string message = messages[Util.Random(messages.Length - 1)];
			return string.IsNullOrWhiteSpace(itemName) ? message : $"{message} This {itemName} will serve well.";
		}

		private static string GetTownNpcSupplySlotName(eInventorySlot slot)
		{
			return slot switch
			{
				eInventorySlot.RightHandWeapon => "right hand weapon",
				eInventorySlot.LeftHandWeapon => "shield or off-hand",
				eInventorySlot.TwoHandWeapon => "two-handed weapon",
				eInventorySlot.DistanceWeapon => "ranged weapon",
				eInventorySlot.HeadArmor => "helm",
				eInventorySlot.TorsoArmor => "chest armor",
				eInventorySlot.ArmsArmor => "sleeves",
				eInventorySlot.HandsArmor => "gloves",
				eInventorySlot.LegsArmor => "leggings",
				eInventorySlot.FeetArmor => "boots",
				eInventorySlot.Cloak => "cloak",
				eInventorySlot.Neck => "necklace",
				eInventorySlot.Waist => "belt",
				eInventorySlot.LeftBracer or eInventorySlot.RightBracer => "bracer",
				eInventorySlot.LeftRing or eInventorySlot.RightRing => "ring",
				eInventorySlot.Jewelry => "jewel",
				eInventorySlot.Mythical => "mythical item",
				_ => slot.ToString()
			};
		}

		private static void RemoveTownNpcTurnInItem(GamePlayer player, DbInventoryItem item)
		{
			if (item.Count > 1)
				player.Inventory.RemoveCountFromStack(item, 1);
			else
				player.Inventory.RemoveItem(item);
		}

		private static void AwardTownNpcCraftPoints(GamePlayer player, IReadOnlyList<eCraftingSkill> skills, int count)
		{
			if (skills == null || skills.Count == 0 || count <= 0)
				return;

			foreach (eCraftingSkill skill in skills)
			{
				if (skill == eCraftingSkill.NoCrafting || skill == eCraftingSkill.BasicCrafting)
					continue;

				player.GainCraftingSkill(skill, count);
			}

			player.Out.SendUpdateCraftingSkills();
		}

		private void SendTownNpcCraftRewardText(GamePlayer player, DbInventoryItem item, long rewardMoney, int craftPointReward, IReadOnlyList<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds)
		{
			string nextNeedText = GetTownNpcNextCraftNeedText(player, equipmentNeeds);
			string moneyText = Money.GetString(rewardMoney);
			string craftPointText = craftPointReward == 1 ? "1 craft point" : $"{craftPointReward} craft points";

			ClearChat(player);
			SayTo(player, $"Thank you, {player.Name}. This {item.Name} is perfect. Here is {moneyText} for the materials, and {craftPointText} for the work. I will put it on now. {nextNeedText}", false);
		}

		private string GetTownNpcNextCraftNeedText(GamePlayer player, IReadOnlyList<GuardSupplyService.GuardSupplyEquipmentNeed> equipmentNeeds)
		{
			List<GuardSupplyService.GuardCraftNeed> nextNeeds = GuardSupplyService.GetCraftNeedsForPlayer(player, GuardSupplyService.KeepCraftRequirement - 1, m_suppliedCraftedTownSlots, equipmentNeeds, 2);
			if (nextNeeds.Count == 0)
				return "That should do me for now.";

			string needText = string.Join(" or ", nextNeeds.Select(GuardSupplyService.GetCraftNeedDisplayName));
			return $"If you have time, I could still use {needText}.";
		}

		/// <summary>
		/// Format "say" message and send it to target in popup window
		/// </summary>
		/// <param name="target"></param>
		/// <param name="message"></param>
		public virtual void SayTo(GamePlayer target, string message, bool announce = true)
		{
			SayTo(target, eChatLoc.CL_PopupWindow, message, announce);
		}

		/// <summary>
		/// Format "say" message and send it to target
		/// </summary>
		/// <param name="target"></param>
		/// <param name="loc">chat location of the message</param>
		/// <param name="message"></param>
		public virtual void SayTo(GamePlayer target, eChatLoc loc, string message, bool announce = true)
		{
			if (target == null)
				return;

			TurnTo(target, 10000);
			string resultText = LanguageMgr.GetTranslation(target.Client.Account.Language, "GameNPC.SayTo.Says", GetName(0, true, target.Client.Account.Language, this), message);

			switch (loc)
			{
				case eChatLoc.CL_PopupWindow:
					target.Out.SendMessage(resultText, eChatType.CT_System, eChatLoc.CL_PopupWindow);
					if (announce)
					{
						Message.ChatToArea(this, LanguageMgr.GetTranslation(target.Client.Account.Language, "GameNPC.SayTo.SpeaksTo", GetName(0, true, target.Client.Account.Language, this), target.GetName(0, false)), eChatType.CT_System, WorldMgr.SAY_DISTANCE, target);
					}
					break;
				case eChatLoc.CL_ChatWindow:
					target.Out.SendMessage(resultText, eChatType.CT_Say, eChatLoc.CL_ChatWindow);
					break;
				case eChatLoc.CL_SystemWindow:
					target.Out.SendMessage(resultText, eChatType.CT_System, eChatLoc.CL_SystemWindow);
					break;
			}
		}
		#endregion

		#region Combat

		public override bool BenefitsFromRelics => Brain is ControlledMobBrain brain && brain.GetPlayerOwner() != null;

		/// <summary>
		/// The property that holds charmed tick if any
		/// </summary>
		public const string CHARMED_TICK_PROP = "CharmedTick";

		/// <summary>
		/// The duration of no exp after charmed, in game ticks
		/// </summary>
		public const int CHARMED_NOEXP_TIMEOUT = 60000;

		public virtual void StopAttack()
		{
			attackComponent.StopAttack();
		}

		/// <summary>
		/// Starts a melee attack on a target
		/// </summary>
		/// <param name="target">The object to attack</param>
		public virtual void StartAttack(GameObject target)
		{
			attackComponent.RequestStartAttack(target);
		}

		public void StartAttackWithMeleeWeapon(GameObject target)
		{
			eActiveWeaponSlot newSlot;
			DbInventoryItem rightHandWeapon = Inventory.GetItem(eInventorySlot.RightHandWeapon);
			DbInventoryItem twoHandWeapon = Inventory.GetItem(eInventorySlot.TwoHandWeapon);

			if (twoHandWeapon == null)
				newSlot = eActiveWeaponSlot.Standard;
			else if (rightHandWeapon == null)
				newSlot = eActiveWeaponSlot.TwoHanded;
			else
				newSlot = Util.Chance(50) ? eActiveWeaponSlot.TwoHanded : eActiveWeaponSlot.Standard;

			if (newSlot != ActiveWeaponSlot)
			{
				if (attackComponent.AttackState)
					attackComponent.StopAttack();

				SwitchWeapon(newSlot);
			}

			StartAttack(target);
		}

		public void StartAttackWithRangedWeapon(GameObject target)
		{
			if (ActiveWeaponSlot is not eActiveWeaponSlot.Distance)
			{
				if (attackComponent.AttackState)
					attackComponent.StopAttack();

				SwitchWeapon(eActiveWeaponSlot.Distance);
			}

			StartAttack(target);
		}

		public override int GetClassBaseWeaponSkill(DbInventoryItem weapon)
		{
			return 440;
		}

		public override double GetWeaponSkill(int weaponStat, int classBaseWeaponSkill)
		{
			double weaponSkill = Math.Max(1, (int) Level) * classBaseWeaponSkill * 0.005 * (1 + weaponStat * 0.005);
			return Math.Max(1, weaponSkill * GetModified(eProperty.WeaponSkill) * 0.01);
		}

		/// <summary>
		/// Gets/sets the object health
		/// </summary>
		public override int Health
		{
			get => base.Health;
			set
			{
				base.Health = value;

				// Slow NPCs down when they are hurt.
				if (CurrentSpeed > MaxSpeed)
					OnMaxSpeedChange();
			}
		}

		/// <summary>
		/// npcs can always have mana to cast
		/// </summary>
		public override int Mana => 5000;

		/// <summary>
		/// The Max Mana for this NPC
		/// </summary>
		public override int MaxMana => 1000;

		/// <summary>
		/// The Concentration for this NPC
		/// </summary>
		public override int Concentration => 500;

		public static bool IsProtectiveGuardian(GameLiving living)
		{
			return living is GameGuard or GameKeepGuard or BattleGuardianNPC
				|| (living is GameNPC npc && npc.Brain is GuardBrain or KeepGuardBrain);
		}

		/// <summary>
		/// True for any NPC whose damage must void kill rewards: guards, merchants, other mobs.
		/// Player pets normally get recorded as their owner, but a pet can still land here as itself
		/// (e.g. bonedancer minions while the owner chain is broken mid-release), so summoned pets and
		/// anything player-controlled count as player damage. So do mobs turned by speak-to-turn.
		/// </summary>
		public static bool IsNonPlayerDamageSource(GameLiving living)
		{
			if (IsProtectiveGuardian(living))
				return true;

			if (living is not GameNPC npc || npc is GameSummonedPet)
				return false;

			return npc.Brain switch
			{
				IControlledBrain => false,
				AttackOwnerBrain { m_sttCaster: GamePlayer } => false,
				_ => true
			};
		}

		public bool WasDamagedByGuardian
		{
			get
			{
				lock (XpGainersLock)
				{
					foreach (var pair in XPGainers)
					{
						if (IsNonPlayerDamageSource(pair.Key))
							return true;
					}
				}

				return false;
			}
		}

		/// <summary>
		/// Tests if this MOB should give XP and loot based on the XPGainers
		/// </summary>
		public virtual RewardEligibility RewardStatus
		{
			get
			{
				if (Brain is IControlledBrain)
					return RewardEligibility.DeniedInvalid;

				long charmedTick = TempProperties.GetProperty<long>(CHARMED_TICK_PROP);

				if (charmedTick != 0 && CurrentRegion.Time < charmedTick + CHARMED_NOEXP_TIMEOUT)
					return RewardEligibility.DeniedRecentlyCharmed;

				if (WasDamagedByGuardian)
					return RewardEligibility.DeniedGuardDamaged;

				return RewardEligibility.Eligible;
			}
		}

		public enum RewardEligibility
		{
			Eligible,
			DeniedInvalid,
			DeniedRecentlyCharmed,
			DeniedGuardDamaged
		}

		protected void ControlledNPC_Release()
		{
			(ControlledBrain as ControlledMobBrain)?.OnRelease();
		}

		public bool DeathRealmTaskCalculated
		{
			get;
			set;
		}

		/// <summary>
		/// Called when this living dies
		/// </summary>
		public override void ProcessDeath(GameObject killer, PerformanceMeasurer performanceMeasurer)
		{

			performanceMeasurer?.Start("Stage1");
			if (Brain is StandardMobBrain standardMobBrain)
				standardMobBrain.ClearTownInvasion(false);

			Brain?.KillFSM();
			FireAmbientSentence(eAmbientTrigger.dying, killer);

			if (ControlledBrain != null)
				ControlledNPC_Release();

			StopMoving();
			// Clearing the runtime waypoint also clears the Path object. Preserve the
			// database path ID so the same patrol can be loaded after respawn.
			string pathId = PathID;
			CurrentPathPoint = null;
			PathID = pathId;

			if (killer is GameNPC pet && pet.Brain is IControlledBrain petBrain)
				killer = petBrain.GetPlayerOwner();

			if (IsNamed)
			{
				List<GamePlayer> auditPlayers;
				lock (XpGainersLock)
				{
					auditPlayers = XPGainers.Keys.OfType<GamePlayer>().ToList();
				}

				if (killer is GamePlayer directKiller)
					auditPlayers.Add(directKiller);

				foreach (GamePlayer auditPlayer in auditPlayers.Distinct())
				{
					AuditLogService.Record(auditPlayer, AuditLogService.KilledNamed, new
					{
						player = AuditLogService.SnapshotPlayer(auditPlayer),
						named = new
						{
							internalId = InternalID,
							name = Name,
							level = Level,
							realm = Realm.ToString()
						},
						zone = CurrentZone == null ? null : (object)new
						{
							id = CurrentZone.ID,
							name = CurrentZone.Description,
							regionId = CurrentRegionID
						},
						position = new { x = X, y = Y, z = Z }
					});
				}
			}

			if (killer != null)
			{
				if (!WasDamagedByGuardian)
					ExplorationProgressService.RecordNamedKillForParticipants(this, killer);

				Message.SystemToArea(this, $"{GetName(0, true)} dies!", eChatType.CT_OthersDeath, killer);

				if (killer is GamePlayer player)
					player.Out.SendMessage($"{GetName(0, true)} dies!", eChatType.CT_OthersDeath, eChatLoc.CL_SystemWindow);

				// Deal out experience, realm points, loot... Based on server rules.
				performanceMeasurer?.Start("ServerRules.OnNpcKilled");
				GameServer.ServerRules.OnNpcKilled(this, killer, performanceMeasurer);
				performanceMeasurer?.End("ServerRules.OnNpcKilled");

				// Record mob death for analytics (non-blocking)
				if (Properties.MOB_DEATH_TRACKING_ENABLED && CurrentZone != null)
				{
					DOL.GS.Services.MobDeathTrackingService.RecordDeath(this, CurrentZone);
				}
			}

			Group?.RemoveMember(this);
			performanceMeasurer?.End("Stage1");
			performanceMeasurer?.Start("base.ProcessDeath (GameLiving)");

			base.ProcessDeath(killer, performanceMeasurer);
			performanceMeasurer?.End("base.ProcessDeath (GameLiving)");
			performanceMeasurer?.Start("Stage2");

			// Notify echo camp directly — no event handler overhead.
			// Must be called after base.ProcessDeath (which fires GameLivingEvent.Dying)
			// but before Delete() changes the object state.
			if (EchoCamp != null)
				EchoService.Instance.NotifyCampMobDying(this, killer);

			XpChargeService.Instance.NotifyMobDying(this);

			ClearXPGainers();
			LastKilledTime = TimeProvider.System.GetUtcNow().ToUnixTimeSeconds();

			// [BT] Monsters leave a body on the ground for players who have not discovered them in
			// their bestiary yet (spawned before this NPC leaves the world so clients see both models
			// fall together).
			m_monsterCorpse = MonsterCorpse.TrySpawnFor(this);

			// Delete() also releases the brain for permanent removals. A respawning NPC is the
			// same runtime object coming back, so preserve its own brain and let AddToWorld()
			// start it again. Controlled pets are not eligible for this preservation because
			// Delete() must release their owner relationship.
			if (RespawnInterval > 0 && m_ownBrain is not IControlledBrain)
				DeleteForRespawn();
			else
				Delete();
			TempProperties.RemoveAllProperties();
			StartRespawn();

			// [BT] Temporary debug
			if (log.IsDebugEnabled && (this is GameEpicNPC || IsNamed))
			{
				ECSGameTimer respawnTimer = m_respawnTimer;
				bool timerRunning = respawnTimer?.IsAlive == true;
				int interval = timerRunning ? respawnTimer.Interval : -1;
				log.Debug($"{Name} killed. Respawn timer running: {timerRunning} Interval: {interval}");
			}

			performanceMeasurer?.End("Stage2");
		}

		/// <summary>
		/// Stores the melee damage type of this NPC
		/// </summary>
		protected eDamageType m_meleeDamageType = eDamageType.Slash;

		/// <summary>
		/// Notifies the echo camp on every hit so contributors are tracked.
		/// Called for all damage paths — TakeDamage(AttackData) chains to this overload.
		/// </summary>
		public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
		{
			if (EchoCamp != null)
				EchoService.Instance.NotifyCampMobTakingDamage(this, source);
			base.TakeDamage(source, damageType, damageAmount, criticalAmount);
		}

		/// <summary>
		/// Gets or sets the melee damage type of this NPC
		/// </summary>
		public virtual eDamageType MeleeDamageType
		{
			get { return m_meleeDamageType; }
			set { m_meleeDamageType = value; }
		}

		/// <summary>
		/// Stores the NPC evade chance
		/// </summary>
		protected byte m_evadeChance;
		/// <summary>
		/// Stores the NPC block chance
		/// </summary>
		protected byte m_blockChance;
		/// <summary>
		/// Stores the NPC parry chance
		/// </summary>
		protected byte m_parryChance;
		/// <summary>
		/// Stores the NPC left hand swing chance
		/// </summary>
		protected byte m_leftHandSwingChance;

		/// <summary>
		/// Gets or sets the NPC evade chance
		/// </summary>
		public virtual byte EvadeChance
		{
			get { return m_evadeChance; }
			set { m_evadeChance = value; }
		}

		/// <summary>
		/// Gets or sets the NPC block chance
		/// </summary>
		public virtual byte BlockChance
		{
			get
			{
				//When npcs have two handed weapons, we don't want them to block
				if (ActiveWeaponSlot != eActiveWeaponSlot.Standard)
					return 0;

				return m_blockChance;
			}
			set
			{
				m_blockChance = value;
			}
		}

		/// <summary>
		/// Gets or sets the NPC parry chance
		/// </summary>
		public virtual byte ParryChance
		{
			get { return m_parryChance; }
			set { m_parryChance = value; }
		}

		/// <summary>
		/// Gets or sets the NPC left hand swing chance
		/// </summary>
		public byte LeftHandSwingChance
		{
			get { return m_leftHandSwingChance; }
			set { m_leftHandSwingChance = value; }
		}

		/// <summary>
		/// Checks whether Living has ability to use lefthanded weapons
		/// </summary>
		// Derived from LeftHandSwingChance; the old setter assigned to itself and overflowed the
		// stack on every GameNPC.Copy().
		public bool CanUseLefthandedWeapon => m_leftHandSwingChance > 0;

		public override void StartInterruptTimer(int duration, AttackData.eAttackType attackType, GameLiving attacker)
		{
			// Substantially increase the base interrupt duration to prevent NPCs from
			// being overly effective at resuming spell casting after an interruption.
			// It makes repositioning them easier without having to constantly attack them,
			// and makes interrupts more effective against FnFs for example.
			if (attacker != this && this is not NecromancerPet)
				duration += 2500;

			base.StartInterruptTimer(duration, attackType, attacker);
		}

		/// <summary>
		/// The time to wait before each mob respawn
		/// </summary>
		protected int m_respawnInterval = -1;
		/// <summary>
		/// A timer that will respawn this mob
		/// </summary>
		protected ECSGameTimer m_respawnTimer;
		/// <summary>
		/// The sync object for respawn timer modifications
		/// </summary>
		protected readonly Lock _respawnTimerLock = new();


		CacheValue<int> m_PlayersInRadiusCache = new CacheValue<int>();

        /// <summary>
        /// The Respawn Interval of this mob in milliseconds
        /// </summary>
        public virtual int RespawnInterval
		{
			get
			{
				if (CurrentZone == null) return 0;
				if (m_respawnInterval < 0) return m_respawnInterval;

				int nearbyPlayers = m_PlayersInRadiusCache.GetOrUpdate(() =>
				{
					if (this.CurrentZone.IsDungeon)
					{
						return this.CurrentZone.GetPlayersOfZone().Count;
					}
					return this.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE).Count;
				}, 30);


                int spawnSeconds = this.CurrentZone.IsDungeon ? 360 : 330;
				if (this.Level >= 62)
				{
					//higher level mobs, longer respawn
					spawnSeconds *= 2;
				}
				if (CurrentRegionID == OldThidranki.RegionId)
				{
					spawnSeconds *= 2;
				}
				spawnSeconds = spawnSeconds - (nearbyPlayers * 30);
				if (spawnSeconds < 180) spawnSeconds = 180;

				if (this.IsNamed)
				{
					return (spawnSeconds * 1000) * 2;
                }
				return spawnSeconds * 1000;

                /*
				if (m_respawnInterval > 0 || m_respawnInterval < 0)
					return m_respawnInterval;

				int minutes = Util.Random(ServerProperties.Properties.NPC_MIN_RESPAWN_INTERVAL, ServerProperties.Properties.NPC_MIN_RESPAWN_INTERVAL + 5);

				if (Name != Name.ToLower())
				{
					minutes += 5;
				}

				if (Level <= 65 && Realm == 0)
				{
					return minutes * 60000;
				}
				else if (Realm != 0)
				{
					// 5 to 10 minutes for realm npc's
					return Util.Random(5 * 60000, 10 * 60000);
				}
				else
				{
					int add = (Level - 65) + ServerProperties.Properties.NPC_MIN_RESPAWN_INTERVAL;
					return (minutes + add) * 60000;
				}*/
            }
			set
			{
				m_respawnInterval = value;
			}
		}

		/// <summary>
		/// True if NPC is alive, else false.
		/// </summary>
		public override bool IsAlive
		{
			get
			{
				bool alive = base.IsAlive;
				if (alive && IsRespawning)
					return false;
				return alive;
			}
		}

		/// <summary>
		/// True, if the mob is respawning, else false.
		/// </summary>
		public bool IsRespawning
		{
			get
			{
				if (m_respawnTimer == null)
					return false;
				return m_respawnTimer.IsAlive;
			}
		}

		/// <summary>
		/// Milliseconds remaining until the respawn timer fires, or -1 if no respawn timer is running.
		/// </summary>
		public int RespawnTimeRemaining
		{
			get
			{
				if (m_respawnTimer == null || !m_respawnTimer.IsAlive)
					return -1;
				return m_respawnTimer.TimeUntilElapsed;
			}
		}

		//RespawningEntity m_respawningEntity = null;
		/// <summary>
		/// Starts the Respawn Timer
		/// </summary>
		public virtual void StartRespawn()
		{
			if (IsAlive || RespawnInterval <= 0)
				return;

			lock (_respawnTimerLock)
			{
				if (m_respawnTimer == null)
				{
					m_respawnTimer = new ECSGameTimer(this) { RunsWhileOwnerDeleted = true };
					m_respawnTimer.Callback = new ECSGameTimer.ECSTimerCallback(RespawnTimerCallback);
				}

				m_respawnTimer.Start(RespawnInterval);
				/*
                m_respawningEntity = new RespawningEntity()
				{
					NPC = this,
					Timer = m_respawnTimer
				};

				ReaperService.AddRespawningEntity(m_respawningEntity);*/

            }
		}

		public void StartRespawn(int remainingMs)
		{
			if (remainingMs <= 0)
				return;

			lock (_respawnTimerLock)
			{
				if (m_respawnTimer == null)
				{
					m_respawnTimer = new ECSGameTimer(this) { RunsWhileOwnerDeleted = true };
					m_respawnTimer.Callback = new ECSGameTimer.ECSTimerCallback(RespawnTimerCallback);
				}
				else if (m_respawnTimer.IsAlive)
					return;

				m_respawnTimer.Start(remainingMs);
			}
		}

		/// <summary>
		/// Holds a freshly loaded NPC out of the world for whatever is left of the respawn timer it
		/// was killed on before the last shutdown. Must not touch LastKilledTime or Dirty, so that a
		/// reboot during the hold recomputes the remaining time from the original death.
		/// </summary>
		public void ResumePersistedRespawn()
		{
			long remainingMs = GetRemainingRespawnMs(LastKilledTime, RespawnInterval, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

			if (remainingMs <= 0)
				return;

			DeleteForRespawn();
			StartRespawn((int) remainingMs);
		}

		public static long GetRemainingRespawnMs(long lastKilledTimeSeconds, int respawnIntervalMs, long nowUnixMs)
		{
			if (lastKilledTimeSeconds <= 0 || respawnIntervalMs <= 0)
				return 0;

			long remainingMs = lastKilledTimeSeconds * 1000 + respawnIntervalMs - nowUnixMs;

			if (remainingMs <= 0)
				return 0;

			return Math.Min(remainingMs, respawnIntervalMs);
		}

		public void StopRespawnTimer()
		{
            lock (_respawnTimerLock)
            {
                if (m_respawnTimer != null)
                {
                    m_respawnTimer.Stop();
                    m_respawnTimer = null;
                }
            }

        }
		/// <summary>
		/// The callback that will respawn this mob
		/// </summary>
		/// <param name="respawnTimer">the timer calling this callback</param>
		/// <returns>the new interval</returns>
		public virtual int RespawnTimerCallback(ECSGameTimer respawnTimer)
		{
			lock (_respawnTimerLock)
			{
				if (m_respawnTimer != null)
				{
					m_respawnTimer.Stop();
					m_respawnTimer = null;
				}
			}
			/*
			if (m_respawningEntity != null)
			{
				ReaperService.RemoveRespawningEntity(m_respawningEntity);
			}*/

            if (IsAlive || ObjectState == eObjectState.Active)
				return 0;

			// [BT] Clear this monster's body before it stands up again.
			MonsterCorpse corpse = m_monsterCorpse;
			m_monsterCorpse = null;

			if (corpse?.ObjectState == eObjectState.Active)
				corpse.Delete();

			var savedEchoCamp = EchoCamp; // save before clearing — restore after AddToWorld if camp is still active
			EchoCamp = null;
			DeathRealmTaskCalculated = false;


            LoadTemplate(NPCTemplate);
			Health = MaxHealth;
			Mana = MaxMana;
			Endurance = MaxEndurance;
			m_x = m_spawnPoint.X;
			m_y = m_spawnPoint.Y;
			m_z = m_spawnPoint.Z;
			Heading = m_spawnHeading;
			SpawnTick = GameLoop.GameLoopTime;
			m_AoEDotDamageReceived = 0;

            // Set stealth back on respawn instead of when the NPC is dying to prevent the corpse from immediately disappearing.
            if (WasStealthed)
				Flags |= eFlags.STEALTH;

			AddToWorld();
			XpChargeService.Instance.NotifyMobRespawned(this);

			// Restore echo camp reference and re-apply all visual effects if the camp is still active.
			// LoadTemplate (called above) resets Size, Flags, and GuildName from the NPC template,
			// so we must re-apply the camp's modifications after AddToWorld.
			if (savedEchoCamp?.NPC?.ObjectState == GameObject.eObjectState.Active && savedEchoCamp.CanRespawnMemberAsEcho())
			{
				EchoCamp = savedEchoCamp;
				EchoService.Instance.ReapplyEffectsOnRespawn(this, savedEchoCamp);
			}

			return 0;
		}

		public override void OnAttackedByEnemy(AttackData ad)
		{
			Flags &= ~eFlags.STEALTH;

			if (Brain is StandardMobBrain standardMobBrain)
				standardMobBrain.OnAttackedByEnemy(ad);

			base.OnAttackedByEnemy(ad);
		}

		public virtual bool CanDropLoot => true;
		public virtual bool CanAwardKillExperience => true;

		public override long LastAttackTickPvE
		{
			set
			{
				base.LastAttackTickPvE = value;

				if (Brain is IControlledBrain controlledBrain)
					controlledBrain.Owner.LastAttackTickPvE = value;
			}
		}

		public override long LastAttackTickPvP
		{
			set
			{
				base.LastAttackTickPvP = value;

				if (Brain is IControlledBrain controlledBrain)
					controlledBrain.Owner.LastAttackTickPvP = value;
			}
		}

		public override long LastAttackedByEnemyTickPvE
		{
			set
			{
				base.LastAttackedByEnemyTickPvE = value;

				if (Brain is IControlledBrain controlledBrain)
					controlledBrain.Owner.LastAttackedByEnemyTickPvE = value;
			}
		}

		public override long LastAttackedByEnemyTickPvP
		{
			set
			{
				base.LastAttackedByEnemyTickPvP = value;

				if (Brain is IControlledBrain controlledBrain)
					controlledBrain.Owner.LastAttackedByEnemyTickPvP = value;
			}
		}

		#endregion

		#region Spell

		private List<Spell> m_spells = [];

		/// <summary>
		/// property of spell array of NPC
		/// </summary>
		public virtual List<Spell> Spells
		{
			get => m_spells;
			set
			{
				if (value == null || value.Count < 1)
				{
					m_spells.Clear();
					InstantHarmfulSpells = null;
					HarmfulSpells = null;
					InstantHealSpells = null;
					HealSpells = null;
					InstantMiscSpells = null;
					MiscSpells = null;
				}
				else
				{
					// Voluntary copy. This isn't ideal and needs to be changed eventually.
					m_spells = value.ToList();
					SortSpells();
				}
			}
		}

		public List<Spell> HarmfulSpells { get; set; }
		public List<Spell> InstantHarmfulSpells { get; set; }
		public List<Spell> HealSpells { get; set; }
		public List<Spell> InstantHealSpells { get; set; }
		public List<Spell> MiscSpells { get; set; }
		public List<Spell> InstantMiscSpells { get; set; }

		// These should only be used to check if the lists have something in them.
		public bool CanCastHarmfulSpells => HarmfulSpells != null && HarmfulSpells.Count > 0;
		public bool CanCastInstantHarmfulSpells => InstantHarmfulSpells != null && InstantHarmfulSpells.Count > 0;
		public bool CanCastHealSpells => HealSpells != null && HealSpells.Count > 0;
		public bool CanCastInstantHealSpells => InstantHealSpells != null && InstantHealSpells.Count > 0;
		public bool CanCastMiscSpells => MiscSpells != null && MiscSpells.Count > 0;
		public bool CanCastInstantMiscSpells => InstantMiscSpells != null && InstantMiscSpells.Count > 0;

		private long _nextInstantHarmfulSpell;
		public virtual bool IsInstantHarmfulSpellCastingLocked => !GameServiceUtils.ShouldTick(_nextInstantHarmfulSpell);

		public virtual void ApplyInstantHarmfulSpellDelay()
		{
			// Delay the next spell by 1~6 seconds (triangular distribution).
			_nextInstantHarmfulSpell = GameLoop.GameLoopTime + 1000 + Util.Random(2500) + Util.Random(2500);
		}

		/// <summary>
		/// Sort spells into specific lists
		/// </summary>
		public virtual void SortSpells()
		{
			if (Spells.Count < 1)
				return;

			// Clear the lists
			if (InstantHarmfulSpells != null)
				InstantHarmfulSpells.Clear();
			if (HarmfulSpells != null)
				HarmfulSpells.Clear();

			if (InstantHealSpells != null)
				InstantHealSpells.Clear();
			if (HealSpells != null)
				HealSpells.Clear();

			if (InstantMiscSpells != null)
				InstantMiscSpells.Clear();
			if (MiscSpells != null)
				MiscSpells.Clear();

			// Sort spells into lists
			foreach (Spell spell in m_spells)
			{
				if (spell == null)
					continue;

				if (spell.IsHarmful)
				{
					if (spell.IsInstantCast)
					{
						if (InstantHarmfulSpells == null)
							InstantHarmfulSpells = new List<Spell>(1);
						InstantHarmfulSpells.Add(spell);
					}
					else
					{
						if (HarmfulSpells == null)
							HarmfulSpells = new List<Spell>(1);
						HarmfulSpells.Add(spell);
					}
				}
				else if (spell.IsHealing)
				{
					if (spell.IsInstantCast)
					{
						if (InstantHealSpells == null)
							InstantHealSpells = new List<Spell>(1);
						InstantHealSpells.Add(spell);
					}
					else
					{
						if (HealSpells == null)
							HealSpells = new List<Spell>(1);
						HealSpells.Add(spell);
					}
				}
				else
				{
					if (spell.IsInstantCast)
					{
						if (InstantMiscSpells == null)
							InstantMiscSpells = new List<Spell>(1);
						InstantMiscSpells.Add(spell);
					}
					else
					{
						if (MiscSpells == null)
							MiscSpells = new List<Spell>(1);
						MiscSpells.Add(spell);
					}
				}
			}
		}

		public Spell GetScaledSpell(Spell spell)
		{
			spell.IsDynamic = true; // We don't know if another NPC will scale it. We have to assume that it will happen.

			if (spell == null || Level < 1)
				return spell;

			double scalingFactor = GetSpellScalingFactor();

			if (scalingFactor == 1.0)
				return spell;

			// Always copy the spell. We don't want to modify the real one.
			spell = spell.Copy();

			switch (spell.SpellType)
			{
				// Scale Damage.
				case eSpellType.DamageOverTime:
				case eSpellType.DamageShield:
				case eSpellType.DamageAdd:
				case eSpellType.ResistBasedDamageAdd:
				case eSpellType.DirectDamage:
				case eSpellType.Lifedrain:
				case eSpellType.DamageSpeedDecrease:
				case eSpellType.StyleBleeding:
				{
					spell.Damage = Math.Round(spell.Damage * scalingFactor, 2);
					break;
				}
				// Scale Value.
				case eSpellType.EnduranceRegenBuff:
				case eSpellType.Heal:
				case eSpellType.StormEnduDrain:
				case eSpellType.PowerRegenBuff:
				case eSpellType.PowerHealthEnduranceRegenBuff:
				case eSpellType.CombatSpeedBuff:
				case eSpellType.HasteBuff:
				case eSpellType.CelerityBuff:
				case eSpellType.CombatSpeedDebuff:
				case eSpellType.StyleCombatSpeedDebuff:
				case eSpellType.CombatHeal:
				case eSpellType.HealthRegenBuff:
				case eSpellType.HealOverTime:
				case eSpellType.ConstitutionBuff:
				case eSpellType.DexterityBuff:
				case eSpellType.StrengthBuff:
				case eSpellType.ConstitutionDebuff:
				case eSpellType.DexterityDebuff:
				case eSpellType.StrengthDebuff:
				case eSpellType.ArmorFactorDebuff:
				case eSpellType.BaseArmorFactorBuff:
				case eSpellType.SpecArmorFactorBuff:
				case eSpellType.PaladinArmorFactorBuff:
				case eSpellType.ArmorAbsorptionBuff:
				case eSpellType.ArmorAbsorptionDebuff:
				case eSpellType.DexterityQuicknessBuff:
				case eSpellType.StrengthConstitutionBuff:
				case eSpellType.DexterityQuicknessDebuff:
				case eSpellType.StrengthConstitutionDebuff:
				case eSpellType.Taunt:
				case eSpellType.SpeedDecrease:
				case eSpellType.SavageCombatSpeedBuff:
				{
					spell.Value = Math.Round(spell.Value * scalingFactor, 2);
					break;
				}
				// Scale Duration.
				case eSpellType.Disease:
				case eSpellType.Stun:
				case eSpellType.UnrresistableNonImunityStun:
				case eSpellType.Mesmerize:
				case eSpellType.StyleStun:
				case eSpellType.StyleSpeedDecrease:
				{
					spell.Duration = (int) Math.Ceiling(spell.Duration * scalingFactor);
					break;
				}
				// Scale Damage and Value.
				case eSpellType.DirectDamageWithDebuff:
				{
					// Patch 1.123: For Cabalist, Enchanter, and Spiritmaster pets
					// The debuff component of its nuke has been as follows:
					// For pet level 1-23, the debuff is now 10%.
					// For pet level 24-43, the debuff is now 20%.
					// For pet level 44-50, the debuff is now 30%.
					spell.Value = Math.Round(spell.Value * scalingFactor, 2);
					spell.Damage = Math.Round(spell.Damage * scalingFactor, 2);
					spell.Duration = (int) Math.Ceiling(spell.Duration * scalingFactor);
					break;
				}
				case eSpellType.OffensiveProc:
				case eSpellType.DefensiveProc:
				case eSpellType.StyleTaunt:
				case eSpellType.CurePoison:
				case eSpellType.CureDisease:
					return spell;
				default:
				{
					if (log.IsDebugEnabled)
						log.Debug($"Unhandled spell in {nameof(GetScaledSpell)}: {spell}");

					return spell;
				}
			}

			return spell;
		}

		public virtual double GetSpellScalingFactor()
		{
			return Level / 50.0;
		}

		/// <summary>
		/// Cast a spell, with optional LOS check
		/// </summary>
		public virtual bool CastSpell(Spell spell, SpellLine line, bool checkLos)
		{
			return base.CastSpell(spell, line, null, checkLos);
		}

		#endregion

		#region Styles

		/// <summary>
		/// Styles for this NPC
		/// </summary>
		private List<Style> m_styles = [];
		public List<Style> Styles
		{
			get => m_styles;
			set
			{
				m_styles = value;
				SortStyles();
			}
		}

		/// <summary>
		/// Chain styles for this NPC
		/// </summary>
		public List<Style> StylesChain { get; protected set; } = null;

		/// <summary>
		/// Defensive styles for this NPC
		/// </summary>
		public List<Style> StylesDefensive { get; protected set; } = null;

		/// <summary>
		/// Back positional styles for this NPC
		/// </summary>
		public List<Style> StylesBack { get; protected set; } = null;

		/// <summary>
		/// Side positional styles for this NPC
		/// </summary>
		public List<Style> StylesSide { get; protected set; } = null;

		/// <summary>
		/// Front positional styles for this NPC
		/// </summary>
		public List<Style> StylesFront { get; protected set; } = null;

		/// <summary>
		/// Anytime styles for this NPC
		/// </summary>
		public List<Style> StylesAnytime { get; protected set; } = null;

		/// <summary>
		/// Sorts styles by type for more efficient style selection later
		/// </summary>
		public virtual void SortStyles()
		{
			if (StylesChain != null)
				StylesChain.Clear();

			if (StylesDefensive != null)
				StylesDefensive.Clear();

			if (StylesBack != null)
				StylesBack.Clear();

			if (StylesSide != null)
				StylesSide.Clear();

			if (StylesFront != null)
				StylesFront.Clear();

			if (StylesAnytime != null)
				StylesAnytime.Clear();

			if (m_styles == null)
				return;

			foreach (Style s in m_styles.ToList())
			{
				if (s == null)
				{
					if (log.IsWarnEnabled)
					{
						String sError = $"GameNPC.SortStyles(): NULL style for NPC named {Name}";
						if (m_InternalID != null)
							sError += $", InternalID {this.m_InternalID}";
						if (m_npcTemplate != null)
							sError += $", NPCTemplateID {m_npcTemplate.TemplateId}";
						log.Warn(sError);
					}
					continue; // Keep sorting, as a later style may not be null
				}// if (s == null)

				switch (s.OpeningRequirementType)
				{
					case Style.eOpening.Defensive:
						if (StylesDefensive == null)
							StylesDefensive = new List<Style>(1);
						StylesDefensive.Add(s);
						break;
					case Style.eOpening.Positional:
						switch ((Style.eOpeningPosition)s.OpeningRequirementValue)
						{
							case Style.eOpeningPosition.Back:
								if (StylesBack == null)
									StylesBack = new List<Style>(1);
								StylesBack.Add(s);
								break;
							case Style.eOpeningPosition.Side:
								if (StylesSide == null)
									StylesSide = new List<Style>(1);
								StylesSide.Add(s);
								break;
							case Style.eOpeningPosition.Front:
								if (StylesFront == null)
									StylesFront = new List<Style>(1);
								StylesFront.Add(s);
								break;
							default:
								if (log.IsWarnEnabled)
									log.Warn($"GameNPC.SortStyles(): Invalid OpeningRequirementValue for positional style {s.Name }, ID {s.ID}, ClassId {s.ClassID}");

								break;
						}
						break;
					default:
						if (s.OpeningRequirementValue > 0)
						{
							if (StylesChain == null)
								StylesChain = new List<Style>(1);
							StylesChain.Add(s);
						}
						else
						{
							if (StylesAnytime == null)
								StylesAnytime = new List<Style>(1);
							StylesAnytime.Add(s);
						}
						break;
				}// switch (s.OpeningRequirementType)
			}// foreach
		}// SortStyles()

		/// <summary>
		/// Can we use this style without spamming a stun style?
		/// </summary>
		/// <param name="style">The style to check.</param>
		/// <returns>True if we should use the style, false if it would be spamming a stun effect.</returns>
		public bool CheckStyleStun(Style style)
		{
			if (TargetObject is GameLiving living && style.Procs.Count > 0)
			{
				foreach (StyleProcInfo t in style.Procs)
				{
					if (t.Spell.SpellType == eSpellType.StyleStun && living.HasEffect(t.Spell))
						return false;
				}
			}

			return true;
		}

		#endregion

		#region Notify

		/// <summary>
		/// Handle event notifications
		/// </summary>
		/// <param name="e">The event</param>
		/// <param name="sender">The sender</param>
		/// <param name="args">The arguements</param>
		public override void Notify(DOLEvent e, object sender, EventArgs args)
		{
			base.Notify(e, sender, args);
			ABrain brain = Brain;
			brain?.Notify(e, sender, args);
		}

		/// <summary>
		/// Handles all ambient messages triggered by a mob or NPC action
		/// </summary>
		/// <param name="trigger">The action triggering the message (e.g., aggroing, dying, roaming)</param>
		/// <param name="living">The entity triggering the action (e.g., a player)</param>
		public virtual void FireAmbientSentence(eAmbientTrigger trigger, GameObject living)
		{
			if (IsSilent || ambientTexts == null || ambientTexts.Count == 0)
				return;

			if (trigger is eAmbientTrigger.interact && living == null)
				return;

			string triggerName = trigger.ToString();
			List<DbMobXAmbientBehavior> candidates = null;

			foreach (var ambient in ambientTexts)
			{
				if (ambient.Trigger == triggerName)
				{
					candidates ??= new();
					candidates.Add(ambient);
				}
			}

			if (candidates == null || candidates.Count == 0)
				return;

			DbMobXAmbientBehavior chosen = candidates[Util.Random(candidates.Count - 1)];

			if (!Util.Chance(chosen.Chance))
				return;

			string controllerName = string.Empty;

			if (Brain is IControlledBrain controlledBrain)
				controllerName = controlledBrain.GetPlayerOwner()?.Name ?? string.Empty;

			GameObject effectiveTarget = TargetObject ?? living;
			StringBuilder sb = new(chosen.Text);

			sb.Replace("{sourcename}", Brain?.Body?.Name ?? string.Empty);
			sb.Replace("{targetname}", effectiveTarget?.Name ?? string.Empty);
			sb.Replace("{controller}", controllerName);

			if (effectiveTarget is GamePlayer player)
			{
				sb.Replace("{class}", player.CharacterClass.Name);
				sb.Replace("{race}", player.RaceName);
			}
			else if (effectiveTarget is GameNPC)
			{
				sb.Replace("{class}", "NPC");
				sb.Replace("{race}", "NPC");
			}

			string text = sb.ToString();

			if (chosen.Emote != 0)
				Emote((eEmote) chosen.Emote);

			switch (chosen.Voice)
			{
				case "b": // Broadcast
				{
					foreach (GamePlayer playerInRadius in GetPlayersInRadius(25000))
						playerInRadius.Out.SendMessage(text, eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);

					break;
				}
				case "y": // Yell
				{
					Yell(text);
					break;
				}
				case "s": // System message
				{
					Message.MessageToArea(Brain.Body, text, eChatType.CT_System, eChatLoc.CL_SystemWindow, 512);
					break;
				}
				case "c": // Custom Say
				{
					Message.MessageToArea(Brain.Body, text, eChatType.CT_Say, eChatLoc.CL_ChatWindow, 512);
					break;
				}
				case "p": // Popup to interactor
				{
					if (living is GamePlayer livingPlayer)
						livingPlayer.Out.SendMessage(text, eChatType.CT_System, eChatLoc.CL_PopupWindow);

					break;
				}
				default: // Standard Say
				{
					Say(text);
					break;
				}
			}
		}

		#endregion

		#region ControlledNPCs

		public override bool AddControlledBrain(IControlledBrain controlledBrain)
		{
			ControlledBrain = controlledBrain;
			return true;
		}

		public override bool RemoveControlledBrain(IControlledBrain controlledBrain)
		{
			if (ControlledBrain == controlledBrain)
			{
				InitControlledBrainArray(1);
				ControlledBrain = null;
				return true;
			}

			return false;
		}

		/// <summary>
		/// Gets the controlled object of this NPC
		/// </summary>
		public override IControlledBrain ControlledBrain
		{
			get
			{
				if (m_controlledBrain == null) return null;
				return m_controlledBrain[0];
			}
		}

		/// <summary>
		/// Gets the controlled array of this NPC
		/// </summary>
		public IControlledBrain[] ControlledNpcList
		{
			get { return m_controlledBrain; }
		}

		#endregion

		/// <summary>
		/// Whether this NPC is available to add on a fight.
		/// </summary>
		public virtual bool IsAvailableToJoinFight => !InCombat && Brain is not IControlledBrain && Brain is StandardMobBrain brain && !brain.HasAggro;

		/// <summary>
		/// Whether this NPC is aggressive.
		/// </summary>
		public virtual bool IsAggressive => Brain is IOldAggressiveBrain;

		/// <summary>
		/// Whether this NPC is a friend or not.
		/// </summary>
		/// <param name="npc">The NPC that is checked against.</param>
		/// <returns></returns>
		public virtual bool IsFriend(GameNPC npc)
		{
			if (Model == npc.Model) return true;

			if (Faction == null || npc.Faction == null)
				return false;

			return Faction.FriendFactions.Contains(npc.Faction);
		}

		/// <summary>
		/// Broadcast loot to the raid.
		/// </summary>
		/// <param name="dropMessages">List of drop messages to broadcast.</param>
		protected virtual void BroadcastLoot(ArrayList droplist)
		{
			if (droplist.Count > 0)
			{
				String lastloot;
				foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.INFO_DISTANCE))
				{
					lastloot = string.Empty;
					foreach (string str in droplist)
					{
						// Suppress identical messages (multiple item drops).
						if (str != lastloot)
						{
							player.Out.SendMessage(String.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.DropLoot.Drops",
								GetName(0, true, player.Client.Account.Language, this), str)), eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
							lastloot = str;
						}
					}
				}
			}
		}

		public override eGender Gender { get; set; }

		public new NpcCastingComponent castingComponent;
		public new NpcMovementComponent movementComponent;

		public GameNPC Copy()
		{
			return Copy(null);
		}

		/// <summary>
		/// Create a copy of the GameNPC
		/// </summary>
		/// <param name="copyTarget">A GameNPC to copy this GameNPC to (can be null)</param>
		/// <returns>The GameNPC this GameNPC was copied to</returns>
		public GameNPC Copy(GameNPC copyTarget)
		{
			if (copyTarget == null)
				copyTarget = new GameNPC();

			copyTarget.TranslationId = TranslationId;
			copyTarget.BlockChance = BlockChance;
			copyTarget.BodyType = BodyType;
			copyTarget.Charisma = Charisma;
			copyTarget.Constitution = Constitution;
			copyTarget.CurrentRegion = CurrentRegion;
			copyTarget.Dexterity = Dexterity;
			copyTarget.Empathy = Empathy;
			copyTarget.Endurance = Endurance;
			copyTarget.EquipmentTemplateID = EquipmentTemplateID;
			copyTarget.EvadeChance = EvadeChance;
			copyTarget.Faction = Faction;
			copyTarget.Flags = Flags;
			copyTarget.GuildName = GuildName;
			copyTarget.ExamineArticle = ExamineArticle;
			copyTarget.MessageArticle = MessageArticle;
			copyTarget.Heading = Heading;
			copyTarget.Intelligence = Intelligence;
			copyTarget.IsCloakHoodUp = IsCloakHoodUp;
			copyTarget.IsCloakInvisible = IsCloakInvisible;
			copyTarget.IsHelmInvisible = IsHelmInvisible;
			copyTarget.LeftHandSwingChance = LeftHandSwingChance;
			copyTarget.Level = Level;
			copyTarget.LoadedFromScript = LoadedFromScript;
			copyTarget.MaxSpeedBase = MaxSpeedBase;
			copyTarget.MeleeDamageType = MeleeDamageType;
			copyTarget.Model = Model;
			copyTarget.Name = Name;
			copyTarget.Suffix = Suffix;
			copyTarget.NPCTemplate = NPCTemplate;
			copyTarget.ParryChance = ParryChance;
			copyTarget.PathID = PathID;
			copyTarget.Quickness = Quickness;
			copyTarget.Piety = Piety;
			copyTarget.Race = Race;
			copyTarget.Realm = Realm;
			copyTarget.RespawnInterval = RespawnInterval;
			copyTarget.RoamingRange = RoamingRange;
			copyTarget.Size = Size;
			copyTarget.SaveInDB = SaveInDB;
			copyTarget.Strength = Strength;
			copyTarget.TetherRange = TetherRange;
			copyTarget.X = m_x;
			copyTarget.Y = m_y;
			copyTarget.Z = m_z;
			copyTarget.OwnerID = OwnerID;
			copyTarget.PackageID = PackageID;

			if (HasAbilities(out _))
			{
				foreach (Ability targetAbility in GetAbilities())
				{
					if (targetAbility != null)
						copyTarget.AddAbility(targetAbility);
				}
			}

			ABrain brain = null;
			foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
			{
				brain = (ABrain)assembly.CreateInstance(Brain.GetType().FullName, true);
				if (brain != null)
					break;
			}

			if (brain == null)
			{
				if (log.IsWarnEnabled)
					log.Warn("GameNPC.Copy():  Unable to create brain:  " + Brain.GetType().FullName + ", using StandardMobBrain.");

				brain = new StandardMobBrain();
			}

			StandardMobBrain newBrainSMB = brain as StandardMobBrain;
			StandardMobBrain thisBrainSMB = this.Brain as StandardMobBrain;

			if (newBrainSMB != null && thisBrainSMB != null)
			{
				newBrainSMB.AggroLevel = thisBrainSMB.AggroLevel;
				newBrainSMB.AggroRange = thisBrainSMB.AggroRange;
			}

			copyTarget.SetOwnBrain(brain);

			if (Inventory != null && Inventory.AllItems.Count > 0)
			{
				GameNpcInventoryTemplate inventoryTemplate = Inventory as GameNpcInventoryTemplate;

				if (inventoryTemplate != null)
					copyTarget.Inventory = inventoryTemplate.CloneTemplate();
			}

			if (Spells != null && Spells.Count > 0)
				copyTarget.Spells = new List<Spell>(Spells);

			if (Styles != null && Styles.Count > 0)
				copyTarget.Styles = new List<Style>(Styles);

			if (copyTarget.Inventory != null)
				copyTarget.SwitchWeapon(ActiveWeaponSlot);

			return copyTarget;
		}

		public GameNPC(ABrain defaultBrain) : base()
		{
			castingComponent ??= base.castingComponent as NpcCastingComponent;
			movementComponent ??= base.movementComponent as NpcMovementComponent;

			Level = 1;
			m_health = MaxHealth;
			Realm = 0;
			m_name = "new mob";
			m_model = 408;
			MaxSpeedBase = 200;
			GuildName = string.Empty;
			m_size = 50;
			m_flags = 0;
			RoamingRange = 0;
			OwnerID = string.Empty;
			m_spawnPoint = new Point3D();
			LinkedFactions = new ArrayList(1);

			if (m_ownBrain == null)
			{
				defaultBrain.Body = this;
				SetOwnBrain(defaultBrain);
			}
		}

		public GameNPC() : this(new StandardMobBrain()) { }

		public GameNPC(INpcTemplate template) : this()
		{
			if (template == null)
				return;

			if (template is NpcTemplate npcTemplate)
				npcTemplate.ReplaceMobValues = true;

			LoadTemplate(template);
		}

		public virtual bool CanAwardKillCredit => false;
		public virtual double CampBonus { get; set; } = 1;
		public override double MaxHealthScalingFactor =>
			(IsNamed ? 2 : base.MaxHealthScalingFactor) *
			(IsNamed && CurrentZone?.IsRvR == true ? 1.3 : 1.0) *
			RaidEncounterHealthScalingFactor * RelicMgr.GetGuardHealthMultiplier(this);
		protected double RaidEncounterHealthScalingFactor => Brain is StandardMobBrain brain && brain.RaidEncounter is { Active: true } raidEncounter && (raidEncounter.Owner == brain || brain.RaidEncounterScalesHealth) ? raidEncounter.HpMultiplier : 1.0;
		public double DamageFactor { get; set; } = 1;

		public override byte GetDisplayLevel(GamePlayer player)
        {
			if (player.Bolstered) //&& player.Level < player.LevelToUse)
			{
				int conLevel = GameObject.GetConLevel(player.LevelToUse, this.LevelToUse);
				// The client compares this mob's packet level with the player's displayed
				// level, while con is calculated from the temporary effective level.
				// Translate that con back into the level range the client is using.
				int playerDisplayLevel = player.GetDisplayLevel(player);
				double doo = CharacterConLevelGrid.GetLevelFromCharacterConLevel(playerDisplayLevel, conLevel);
                if (Name == "demoniac familiar" && Level == 15)
				{
				}

				//return (byte)(player.Level + doo);

                return (byte)doo;
				/*
				 * pre 2024
				 * 
				//Player lvltouse = 35, this level = 33
				//diff is 2
                int diff = (int)player.LevelToUse - (int)this.Level;
				return (byte)(player.Level - diff);*/
			}
            return base.GetDisplayLevel(player);
        }

        /// <summary>
        /// check if mob shows interact indicator for 
        /// DQ reward quest
        /// </summary>		
        public bool CanShowInteractIndicator(GamePlayer player)
        {
            if (global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.HasPendingNpcObjective(player, this))
                return true;

            // browse Quests. // patch 0031
            List<AbstractQuest> dqs = new List<AbstractQuest>(player.QuestList.Keys);

            foreach (AbstractQuest q in dqs)
            {
                PlayerRewardQuestProgress dqrQuest = null;
                if (q is PlayerRewardQuestProgress)
                {
                    dqrQuest = (PlayerRewardQuestProgress)q;

                    if (dqrQuest != null && dqrQuest.CurrentGoal != null && dqrQuest.CurrentGoal.ShowQuestInteractIcon(this, player))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

		bool searchedForLocalTown = false;
		NPCArea_TownInfluence m_NPCArea_TownInfluence = null;

        public NPCArea_TownInfluence LocalTownController
		{
			get
			{
				if (m_NPCArea_TownInfluence == null && !searchedForLocalTown)
				{
					m_NPCArea_TownInfluence = QuestGenTimer.FindTownInfluenceController(this.CurrentRegionID, this.X, this.Y, this.Z);
                }
				return m_NPCArea_TownInfluence;

            }
			set
			{
				m_NPCArea_TownInfluence = value;
			}
		} 
        
        public virtual bool ExplorationChestEnabled { get; set; }

        /// <summary>
        /// Gets or sets the exploration chest tag for this NPC
        /// </summary>
        public virtual string ExplorationChestTag { get; set; } = string.Empty;

		/// <summary>
		/// Key/value tags assigned to this NPC from entitytag_npc.
		/// </summary>
		public virtual List<NPCEntityTag> Tags { get; protected set; } = [];

        /// <summary>
        /// Determines if this NPC should spawn exploration chests when killed
        /// </summary>
        public virtual bool ShouldSpawnExplorationChest
        {
            get
            {
				// Script-created NPCs include temporary encounter adds. Their generated names can
				// make them look named, but they are not independent chest-worthy encounters.
				if (LoadedFromScript)
					return false;

				if (IsNamed) return true;

                // Manually enabled NPCs
                if (ExplorationChestEnabled)
                    return true;

                // NPCs with exploration tags
                if (!string.IsNullOrEmpty(ExplorationChestTag))
                    return true;
                /*

                // Named mobs in dungeons automatically get exploration chests
                if (IsNamed && CurrentZone.ZoneRegion.IsDungeon)
                    return true;
            
                // Manually enabled NPCs
                if (ExplorationChestEnabled)
                    return true;
            
                // NPCs with exploration tags
                if (!string.IsNullOrEmpty(ExplorationChestTag))
                    return true;*/

                return false;
            }
        }

		public bool Dirty
		{
			get;
			set;
		}

		long m_LastKilledTime = 0;

        public long LastKilledTime
		{
			get
			{
				return m_LastKilledTime;
			}
			set
			{
				m_LastKilledTime = value;
				Dirty = true;
            }
		}

		//[bt]
        public EchoCamp EchoCamp { get; set; }

		//[bt]
        public override short MaxSpeedBase
		{
			get
			{
				if (EchoCamp != null) return (short)(base.MaxSpeedBase * 1.2);
                return base.MaxSpeedBase;
			}
			set
			{
				base.MaxSpeedBase = value;
			}
		}

        //[bt]
        private readonly ConcurrentDictionary<RewardQuestTemplate, byte> _questTemplatesTargetingNpc = new();

        /// <summary>
        /// Shared quest templates whose objectives target this NPC. This is world
        /// metadata, not a collection of quests currently held by players.
        /// Player-owned quest instances are rejected so this index cannot retain
        /// players after logout.
        /// </summary>
        /// <remarks>
        /// A live view rather than <c>ConcurrentDictionary.Keys</c>, which takes every bucket lock and copies the keys
        /// on each call: this is read for every kill and every bot hunt step. Check <see cref="QuestTemplateTargets.IsEmpty"/>
        /// rather than <c>Count</c>, which also takes every lock.
        /// </remarks>
        public QuestTemplateTargets QuestTemplatesTargetingNpc => new(_questTemplatesTargetingNpc);

        public readonly struct QuestTemplateTargets : IEnumerable<RewardQuestTemplate>
        {
            private readonly ConcurrentDictionary<RewardQuestTemplate, byte> _targets;

            internal QuestTemplateTargets(ConcurrentDictionary<RewardQuestTemplate, byte> targets)
            {
                _targets = targets;
            }

            public bool IsEmpty => _targets.IsEmpty;

            public int Count => _targets.Count;

            public bool Contains(RewardQuestTemplate questTemplate) => questTemplate != null && _targets.ContainsKey(questTemplate);

            public IEnumerator<RewardQuestTemplate> GetEnumerator()
            {
                if (_targets.IsEmpty)
                    yield break;

                foreach (KeyValuePair<RewardQuestTemplate, byte> target in _targets)
                    yield return target.Key;
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        public bool AddQuestTemplateTarget(RewardQuestTemplate questTemplate)
        {
            ArgumentNullException.ThrowIfNull(questTemplate);
            return _questTemplatesTargetingNpc.TryAdd(questTemplate, 0);
        }

        public bool HasQuestTemplateTarget(RewardQuestTemplate questTemplate) =>
            questTemplate != null && _questTemplatesTargetingNpc.ContainsKey(questTemplate);

        public bool RemoveQuestTemplateTarget(RewardQuestTemplate questTemplate) =>
            questTemplate != null && _questTemplatesTargetingNpc.TryRemove(questTemplate, out _);
    }
}
