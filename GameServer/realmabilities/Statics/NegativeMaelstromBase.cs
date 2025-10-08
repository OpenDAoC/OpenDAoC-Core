using System;
using DOL.Database;
using DOL.GS.Spells;
using DOL.AI.Brain;

namespace DOL.GS.RealmAbilities.Statics
{
    public class NegativeMaelstromBase : GenericBase 
    {
		protected override string GetStaticName() {return "Negative Maelstrom";}
		protected override ushort GetStaticModel() => 1869;
		protected override ushort GetStaticEffect() {return 2606;}
		private DbSpell dbs;
		private Spell   s;
		private SpellLine sl;
		private int damage;
		private GameNPC effectAnchor;
        private bool initialPulse = true;
		public NegativeMaelstromBase(int damage) 
        {
			this.damage = damage;
			dbs = new DbSpell();
			dbs.Name = GetStaticName();
			dbs.Icon = GetStaticEffect();
			dbs.ClientEffect = GetStaticEffect();
			dbs.Damage = damage;
			dbs.DamageType = (int)eDamageType.Cold;
			dbs.Target = eSpellTarget.ENEMY.ToString();
			dbs.Radius = 0;
            dbs.Type = eSpellType.DirectDamageWithDebuff.ToString();
			dbs.Value = 10;
			dbs.Duration = 10;
			dbs.Pulse = 0;
			dbs.PulsePower = 0;
			dbs.Power = 0;
			dbs.CastTime = 0;
			dbs.Range = WorldMgr.VISIBILITY_DISTANCE;
			sl = GlobalSpellsLines.RealmSpellsSpellLine;
		}
		public override bool AddToWorld()
		{
			if (base.AddToWorld())
			{
				// Create invisible effect anchor mob above the negative maelstrom
				effectAnchor = new GameNPC();
				effectAnchor.Name = "";
				effectAnchor.Model = 1; // Invisible model
				effectAnchor.Size = 65;
				effectAnchor.Level = 50;
				effectAnchor.MaxSpeedBase = 0; // Stationary
				effectAnchor.X = this.X;
				effectAnchor.Y = this.Y; 
				effectAnchor.Z = this.Z + 100; // Position above maelstrom
				effectAnchor.CurrentRegionID = this.CurrentRegionID;
				effectAnchor.Realm = eRealm.None;
				
				// Set flags to make it invisible, unattackable, and peaceful
				effectAnchor.Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET | GameNPC.eFlags.DONTSHOWNAME;
				
				// Set brain to prevent AI behavior
				effectAnchor.SetOwnBrain(new BlankBrain());
				effectAnchor.RespawnInterval = -1; // Don't respawn
				effectAnchor.LoadedFromScript = true; // Don't save to database
				
				effectAnchor.AddToWorld();
				
				return true;
			}
			return false;
		}

        protected override void DisplayPulseEffects()
        {
            if (effectAnchor != null && initialPulse)
            {
                initialPulse = false;
                foreach (GamePlayer player in effectAnchor.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    player.Out.SendSpellEffectAnimation(effectAnchor, effectAnchor, 4558, 1, false, 1);
                }
            }
            
            base.DisplayPulseEffects();
        }

        public override bool RemoveFromWorld()
		{
			// Clean up the effect anchor when maelstrom expires
			if (effectAnchor != null)
			{
				effectAnchor.RemoveFromWorld();
				effectAnchor = null;
			}
			return base.RemoveFromWorld();
		}

		protected override void CastSpell (GameLiving target)
        {
            if (!target.IsAlive) return;
			if (GameServer.ServerRules.IsAllowedToAttack(m_caster, target, true))
            {
				int dealDamage = damage;
				if (getCurrentPulse() <= 6)
					dealDamage = (int)Math.Round(((double)getCurrentPulse() / 6 * damage));
				dbs.Damage = dealDamage;				
				s = new Spell(dbs, 1);
				ISpellHandler dd = ScriptMgr.CreateSpellHandler(m_caster, s, sl);
				dd.StartSpell(target);
			}
		}
	}
}
