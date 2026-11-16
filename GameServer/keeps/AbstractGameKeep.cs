using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;

namespace DOL.GS.Keeps
{
	/// <summary>
	/// AbstractGameKeep is the keep or a tower in game in RVR
	/// </summary>
	public abstract class AbstractGameKeep : IGameKeep
	{
		/// <summary>
		/// Defines a logger for this class.
		/// </summary>
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		public bool HasCommander = false;
		public bool HasHastener = false;
		public bool HasLord = false;

		/// <summary>
		/// Height of the keep
		/// </summary>
		public virtual int Height
		{
			get
			{
				return GameServer.KeepManager.GetHeightFromLevel(this.Level);
			}
		}

		public FrontiersPortalStone TeleportStone;
		/// <summary>
		/// The keep's single relic pad.  Keep pads are loaded from KeepPosition rows;
		/// temple pads are separate world objects and are not stored here.
		/// </summary>
		public DOL.GS.GameRelicPad RelicPad;
		public KeepArea Area;
		private bool _pendingRelicDoorReset;

		/// <summary>
		/// The time interval in milliseconds that defines how
		/// often guild bounty points should be removed
		/// </summary>
		protected readonly int CLAIM_CALLBACK_INTERVAL = 60 * 60 * 1000;
		protected const int KEEP_DOWNGRADE_SPEED_MULTIPLIER = 4;

		/// <summary>
		/// Timer to remove guild bounty points for claimed keep upkeep
		/// </summary>
		protected ECSGameTimer m_claimTimer;

		/// <summary>
		/// Timerto upgrade the keep level
		/// </summary>
		protected ECSGameTimer m_changeLevelTimer;

		protected long m_lastAttackedByEnemyTick = 0;
		private readonly KeepCombatDamageWindow _combatDamageWindow = new();
		private ECSGameTimer _mapMarkerCombatClearTimer;
		private int _combatGuardKills = 0;

		private const int SIEGE_GUARD_KILL_THRESHOLD = 5;
		/// <summary>How healthy a keep's structures must stay for a siege not to count against it.</summary>
		private const int SIEGE_STRUCTURE_HEALTH_PERCENT = 90;
		/// <summary>Minimum structure health required before a keep level can change.</summary>
		private const int LEVEL_CHANGE_STRUCTURE_HEALTH_PERCENT = 75;

		public long LastAttackedByEnemyTick
		{
			get { return m_lastAttackedByEnemyTick; }
			set
			{
				bool wasInCombat = InCombat;

				// if we aren't currently in combat then treat this attack as the beginning of combat
				if (!wasInCombat)
				{
					_combatGuardKills = 0;
					bool underAttack = false;
					foreach (GameKeepDoor door in this.Doors.Values)
					{
						if (door.State == eDoorState.Open)
						{
							underAttack = true;
							break;
						}
					}

					if (!underAttack || StartCombatTick == 0)
						StartCombatTick = value;
				}

				m_lastAttackedByEnemyTick = value;
				HandleMapMarkerCombatStateChange(wasInCombat);

				if (!wasInCombat && InCombat)
					SiegeAwardService.OnCombatStarted(this);
			}
		}

		public bool RecordCombatDamage(GameObject target, int damageAmount, int criticalAmount)
		{
			if (target == null)
				return false;

			int totalDamage = Math.Max(0, damageAmount) + Math.Max(0, criticalAmount);
			long currentTick = CurrentRegion?.Time ?? target.CurrentRegion?.Time ?? 0;
			bool thresholdMet = _combatDamageWindow.AddDamage(
				target,
				target.MaxHealth,
				totalDamage,
				currentTick,
				ServerProperties.Properties.KEEP_COMBAT_DAMAGE_THRESHOLD_PERCENT,
				ServerProperties.Properties.KEEP_COMBAT_DAMAGE_WINDOW_MINUTES);

			if (thresholdMet)
				LastAttackedByEnemyTick = currentTick;

			return thresholdMet;
		}

		private void HandleMapMarkerCombatStateChange(bool wasInCombat)
		{
			bool isInCombat = InCombat;
			if (isInCombat)
			{
				ScheduleMapMarkerCombatClearUpdate();
			}
			else
			{
				StopMapMarkerCombatClearUpdate();
			}

			if (wasInCombat != isInCombat)
			{
				BTUIMapMarkerService.SendKeepMapMarkerUpdate(this);
				SendWarmapUpdateToPlayers();
			}
		}

		private static void SendWarmapUpdateToPlayers()
		{
			// The keep list depends only on the map page, and building it walks every keep: once per page, not
			// per player. Bots have no client to draw a warmap. Both together held a tick for 116 ms with 19,000
			// players online.
			Dictionary<int, ICollection<IGameKeep>> keepsByPage = new();
			foreach (GamePlayer player in ClientService.Instance.GetPlayers())
			{
				if (player.Client is Commands.FakeClient)
					continue;

				if (!keepsByPage.TryGetValue(player.WarMapPage, out ICollection<IGameKeep> keeps))
					keepsByPage[player.WarMapPage] = keeps = GameServer.KeepManager.GetKeepsByRealmMap(player.WarMapPage);
				player.Out.SendWarmapUpdate(keeps);
			}
		}

		private void ScheduleMapMarkerCombatClearUpdate()
		{
			if (_mapMarkerCombatClearTimer == null)
			{
				_mapMarkerCombatClearTimer = new ECSGameTimer(new GameNPC(), MapMarkerCombatClearTimerCallback);
			}

			_mapMarkerCombatClearTimer.Start(GetMapMarkerCombatClearDelay());
		}

		private void StopMapMarkerCombatClearUpdate()
		{
			if (_mapMarkerCombatClearTimer == null)
				return;

			_mapMarkerCombatClearTimer.Stop();
			_mapMarkerCombatClearTimer = null;
		}

		private int MapMarkerCombatClearTimerCallback(ECSGameTimer timer)
		{
			if (InCombat)
			{
				return GetMapMarkerCombatClearDelay();
			}

			BTUIMapMarkerService.SendKeepMapMarkerUpdate(this);
			SendWarmapUpdateToPlayers();
			_mapMarkerCombatClearTimer = null;

			// Combat lapsed with the keep still ours. Reset stops this timer before a capture can
			// reach here, so this is only ever a siege that was turned away.
			GameEventMgr.Notify(KeepEvent.KeepDefended, new KeepEventArgs(this));

			return 0;
		}

