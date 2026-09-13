using System.Collections.Generic;

namespace DOL.GS
{
	public class StealthExposedECSEffect : ECSGameAbilityEffect
	{
		public const ushort IconId = 3210;
		public const ushort TooltipIdValue = 64811;

		public StealthExposedECSEffect(in ECSGameEffectInitParams initParams)
			: base(initParams)
		{
			EffectType = eEffect.StealthExposed;
		}

		public override ushort Icon => IconId;
		public override ushort TooltipId => TooltipIdValue;
		public override string Name => "Exposed";
		public override bool HasPositiveEffect => true;
		public override bool CanBePlayerCanceled => false;

		public override List<string> DelveInfo()
		{
			return new List<string>
			{
				"Too many friendly stealthers are gathered around you.",
				" ",
				"If they are still nearby when this timer runs out, you become Conspicuous and enemies will detect you more easily.",
				" ",
				"Moving away from them clears this.",
				" ",
				"Has no effect near a keep."
			};
		}
	}
}
