using System;
using System.Numerics;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
	public class GameSiegeRam : GameSiegeWeapon
	{
		internal const string RiderMountedAtTickProperty = "GameSiegeRam.RiderMountedAtTick";

		private const int DESTINATION_SNAP_DISTANCE = 500;
		private const int DESTINATION_DOOR_DISTANCE = 200;
		private const int KEEP_COMPONENT_CLEARANCE = 150;

		public GameSiegeRam() : base()
		{
			MeleeDamageType = eDamageType.Crush;
			Name = "siege ram";

			//AmmoType = 0x3B00;
			//this.Effect = 0x8A1;
			AmmoType = 0x26;
			this.Model = 0xA2A;//0xA28
			EnableToMove = true;
			//TODO find all value for ram
			ActionDelay = new int[]
			{
				0,//none
				5000,//aiming
				10000,//arming
				0,//loading
				1100//fireing
			};//en ms
		}
		/// <summary>
		/// Each boiling oil hit removes 50 percentage points from the ram's passenger damage-protection.
		/// Resets only when a new ram instance is created.
		/// </summary>
		private const int OIL_PROTECTION_REDUCTION_PERCENT = 50;
		private int m_oilProtectionReductionPercent;

		public int PassengerProtectionPercent => Math.Max(0, GetBasePassengerProtectionPercent() - m_oilProtectionReductionPercent);

		public void ReducePassengerProtection()
		{
			m_oilProtectionReductionPercent = Math.Min(100, m_oilProtectionReductionPercent + OIL_PROTECTION_REDUCTION_PERCENT);
		}

		private int GetBasePassengerProtectionPercent()
		{
			return Level switch
			{
				0 => 60,
				1 => 65,
				2 => 70,
				3 => 75,
				_ => 0
			};
		}
		//Set the maxium rams allowed to attack a target at the same time.
		private const int MAX_RAMS_ATTACKING_TARGET = 2;
		public override ushort Type()
		{
			return 0x9602;
		}

		public override int MAX_PASSENGERS
		{
			get
			{
				switch (Level)
				{
					case 0:
						return 2;
					case 1:
						return 6;
					case 2:
						return 8;
					case 3:
						return 12;
				}
				return Level * 3;
			}
		}

		public override int SLOT_OFFSET
		{
			get
			{
				return 1;
			}
		}

		public override void Aim()
		{
			if (!CanUse())
				return;

			if (!TryGetPlayerTargetDoor(out GameKeepDoor targetDoor))
			{
				Owner.Out.SendMessage("You must target an enemy keep door.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			Owner.TargetObject = targetDoor;
			TargetObject = targetDoor;

			//Range Check
			if (!this.IsWithinRadius(targetDoor, attackComponent.AttackRange))
			{
				if (Owner != null)
					Owner.Out.SendMessage("You are too far away to attack " + targetDoor.Name, eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			//Limit 2 Rams aimed at door at a time
			//Check # of rams on the target
			int ramsAimedAtTarget = 0;
			foreach (GameNPC npc in targetDoor.GetNPCsInRadius(600))
			{
				if (npc is GameSiegeRam ram)
				{
					if (ram != this && ram.TargetObject == targetDoor)
					{
						ramsAimedAtTarget++;
					}
				}
			}

			if (ramsAimedAtTarget >= MAX_RAMS_ATTACKING_TARGET)
			{
				if (Owner != null)
					Owner.Out.SendMessage("Too many rams already attacking " + targetDoor.Name, eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			base.Aim();
		}

		public override void Move()
		{
			if (!CanUse())
				return;

			if (Owner == null)
				return;

			if (!TryGetPlayerTargetDoor(out GameKeepDoor targetDoor))
			{
				Owner.Out.SendMessage("You must target an enemy keep door.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!TryGetDoorDestination(targetDoor, out Point3D destination))
			{
				Owner.Out.SendMessage("The ram cannot find a valid position to attack that door from.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (SiegeWeaponTimer.IsAlive)
				SiegeWeaponTimer.Stop();

			SiegeWeaponTimer.CurrentAction = SiegeTimer.eAction.None;
			CurrentState &= ~eState.Armed;
			CurrentState &= ~eState.Aimed;
			StopMoving();
			TargetObject = targetDoor;
			Owner.Out.SendSiegeWeaponInterface(this, 0);
			BroadcastSiegeState();

			if (CurrentZone?.IsPathfindingEnabled == true)
				PathTo(destination, 100);
			else
				WalkTo(destination, 100);
		}

		public override void Fire()
		{
			GameLiving target = (TargetObject as GameLiving);
			if(target != null && !target.IsAlive)
			{

				if(Owner != null)
					Owner.Out.SendMessage(target.Name + " is already destroyed!" , eChatType.CT_System,eChatLoc.CL_SystemWindow);
				return;
			}

			base.Fire();
		}

		public override void DoDamage()
		{
			GameLiving target = (TargetObject as GameLiving);
			if (target == null)
			{
				if(Owner != null)
					Owner.Out.SendMessage("Select a target first.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			//Only allow rams to attack keep or relic doors 
			if (!(target is GameKeepDoor) && !(target is GameRelicDoor))
			{
				if(Owner != null)
					Owner.Out.SendMessage("Rams can only attack doors!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			//todo good  distance check
			if (!this.IsWithinRadius(target, attackComponent.AttackRange))
			{
				if(Owner != null)
					Owner.Out.SendMessage("You are too far away to attack " + target.Name, eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int damageAmount = GetDamageToTarget(target);

			AttackData ad = new AttackData();
			ad.Attacker = this;
			ad.Target = target;
			ad.AttackType = AttackData.eAttackType.Siege;
			ad.AttackResult = eAttackResult.HitUnstyled;
			ad.Damage = damageAmount;
			ad.DamageType = MeleeDamageType;
			
			target.TakeDamage(this, eDamageType.Crush, damageAmount, 0);
			target.OnAttackedByEnemy(ad);

			if(Owner != null)
			{
				Owner.OnAttackEnemy(ad);
				Owner.Out.SendMessage("The " + this.Name + " hits " + target.Name + " for " + damageAmount + " damage!", eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);
				Message.SystemToArea(this, GetName(0, false) + " hits " + target.GetName(0, true), eChatType.CT_OthersCombat, Owner);
			}
			base.DoDamage();
		}

		public override bool RiderMount(GamePlayer rider, bool forced)
		{
			if (!base.RiderMount(rider, forced))
				return false;
			rider.TempProperties.SetProperty(RiderMountedAtTickProperty, GameLoop.GameLoopTime);
			UpdateRamStatus();
			return true;
		}

		public override bool RiderDismount(bool forced, GamePlayer player)
		{
			if (!base.RiderDismount(forced, player))
				return false;
			player.TempProperties.RemoveProperty(RiderMountedAtTickProperty);
			if (player.SiegeWeapon == this)
				ReleaseControl();
			UpdateRamStatus();
			return true;
		}

		public override void ReleaseControl()
		{
			base.ReleaseControl();
			foreach (GamePlayer player in CurrentRiders)
				player.DismountSteed(true);
		}

		/// <summary>
		/// A ram is the one siege engine the Siege Master realm standing bonus hurries, so the
		/// whole swing cycle is shortened for the player working it rather than the delays being
		/// touched one at a time.
		/// </summary>
		public override int GetActionDelay(SiegeTimer.eAction action)
		{
			if (action == SiegeTimer.eAction.Arming)
				ActionDelay[2] = GetReloadDelay;
			return SiegeMasterPolicy.ApplyToDelay(Owner, base.GetActionDelay(action));
		}

		public void UpdateRamStatus()
		{
			//speed of reload/arming changed by number of riders
			ActionDelay[2] = GetReloadDelay;
		}

		private int GetReloadDelay
		{
			get
			{
				return RamCrewBalance.GetReloadDelay(Level, GetMountedRiderCount());
			}
		}

		public override int CalcDamageToTarget(GameLiving target)
		{
			return RamCrewBalance.GetDamage(Level, GetMountedRiderCount());
		}

		private int GetMountedRiderCount()
		{
			int count = 0;
			if (Riders != null)
				for (int i = 0; i < Riders.Length && i < MAX_PASSENGERS; i++)
					if (Riders[i] != null)
						count++;
			return count;
		}

		public override int BaseDamage
		{
			get
			{
				return Level switch
				{
					0 => Properties.SIEGE_DAMAGE_RAM_MINI,
					1 => Properties.SIEGE_DAMAGE_RAM_LIGHT,
					2 => Properties.SIEGE_DAMAGE_RAM_MEDIUM,
					3 => Properties.SIEGE_DAMAGE_RAM_HEAVY,
					_ => Properties.SIEGE_DAMAGE_RAM_MINI
				};
			}
		}

		public override int MaxHealth
		{
			get
			{
				return Level switch
				{
					0 => Properties.SIEGE_HEALTH_RAM_MINI,
					1 => Properties.SIEGE_HEALTH_RAM_LIGHT,
					2 => Properties.SIEGE_HEALTH_RAM_MEDIUM,
					3 => Properties.SIEGE_HEALTH_RAM_HEAVY,
					_ => Properties.SIEGE_HEALTH_RAM_MINI
				};
			}
		}

		public override int MeleeAttackRange
		{
			get { return GetAttackRangeForLevel(Level); }
		}

		public static int GetAttackRangeForLevel(int level)
		{
			return level switch
			{
				0 => 300,
				1 => 400,
				2 => 500,
				3 => 500,
				_ => 500
			};
		}

		public override short MaxSpeed
		{
			get
			{
				double speed = 10.0 + 5.0 * Level + 50.0 * CurrentRiders.Length / MAX_PASSENGERS;

				foreach (GamePlayer player in CurrentRiders)
				{
					RealmAbilities.RAPropertyEnhancer ab = player.GetAbility<RealmAbilities.AtlasOF_LifterAbility>();

					if (ab != null)
						speed *= 1 + ab.Amount / 100;
				}

				return (short) speed;
			}
		}

		private bool TryGetPlayerTargetDoor(out GameKeepDoor targetDoor)
		{
			targetDoor = Owner?.TargetObject as GameKeepDoor;

			return targetDoor != null
				&& targetDoor.IsAttackableDoor
				&& targetDoor.Health > 0
				&& GameServer.ServerRules.IsAllowedToAttack(Owner, targetDoor, true);
		}

		private bool TryGetDoorDestination(GameKeepDoor door, out Point3D destination)
		{
			return TryGetDoorDestination(CurrentZone, X, Y, attackComponent.AttackRange, door, out destination);
		}

		internal static bool TryGetDoorDestination(Zone zone, int originX, int originY, int attackRange, GameKeepDoor door, out Point3D destination)
		{
			destination = null;
			if (door == null)
				return false;

			Point2D candidateA = door.GetPointFromHeading(door.Heading, DESTINATION_DOOR_DISTANCE);
			Point2D candidateB = door.GetPointFromHeading(door.Heading, -DESTINATION_DOOR_DISTANCE);

			if (GetDistanceTo2D(originX, originY, candidateA) > GetDistanceTo2D(originX, originY, candidateB))
			{
				Point2D swap = candidateA;
				candidateA = candidateB;
				candidateB = swap;
			}

			if (TryGetDoorDestination(zone, attackRange, door, candidateA, out destination))
				return true;

			return TryGetDoorDestination(zone, attackRange, door, candidateB, out destination);
		}

		private static bool TryGetDoorDestination(Zone zone, int attackRange, GameKeepDoor door, Point2D candidate, out Point3D destination)
		{
			destination = null;
			int candidateZ = door.Z;
			if (zone != null && zone.IsPathfindingEnabled)
			{
				Vector3 snapPos = new(candidate.X, candidate.Y, door.Z);
				if (!PathfindingProvider.Instance.TrySnapToMesh(zone, ref snapPos, DESTINATION_SNAP_DISTANCE))
					return false;

				candidateZ = (int)System.Math.Round(snapPos.Z);
			}

			Point3D point = new(candidate.X, candidate.Y, candidateZ);
			if (!door.IsWithinRadius(point, attackRange) || IsTooCloseToKeepComponent(door.Component?.Keep, point))
				return false;

			destination = point;
			return true;
		}

		internal static bool IsTooCloseToKeepComponent(AbstractGameKeep keep, Point3D point)
		{
			if (keep?.KeepComponents == null || point == null)
				return false;

			foreach (GameKeepComponent component in keep.KeepComponents)
			{
				if (component != null && component.IsWithinRadius(point, KEEP_COMPONENT_CLEARANCE, true))
					return true;
			}

			return false;
		}

		private void BroadcastSiegeState()
		{
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
				player.Out.SendSiegeWeaponAnimation(this);
		}

		private static int GetDistanceTo2D(int originX, int originY, Point2D point)
		{
			int xdiff = point.X - originX;
			int ydiff = point.Y - originY;
			return xdiff * xdiff + ydiff * ydiff;
		}
	}
}