		private static int GetMapMarkerCombatClearDelay()
		{
			return Math.Max(1000, (ServerProperties.Properties.KEEP_COMBAT_TIMEOUT_MINUTES * 60 * 1000) + 1000);
		}

		protected long m_startCombatTick = 0;
		public long StartCombatTick
		{
			get { return m_startCombatTick; }
			set { m_startCombatTick = value; }
		}

		public bool InCombat
		{
			get
			{
				if (m_lastAttackedByEnemyTick == 0)
					return false;
				return CurrentRegion.Time - m_lastAttackedByEnemyTick < (ServerProperties.Properties.KEEP_COMBAT_TIMEOUT_MINUTES * 60 * 1000);
			}
		}

		public void OnGuardKilled()
		{
			_combatGuardKills++;
		}

		public bool IsUnderSiege
		{
			get
			{
				if (InCombat)
					return true;

				if (_combatGuardKills >= SIEGE_GUARD_KILL_THRESHOLD)
					return true;

				foreach (GameKeepComponent component in this.KeepComponents)
				{
					if (component.MaxHealth <= 0)
						continue;

					if (component.Health * 100 < component.MaxHealth * SIEGE_STRUCTURE_HEALTH_PERCENT)
						return true;
				}

				foreach (GameKeepDoor door in this.Doors.Values)
				{
					if (!door.IsAttackableDoor || door.MaxHealth <= 0)
						continue;

					if (door.Health * 100 < door.MaxHealth * SIEGE_STRUCTURE_HEALTH_PERCENT)
						return true;
				}

				return false;
			}
		}

		public virtual bool IsPortalKeep
		{
			get
			{
				return ((this is GameKeepTower && this.KeepComponents.Count > 1) || this.BaseLevel >= 100);
			}
		}

		/// <summary>
		/// The Keep Type
		/// This enum holds type of keep related to shape - Repurposed this due to game changes that eliminated melee/magic... keep types
		/// </summary>
		public enum eKeepType : byte
		{
			/*
				update keep set keeptype = 0 where keeptype = 1;
				update keep set keeptype = 1 where name = 'Dun Crauchon' or name = 'Bledmeer Faste' or name = 'Caer Benowyc';
				update keep set keeptype = 2 where name = 'Dun Crimthain' or name = 'Nottmoor Faste' or name = 'Caer Berkstead';
				update keep set keeptype = 3 where name = 'Dun Bolg' or name = 'Hlidskialf Faste' or name = 'Caer Erasleigh';
				update keep set keeptype = 4 where name = 'Dun nGed' or name = 'Glenlock Faste' or name = 'Caer Boldiam';
				update keep set keeptype = 5 where name = 'Dun Da Behnn' or name = 'Blendrake Faste' or name = 'Caer Sursbrooke';
				update keep set keeptype = 6 where name = 'Dun Scathaig' or name = 'Fensalir Faste' or name = 'Caer Renaris';
				update keep set keeptype = 7 where name = 'Dun Ailinne' or name = 'Arvakr Faste' or name = 'Caer Hurbury';
			*/
			Any = 0,
			Crauchon_Bledmeer_Benowyc = 1,
			Crimthain_Nottmoor_Berkstead = 2,
			Bolg_Hlidskialf_Erasleigh = 3,
			nGed_Glenlock_Boldiam = 4,
			DaBehnn_Blendrake_Sursbrooke = 5,
			Ailinne_Fensalir_Renaris = 6,
			Scathaig_Arvakr_Hurbury = 7,
		}

		#region Properties
		public List<GameKeepComponent> KeepComponents { get; set; } = new List<GameKeepComponent>();

		/// <summary>
		/// Keep components ( wall, tower, gate,...)
		/// </summary>
		public List<IGameKeepComponent> SentKeepComponents
		{
			get
			{
				List<IGameKeepComponent> ret = new List<IGameKeepComponent>();
				foreach (GameKeepComponent comp in KeepComponents)
					ret.Add(comp);

				return ret;
			}
			set
			{
				List<GameKeepComponent> newList = new List<GameKeepComponent>();
				foreach (IGameKeepComponent comp in value)
					newList.Add((GameKeepComponent)comp);
				KeepComponents = newList;
			}
		}

		public Dictionary<string, GameKeepDoor> Doors { get; set; } = new Dictionary<string, GameKeepDoor>();

		public DbKeep DBKeep { get; set; }

		public Dictionary<string, GameKeepGuard> Guards { get; } = new Dictionary<string, GameKeepGuard>();

		public Dictionary<string, GameKeepBanner> Banners { get; set; } = new Dictionary<string, GameKeepBanner>();

		public Dictionary<string, Patrol> Patrols { get; set; } = new Dictionary<string, Patrol>();

		public Region CurrentRegion { get; set; }

		public Zone CurrentZone
		{
			get
			{
				if (CurrentRegion != null)
				{
					return CurrentRegion.GetZone(X, Y);
				}
				return null;
			}
		}

		/// <summary>
		/// The guild which has claimed the keep
		/// </summary>
		public Guild Guild { get; set; } = null;

		/// <summary>
		/// Difficulty level of keep for each realm
		/// the keep is more difficult the guild which have claimed gain more bonus
		/// </summary>
		protected int[] m_difficultyLevel = new int[3];

		/// <summary>
		/// Difficulty level of keep for each realm
		/// the keep is more difficult the guild which have claimed gain more bonus
		/// </summary>
		public int DifficultyLevel
		{
			get
			{
				return m_difficultyLevel[(int)Realm - 1];
			}
		}

		/// <summary>
		/// The target level for upgrading or downgrading
		/// </summary>
		public byte TargetLevel
		{
			get { return DBKeep.TargetLevel; }
			private set { DBKeep.TargetLevel = value; }
		}

		public virtual int RealmPointsValue()
		{
			return GameServer.ServerRules.GetRealmPointsForKeep(this);
		}

		public virtual int BountyPointsValue()
		{
			return GameServer.ServerRules.GetBountyPointsForKeep(this);
		}

		public virtual long ExperiencePointsValue()
		{
			return GameServer.ServerRules.GetExperienceForKeep(this);
		}

