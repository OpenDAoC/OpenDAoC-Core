using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
	/// <summary>
	/// GameMovingObject is a base class for boats and siege weapons.
	/// </summary>
	public class GameSiegeCauldron : GameSiegeWeapon
	{
		public GameKeepComponent Component = null;

		public GameSiegeCauldron()
			: base()
		{
			MeleeDamageType = eDamageType.Heat;
			Name = "cauldron of boiling oil";
			AmmoType = 0x3B;
			EnableToMove = false;
			Effect = 0x8A1;
			Model = 0xA2F;
			CurrentState = eState.Aimed;
			SetGroundTarget(X, Y, Z - 100);
			ActionDelay = new int[]
                {
                    0, //none
                    0, //aiming
                    15000, //arming
                    0, //loading
                    1000 //fireing
                }; //en ms
		}

		public override int MaxHealth => Properties.SIEGE_HEALTH_CAULDRON;

		public override bool AddToWorld()
		{
			if (!base.AddToWorld()) return false;
			SetGroundTarget(X, Y, Component.Keep.Z);
			return true;
		}

		public override void DoDamage()
		{
			//todo remove ammo + spell in db and uncomment
			//m_spellHandler.StartSpell(player);
			base.DoDamage(); //anim mut be called after damage
			//CastSpell(OilSpell, SiegeSpellLine); // [BT] Disable damage spell
			CastSpell(SlowSpell, SiegeSpellLine);

			// Apply oil debuffs to siege weapons in the splash area
			var gt = GroundTarget;
			foreach (GameNPC npc in WorldMgr.GetNPCsCloseToSpot(CurrentRegionID, gt.X, gt.Y, gt.Z, (ushort)SlowSpell.Radius))
			{
				if (npc is GameSiegeRam ram)
					ram.ReducePassengerProtection();
				if (npc is GameSiegeWeapon siege)
					siege.ApplyOilVulnerability(180_000); // 3 minutes
			}
		}

		private static Spell m_SlowSpell;

		public static Spell SlowSpell
		{
			get
			{
				if (m_SlowSpell == null)
				{
					DbSpell spell = new DbSpell();
					spell.AllowAdd = false;
					spell.CastTime = 0;
					spell.ClientEffect = 2209;
					spell.Value = 50; // 50% movement speed reduction
					spell.Duration = 10; // 10 seconds
					spell.Name = "Boiling Snare";
					spell.Radius = 350;
					spell.Range = WorldMgr.VISIBILITY_DISTANCE;
					spell.SpellID = 50006;
					spell.Target = eSpellTarget.AREA.ToString();
					spell.Type = eSpellType.UnbreakableSpeedDecrease.ToString();
					m_SlowSpell = new Spell(spell, 50);
				}
				return m_SlowSpell;
			}
		}

		// [BT] Disable damage spell
		/*private static Spell m_OilSpell;

		public static Spell OilSpell
		{
			get
			{
				if (m_OilSpell == null)
				{
					DbSpell spell = new DbSpell();
					spell.AllowAdd = false;
					spell.CastTime = 0;
					spell.ClientEffect = 2209; //2209? 5909? 7086? 7091?
					spell.Damage = 1000;
					spell.DamageType = (int)eDamageType.Heat;
					spell.Name = "Boiling Oil";
					spell.Radius = 350;
					spell.Range = WorldMgr.VISIBILITY_DISTANCE;
					spell.SpellID = 50005;
					spell.Target = eSpellTarget.AREA.ToString();
					spell.Type = eSpellType.SiegeDirectDamage.ToString();
					m_OilSpell = new Spell(spell, 50);
				}
				return m_OilSpell;
			}
		}*/
	}
}
