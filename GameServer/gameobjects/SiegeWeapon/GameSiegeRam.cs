using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
	public class GameSiegeRam : GameSiegeWeapon
	{
		private const int DOOR_SEARCH_RADIUS = 5000;
		private const int DOOR_OCCUPANCY_RADIUS = 600;
		private const int DESTINATION_SNAP_DISTANCE = 500;
		private const int DESTINATION_DOOR_OFFSET = 50;
		private const int DESTINATION_DOOR_DISTANCE = 200;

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
		/// When true the ram's passenger damage-protection is permanently stripped (e.g. by boiling oil).
		/// Resets only when a new ram instance is created.
		/// </summary>
		public bool ProtectionDisabled { get; set; } = false;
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

			GameKeepDoor nearestDoor = FindNearestAttackableDoor(requireUnoccupiedDoor: false);
			if (nearestDoor == null)
			{
				Owner.Out.SendMessage("No enemy keep door is close enough for this ram to aim at.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			Owner.TargetObject = nearestDoor;
			TargetObject = nearestDoor;

			//Range Check
			if (!this.IsWithinRadius(nearestDoor, attackComponent.AttackRange))
			{
				if (Owner != null)
					Owner.Out.SendMessage("You are too far away to attack " + nearestDoor.Name, eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			//Limit 2 Rams aimed at door at a time
			//Check # of rams on the target
			int ramsAimedAtTarget = 0;
			foreach (GameNPC npc in nearestDoor.GetNPCsInRadius(600))
			{
				if (npc is GameSiegeRam ram)
				{
					if (ram != this && ram.TargetObject == nearestDoor)
					{
						ramsAimedAtTarget++;
					}
				}
			}

			if (ramsAimedAtTarget >= MAX_RAMS_ATTACKING_TARGET)
			{
				if (Owner != null)
					Owner.Out.SendMessage("Too many rams already attacking " + nearestDoor.Name, eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

			if (!TryFindMoveDestination(out GameKeepDoor targetDoor, out Point3D destination))
			{
				Owner.Out.SendMessage("No valid enemy keep door could be found for this ram to move to.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (SiegeWeaponTimer.IsAlive)
				SiegeWeaponTimer.Stop();

			SiegeWeaponTimer.CurrentAction = SiegeTimer.eAction.None;
			CurrentState &= ~eState.Armed;
			CurrentState &= ~eState.Aimed;
			StopMoving();
			TargetObject = targetDoor;
			m_cachedFireTarget = null;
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

			int damageAmount = CalcDamageToTarget(target);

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
			UpdateRamStatus();
			return true;
		}

		public override bool RiderDismount(bool forced, GamePlayer player)
		{
			if (!base.RiderDismount(forced, player))
				return false;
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

		public void UpdateRamStatus()
		{
			//speed of reload/arming changed by number of riders
			ActionDelay[2] = GetReloadDelay;
		}

		private int GetReloadDelay
		{
			get
			{
				//custom formula
				return 10000 + ((Level + 1) * 2000) - (int)(10000 * ((double)CurrentRiders.Length / (double)MAX_PASSENGERS));
			}
		}

		public override int CalcDamageToTarget(GameLiving target)
		{
			//return BaseDamage + (int)(((double)BaseDamage / 2.0) * (double)((double)CurrentRiders.Length / (double)MAX_PASSENGERS));
			return BaseDamage + (BaseDamage/2 * CurrentRiders.Length);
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

		private bool TryFindMoveDestination(out GameKeepDoor targetDoor, out Point3D destination)
		{
			targetDoor = null;
			destination = null;

			foreach (GameKeepDoor door in GetCandidateDoors())
			{
				if (IsDoorOccupied(door))
					continue;

				if (!TryGetDoorDestination(door, out Point3D candidate))
					continue;

				targetDoor = door;
				destination = candidate;
				return true;
			}

			return false;
		}

		private GameKeepDoor FindNearestAttackableDoor(bool requireUnoccupiedDoor)
		{
			foreach (GameKeepDoor door in GetCandidateDoors())
			{
				if (requireUnoccupiedDoor && IsDoorOccupied(door))
					continue;

				return door;
			}

			return null;
		}

		private IEnumerable<GameKeepDoor> GetCandidateDoors()
		{
			if (Owner == null || CurrentRegion == null)
				return Enumerable.Empty<GameKeepDoor>();

			return CurrentRegion
				.GetDoorsInRadius(this, DOOR_SEARCH_RADIUS)
				.OfType<GameKeepDoor>()
				.Where(IsValidDoorTarget)
				.OrderBy(GetDistanceTo);
		}

		private bool IsValidDoorTarget(GameKeepDoor door)
		{
			return door != null
				&& door.IsAttackableDoor
				&& door.Health > 0
				&& GameServer.ServerRules.IsAllowedToAttack(Owner, door, true);
		}

		private bool IsDoorOccupied(GameKeepDoor door)
		{
			foreach (GameNPC npc in door.GetNPCsInRadius(DOOR_OCCUPANCY_RADIUS))
			{
				if (npc is GameSiegeRam existingRam && existingRam != this && existingRam.Realm == Realm)
					return true;
			}

			foreach (GameObject obj in door.GetItemsInRadius(DOOR_OCCUPANCY_RADIUS))
			{
				if (obj is GameSiegeBuildSite { SiegeType: eObjectType.SiegeRam } existingBuild && existingBuild.Realm == Realm)
					return true;
			}

			return false;
		}

		private bool TryGetDoorDestination(GameKeepDoor door, out Point3D destination)
		{
			destination = null;

			int distance = DESTINATION_DOOR_DISTANCE;
			Point2D candidateA = door.GetPointFromHeading(door.Heading, distance);
			Point2D candidateB = door.GetPointFromHeading(door.Heading, -distance);
			var candidates = new List<Point2D> { candidateA, candidateB };
			candidates.Sort((left, right) => GetDistanceTo2D(left).CompareTo(GetDistanceTo2D(right)));

			foreach (Point2D candidate in candidates)
			{
				int candidateZ = door.Z;
				if (CurrentZone != null && CurrentZone.IsPathfindingEnabled)
				{
					Vector3 snapPos = new(candidate.X, candidate.Y, door.Z);
					if (!PathfindingProvider.Instance.TrySnapToMesh(CurrentZone, ref snapPos, DESTINATION_SNAP_DISTANCE))
						continue;

					candidateZ = (int)System.Math.Round(snapPos.Z);
				}

				Point3D point = new(candidate.X, candidate.Y, candidateZ);
				if (!door.IsWithinRadius(point, attackComponent.AttackRange))
					continue;

				destination = point;
				return true;
			}

			return false;
		}

		private void BroadcastSiegeState()
		{
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
				player.Out.SendSiegeWeaponAnimation(this);
		}

		private int GetDistanceTo2D(Point2D point)
		{
			int xdiff = point.X - X;
			int ydiff = point.Y - Y;
			return xdiff * xdiff + ydiff * ydiff;
		}
	}
}
