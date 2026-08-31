using System.Collections.Generic;

namespace DOL.GS
{
	public class SupplyLinesECSEffect : ECSGameAbilityEffect
	{
		private const int BONUS_PERCENT = 10;

		private static readonly eProperty[] BONUS_PROPERTIES =
		{
			eProperty.XpPoints,
			eProperty.BountyPoints,
			eProperty.MythicalCoin
		};

		public SupplyLinesECSEffect(in ECSGameEffectInitParams initParams)
			: base(initParams)
		{
			EffectType = eEffect.SupplyLines;
		}

		public override ushort Icon => 2914;
		public override string Name => "Supply Lines";
		public override bool HasPositiveEffect => true;

		public override List<string> DelveInfo()
		{
			return new List<string>
			{
				"Your realm's supply lines flow through this camp.",
				" ",
				$"Grants a {BONUS_PERCENT}% bonus to experience, bounty point and mythical coin gains.",
				" ",
				"Awarded for capturing a supply camp."
			};
		}

		public override void OnStartEffect()
		{
			if (OwnerPlayer == null)
				return;

			foreach (eProperty property in BONUS_PROPERTIES)
				OwnerPlayer.BaseBuffBonusCategory[property] += BONUS_PERCENT;

			OwnerPlayer.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Stats);
		}

		public override void OnStopEffect()
		{
			if (OwnerPlayer == null)
				return;

			foreach (eProperty property in BONUS_PROPERTIES)
				OwnerPlayer.BaseBuffBonusCategory[property] -= BONUS_PERCENT;

			OwnerPlayer.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Stats);
		}
	}
}