		public virtual double ExceedXPCapAmount()
		{
			return GameServer.ServerRules.GetExperienceCapForKeep(this);
		}

		public virtual long MoneyValue()
		{
			return GameServer.ServerRules.GetMoneyValueForKeep(this);
		}


		/// <summary>
		/// Respawn time for the lord of this keep (milliseconds)
		/// </summary>
		public virtual int LordRespawnTime
		{
			get
            {
				if (this.Realm == eRealm.None && (GameServer.Instance.Configuration.ServerType == EGameServerType.GST_PvE ||
					GameServer.Instance.Configuration.ServerType == EGameServerType.GST_PvP))
				{
					// In PvE & PvP servers, lords are really just mobs farmed for seals.
					int iVariance = 1000 * Math.Abs(ServerProperties.Properties.GUARD_RESPAWN_VARIANCE);
					int iRespawn = 60 * ((Math.Abs(ServerProperties.Properties.GUARD_RESPAWN) * 1000) +
						(Util.Random(-iVariance, iVariance)));

					return (iRespawn > 1000) ? iRespawn : 1000; // Make sure we don't end up with an impossibly low respawn interval.
				}
				return 1000;
            }
		}


		#region DBKeep Properties
		/// <summary>
		/// The Keep ID linked to the DBKeep
		/// </summary>
		public ushort KeepID
		{
			get	{ return (ushort)DBKeep.KeepID; }
			set
			{
				SendRemoveKeep();
				DBKeep.KeepID = (ushort)value;
				SendKeepInfo();
			}
		}

		/// <summary>
		/// The Keep Level linked to the DBKeep (0 - 10)
		/// Relic keeps are always level 10
		/// </summary>
		public byte Level
		{
			get	{ return IsRelic ? (byte)8 : DBKeep.Level; }
			set
			{
				// Relic keeps cannot have their level changed - they are always level 8
				if (!IsRelic)
					DBKeep.Level = value;
			}
		}

		protected byte m_baseLevel = 0;

		/// <summary>
		/// The Base Keep Level, typically 50 or the BG cap level
		/// </summary>
		public byte BaseLevel
		{
			get
            {
                if (IsRelic) return 60;
				if (m_baseLevel == 0)
					m_baseLevel = DBKeep.BaseLevel;
				return m_baseLevel;
			}
			set
			{
				m_baseLevel = value;
			}
		}

		protected byte m_skinType = 0;
		public bool IsRelic
		{
			get
			{
				if (m_skinType == 0)
					m_skinType = DBKeep.SkinType;
				return m_skinType == 99;
			}
		}

		/// <summary>
		/// calculate the effective level from a keep level
		/// </summary>
		public byte EffectiveLevel(byte level)
		{
			return (byte)Math.Max(0, level - 1);
		}

		string m_name = string.Empty;

		/// <summary>
		/// The Keep Name linked to the DBKeep
		/// </summary>
		public virtual string Name
		{
			get	
			{
				if (DBKeep != null)
				{
					string name = DBKeep.Name;

					if (ServerProperties.Properties.ENABLE_DEBUG)
					{
						name += string.Format(" KID: {0}", KeepID);
					}

					m_name = name;
				}

				return m_name;
			}
			set	{ DBKeep.Name = value; }
		}

		/// <summary>
		/// The Keep Region ID linked to the DBKeep
		/// </summary>
		public ushort Region
		{
			get	{ return DBKeep.Region; }
			set	{ DBKeep.Region = value; }
		}

		/// <summary>
		/// The Keep X linked to the DBKeep
		/// </summary>
		public int X
		{
			get	{ return DBKeep.X; }
			set	{ DBKeep.X = value; }
		}

		/// <summary>
		/// The Keep Y linked to the DBKeep
		/// </summary>
		public int Y
		{
			get	{ return DBKeep.Y; }
			set	{ DBKeep.Y = value; }
		}

		/// <summary>
		/// The Keep Z linked to the DBKeep
		/// </summary>
		public int Z
		{
			get	{ return DBKeep.Z; }
			set	{ DBKeep.Z = value; }
		}

		/// <summary>
		/// The Keep Heading linked to the DBKeep
		/// </summary>
		public ushort Heading
		{
			get	{ return DBKeep.Heading; }
			set	{ DBKeep.Heading = value; }
		}

		/// <summary>
		/// The Keep Realm linked to the DBKeep
		/// </summary>
		public eRealm Realm
		{
			get	{ return (eRealm)DBKeep.Realm; }
			set
			{
				bool changed = DBKeep.Realm != (byte)value;
				DBKeep.Realm = (byte)value;

				if (changed)
					RealmOwnershipBonus.Invalidate();
			}
		}

		/// <summary>
		/// The Original Keep Realm linked to the DBKeep
		/// </summary>
		public eRealm OriginalRealm
		{
			get	{ return (eRealm)DBKeep.OriginalRealm; }
		}

		protected string m_InternalID;
		/// <summary>
		/// The Keep Internal ID
		/// </summary>
		public string InternalID
		{
			get { return m_InternalID; }
			set { m_InternalID = value; }
		}

		/// <summary>
		/// The Keep Type, related to shape for NF keeps, 0 for everything else
		/// </summary>
		public eKeepType KeepType
		{
			get	{ return (eKeepType)DBKeep.KeepType; }
			set
			{
				DBKeep.KeepType = (int)value;
			}
		}

		/// <summary>
		/// The time when this keep was last captured
		/// </summary>
		public DateTime CapturedTime
		{
			get { return DBKeep.CapturedTime; }
			set { DBKeep.CapturedTime = value; }
		}

		#endregion

		#endregion

		#region LOAD/UNLOAD

		/// <summary>
		/// load keep from Db object and load keep component and object of keep
		/// </summary>
		/// <param name="keep"></param>
		public virtual void Load(DbKeep keep)
		{
			CurrentRegion = WorldMgr.GetRegion((ushort)keep.Region);
			InitialiseTimers();
			LoadFromDatabase(keep);
			GameEventMgr.AddHandler(CurrentRegion, RegionEvent.PlayerEnter, new DOLEventHandler(SendKeepInit));
			KeepArea area = null;
			//see if any keep areas for this keep have already been added via DBArea
			foreach (AbstractArea a in CurrentRegion.GetAreasOfSpot(keep.X, keep.Y, keep.Z))
			{
				if (a is KeepArea && a.Description == keep.Name)
				{
					log.Debug("Found a DBArea entry for " + keep.Name + ", loading that instead of creating a new one.");
					area = a as KeepArea;
					area.Keep = this;
					break;
				}
			}

			if (area == null)
			{
				area = new KeepArea(this);
				area.CanBroadcast = true;
				CurrentRegion.AddArea(area);
			}
			area.Keep = this;
			this.Area = area;
		}

