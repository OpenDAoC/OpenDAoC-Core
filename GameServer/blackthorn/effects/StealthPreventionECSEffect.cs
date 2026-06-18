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
		public override bool HasPositiveEffect => false;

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
