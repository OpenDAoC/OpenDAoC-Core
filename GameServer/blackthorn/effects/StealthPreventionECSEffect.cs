using System.Collections.Generic;

namespace DOL.GS
{
	public class StealthPreventionECSEffect : ECSGameAbilityEffect
	{
		public StealthPreventionECSEffect(in ECSGameEffectInitParams initParams)
			: base(initParams)
		{
			EffectType = eEffect.StealthPrevention;
		}

		public override ushort Icon => 3209;
		public override string Name => "Revealed";
		public override bool HasPositiveEffect => true;
		public override bool CanBePlayerCanceled => false;

		public override List<string> DelveInfo()
		{
			return new List<string>
			{
				"Your position has been revealed and you cannot hide while this effect lasts.",
				" ",
				"Applied to stealthers who capture a scouting post."
			};
		}

		public override void OnStartEffect()
		{
			if (OwnerPlayer == null)
				return;

			if (OwnerPlayer.IsStealthed)
				OwnerPlayer.Stealth(false);
		}

		public override void OnStopEffect()
		{
		}
	}
}
