using DOL.GS.PacketHandler;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

/*1,Ballista,1,ammo,0.46,1
2,Catapult,2,ammo,0.39,1
3,Trebuchet,2,ammo,1.03,1
4,Scorpion,1,ammo,0.22,1
5,Oil,3,ammo,0,1*/
/*ID,Textual Name,Load start,Load End,Fire Start,Fire End,Release Point
1,Ballista,30,60,0,30,12
2,Ram,30,60,0,30,12
3,Mangonel,30,200,0,30,12
4,trebuchet,97,180,0,96,
5,Ballista Low,11,30,0,10,
6,Ballista High,20,90,0,19,
7,Catapult W,40,111,0,40,
8,Catapult G,40,111,0,40,
9,Ram High,0,12,13,80,
10,Ram Mid,0,12,13,80,
11,Ram Low,0,12,13,80,*/

namespace DOL.GS
{
	/// <summary>
	/// GameMovingObject is a base class for boats and siege weapons.
	/// </summary>
	public class GameSiegeBallista : GameSiegeWeapon
	{
		private FireLosCheckListener _fireLosCheckListener;

		public GameSiegeBallista() : base()
		{
			MeleeDamageType = eDamageType.Thrust;
			Name = "field ballista";
			AmmoType = 0x18;
			this.Model = 0x0A55;
			this.Effect = 0x089A;
			ActionDelay = new int[]{
				0,//none
				5000,//aiming
				10000,//arming
				0,//loading
				0//fireing base delay
			};
			BaseDamage = Properties.SIEGE_DAMAGE_BALLISTA;
			MinAttackRange = 50;
			MaxAttackRange = 4000;
			SIEGE_WEAPON_CONTROLE_DISTANCE=75; //since LOS is based on Owner, making distance smaller
			//en ms
			/*SpellLine siegeWeaponSpellLine = SkillBase.GetSpellLine(GlobalSpellsLines.SiegeWeapon_Spells);
			IList spells = SkillBase.GetSpellList(siegeWeaponSpellLine.KeyName);
			if (spells != null)
			{
				foreach (Spell spell in spells)
				{
					if (spell.ID == 2430) //TODO good id for balista
					{
						if(spell.Level <= Level)
						{
							m_spellHandler = ScriptMgr.CreateSpellHandler(this, spell, siegeWeaponSpellLine);
						}
						break;
					}
				}
			}*/
			_fireLosCheckListener = new(this);
		}

		public override void Fire()
		{
			if (TargetObject == null)
				return;

			if (Owner != null && TargetObject != null)
			{
				// The client always reports LoS from the ballista itself, so client checks start from the owner.
				GameObject source = ServerLineOfSight.IsAuthoritative(this, TargetObject) ? this : Owner;
				LosCheckHandler.Request(source, TargetObject, _fireLosCheckListener, Owner);
			}
		}

		public void FireAfterLosCheck(ushort targetId)
		{
			// Doesn't handle target changes during LoS checks.
			if (TargetObject != CurrentRegion.GetObject(targetId))
				return;

			if (!GameServer.ServerRules.IsAllowedToAttack(Owner, TargetObject as GameLiving, true))
			{
				Owner.Out.SendMessage("You cannot attack that!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
				return;
			}

			base.Fire();
		}

		public override void DoDamage()
		{
			base.DoDamage();//anim mut be called after damage

			if (TargetObject is not GameLiving target)
				return;

			if (!GameServer.ServerRules.IsAllowedToAttack(Owner, target, true))
				return;

			int damageAmount = GetDamageToTarget(target) + Util.Random(GetDamageVariance(target));

			AttackData ad = new AttackData();
			ad.Target = target;
			ad.AttackType = AttackData.eAttackType.Siege;
			ad.AttackResult = eAttackResult.HitUnstyled;
			ad.Damage = damageAmount;
			ad.DamageType = MeleeDamageType;

			if(Owner != null)
			{
				ad.Attacker = Owner;
				target.TakeDamage(Owner, eDamageType.Crush, damageAmount, 0);
				target.OnAttackedByEnemy(ad);

				Owner.OnAttackEnemy(ad);
				Owner.Out.SendMessage("The " + this.Name + " hits " + target.Name + " for " + damageAmount + " damage!", eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);
			}
			else
			{
				ad.Attacker = this;
				target.TakeDamage(this, eDamageType.Crush, damageAmount, 0);
				target.OnAttackedByEnemy(ad);
			}


			foreach (GamePlayer player in target.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
				player.Out.SendCombatAnimation(this, target, 0x0000, 0x0000, 0x00, 0x00, 0x14, target.HealthPercent);
		}

		public override int MaxHealth => Properties.SIEGE_HEALTH_BALLISTA;

		/// <summary>
		/// Calculates the damage based on the target type (door, siege, player)
		/// <summary>
		public override int CalcDamageToTarget(GameLiving target)
		{
			if (target is GameKeepDoor || target is GameRelicDoor || target is GameKeepComponent)
				return Properties.SIEGE_DAMAGE_BALLISTA_DOOR;

			//Ballistas are good against siege and players/npc
			if(target is GameSiegeWeapon || target is GamePlayer || target is GameNPC)
				return BaseDamage * 3;
			else
				return BaseDamage;
		}

		public override int GetDamageVariance(GameLiving target) =>
			target is GameKeepDoor || target is GameRelicDoor || target is GameKeepComponent
				? 25 : base.GetDamageVariance(target);

		public override bool ReceiveItem(GameLiving source, DOL.Database.DbInventoryItem item)
		{
			//todo check if bullet
			return base.ReceiveItem(source, item);
		}

		private class FireLosCheckListener : ILosCheckListener
		{
			private GameSiegeBallista _owner;

			public FireLosCheckListener(GameSiegeBallista owner)
			{
				_owner = owner;
			}

			public void HandleLosCheckResponse(GamePlayer player, LosCheckResponse response, ushort targetId)
			{
				if (response is LosCheckResponse.True)
					_owner.FireAfterLosCheck(targetId);
				else if (response is LosCheckResponse.False)
					_owner.Owner?.Out.SendMessage("Target is not in view!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
			}
		}
	}
}
