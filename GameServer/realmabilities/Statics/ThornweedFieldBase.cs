using DOL.Database;
using DOL.GS.Spells;
using DOL.AI.Brain;

namespace DOL.GS.RealmAbilities.Statics
{
    public class ThornweedFieldBase : RealmAbilityStaticItemBase 
    {
		protected override string GetStaticName() {return "Thornwood Field";}
		protected override ushort GetStaticModel() {return 1869;}
		protected override ushort GetStaticEffect() {return 7146;}
		private DbSpell dbs;
		private Spell   s;
		private SpellLine sl;
		private GameNPC effectAnchor;
        private bool initialPulse = true;

        /// <summary>
        /// Constructor for ThornweedFieldBase
        /// </summary>
        /// <param name="damage">Damage amount to apply</param>
		public ThornweedFieldBase (int damage) 
        {
			dbs = new DbSpell();
			dbs.Name = GetStaticName();
			dbs.Icon = GetStaticEffect();
			dbs.ClientEffect = GetStaticEffect();
			dbs.Damage = damage;
			dbs.DamageType = (int)eDamageType.Natural;
			dbs.Target = eSpellTarget.ENEMY.ToString();
			dbs.Radius = 0;
			dbs.Type = eSpellType.DamageSpeedDecrease.ToString();
			dbs.Value = 35;
			dbs.Duration = 5;
			dbs.Pulse = 0;
			dbs.PulsePower = 0;
			dbs.Power = 0;
			dbs.CastTime = 0;
			dbs.Range = WorldMgr.VISIBILITY_DISTANCE;
			s = new Spell(dbs,1);
			sl = GlobalSpellsLines.RealmSpellsSpellLine;
        }

		protected override void CastSpell (GameLiving target)
        {
            if (!target.IsAlive) return;
			if (GameServer.ServerRules.IsAllowedToAttack(_caster, target, true))
            {
				ISpellHandler snare = ScriptMgr.CreateSpellHandler(_caster, s, sl);
				snare.StartSpell(target);
			}
		}

		public override bool AddToWorld()
		{
			if (base.AddToWorld())
			{
				// Create invisible effect anchor mob above the thornweed field
				effectAnchor = new GameNPC();
				effectAnchor.Name = "Thornweed Anchor";
				effectAnchor.Model = 1; // Invisible model
				effectAnchor.Size = 100;
				effectAnchor.Level = 50;
				effectAnchor.MaxSpeedBase = 0; // Stationary
				effectAnchor.X = this.X;
				effectAnchor.Y = this.Y; 
				effectAnchor.Z = this.Z + 100; // Position above thornweed field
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
            // Show effect on the invisible anchor mob each pulse
            if (effectAnchor != null && initialPulse)
            {
                initialPulse = false;
                foreach (GamePlayer player in this.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    player.Out.SendSpellEffectAnimation(effectAnchor, effectAnchor, GetStaticEffect(), 0, false, 1);
                }
            }
            
            base.DisplayPulseEffects();
        }

        public override bool RemoveFromWorld()
		{
			// Clean up the effect anchor when thornweed expires
			if (effectAnchor != null)
			{
				effectAnchor.RemoveFromWorld();
				effectAnchor = null;
			}
			return base.RemoveFromWorld();
		}
    }
}
