using System.Collections;
using System.Collections.Generic;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
	/// <summary>
	/// GameMovingObject is a base class for boats and siege weapons.
	/// </summary>
	public class GameSiegeCatapult : GameSiegeWeapon
	{
		public GameSiegeCatapult() : base()
		{
			MeleeDamageType = eDamageType.Crush;
			Name = "field catapult";
			AmmoType = 0x13;
			this.Effect = 0x89C;
			this.Model = 0xA26;
			ActionDelay = new int[]
			{
				0,//none
				5000,//aiming
				10000,//arming
				0,//loading
				0//fireing base delay
			};//en ms
			BaseDamage = Properties.SIEGE_DAMAGE_CATAPULT;
			MinAttackRange = 1000;
			MaxAttackRange = 3000;
			AttackRadius = 150;

			/*SpellLine siegeWeaponSpellLine = SkillBase.GetSpellLine(GlobalSpellsLines.SiegeWeapon_Spells);
			IList spells = SkillBase.GetSpellList(siegeWeaponSpellLine.KeyName);
			if (spells != null)
			{
				foreach (Spell spell in spells)
				{
					if (spell.ID == 2430) //TODO good id for catapult
					{
						if(spell.Level <= Level)
						{
							m_spellHandler = ScriptMgr.CreateSpellHandler(this, spell, siegeWeaponSpellLine);
						}
						break;
					}
				}
			}*/
		}
		
		public int AttackRadius;

		private GameNPC tempLOSSkyChecker;
		private GameNPC tempLOSGTChecker;
		private int loschecks;
		public override void Aim()
		{
			if (!CanUse()) return;
			if (this.IsMoving)
			{
				Owner.Out.SendMessage(GetName(0, true) + " can't be aimed while moving!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}
			
			Point3D newGroundTarget = null;
			GameLiving livingTarget = null;

			if (Owner.TargetObject != null)
			{
				// Validate we're allowed to attack the selected target
				if (Owner.TargetObject is GameLiving ownerLiving && !GameServer.ServerRules.IsAllowedToAttack(Owner, ownerLiving, true))
				{
					Owner.Out.SendMessage("You cannot attack that!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
					return;
				}
				newGroundTarget = Owner.TargetObject;
				livingTarget = Owner.TargetObject as GameLiving;
			}
			else if (Owner.GroundTarget.IsValid)
				newGroundTarget = Owner.GroundTarget;

			if (newGroundTarget == null)
			{
				Owner.Out.SendMessage("You must have a target!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}

			//Range Checks
			if (MinAttackRange != -1 && this.GetDistanceTo(newGroundTarget) < MinAttackRange)
			{
				Owner.Out.SendMessage("The " + GetName(0, false) + "'s target location is too close!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}
			if (MaxAttackRange != -1 && this.GetDistanceTo(newGroundTarget) > MaxAttackRange)
			{
				Owner.Out.SendMessage("The " + GetName(0, false) + "'s target is too far away to reach!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}

			CurrentState &= ~eState.Aimed;
			SetGroundTarget(newGroundTarget.X, newGroundTarget.Y, newGroundTarget.Z);
			TargetObject = livingTarget;

			// Cache the fire target location when aiming to prevent ground target manipulation exploit
			m_cachedFireTarget = new Point3D(newGroundTarget.X, newGroundTarget.Y, newGroundTarget.Z);

			SiegeWeaponTimer.CurrentAction = SiegeTimer.eAction.Aiming;

			bool isFixedSiege = HookPoint != null || !EnableToMove;

			if (isFixedSiege)
			{
				TurnTo(newGroundTarget.X, newGroundTarget.Y);
				PreAction(false);
			}
			else
			{
				TurnTo(newGroundTarget.X, newGroundTarget.Y);
				PreAction(true);
			}
			if (Owner != null)
			{
				Owner.Out.SendMessage(GetName(0, true) + " is turning to your target. (" + (GetActionDelay(SiegeTimer.eAction.Aiming) / 1000).ToString("N") + "s)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		protected virtual IList SelectTargets()
		{
			ArrayList list = new ArrayList(20);

			// Use FireTarget (cached location from when Fire() was called) to prevent ground target manipulation exploit
			var fireTarget = FireTarget;
			if (fireTarget == null)
				return list;

			foreach (GamePlayer player in WorldMgr.GetPlayersCloseToSpot(CurrentRegionID, fireTarget.X, fireTarget.Y, fireTarget.Z, (ushort) AttackRadius))
			{
				if (Owner != null && GameServer.ServerRules.IsAllowedToAttack(Owner, player, true))
				{
					list.Add(player);
				}
				else if (GameServer.ServerRules.IsAllowedToAttack(this, player, true)) //use this siege as attacker if owner is null
				{
					list.Add(player);
				}
			}

			foreach (GameDoorBase door in CurrentRegion.GetDoorsInRadius(fireTarget, (ushort) AttackRadius))
			{
				if (Owner != null && door is GameKeepDoor && GameServer.ServerRules.IsAllowedToAttack(Owner, (GameKeepDoor)door, true))
				{
					list.Add(door);
				}
				else if (door is GameKeepDoor && GameServer.ServerRules.IsAllowedToAttack(this, (GameKeepDoor)door, true)) //use this siege as attacker if Owner is null
				{
					list.Add(door);
				}
			}

			List<GameKeepComponent> keepComponents = new List<GameKeepComponent>();
			CurrentRegion.GetInRadius(fireTarget, eGameObjectType.KEEP_COMPONENT, (ushort) AttackRadius, keepComponents);
			foreach (GameKeepComponent component in keepComponents)
			{
				if (Owner != null && GameServer.ServerRules.IsAllowedToAttack(Owner, component, true))
				{
					list.Add(component);
				}
				else if (GameServer.ServerRules.IsAllowedToAttack(this, component, true))
				{
					list.Add(component);
				}
			}

			foreach (GameNPC npc in WorldMgr.GetNPCsCloseToSpot(CurrentRegionID, fireTarget.X, fireTarget.Y, fireTarget.Z, (ushort) AttackRadius))
			{
				if (Owner != null &&GameServer.ServerRules.IsAllowedToAttack(Owner, npc, true))
				{
					list.Add(npc);
				}
				else if (GameServer.ServerRules.IsAllowedToAttack(this, npc, true)) //use this siege as attacker if Owner is null
				{
					list.Add(npc);
				}
			}

			return list;
		}

		public override void DoDamage()
		{
			//			InventoryItem ammo = this.Ammo[AmmoSlot] as DbInventoryItem;
			//todo remove ammo + spell in db and uncomment
			//m_spellHandler.StartSpell(player);
			base.DoDamage();//anim mut be called after damage
			if (FireTarget == null) return;
			IList targets = SelectTargets();

			foreach (GameLiving living in targets)
			{
				if (living == null)
					continue;

				// Catapults interrupt players but deal no damage
				if (living is GamePlayer)
				{
					AttackData ad = new AttackData();
					ad.Target = living;
					ad.Attacker = Owner != null ? (GameLiving)Owner : this;
					ad.AttackType = AttackData.eAttackType.Siege;
					ad.AttackResult = eAttackResult.HitUnstyled;
					ad.Damage = 0;
					ad.DamageType = MeleeDamageType;
					living.OnAttackedByEnemy(ad);
					continue;
				}

				int damageAmount = CalcDamageToTarget(living) + Util.Random(50);

				AttackData attackData = new AttackData();
				attackData.Target = living;
				attackData.AttackType = AttackData.eAttackType.Siege;
				attackData.AttackResult = eAttackResult.HitUnstyled;
				attackData.Damage = damageAmount;
				attackData.DamageType = MeleeDamageType;

				if (Owner != null)
				{
					attackData.Attacker = Owner;
					living.TakeDamage(Owner, eDamageType.Crush, damageAmount, 0);
					living.OnAttackedByEnemy(attackData);
					Owner.OnAttackEnemy(attackData);
					Owner.Out.SendMessage("The " + this.Name + " hits " + living.Name + " for " + damageAmount + " damage!", eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);
				}
				else
				{
					attackData.Attacker = this;
					living.TakeDamage(this, eDamageType.Crush, damageAmount, 0);
					living.OnAttackedByEnemy(attackData);
				}

				foreach (GamePlayer player in living.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
					player.Out.SendCombatAnimation(this, living, 0x0000, 0x0000, 0x00, 0x00, 0x14, living.HealthPercent);
			}
		}

		public override int MaxHealth => Properties.SIEGE_HEALTH_CATAPULT;

		/// <summary>
		/// Calculates the damage based on the target type (door, siege, player)
		/// <summary>
		public override int CalcDamageToTarget(GameLiving target)
		{
			//Catapults are better against players/NPCs than against doors/other objects
			if(target is GamePlayer || target is GameNPC)
				return BaseDamage * 2;
			else
				return BaseDamage;
		}


		public override bool ReceiveItem(GameLiving source, DOL.Database.DbInventoryItem item)
		{
			//todo check if bullet
			return base.ReceiveItem(source, item);
		}
	}
}
