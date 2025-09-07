using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.Language;

namespace DOL.GS.RealmAbilities
{
	/// <summary>
	/// Second Wind, restores 100% endu
	/// </summary>
	public class AtlasOF_SecondWind : TimedRealmAbility
	{
		public AtlasOF_SecondWind(DbAbility dba, int level) : base(dba, level) { }

        /// <summary>
        /// Action
        /// </summary>
        /// <param name="living"></param>

        public override int MaxLevel { get { return 1; } }

		public override int CostForUpgrade(int level) { return 10; }

		public override bool CheckRequirement(GamePlayer player)
		{
			return true;
		}
		public override void Execute(GameLiving living)
		{
			if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

			int regged = living.ChangeEndurance(living, eEnduranceChangeType.Spell, living.MaxEndurance);

			SendCasterSpellEffectAndCastMessage(living, 7003, regged > 0);

			if (regged > 0) DisableSkill(living);
		}

		public override int GetReUseDelay(int level)
		{
			return 300;		// 300 = 5 min
		}
	}
}