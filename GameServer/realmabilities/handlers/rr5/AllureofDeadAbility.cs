using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Effects;
using Google.Protobuf.WellKnownTypes;

namespace DOL.GS.RealmAbilities
{
	/// <summary>
	/// Custom BT
	/// Allure Of Death Realm Ability
	/// </summary>
	public class AllureOfDeathAbility : TimedRealmAbility
	{
		private const int DURATION = 90000;
		public AllureOfDeathAbility(DbAbility dba, int level) : base(dba, level) { }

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
				SendCasterSpellEffectAndCastMessage(player, 7076, true);
				ECSGameEffectFactory.Create(new(player, DURATION, 1), static (in ECSGameEffectInitParams i) => new AllureofDeathEffect(i));
			}
			DisableSkill(living);
		}

		public override int GetReUseDelay(int level)
		{
			return 600;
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
			return 5;
		}
		public override void AddEffectsInfo(IList<string> list)
		{
			list.Add("Allure of Death.");
			list.Add("");
			list.Add("Target: Self");
			list.Add($"Duration: {DURATION/1000} seconds");
			list.Add("Casting time: instant");
		}

	}
}