using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
	public class GameSiegePalintone : GameSiegeWeapon
	{
		public GameSiegePalintone() : base()
		{
			MeleeDamageType = eDamageType.Thrust;
			Name = "field palintone";
			// Existing DOL siege-interface value; the client CSV has no Palintone-specific ammo byte.
			AmmoType = 0x18;
			Effect = 0x089A;
			Model = 0x0A22;
			EnableToMove = false;
			ActionDelay = new int[]
			{
				0,
				5000,
				10000,
				0,
				0
			};
			BaseDamage = Properties.SIEGE_DAMAGE_PALINTONE;
			MinAttackRange = 50;
			MaxAttackRange = 4000;
			SIEGE_WEAPON_CONTROLE_DISTANCE = 75;
		}

		public override void DoDamage()
		{
			base.DoDamage();

			if (TargetObject is not GameLiving target)
				return;

			GameLiving attacker = Owner;
			if (attacker == null)
				attacker = this;
			if (!GameServer.ServerRules.IsAllowedToAttack(attacker, target, true))
				return;

			int damageAmount = GetDamageToTarget(target);
			AttackData attackData = new AttackData
			{
				Attacker = attacker,
				Target = target,
				AttackType = AttackData.eAttackType.Siege,
				AttackResult = eAttackResult.HitUnstyled,
				Damage = damageAmount,
				DamageType = MeleeDamageType
			};

			target.TakeDamage(attacker, eDamageType.Crush, damageAmount, 0);
			target.OnAttackedByEnemy(attackData);

			if (Owner != null)
			{
				Owner.OnAttackEnemy(attackData);
				Owner.Out.SendMessage("The " + Name + " hits " + target.Name + " for " + damageAmount + " damage!", eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);
			}

			foreach (GamePlayer player in target.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
				player.Out.SendCombatAnimation(this, target, 0x0000, 0x0000, 0x00, 0x00, 0x14, target.HealthPercent);
		}

		public override int MaxHealth => Properties.SIEGE_HEALTH_PALINTONE;

		public override int CalcDamageToTarget(GameLiving target)
		{
			if (target is GameKeepDoor || target is GameRelicDoor || target is GameKeepComponent)
				return Properties.SIEGE_DAMAGE_PALINTONE_DOOR;

			if (target is GameSiegeRam ram)
			{
				int damagePercent = ram.Level switch
				{
					0 => 20, // mini ram
					1 => 15, // light ram
					2 => 10, // medium ram
					3 => 5,  // heavy ram
					_ => 5
				};

				return ram.MaxHealth * damagePercent / 100;
			}

			if (target is GameSiegeWeapon siegeWeapon)
				return siegeWeapon.MaxHealth * 10 / 100;

			return BaseDamage;
		}

	}
}
