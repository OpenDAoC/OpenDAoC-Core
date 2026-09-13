using System.Collections.Generic;

namespace DOL.GS
{
	public class StealthCrowdPenaltyECSEffect : ECSGameAbilityEffect
	{
		public const ushort IconId = 3209;
		public const ushort TooltipIdValue = 64810;

		public StealthCrowdPenaltyECSEffect(in ECSGameEffectInitParams initParams)
			: base(initParams)
		{
			EffectType = eEffect.StealthCrowdPenalty;
		}

		public override ushort Icon => IconId;
		public override ushort TooltipId => TooltipIdValue;
		public override string Name => "Conspicuous";
		public override bool HasPositiveEffect => true;
		public override bool CanBePlayerCanceled => false;

		public int CurrentPenalty { get; set; }
		public int NearbyStealtherCount { get; set; }

		public override List<string> DelveInfo()
		{
			return new List<string>
			{
				"Nearby friendly stealthers make it easier for enemies to detect you.",
				" ",
				"Applies once four or more of you gather and stay together.",
				" ",
				$"Stealth spec penalty: {CurrentPenalty}",
				$"Stealth-trained allies nearby: {NearbyStealtherCount}",
				" ",
				"Has no effect near a keep."
			};
		}

		public override void OnStartEffect()
		{
			StealthCrowdPenaltyService.Instance.RegisterEffect(this);
		}

		public override void OnStopEffect()
		{
			StealthCrowdPenaltyService.Instance.UnregisterEffect(this);
		}

		public static int GetPenalty(GamePlayer player)
		{
			return EffectListService.GetEffectOnTarget(player, eEffect.StealthCrowdPenalty) is StealthCrowdPenaltyECSEffect effect ? effect.CurrentPenalty : 0;
		}
	}
}
