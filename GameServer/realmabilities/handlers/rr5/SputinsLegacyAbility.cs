using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Effects;

namespace DOL.GS.RealmAbilities
{
	/// <summary>
	/// Sputins Legacy Realm Ability
	/// </summary>
	public class SputinsLegacyAbility : TimedRealmAbility
	{
		private const int DURATION = 30000;
		public SputinsLegacyAbility(DbAbility dba, int level) : base(dba, level) { }

		/// <summary>
		/// Action
		/// </summary>
		/// <param name="living"></param>
		public override void Execute(GameLiving living)
		{
			if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

			GamePlayer player = living as GamePlayer;
			if (player != null)
			{
				SendCasterSpellEffectAndCastMessage(player, 7070, true);
				ECSGameEffectFactory.Create(new(player, DURATION, 1), static (in ECSGameEffectInitParams i) => new SputinsLegacyEffect(i));
			}
			DisableSkill(living);
		}

		public override int GetReUseDelay(int level)
		{
			return 900;
		}

		public override int MaxLevel
		{
			get
			{
				return 1;
			}
		}

		public override int CostForUpgrade(int level)
		{
			return 10;
		}
		public override void AddEffectsInfo(IList<string> list)
		{
			list.Add("");
			list.Add("Target: Self");
			list.Add("Duration: 30 sec");
			list.Add("Casting time: instant");
		}

	}
}