		/// <summary>
		/// Remove a keep from the database
		/// </summary>
		/// <param name="area"></param>
		public virtual void Remove(KeepArea area)
		{
			Dictionary<string, GameKeepGuard> guards = new Dictionary<string, GameKeepGuard>(Guards); // Use a shallow copy
			foreach (GameKeepGuard guard in guards.Values)
			{
				guard.Delete();
				guard.DeleteFromDatabase();
			}

			Dictionary<string, GameKeepBanner> banners = new Dictionary<string, GameKeepBanner>(Banners); // Use a shallow copy
			foreach (GameKeepBanner banner in banners.Values)
			{
				banner.Delete();
				banner.DeleteFromDatabase();
			}

			Dictionary<string, GameKeepDoor> doors = new Dictionary<string, GameKeepDoor>(Doors); // Use a shallow copy
			foreach (GameKeepDoor door in doors.Values)
			{
				door.Delete();
				GameDoor d = new GameDoor();
				d.CurrentRegionID = door.CurrentRegionID;
				d.DoorId = door.DoorId;
				d.Heading = door.Heading;
				d.Level = door.Level;
				d.Model = door.Model;
				d.Name = "door";
				d.Realm = door.Realm;
				d.State = eDoorState.Closed;
				d.X = door.X;
				d.Y = door.Y;
				d.Z = door.Z;
				DoorMgr.RegisterDoor(door);
				d.AddToWorld();
			}

			if (RelicPad != null)
			{
				RelicPad.Delete();
				RelicPad = null;
			}

			UnloadTimers();
			GameEventMgr.RemoveHandler(CurrentRegion, RegionEvent.PlayerEnter, new DOLEventHandler(SendKeepInit));
			if (area != null)
			{
				CurrentRegion.RemoveArea(area);
			}

			RemoveFromDatabase();
			GameServer.KeepManager.UnregisterKeep(KeepID);
		}

		/// <summary>
		/// load keep from DB
		/// </summary>
		/// <param name="keep"></param>
		public virtual void LoadFromDatabase(DataObject keep)
		{
			DBKeep = keep as DbKeep;
			InternalID = keep.ObjectId;
			m_difficultyLevel[0] = DBKeep.AlbionDifficultyLevel;
			m_difficultyLevel[1] = DBKeep.MidgardDifficultyLevel;
			m_difficultyLevel[2] = DBKeep.HiberniaDifficultyLevel;
			if (DBKeep.ClaimedGuildName != null && DBKeep.ClaimedGuildName != string.Empty)
			{
				Guild myguild = GuildMgr.GetGuildByName(DBKeep.ClaimedGuildName);
				if (myguild != null)
				{
					Guild = myguild;
					Guild.ClaimedKeeps.Add(this);
					StartDeductionTimer();
				}
			}
			if (Guild != null)
			{
				byte targetLevel = DBKeep.TargetLevel;
				if (targetLevel < 1 || targetLevel > ServerProperties.Properties.MAX_KEEP_LEVEL)
					targetLevel = (byte)ServerProperties.Properties.MAX_KEEP_LEVEL;

				if (Level != targetLevel || DBKeep.TargetLevel != targetLevel)
					StartChangeLevel(targetLevel);
			}
			else if (Level <= ServerProperties.Properties.MAX_KEEP_LEVEL && Level > ServerProperties.Properties.STARTING_KEEP_LEVEL && Guild == null)
				StartUnclaimedKeepDowngrade();
		}

		/// <summary>
		/// remove keep from DB
		/// </summary>
		public virtual void RemoveFromDatabase()
		{
			GameServer.Database.DeleteObject(DBKeep);
			log.Warn("Keep ID " + KeepID + " removed from database!");
		}

		/// <summary>
		/// save keep in DB
		/// </summary>
		public virtual void SaveIntoDatabase()
		{
			if (Guild != null)
				DBKeep.ClaimedGuildName = Guild.Name;
			else
				DBKeep.ClaimedGuildName = string.Empty;
			if(InternalID == null)
			{
				GameServer.Database.AddObject(DBKeep);
				InternalID = DBKeep.ObjectId;
			}
			else
				GameServer.Database.SaveObject(DBKeep);

			foreach (GameKeepComponent comp in this.KeepComponents)
				comp.SaveIntoDatabase();
		}


		#endregion

		#region Claim

