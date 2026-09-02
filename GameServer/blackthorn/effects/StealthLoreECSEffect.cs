using System.Collections.Generic;

namespace DOL.GS
{
	public class StealthLoreECSEffect : ECSGameAbilityEffect
	{
		private const int BASE_DETECTION_RANGE = 500;

		public StealthLoreECSEffect(in ECSGameEffectInitParams initParams)
			: base(initParams)
		{
			EffectType = eEffect.StealthLore;
		}

		public override ushort Icon => 3013;
		public override string Name => "Stealth Lore";
		public override bool HasPositiveEffect => true;

		public override List<string> DelveInfo()
		{
			List<string> delve = new()
			{
				"Reveals enemy stealthers who stray too close.",
				" ",
				$"Detection range: {BASE_DETECTION_RANGE} units when solo, reduced sharply for each member in your group."
			};

			if (OwnerPlayer != null)
				delve.Add($"Your current detection range: {GetDetectionRange(OwnerPlayer)} units.");

			delve.Add(" ");
			delve.Add("Awarded for capturing a scouting post.");
			return delve;
		}

		public override void OnStartEffect()
		{
		}

		public override void OnStopEffect()
		{
		}

		/// <summary>
		/// The detection range granted to the observer, scaled down by the size of the group they are in
		/// so a full group cannot blanket the field with detection.
		/// </summary>
		public static int GetDetectionRange(GamePlayer observer)
		{
			double factor = (observer.Group?.MemberCount ?? 1) switch
			{
				<= 1 => 1.00,
				2 => 0.50,
				3 => 0.25,
				4 => 0.10,
				5 => 0.05,
				6 => 0.03,
				7 => 0.02,
				_ => 0.01
			};

			return (int)(BASE_DETECTION_RANGE * factor);
		}
	}
}
