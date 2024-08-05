using System.Collections;
using System;
using System.Collections.Generic;
using DOL;
using DOL.GS;
using DOL.Events;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Effects
{

	public class FungalUnionEffect : ECSGameAbilityEffect
	{
		public FungalUnionEffect(ECSGameEffectInitParams initParams) : base(initParams)
		{
			EffectService.RequestStartEffect(this);
		}
		public override void OnStartEffect()
		{
			base.OnStartEffect();
			OwnerPlayer.Model = 1648;
		}

		public override void OnStopEffect()
		{
			base.OnStopEffect();
			OwnerPlayer.Model = OwnerPlayer.CreationModel;

		}

		public override ushort Icon => 3061;
		public override string Name => "Fungal Union";
		public override bool HasPositiveEffect => true;

		public override List<string> DelveInfo()
		{
				var list = new List<string>();
				list.Add($"Turns the animist into a mushroom for {Duration/1000} seconds. Does not break on attack.");
				return list;
		}
	}
}