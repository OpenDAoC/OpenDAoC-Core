using System;
using System.Collections;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Commands;
using DOL.GS.Effects;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	#region GameSiegeweapon
	/// <summary>
	/// Description resumee de GameSiegeWeapon.
	/// </summary>
	public class GameSiegeWeapon : GameMovingObject, ISupplyInvested
	{
		/// <summary>Supplies that went into building it; salvage or destruction gives part of them back once.</summary>
		public int SuppliesInvested { get; set; }
		public string PlacedById { get; set; }
		public string PlacedByName { get; set; }
		public bool RecoveryPaid { get; set; }

		public bool EnableToMove { get; set; }

		public GameSiegeWeapon() : base(new BlankBrain())
		{
			this.Realm = 0;
			Level = 1;
			CurrentState = eState.Inactive;
			m_ammo = new ArrayList();

			m_ammoSlot = 0x14;
			ActionDelay	= new int[]
				{
					0,//none
					10000,//aiming
					15000,//arming
					5000,//loading
					0//fireing
				};//en ms
			EnableToMove = true;
			MaxSpeedBase = 50;
			MinAttackRange = -1;
			MaxAttackRange = -1;
			BaseDamage = 0;
		}
		public int SIEGE_WEAPON_CONTROLE_DISTANCE = 256;
		public const int TIME_TO_DECAY = 60 * 1000 * 3; //3 min
		public const int DECAYPERIOD = 240000; //ms
		#region enum
		public enum eState : byte
		{
			Inactive = 0x0,
			Armed = 0x01,
			Aimed = 0x02,
			Ready = 0x03,//armed+aimed
		}

		public enum eCommand : byte
		{
			None = 0x00,
			PutAmmo = 0x01,
			Aim = 0x03,
			Fire = 0x04,
			Move = 0x05,
			Repair = 0x06,
			Salvage = 0x07,
			Release = 0x08,
		}
		#endregion
		#region properties
		private GameKeepHookPoint m_hookPoint;
		public GameKeepHookPoint HookPoint
		{
			get { return m_hookPoint; }
			set { m_hookPoint = value; }
		}

		public override Region CurrentRegion
		{
			get
			{
				return base.CurrentRegion;
			}
			set
			{
				base.CurrentRegion = value;
				SiegeWeaponTimer = new SiegeTimer(this);
			}
		}

		private byte m_ammoType;
		public byte AmmoType
		{
			get { return m_ammoType; }
			set { m_ammoType = value; }
		}

		private GamePlayer m_owner;
		public GamePlayer Owner
		{
			get { return m_owner; }
			set { m_owner = value; }
		}
		private eState m_currentState;
		public eState CurrentState
		{
			get { return m_currentState; }
			set { m_currentState = value; }
		}

		public virtual ushort Effect
		{
			get { return m_effect; }
			set { m_effect = value; }
		}
		protected ArrayList m_ammo;
		public virtual ArrayList Ammo
		{
			get { return m_ammo; }
			set { m_ammo = value; }
		}
		protected SiegeTimer m_siegeTimer;
		public virtual SiegeTimer SiegeWeaponTimer
		{
			get { return m_siegeTimer; }
			set { m_siegeTimer = value; }
		}
		public override int MaxHealth
		{
			get
			{
				return 10000;
			}
		}

		public override int Mana
		{
			get { return 50000; }
		}

		private int m_timesrepaired;
		public int TimesRepaired
		{
			get { return m_timesrepaired; }
			set { m_timesrepaired = value; }
		}

		protected ECSGameTimer m_decayTimer;
		/// <summary>
		/// The lock object for lazy regen timers initialization
		/// </summary>
		protected readonly Lock _decayTimerLock = new();

		protected ECSGameTimer m_controlRangeTimer;
		/// <summary>
		/// The lock object for controlcheck timers initialization
		/// </summary>
		protected readonly Lock _controlRangeTimerLock = new();

		private ushort m_ammoSlot;
		public ushort AmmoSlot
		{
			get { return m_ammoSlot; }
			set { m_ammoSlot = value; }
		}

		//The Decayed HP ammount to put this Siege Weapon into "this siegeweapon needs to be repaired" and unusable;
		public int DecayedHp
		{
			get { return 3 * (this.MaxHealth / 10); }
		}

		//Amount of HP to deduct from Siege Weapon on each Decay Tick
		public int DecayDeductHp
		{
			get { return this.MaxHealth / 10; }
		}

		private string m_itemId;
		public string ItemId
		{
			get { return m_itemId; }
			set { m_itemId = value; }
		}

		// --- Boiling-oil vulnerability ---
		private long m_oilVulnerableUntil;
		public bool IsOilVulnerable => GameLoop.GameLoopTime < m_oilVulnerableUntil;
		public void ApplyOilVulnerability(long durationMs) => m_oilVulnerableUntil = GameLoop.GameLoopTime + durationMs; 

		/// <summary>
		/// Base damage for this siege, used to calculate damage against specific targets
		/// <summary>
		private int m_baseDamage;
	
		public virtual int BaseDamage
		{
			get { return m_baseDamage; }
			set { m_baseDamage = value; }
		}

		/// <summary>
		/// The minimum range a target/groundtarget must be above for this siege to fire
		/// </summary>
		public int MinAttackRange;

		/// <summary>
		/// The maximum range a target/groundtarget must be below for this siege to fire
		/// </summary>
		public int MaxAttackRange;
		

		#endregion
		#region public methode
		public void TakeControl(GamePlayer player)
		{
			if (Owner != null && Owner != player)
			{
				player.Out.SendMessage(GetName(0, true) + " is already under control.", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}
			if (player.SiegeWeapon != null && player.SiegeWeapon != this)
			{
				player.Out.SendMessage("You already have a siege weapon under your control.", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}
			if (IsMoving)
			{
				player.Out.SendMessage("You can't take control of a siege weapon while it is moving.", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}
			if (IsBusyFighting(player))
			{
				player.Out.SendMessage("You can't operate siege equipment while fighting or casting.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (Realm == 0) Realm = player.Realm;
			Owner = player;
			player.SiegeWeapon = this;
			Owner.Out.SendSiegeWeaponInterface(this, SiegeWeaponTimer.TimeUntilElapsed / 100);
			player.Out.SendMessage("You take control of " + GetName(0, false) + ".", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
			StartControlRangeCheck();
			if ((CurrentState & GameSiegeWeapon.eState.Armed) != GameSiegeWeapon.eState.Armed)
				Arm(false);

		}
		public virtual void ReleaseControl()
		{
			if (Owner == null) return;
			Owner.Out.SendMessage("You are no longer controlling " + GetName(0, false) + ".", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
			Owner.Out.SendSiegeWeaponCloseInterface();
			Owner.SiegeWeapon = null;
			Owner = null;
			StopControlRangeCheck();
			StopMove();
		}

		public override void Die(GameObject killer)
		{
			SiegeRecoveryService.OnDestroyed(this, killer);
			StopDecay();
			ReleaseControl();
			Delete();
		}

		public virtual void Aim()
		{
			if (!CanUse()) return;
			if(SiegeWeaponTimer.IsAlive || this.IsMoving)
			{
				Owner.Out.SendMessage(GetName(0, true) +" isn't ready to be aimed yet!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}
			if (Owner.TargetObject == null)
			{
				Owner.Out.SendMessage("You must have a target!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			} 
			if (!GameServer.ServerRules.IsAllowedToAttack(Owner, ((GameLiving)Owner.TargetObject), true))
			{
				Owner.Out.SendMessage("You cannot attack that!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			} 

			//Range Checks
			if (MinAttackRange != -1 && this.GetDistanceTo(Owner.TargetObject) < MinAttackRange)
			{
				Owner.Out.SendMessage("The " + GetName(0, false) + "'s target location is too close!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}
			if (MaxAttackRange != -1 && this.GetDistanceTo(Owner.TargetObject) > MaxAttackRange)
			{
				Owner.Out.SendMessage("The " + GetName(0, false) + "'s target is too far away to reach!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}

			CurrentState &= ~eState.Aimed;
			SetGroundTarget(Owner.TargetObject.X, Owner.TargetObject.Y, Owner.TargetObject.Z);
			TargetObject = Owner.TargetObject;
			SiegeWeaponTimer.CurrentAction = SiegeTimer.eAction.Aiming;

			bool isFixedSiege = HookPoint != null || !EnableToMove;

			if (isFixedSiege)
			{
				TurnTo(Owner.TargetObject);
				PreAction(false);
			}
			else
			{
				TurnTo(Owner.TargetObject);
				PreAction(true);
			}
			if (Owner != null)
			{
				Owner.Out.SendMessage(GetName(0, true) + " is turning to your target. (" + (GetActionDelay(SiegeTimer.eAction.Aiming) / 1000).ToString("N") + "s)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		public int Arm(bool isAutoArm)
		{
			if (!CanUse())
				return 0;

			CurrentState &= ~eState.Armed;
			SiegeWeaponTimer.CurrentAction = SiegeTimer.eAction.Arming;
			int delay = GetActionDelay(SiegeTimer.eAction.Arming);

			if (isAutoArm)
				UpdateClientInterface();
			else
				PreAction();

			Owner?.Out.SendMessage($"You prepare {GetName(0, false)} for firing. ({delay / 1000:N}s until armed)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			return delay;
		}

		public virtual void Move()
		{
			if (!CanUse()) return;
			if (!EnableToMove)
			{
				if (Owner != null)
					Owner.Out.SendMessage("This siege weapon cannot be moved!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}
			if (Owner == null) return;
			if (!Owner.GroundTarget.IsValid)
			{
				Owner.Out.SendMessage("You must set a ground target first!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}
            if ( !this.IsWithinRadius( Owner.GroundTarget, 1000 ) )
			{
				Owner.Out.SendMessage("Ground target is too far away to move to!", eChatType.CT_System,
									  eChatLoc.CL_SystemWindow);
				return;
			}
            
            if (!Owner.GroundTargetInView)
			{
				Owner.Out.SendMessage("Ground target is out of sight!", eChatType.CT_System,
									  eChatLoc.CL_SystemWindow);
				return;
			}
   
			if (Owner.GroundTarget.Z > this.Z + 100)
			{
				Owner.Out.SendMessage("Ground target too high!", eChatType.CT_System,
					eChatLoc.CL_SystemWindow);
				return;
			}
   
			//let's check if we are trying to move too close to a door, if we are, don't move
			foreach (GameDoorBase door in Owner.CurrentRegion.GetDoorsInRadius(Owner.GroundTarget, (ushort)(attackComponent.AttackRange - 50)))
			{
				if (door is GameKeepDoor)
				{
					Owner.Out.SendMessage("You can't move a ram that close to a door!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}
			}
   
			//unarmed & unaim siege weapon
			CurrentState = eState.Inactive;
			SiegeWeaponTimer.Stop();
			Owner.Out.SendSiegeWeaponInterface(this, 0);
			WalkTo(Owner.GroundTarget, 100);
		}

		public void StopMove()
		{
			StopMoving();
		}

		public void Load(int ammo)
		{
			AmmoSlot = (ushort)ammo;
		}
		public void Aimed()
		{
			if (!CanUse()) return;
			CurrentState |= eState.Aimed;
			if (Owner != null)
			{
				Owner.Out.SendMessage("Your " + Name + " is now aimed! (CurrentState=" + CurrentState + ")", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}
		public void Armed()
		{
			if (!CanUse()) return;
			CurrentState |= eState.Armed;
			if (Owner != null)
			{
				Owner.Out.SendMessage("Your " + Name + " is now armed! (CurrentState=" + CurrentState + ")", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}
		public virtual void Fire()
		{
			if (!CanUse()) return;
			if (CurrentState != eState.Ready)
			{
				if (Owner != null)
				{
					Owner.Out.SendMessage("The " + Name + " is not ready to fire yet! (CurrentState=" + CurrentState + ", Armed=" + ((CurrentState & eState.Armed) == eState.Armed) + ", Aimed=" + ((CurrentState & eState.Aimed) == eState.Aimed) + ")", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
				return;
			}
			if (TargetObject != null)
				SetGroundTarget(TargetObject.X, TargetObject.Y, TargetObject.Z);
			if (GroundTarget == null)
				return;

			if ((this is GameSiegeCatapult or GameSiegePalintone or GameSiegeTrebuchet)
				&& ShouldUseRoofCollision(TargetObject))
			{
				Zone targetZone = TargetObject?.CurrentZone ?? CurrentRegion?.GetZone(GroundTarget.X, GroundTarget.Y);
				if (targetZone?.IsPathfindingEnabled == true)
				{
					var roof = PathfindingProvider.Instance.GetHighestRoofAbove(
						targetZone,
						new(GroundTarget.X, GroundTarget.Y, GroundTarget.Z),
						1024f,
						PathfindingProvider.Instance.DefaultFilters);

					if (roof.HasValue && roof.Value.Z > GroundTarget.Z)
					{
						SetGroundTarget((int)roof.Value.X, (int)roof.Value.Y, (int)roof.Value.Z);
						TargetObject = null;
					}
				}
			}

			//Range Checks
			if (MinAttackRange != -1 && this.GetDistanceTo(GroundTarget) < MinAttackRange)
			{
				Owner.Out.SendMessage("Your target is too close to this siege weapon!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}
			if (MaxAttackRange != -1 && this.GetDistanceTo(GroundTarget) > MaxAttackRange)
			{
				Owner.Out.SendMessage("Your target is too far away to this siege weapon!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}

			new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(MakeDelayedDamage), GetActionDelay(SiegeTimer.eAction.Fire));
			BroadcastFireAnimation(GetActionDelay(SiegeTimer.eAction.Fire));
			if (Owner != null)
				Owner.Out.SendMessage("You fire " + GetName(0, false) + "!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			Arm(false);
		}

		/// <summary>
		/// Returns whether the projectile should be stopped by a roof above the aimed point.
		/// A null target means that the shot was aimed at a ground location, so it still
		/// needs the roof check. Keep structures are valid impact targets and must not be
		/// replaced by the roof above them.
		/// </summary>
		internal static bool ShouldUseRoofCollision(GameObject target) =>
			target is not (GameKeepDoor or GameRelicDoor or GameKeepComponent or GameSiegeWeapon);

		private int MakeDelayedDamage(ECSGameTimer callingTimer)
		{
			DoDamage();
			return 0;
		}

		/// <summary>
		/// Calculates the damage based on the target type (door, siege, player)
		/// <summary>
		public virtual int CalcDamageToTarget(GameLiving target)
		{
			return BaseDamage;
		}

		public virtual int GetDamageVariance(GameLiving target) => 50;

		public int GetDamageToTarget(GameLiving target)
		{
			int damage = (int) (CalcDamageToTarget(target) * RelicMgr.GetSiegeDamageMultiplier(siegeRealm: Owner?.Realm ?? Realm, target: target));

			if (Owner == null)
				return damage;

			AbstractGameKeep keep = target switch
			{
				GameKeepDoor door => door.Component?.Keep,
				GameKeepComponent component => component.Keep,
				_ => null
			};

			if (keep == null)
				return damage;

			return (int)(damage * SupplyCampService.Instance.GetSiegeDamageMultiplier(keep, Owner.Realm));
		}

		public virtual void DoDamage()
		{
		}
		/*	slot:48 level:90 value1:0x00 value2:0x00 hand:0x00 damageType:0x00 objectType:0x29 weight:2    con:100 dur:0   qual:0   bonus:0  model:0x0A3C color:0x0000 effect:0x00 unk1_172:1 "2 greek fire"
			slot:49 level:90 value1:0x00 value2:0x00 hand:0x00 damageType:0x00 objectType:0x29 weight:2    con:100 dur:0   qual:0   bonus:0  model:0x0A3D color:0x0000 effect:0x00 unk1_172:1 "2 ice ball"
			index:0  unk1:0x5A00 unk2:0x0000 unk3:0x2900 unk4:0x0264 unk5:0x00 unk6:0x0000 model:0x0A3D unk7:0x0001 unk7:0x0000 name:"2 ice ball")
			index level value1  value2 hand  objecttype damagetype weight conc dur qual bonnus model color effect
		*/

		public void TryRepair()
		{
			if (Owner == null) return;
			if (TimesRepaired <= 3)
			{
				if (Owner.GetCraftingSkillValue(eCraftingSkill.WoodWorking) < 301)
				{
					Owner.Out.SendMessage("You must have woodworking skill to repair a siege weapon.", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
					return;
				}
			}
			else
			{
				this.Owner.Out.SendMessage("The siegeweapon has decayed beyond repairs!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}

			RepairCommandHandler repairCommand = new RepairCommandHandler();
			if (!repairCommand.PreFireChecks(Owner, this)) return;
			repairCommand.StartRepair(Owner, this);
		}
		public bool Repair(int amount)
		{
			if (TimesRepaired <= 3)
			{
				// if (Owner.GetCraftingSkillValue(eCraftingSkill.WoodWorking) < 301)
				// {
				// 	Owner.Out.SendMessage("You must have woodworking skill to repair a siege weapon.", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				// 	return false;
				// }
				TimesRepaired += 1;
				Health += amount;
				return true;
			}
			else
			{
				// this.Owner.Out.SendMessage("The siegeweapon has decayed beyond repairs!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return false;
			}
		}

		public void Salvage()
		{
			GS.Salvage.BeginWork(Owner, this);
		}

		#endregion
		#region private methods
		private void BroadcastAnimation()
		{
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
			{
				player.Out.SendSiegeWeaponAnimation(this);
			}
		}
		private void BroadcastFireAnimation(int timer)
		{
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
			{
				player.Out.SendSiegeWeaponFireAnimation(this, timer);
				//				player.Out.SendEmoteAnimation(this, (eEmote)201); // on trebuchet fire external ammo ?
			}
		}
		protected int[] ActionDelay;
		private ushort m_effect;

        /// <summary>
        /// delay to do action in Ms
        /// </summary>
        /// <param name="action"></param>
        /// <returns></returns>
        public virtual int GetActionDelay(SiegeTimer.eAction action)
		{
			if (action == SiegeTimer.eAction.Fire && GroundTarget.IsValid)
                return (int)( ActionDelay[(int)action] + this.GetDistanceTo( GroundTarget ) );
			
			int delay = ActionDelay[(int)action];
			//TODO: better to use a property here - discuss to implement one? dunnow if siegespeed is used at another place.
			if (Owner != null && Owner.EffectList.CountOfType<BannerOfBesiegingEffect>() > 0)
			{
				BannerOfBesiegingEffect eff = Owner.EffectList.GetOfType<BannerOfBesiegingEffect>();
				if (eff != null)
					delay = (int)(delay * (1 - 0.06 * eff.Effectiveness));

			}
			return delay;
		}

		/// <summary>
		/// Siege equipment can't be operated while in melee attack mode or casting.
		/// Ranged attack mode is allowed, as before.
		/// </summary>
		public static bool IsBusyFighting(GamePlayer player)
		{
			if (player.IsCasting)
				return true;

			return player.attackComponent.AttackState && player.ActiveWeaponSlot is not eActiveWeaponSlot.Distance;
		}

		public Boolean CanUse()
		{
			if (Owner == null)
				return false;
			Owner.Stealth(false);
			if (Owner.IsIncapacitated)
			{
				this.Owner.Out.SendMessage("You can't use this siegeweapon now!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return false;
			}
			if (IsBusyFighting(Owner))
			{
				Owner.Out.SendMessage("You can't operate siege equipment while fighting or casting.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				ReleaseControl();
				return false;
			}
			if (Health <= DecayedHp)
			{
				this.Owner.Out.SendMessage("The siegeweapon needs to be repaired!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return false;
			}
			if (!this.IsWithinRadius(this.Owner, SIEGE_WEAPON_CONTROLE_DISTANCE))
			{
				Owner.Out.SendMessage("You are too far from your siege equipment to control it any longer!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			if (Owner.Realm != this.Realm)
			{
				Owner.Out.SendMessage($"This siege equipment is owned by an enemy realm!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}
				
			
			return true;
		}

		public void PreAction(bool broadcastAnimation = true)
		{
			if (SiegeWeaponTimer.IsAlive)
			{
				SiegeWeaponTimer.Stop();
				Owner?.Out.SendSiegeWeaponCloseInterface();
			}

			SiegeWeaponTimer.Start(GetActionDelay(SiegeWeaponTimer.CurrentAction));
			UpdateClientInterface(broadcastAnimation);
		}

		private void UpdateClientInterface(bool broadcastAnimation = true)
		{
			if (Owner != null)
			{
				int actionDelay = GetActionDelay(SiegeWeaponTimer.CurrentAction) / 100;

				// Ram siege interface is 2 seconds faster for some reason. Adding 2 seconds to the action delay.
				if (this is GameSiegeRam)
					actionDelay += 20;

				Owner.Out.SendSiegeWeaponInterface(this, actionDelay);
			}

			if (broadcastAnimation)
				BroadcastAnimation();
		}

		private void StartControlRangeCheck()
		{
			if (ObjectState != eObjectState.Active)
				return;
			lock (_controlRangeTimerLock)
			{
				if (m_controlRangeTimer == null)
				{
					m_controlRangeTimer = new ECSGameTimer(this);
					m_controlRangeTimer.Callback = new ECSGameTimer.ECSTimerCallback(ControlRangeTimerCallback);
				}
				else if (m_controlRangeTimer.IsAlive)
					return;
				m_controlRangeTimer.Start(1500);
			}
		}

		private void StopControlRangeCheck()
		{
			lock (_controlRangeTimerLock)
			{
				if (m_controlRangeTimer == null)
					return;
				m_controlRangeTimer.Stop();
				m_controlRangeTimer = null;
			}
		}

		private int ControlRangeTimerCallback(ECSGameTimer callingTimer)
		{
			if(Owner==null)
			{
				StopControlRangeCheck();
				return 0;
			}
			if(this.GetDistanceTo(Owner)>SIEGE_WEAPON_CONTROLE_DISTANCE)
			{
				ReleaseControl();
				return 0;
			}
			return 1500;
		}
		#endregion
		#region override function
		public override bool ReceiveItem(GameLiving source, DOL.Database.DbInventoryItem item)
		{
			//todo check if bullet
			return base.ReceiveItem(source, item);
		}

		public override void ModifyAttack(AttackData attackData)
		{
			attackData.Damage /= 30;
			attackData.StyleDamage /= 30;
			attackData.CriticalDamage /= 30;
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			if (Owner == player)
				return false;

			TakeControl(player);
			return true;
		}
		public override void LoadFromDatabase(DataObject obj)
		{
			base.LoadFromDatabase(obj);
			if (!(obj is DbItemTemplate)) return;
			DbItemTemplate item = (DbItemTemplate)obj;
            this.TranslationId = item.TranslationId;
			this.Name = item.Name;
            this.ExamineArticle = item.ExamineArticle;
            this.MessageArticle = item.MessageArticle;
			this.Model = (ushort)item.Model;
		}

		public override bool AddToWorld()
		{
			if (!base.AddToWorld()) return false;
			StartDecay();
			TimesRepaired = 0;
			return true;
		}
		public override bool RemoveFromWorld()
		{
			if (!base.RemoveFromWorld()) return false;
			StopDecay();
			return true;
		}

		#endregion
		#region decay
		public override void StartHealthRegeneration()
		{
			//don't regenerate health
		}

		private void StartDecay()
		{
			if (ObjectState != eObjectState.Active)
				return;
			lock (_decayTimerLock)
			{
				if (m_decayTimer == null)
				{
					m_decayTimer = new ECSGameTimer(this);
					m_decayTimer.Callback = new ECSGameTimer.ECSTimerCallback(DecayTimerCallback);
				}
				else if (m_decayTimer.IsAlive)
					return;
				m_decayTimer.Start(DECAYPERIOD);
			}
		}

		private void StopDecay()
		{
			lock (_decayTimerLock)
			{
				if (m_decayTimer == null)
					return;
				m_decayTimer.Stop();
				m_decayTimer = null;
			}
		}

		public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
		{
			if (IsOilVulnerable)
			{
				damageAmount *= 2;
				criticalAmount *= 2;
			}
			base.TakeDamage(source, damageType, damageAmount, criticalAmount);
		}

		private int DecayTimerCallback(ECSGameTimer callingTimer)
		{
			TakeDamage(this, eDamageType.Natural, DecayDeductHp, 0);
			return DECAYPERIOD;
		}

		#endregion

		private static SpellLine m_SiegeSpellLine;
		public static SpellLine SiegeSpellLine
		{
			get
			{
				if (m_SiegeSpellLine == null)
					m_SiegeSpellLine = new SpellLine("SiegeSpellLine", "Siege Weapon Spells", "unknown", false);

				return m_SiegeSpellLine;
			}
		}
	}
	#endregion
	#region siegeTimer
	public class SiegeTimer : ECSGameTimerWrapperBase
	{
		public enum eAction : byte
		{
			None = 0x00,
			Aiming = 0x01,
			Arming = 0x02,
			Loading = 0x03,
			Fire = 0x04,
		}

		/// <summary>
		/// Constructs a new UseSlotAction
		/// </summary>
		/// <param name="siegeWeapon">The siege weapon</param>
		public SiegeTimer(GameSiegeWeapon siegeWeapon)
			: base(siegeWeapon)
		{
			m_siegeWeapon = siegeWeapon;
		}

		private eAction m_currentAction;
		private GameSiegeWeapon m_siegeWeapon;

		public eAction CurrentAction
		{
			get { return m_currentAction; }
			set { m_currentAction = value; }
		}
		public GameSiegeWeapon SiegeWeapon
		{
			get { return m_siegeWeapon; }
			set { m_siegeWeapon = value; }
		}

		protected override int OnTick(ECSGameTimer timer)
		{
			if (SiegeWeapon.Owner == null)
				return 0;

			switch (CurrentAction)
			{
				case eAction.Arming:
					SiegeWeapon.Armed();
					break;
				case eAction.Aiming:
					SiegeWeapon.Aimed();
					break;
				case eAction.Loading:
					//todo set ammo
					break;
				case eAction.Fire:
					SiegeWeapon.DoDamage();
					break;
				default: break;
			}

			SiegeWeapon.Owner?.Out.SendSiegeWeaponInterface(this.SiegeWeapon, 0);

			if ((SiegeWeapon.CurrentState & GameSiegeWeapon.eState.Armed) != GameSiegeWeapon.eState.Armed)
				return SiegeWeapon.Arm(true);

			return 0;
		}
	}
	#endregion
}
/* messages:

You are too far from your siege equipment to control it any longer!
You can't salvage the trebuchet!
The trebuchet's target is too far away to reach!
Your target has moved out of range!
You put the ice ball into the field catapult.
The trebuchet is fully repaired!
That object isn't carryable...
*/
