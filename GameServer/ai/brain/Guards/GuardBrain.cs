using DOL.GS;

namespace DOL.AI.Brain
{
	public class GuardBrain : StandardMobBrain
	{
		public override int ThinkInterval => 1500;
		public override int AggroLevel => 1000;
		public override int AggroRange
		{
			get
			{
				if (this.Body == null) return 500;
				if (this.Body.Level > 80)
				{
					return 2000;
				}
				return 1000;
			}
		}
			

		public GuardBrain() : base()
		{
			FSM.Add(new GuardState_RETURN_TO_SPAWN(this));
		}

		protected override void CheckPlayerAggro()
		{
			foreach (GamePlayer player in Body.GetPlayersInRadius((ushort)AggroRange))
			{
				if (!CanAggroTarget(player))
					continue;

				if (player.IsStealthed || player.Steed != null)
					continue;

				if (player.effectListComponent.ContainsEffectForEffectType(eEffect.Shade))
					continue;

				SendAggroLosCheck(player, player);
				// We don't know if the LoS check will be positive, so we have to ask other players
			}
		}

		protected override void CheckNpcAggro()
		{
			foreach (GameNPC npc in Body.GetNPCsInRadius((ushort)AggroRange))
			{
				if (TryAggroNpc(npc))
					return;
			}
		}

		protected override bool TryAggroNpc(GameNPC npc)
		{
			if (!CanAggroTarget(npc))
				return false;

			if ((npc.Flags & GameNPC.eFlags.FLYING) != 0)
				return false;

			AddToAggroList(npc);
			// No LoS check, we just attack what's in range.
			return true;
		}

		/// <summary>
		/// We override this because we want guards to attack even gray npcs
		/// </summary>
		/// <param name="target"></param>
		/// <returns></returns>
		public override bool CanAggroTarget(GameLiving target)
		{
			return AggroLevel > 0 && GameServer.ServerRules.IsAllowedToAttack(Body, target, true);
		}
	}
}
