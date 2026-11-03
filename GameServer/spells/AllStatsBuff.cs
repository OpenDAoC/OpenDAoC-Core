using System.Collections.Generic;
using DOL.AI.Brain;

namespace DOL.GS.Spells
{
    /// <summary>
    /// All Stats buff
    /// </summary>
    [SpellHandler(eSpellType.AllStatsBarrel)]
    public class AllStatsBarrel : SingleStatBuff
    {
        /// <summary>
        /// Helper method to apply subsistence buffs to necromancer pet if one exists
        /// </summary>
        internal static void ApplyBuffsToNecromancerPet(GameLiving caster, List<int> buffIds, SpellLine spellLine)
        {
            if (caster is GamePlayer player && player.ControlledBrain is NecromancerPetBrain necroPetBrain)
            {
                GameNPC pet = necroPetBrain.Body;
                if (pet != null && pet.IsAlive)
                {
                    foreach (int buffId in buffIds)
                    {
                        Spell buffSpell = SkillBase.FindSpell(buffId, spellLine);
                        if (buffSpell != null)
                        {
                            SpellHandler handler = ScriptMgr.CreateSpellHandler(pet, buffSpell, spellLine) as SpellHandler;
                            handler?.StartSpell(pet);
                        }
                    }
                }
            }
        }
        public static List<int> BuffList = new List<int> {62183,62184,62185,62186,62187,62188};
        private int strengthID = 62183;
        private int conID = 62184;
        private int strenghtConID = 62186;
        private int dexID = 62185;
        private int dexQuickID = 62188;
        private int acuityID = 62187;
        //private int hasteID = 8071;

        public override string ShortDescription => $"Increases {TargetPronoun} stats by {Spell.Value}{GetFrequencyAndDurationSuffix()}.";
        public override eProperty Property1 => eProperty.Strength;
        public override eProperty Property2 => eProperty.Constitution;
        public override eProperty Property3 => eProperty.Dexterity;
        public override eProperty Property4 => eProperty.Quickness;
        public override eProperty Property5 => eProperty.Acuity;

        public AllStatsBarrel(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        public override bool StartSpell(GameLiving target)
        {
            SpellLine potionEffectLine = SkillBase.GetSpellLine(GlobalSpellsLines.Potions_Effects);

            Spell strengthSpell = SkillBase.FindSpell(strengthID, potionEffectLine);
            SpellHandler strenghtSpellHandler = ScriptMgr.CreateSpellHandler(target, strengthSpell, potionEffectLine) as SpellHandler;

            Spell conSpell = SkillBase.FindSpell(conID, potionEffectLine);
            SpellHandler conSpellHandler = ScriptMgr.CreateSpellHandler(target, conSpell, potionEffectLine) as SpellHandler;

            Spell strengthConSpell = SkillBase.FindSpell(strenghtConID, potionEffectLine);
            SpellHandler strenghtConSpellHandler = ScriptMgr.CreateSpellHandler(target, strengthConSpell, potionEffectLine) as SpellHandler;

            Spell dexSpell = SkillBase.FindSpell(dexID, potionEffectLine);
            SpellHandler dexSpellHandler = ScriptMgr.CreateSpellHandler(target, dexSpell, potionEffectLine) as SpellHandler;

            Spell dexQuickSpell = SkillBase.FindSpell(dexQuickID, potionEffectLine);
            SpellHandler dexQuickSpellHandler = ScriptMgr.CreateSpellHandler(target, dexQuickSpell, potionEffectLine) as SpellHandler;

            Spell acuitySpell = SkillBase.FindSpell(acuityID, potionEffectLine);
            SpellHandler acuitySpellHandler = ScriptMgr.CreateSpellHandler(target, acuitySpell, potionEffectLine) as SpellHandler;

            bool success = strenghtSpellHandler.StartSpell(target) |
                conSpellHandler.StartSpell(target) |
                strenghtConSpellHandler.StartSpell(target) |
                dexSpellHandler.StartSpell(target) |
                dexQuickSpellHandler.StartSpell(target) |
                acuitySpellHandler.StartSpell(target);

            // Also buff necromancer pet if one exists
            ApplyBuffsToNecromancerPet(Caster, BuffList, potionEffectLine);

            return success;
        }
    }

    [SpellHandler(eSpellType.AllStatsBarrelWeak)]
	public class AllStatsBarrelWeak : SingleStatBuff
	{
		public static List<int> BuffList = new List<int> {621830,621840,621850,621860,621870,621880};
		private int strengthID = 621830;
		private int conID = 621840;
		private int strenghtConID = 621860;
		private int dexID = 621850;
		private int dexQuickID = 621880;
		private int acuityID = 621870;
		//private int hasteID = 8071;

        public override bool StartSpell(GameLiving target)
        {
			SpellLine potionEffectLine = SkillBase.GetSpellLine(GlobalSpellsLines.Potions_Effects);

			Spell strengthSpell = SkillBase.FindSpell(strengthID, potionEffectLine);
			SpellHandler strenghtSpellHandler = ScriptMgr.CreateSpellHandler(target, strengthSpell, potionEffectLine) as SpellHandler;

			Spell conSpell = SkillBase.FindSpell(conID, potionEffectLine);
			SpellHandler conSpellHandler = ScriptMgr.CreateSpellHandler(target, conSpell, potionEffectLine) as SpellHandler;

			Spell strengthConSpell = SkillBase.FindSpell(strenghtConID, potionEffectLine);
			SpellHandler strenghtConSpellHandler = ScriptMgr.CreateSpellHandler(target, strengthConSpell, potionEffectLine) as SpellHandler;

			Spell dexSpell = SkillBase.FindSpell(dexID, potionEffectLine);
			SpellHandler dexSpellHandler = ScriptMgr.CreateSpellHandler(target, dexSpell, potionEffectLine) as SpellHandler;

			Spell dexQuickSpell = SkillBase.FindSpell(dexQuickID, potionEffectLine);
			SpellHandler dexQuickSpellHandler = ScriptMgr.CreateSpellHandler(target, dexQuickSpell, potionEffectLine) as SpellHandler;

			Spell acuitySpell = SkillBase.FindSpell(acuityID, potionEffectLine);
			SpellHandler acuitySpellHandler = ScriptMgr.CreateSpellHandler(target, acuitySpell, potionEffectLine) as SpellHandler;

			bool success = strenghtSpellHandler.StartSpell(target) |
				conSpellHandler.StartSpell(target) |
				strenghtConSpellHandler.StartSpell(target) |
				dexSpellHandler.StartSpell(target) |
				dexQuickSpellHandler.StartSpell(target) |
				acuitySpellHandler.StartSpell(target);

            // Also buff necromancer pet if one exists
            AllStatsBarrel.ApplyBuffsToNecromancerPet(Caster, BuffList, potionEffectLine);

            return success;
		}

        public override eProperty Property1 => eProperty.Strength;

        public override eProperty Property2 => eProperty.Constitution;

        public override eProperty Property3 => eProperty.Dexterity;

        public override eProperty Property4 => eProperty.Quickness;

        public override eProperty Property5 => eProperty.Acuity;

        // constructor
        public AllStatsBarrelWeak(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line)
		{
		}
	}
}