		public virtual bool CheckForClaim(GamePlayer player)
		{
			// Relic keeps cannot be claimed
			if (IsRelic)
			{
				player.Out.SendMessage("Relic keeps cannot be claimed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			if (InCombat)
			{
				player.Out.SendMessage(Name + " is under attack and can't be claimed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				log.DebugFormat("KEEPWARNING: {0} attempted to claim {1} while in combat.", player.Name, Name);
				return false;
			}

			if(player.Realm != this.Realm)
			{
				player.Out.SendMessage("The keep is not owned by your realm.",eChatType.CT_System,eChatLoc.CL_SystemWindow);
				return false;
			}
			
			// Disabled check on DBKeep.BaseLevel to allow claiming of BG keeps
			if (this.DBKeep.BaseLevel != 50 && !ServerProperties.Properties.ALLOW_BG_CLAIM)
			{
			 	player.Out.SendMessage("This keep is not able to be claimed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			 	return false;
			}

			if (player.Guild == null)
			{
				player.Out.SendMessage("You must be in a guild to claim a keep.",eChatType.CT_System,eChatLoc.CL_SystemWindow);
				return false;
			}
			if (!player.Guild.HasRank(player, Guild.eRank.Claim))
			{
				player.Out.SendMessage("You do not have permission to claim for your guild.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}
			if (this.Guild != null)
			{
				player.Out.SendMessage("The keep is already claimed.",eChatType.CT_System,eChatLoc.CL_SystemWindow);
				return false;
			}
			switch (ServerProperties.Properties.GUILDS_CLAIM_LIMIT)
			{
				case 0:
					{
						player.Out.SendMessage("Keep claiming is disabled!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return false;
					}
				case 1:
					{
						if (player.Guild.ClaimedKeeps.Count == 1)
						{
							player.Out.SendMessage("Your guild already owns a keep.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return false;
						}
						break;
					}
				default:
					{
						if (player.Guild.ClaimedKeeps.Count >= ServerProperties.Properties.GUILDS_CLAIM_LIMIT)
						{
							player.Out.SendMessage("Your guild already owns the limit of keeps (" + ServerProperties.Properties.GUILDS_CLAIM_LIMIT + ")", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return false;
						}
						break;
					}
			}

			if (player.Group != null)
			{
				int count = 0;
				foreach (GamePlayer p in player.Group.GetPlayersInTheGroup())
				{
					// if (GameServer.KeepManager.GetKeepCloseToSpot(p.CurrentRegionID, p, 1000) == this)
					if (p.CurrentAreas.Contains(this.Area)) //Check if player is in keep area
						count++;
				}

				int needed = ServerProperties.Properties.CLAIM_NUM;
				if (this is GameKeepTower)
					needed = needed / 2;
				if (player.Client.Account.PrivLevel > 1)
					needed = 0;
				if (count < needed)
				{
					player.Out.SendMessage("Not enough group members are near the keep. You have " + count + "/" + needed + ".", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return false;
				}
			}
			return true;
		}

		/// <summary>
		/// claim the keep to a guild
		/// </summary>
		/// <param name="player">the player who have claim the keep</param>
		public virtual void Claim(GamePlayer player)
		{
			Guild = player.Guild;
			// A keep may be in the middle of its unclaimed decay cycle.  Claiming it
			// must preserve the live level instead of resetting it to the claimed
			// starting level; the claimed target logic below will continue from here.
			StopChangeLevelTimer();
			TargetLevel = 0;
			
			if (ServerProperties.Properties.GUILDS_CLAIM_LIMIT > 1)
				player.Guild.SendMessageToGuildMembers("Your guild has currently claimed " + player.Guild.ClaimedKeeps.Count + " keeps of a maximum of " + ServerProperties.Properties.GUILDS_CLAIM_LIMIT, eChatType.CT_Guild, eChatLoc.CL_ChatWindow);

			PlayerMgr.BroadcastClaim(this);

			foreach (GameKeepGuard guard in Guards.Values)
			{
				guard.ChangeGuild();
			}

			foreach (GameKeepBanner banner in Banners.Values)
			{
				banner.ChangeGuild();
			}

			// GameKeepDoor door = new GameKeepDoor();
    		this.SaveIntoDatabase();
            LoadFromDatabase(DBKeep);
            // door.BroadcastDoorStatus();
            StartDeductionTimer();
            GameEventMgr.Notify(KeepEvent.KeepClaimed, this, new KeepEventArgs(this));
		}

		/// <summary>
		/// Starts the deduction timer
		/// </summary>
		public void StartDeductionTimer()
		{
			m_claimTimer.Start(CLAIM_CALLBACK_INTERVAL);
		}

		/// <summary>
		/// Stops the deduction timer
		/// </summary>
		public void StopDeductionTimer()
		{
			m_claimTimer.Stop();
		}

		protected void InitialiseTimers()
		{
			m_claimTimer = new ECSGameTimer(new GameNPC());
			m_claimTimer.Callback = new ECSGameTimer.ECSTimerCallback(ClaimCallBack);
			m_claimTimer.Interval = CLAIM_CALLBACK_INTERVAL;

			m_changeLevelTimer = new ECSGameTimer(new GameNPC());
			m_changeLevelTimer.Callback = new ECSGameTimer.ECSTimerCallback(ChangeLevelTimerCallback);
		}

		protected void UnloadTimers()
		{
			m_claimTimer.Stop();
			m_claimTimer = null;

			m_changeLevelTimer.Stop();
			m_changeLevelTimer = null;
			StopMapMarkerCombatClearUpdate();
		}

		/// <summary>
		/// Callback method for the claim timer. It deducts guild bounty points for keep upkeep.
		/// </summary>
		/// <param name="timer"></param>
		/// <returns></returns>
		public int ClaimCallBack(ECSGameTimer timer)
		{
			if (Guild == null)
				return 0;

			long amount = Level * 50L;
			if (!Guild.RemoveBountyPoints(amount))
			{
				Release();
				return 0;
			}

			return timer.Interval;
		}

		public virtual int CalculRP()
		{
			return 0;
		}

		#endregion

		#region Release

		public virtual bool CheckForRelease(GamePlayer player)
		{
			if (InCombat && player.Client.Account.PrivLevel == 1)
			{
				player.Out.SendMessage(Name + " is under attack and can't be released.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				log.DebugFormat("KEEPWARNING: {0} attempted to release {1} while in combat.", player.Name, Name);
				return false;
			}

			return true;
		}

		/// <summary>
		/// released the keep of the guild
		/// </summary>
		public virtual void Release()
		{
			Guild.ClaimedKeeps.Remove(this);
			PlayerMgr.BroadcastRelease(this);
			Guild = null;
			FrontierResourceStore.SetReforgeAccess(this, ReforgeAccessLevel.Nobody);
			StopDeductionTimer();
			StopChangeLevelTimer();
			StartUnclaimedKeepDowngrade();

			foreach (GameKeepGuard guard in Guards.Values)
			{
				guard.ChangeGuild();
			}

			foreach (GameKeepBanner banner in Banners.Values)
			{
				banner.ChangeGuild();
			}

			this.SaveIntoDatabase();
		}
		#endregion

		#region Upgrade

		public static int GetUpgradeSupplyCost(int currentLevel)
		{
			return currentLevel * 100;
		}

		/// <summary>
		/// upgrade keep to a target level
		/// </summary>
		/// <param name="targetLevel">the target level</param>
		public virtual void ChangeLevel(byte targetLevel)
		{
			if (Region == OldThidranki.RegionId && targetLevel > 5)
				targetLevel = 5;
			DBKeep.LevelChangeDueAt = null;

			int previousHeight = Height;
			int previousLevel = Level;
			this.Level = targetLevel;
			int newHeight = Height;
			bool appearanceUpdated = PathfindingProvider.Instance.UpdateKeepAppearance(this);

			foreach (GameKeepComponent comp in this.KeepComponents)
			{
				comp.UpdateLevel();

				foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRegion(CurrentRegion))
					player.Out.SendKeepComponentDetailUpdate(comp);

				comp.FillPositions();
				if (appearanceUpdated)
					comp.ForceNearbyNpcReplots();
			}

			foreach (GameKeepGuard guard in this.Guards.Values)
			{
				SetGuardLevel(guard);
			}

			foreach (Patrol p in this.Patrols.Values)
			{
				p.ChangePatrolLevel();
			}

			foreach (GameKeepDoor door in this.Doors.Values)
			{
				door.UpdateLevel();
			}

			KeepGuildMgr.SendLevelChangeMessage(this);
			if (newHeight < previousHeight)
				ResetPlayersOfKeep();

			this.SaveIntoDatabase();
			SiegeAwardService.OnKeepLevelChanged(this, previousLevel, Level);
		}


		public virtual byte GetBaseLevel(GameKeepGuard guard)
		{
			if (guard.Component == null)
			{
				if (guard is GuardLord)
					return 75;
				else if (guard is GuardFighterRK)
					return 70;
				else
					return 65;
			}

			if (guard is GuardLord)
			{
				if (guard.Component.Keep is GameKeep)
					return (byte)(guard.Component.Keep.BaseLevel + ((guard.Component.Keep.BaseLevel / 10) + 1) * 2);
				else
					return (byte)(guard.Component.Keep.BaseLevel + 2); // flat increase for tower captains
			}

			// Relic Guards (GuardFighterRK) have higher base level than normal guards
			// This gives them a floor of ~61 at Keep Level 1 and cap of ~75 at Keep Level 10
			if (guard is GuardFighterRK)
			{
				if (guard.Component.Keep is GameKeep)
					return (byte)(guard.Component.Keep.BaseLevel + 9);
				else
					return (byte)(guard.Component.Keep.BaseLevel + 5); // tower relic guards
			}

			if (guard.Component.Keep is GameKeep)
				return (byte)(guard.Component.Keep.BaseLevel + 1);

			return guard.Component.Keep.BaseLevel;
		}


		public virtual void SetGuardLevel(GameKeepGuard guard)
		{
			if (guard is FrontierHastener)
			{
				guard.Level = 1;
			}
			else
			{
				int bonusLevel = 0;
				double multiplier = ServerProperties.Properties.KEEP_GUARD_LEVEL_MULTIPLIER;

				if (guard.Component != null)
				{
					// level is usually 4 unless upgraded, BaseLevel is usually 50
					bonusLevel = guard.Component.Keep.Level;

					if (guard.Component.Keep is GameKeepTower)
						multiplier = ServerProperties.Properties.TOWER_GUARD_LEVEL_MULTIPLIER;
				}

				guard.Level = (byte)(GetBaseLevel(guard) + (bonusLevel * multiplier));
				guard.Health = guard.MaxHealth;
			}

			guard.StartHealthRegeneration();
		}


		/// <summary>
		/// Start changing the keeps level to a target level
		/// </summary>
		/// <param name="targetLevel">The target level</param>
		public void StartChangeLevel(byte targetLevel)
		{
			StartChangeLevel(targetLevel, false);
		}

		private void StartChangeLevel(byte targetLevel, bool ignoreUpgradeTimerSetting)
		{
			if (Region == OldThidranki.RegionId && targetLevel > 5)
				targetLevel = 5;

			if (ServerProperties.Properties.ENABLE_KEEP_UPGRADE_TIMER || ignoreUpgradeTimerSetting)
			{
				bool targetChanged = TargetLevel != targetLevel;
				if (targetChanged)
					TargetLevel = targetLevel;
				if (this.Level == targetLevel)
				{
					StopChangeLevelTimer();
					GameServer.Database.SaveObject(DBKeep);
					if (this.Guild != null)
						KeepGuildMgr.SendChangeLevelCancelledMessage(this);
					return;
				}
				StartChangeLevelTimer(targetChanged);
				if (this.Guild != null)
					KeepGuildMgr.SendChangeLevelTimeMessage(this);
			}
		}

		/// <summary>
		/// Returns an unclaimed keep to its configured base level without immediately
		/// discarding levels earned by its former guild.
		/// </summary>
		private void StartUnclaimedKeepDowngrade()
		{
			byte startingLevel = (byte)ServerProperties.Properties.STARTING_KEEP_LEVEL;
			if (Level > startingLevel)
			{
				// Unclaimed decay is independent of the guild upgrade timer setting.
				StartChangeLevel(startingLevel, true);
				return;
			}

			TargetLevel = 0;
			DBKeep.LevelChangeDueAt = null;
			if (Level < startingLevel)
				ChangeLevel(startingLevel);
			else
				GameServer.Database.SaveObject(DBKeep);
		}

		/// <summary>
		/// Time remaining for the single level change
		/// </summary>
		public TimeSpan ChangeLevelTimeRemaining
		{
			get
			{
				int totalsec = m_changeLevelTimer.TimeUntilElapsed / 1000;
				int min = (totalsec/60)%60;
				int hours = (totalsec/3600)%24;
				return new TimeSpan(0, hours, min + 1, totalsec%60);
			}
		}

		/// <summary>
		/// Time remaining for total level change
		/// </summary>
		public TimeSpan TotalChangeLevelTimeRemaining
		{
			get
			{
				//TODO
				return new TimeSpan();
			}
		}

		/// <summary>
		/// Starts the Change Level Timer
		/// </summary>
		public void StartChangeLevelTimer(bool resetElapsed = false)
		{
			if (resetElapsed || !DBKeep.LevelChangeDueAt.HasValue)
			{
				int duration = CalculateTimeToChangeLevel();
				DBKeep.LevelChangeDueAt = DateTime.UtcNow.AddMilliseconds(duration);
				GameServer.Database.SaveObject(DBKeep);
			}

			long remainingMilliseconds = (long)Math.Ceiling((DBKeep.LevelChangeDueAt.Value - DateTime.UtcNow).TotalMilliseconds);
			int newinterval = remainingMilliseconds <= 0
				? 1
				: remainingMilliseconds >= int.MaxValue ? int.MaxValue : (int)remainingMilliseconds;

			m_changeLevelTimer.Stop();
			m_changeLevelTimer.Start(newinterval);
		}

		/// <summary>
		/// Stops the Change Level Timer
		/// </summary>
		public void StopChangeLevelTimer()
		{
			m_changeLevelTimer.Stop();
			m_changeLevelTimer.Interval = 1;
			DBKeep.LevelChangeDueAt = null;
		}

		/// <summary>
		/// Destroys the Change Level Timer
		/// </summary>
		public void DestroyChangeLevelTimer()
		{
			if (m_changeLevelTimer != null)
			{
				m_changeLevelTimer.Stop();
				m_changeLevelTimer = null;
			}
		}

		/// <summary>
		/// Change Level Timer Callback, this method handles the the action part of the change level timer
		/// </summary>
		/// <param name="timer"></param>
		/// <returns></returns>
		public int ChangeLevelTimerCallback(ECSGameTimer timer)
		{
			if (this is GameKeep or GameKeepTower)
			{
				foreach (GameKeepComponent component in this.KeepComponents)
				{
					/*
					 * A realm can claim a damaged keep or razed tower, and may even set it to
					 * raise or lower its level, but the level timer must wait until every
					 * structure is repaired to 75% before changing the level.
					 */
					if (component.HealthPercent < LEVEL_CHANGE_STRUCTURE_HEALTH_PERCENT)
						return 5 * 60 * 1000;
				}

				foreach (GameKeepDoor door in this.Doors.Values)
				{
					if (door.IsAttackableDoor && door.HealthPercent < LEVEL_CHANGE_STRUCTURE_HEALTH_PERCENT)
						return 5 * 60 * 1000;
				}
			}
			if (TargetLevel < 1)
			{
				TargetLevel = Guild != null
					? (byte)ServerProperties.Properties.MAX_KEEP_LEVEL
					: (byte)Math.Max(1, ServerProperties.Properties.STARTING_KEEP_LEVEL);
				GameServer.Database.SaveObject(DBKeep);
			}
			if (TargetLevel > Level)
				ChangeLevel((byte)(this.Level + 1));
			else if (TargetLevel < Level)
				ChangeLevel((byte)(this.Level - 1));

			if (this.Level != TargetLevel)
			{
				int nextInterval = CalculateTimeToChangeLevel();
				DBKeep.LevelChangeDueAt = DateTime.UtcNow.AddMilliseconds(nextInterval);
				GameServer.Database.SaveObject(DBKeep);
				return nextInterval;
			}
			else
			{
				if (Guild == null)
					TargetLevel = 0;
				DBKeep.LevelChangeDueAt = null;
				this.SaveIntoDatabase();
				return 0;
			}
		}

		/// <summary>
		/// calculate time to upgrade keep, in milliseconds
		/// </summary>
		/// <returns></returns>
		public virtual int CalculateTimeToUpgrade()
		{
			//todo : relik owner to modify formulat
			/*
			0 Relics owned - Upgrade time from level 5 to level 10 is 3.2 hours
			1 Relic owned - Upgrade time from level 5 to level 10 is 8 hours
			2 Relics owned - Upgrade time from level 5 to level 10 is 24 hours
			3 or 4 Relics owned - Upgrade time from level 5 to level 10 remains unchanged (32 hours)
			5 Relics owned - Upgrade time from level 5 to level 10 is 48 hours
			6 Relics owned - Upgrade time from level 5 to level 10 is 64 hours
			*/
			return 0;
		}

		/// <summary>
		/// Calculate the time to lose the current keep level. Downgrading takes one
		/// fourth of the time of the corresponding upgrade by default.
		/// </summary>
		public virtual int CalculateTimeToDowngrade()
		{
			return Math.Max(1, CalculateTimeToUpgrade() / KEEP_DOWNGRADE_SPEED_MULTIPLIER);
		}

		private int CalculateTimeToChangeLevel()
		{
			return TargetLevel < Level ? CalculateTimeToDowngrade() : CalculateTimeToUpgrade();
		}
		#endregion

		#region Reset

		/// <summary>
		/// reset the realm when the lord have been killed
		/// </summary>
		/// <param name="realm"></param>
		public virtual void Reset(eRealm realm)
		{
			// Relic keeps cannot be captured - they are permanent fortresses
			if (IsRelic)
			{
				log.Info($"Relic keep {Name} cannot be captured - ignoring reset to {realm}");
				return;
			}

			bool wasInCombat = InCombat;
			eRealm previousRealm = Realm;

			m_lastAttackedByEnemyTick = 0;
			_combatDamageWindow.Clear();
			_combatGuardKills = 0;
			StartCombatTick = 0;
			StopMapMarkerCombatClearUpdate();

			// Set capture time when realm changes
			if (realm != eRealm.None)
			{
				CapturedTime = DateTime.UtcNow;
			}

			Realm = realm;

			PlayerMgr.BroadcastCapture(this);
			_pendingRelicDoorReset = HasRelicInsideKeepArea();

			// A captured keep starts at the configured claimed-keep level rather than
			// retaining the previous realm's level or waiting for unclaimed decay.
			byte capturedKeepLevel = (byte)Math.Max(1, ServerProperties.Properties.STARTING_KEEP_CLAIM_LEVEL);
			if (Guild != null)
				Release();
			StopChangeLevelTimer();
			TargetLevel = 0;
			ChangeLevel(capturedKeepLevel);

			// A captured keep starts with fully repaired walls and towers.
			// Clear the raised state first so destroyed tower components return to
			// their normal structure state before the full-health update is sent.
			foreach (GameKeepComponent component in this.KeepComponents)
			{
				bool wasDamaged = component.Health < component.MaxHealth;
				bool wasRaized = component.IsRaized;

				if (wasRaized)
					component.IsRaized = false;

				if (wasDamaged)
				{
					component.Health = component.MaxHealth;
					component.SaveIntoDatabase();
				}

				if (wasDamaged || wasRaized)
				{
					foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRegion(CurrentRegion))
						player.Out.SendKeepComponentDetailUpdate(component);
				}
			}

			//destroy any siege on hook points
			foreach (GameKeepComponent component in this.KeepComponents)
			{
				foreach (GameKeepHookPoint hp in component.HookPoints.Values)
				{
					if (hp.Object != null)
						hp.Object.Die(null);
				}
			}

			//change realm
			foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRegion(CurrentRegion))
				player.Out.SendKeepComponentUpdate(this, false);

			// We reset all doors immediately unless a relic is still inside the keep area.
			if (!_pendingRelicDoorReset)
				ResetDoors(realm);

			//we reset the guards
			foreach (GameKeepGuard guard in Guards.Values)
			{
				// Lords, hasteners, and siege merchants own their keep-capture respawn lifecycle; cancelling
				// their timers can leave the keep without a special guard after capture.
				if (guard is not GuardLord && guard is not FrontierHastener && guard is not GuardSiegeMerchant)
                    guard.StopRespawn();
                
				if ((guard is GuardLord || guard is FrontierHastener || guard is GuardSiegeMerchant) && guard.IsAlive)
				{
					guard.RefreshTemplate();
				}
				else if (guard is not GuardLord && guard is not FrontierHastener && guard is not GuardSiegeMerchant)
				{
					guard.Die(guard);
				}
			}

			//we reset the banners
			foreach (GameKeepBanner banner in Banners.Values)
			{
				banner.ChangeRealm();
			}

			//update guard level for every keep
			if (!IsPortalKeep && ServerProperties.Properties.USE_KEEP_BALANCING)
				GameServer.KeepManager.UpdateBaseLevels();

			//update the counts of keeps for the bonuses
			if (ServerProperties.Properties.USE_LIVE_KEEP_BONUSES)
				KeepBonusMgr.UpdateCounts();

			SaveIntoDatabase();

			if (wasInCombat || previousRealm != realm)
			{
				BTUIMapMarkerService.SendKeepMapMarkerUpdate(this);
				SendWarmapUpdateToPlayers();
			}

			RelicGateMgr.CheckKeep(this);
			ExposedKeepService.Instance.Recompute();

			#region Broken Item Schedule
			var rewardComponents = GameServer.Instance.KeepActivitiesService.KillJobs(Name);
			log.Info($"Capturing this keep which had broken item crafts running would have rewarded {rewardComponents} components");
            #endregion

            GameEventMgr.Notify(KeepEvent.KeepTaken, new KeepEventArgs(this));

		}

		/// <summary>
		/// This method is important, because players could fall through air
		/// if they are on the top of a keep when it is captured because
		/// the keep size will reset
		/// </summary>
		protected void ResetPlayersOfKeep()
		{
			ushort distance = 0;
			int id = 0;
			if (this is GameKeepTower)
			{
				distance = 750;
				id = 11;
			}
			else
			{
				distance = 1500;
				id = 10;
			}


			GameKeepComponent component = null;
			foreach (GameKeepComponent c in this.KeepComponents)
			{
				if (c.Skin == id)
				{
					component = c;
					break;
				}
			}
			if (component == null)
				return;

			if (!component.HookPoints.TryGetValue(97, out GameKeepHookPoint hookpoint))
				return;

			if (hookpoint == null)
				return;

			//predict Z
			DbKeepHookPoint hp = DOLDB<DbKeepHookPoint>.SelectObject(DB.Column("HookPointID").IsEqualTo(97).And(DB.Column("Height").IsEqualTo(Height)));
			if (hp == null)
				return;
			int z = component.Z + hp.Z;

			foreach (GamePlayer player in component.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
			{
                int d = hookpoint.GetDistance( player as IPoint2D );
				if (d > distance)
					continue;

				if (player.Z > z)
					player.MoveTo(player.CurrentRegionID, player.X, player.Y, z, player.Heading);
			}
		}

		private void ResetDoors(eRealm realm)
		{
			foreach (GameKeepDoor door in Doors.Values)
			{
				door.Reset(realm);
			}
		}

		internal void TryCompletePendingRelicDoorReset(GameRelic relic)
		{
			if (!_pendingRelicDoorReset || relic == null || Area == null || relic.LastMountedKeepId != KeepID)
				return;

			if (CurrentRegion != null && relic.CurrentRegionID == CurrentRegion.ID && Area.IsContaining(relic.X, relic.Y, relic.Z))
				return;

			if (HasRelicInsideKeepArea())
				return;

			_pendingRelicDoorReset = false;
			ResetDoors(Realm);
			relic.ClearPickupKeepRestriction();
		}

		private bool HasRelicInsideKeepArea()
		{
			GameRelic[] relics = RelicMgr.GetRelics();

			for (int i = 0; i < relics.Length; i++)
			{
				GameRelic relic = relics[i];

				if (relic == null ||
				    relic.ObjectState != GameObject.eObjectState.Active ||
				    CurrentRegion == null ||
				    relic.CurrentRegionID != CurrentRegion.ID)
					continue;

				if (Area.IsContaining(relic.X, relic.Y, relic.Z))
					return true;
			}

			return false;
		}


		#endregion

		/// <summary>
		/// send keep init when player enter in region
		/// </summary>
		/// <param name="e"></param>
		/// <param name="sender"></param>
		/// <param name="args"></param>
		protected void SendKeepInit(DOLEvent e, object sender, EventArgs args)
		{
			RegionPlayerEventArgs regionPlayerEventArgs = args as RegionPlayerEventArgs;
			GamePlayer player = regionPlayerEventArgs.Player;
			player.Out.SendKeepInfo(this);
			foreach(GameKeepComponent keepComponent in this.KeepComponents)
			{
				player.Out.SendKeepComponentInfo(keepComponent);
			}
		}
		
		/// <summary>
		/// Send Packets to Remove Keep and Components
		/// </summary>
		protected void SendRemoveKeep()
		{
			foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRegion(CurrentRegion))
			{
				foreach(GameKeepComponent keepComponent in KeepComponents)
					player.Out.SendKeepComponentRemove(keepComponent);

				player.Out.SendKeepRemove(this);
			}
		}
		
		/// <summary>
		/// Send Packets to Add Keep and Components
		/// </summary>
		protected void SendKeepInfo()
		{
			foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRegion(CurrentRegion))
			{
				player.Out.SendKeepInfo(this);

				foreach(GameKeepComponent keepComponent in KeepComponents)
					player.Out.SendKeepComponentInfo(keepComponent);
			}
		}
	}
}
