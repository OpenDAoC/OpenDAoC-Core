using System.Collections.Generic;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.RealmAbilities
{
	public class AtlasOF_VeilRecovery : TimedRealmAbility
	{
		public AtlasOF_VeilRecovery(DbAbility dba, int level) : base(dba, level)
		{
		}

		public override int MaxLevel => 1;

		public override void Execute(GameLiving living)
		{
			if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) 
				return;

			GamePlayer player = living as GamePlayer;
			if (player == null) 
				return;

			bool removedEffect = false;

			// Remove PvE resurrection sickness
			ECSGameEffect pveEffect = EffectListService.GetEffectOnTarget(player, eEffect.ResurrectionIllness);
			if (pveEffect != null)
			{
				pveEffect.Stop();
				removedEffect = true;
			}

			// Remove RvR resurrection sickness
			ECSGameEffect rvrEffect = EffectListService.GetEffectOnTarget(player, eEffect.RvrResurrectionIllness);
			if (rvrEffect != null)
			{
				rvrEffect.Stop();
				removedEffect = true;
			}

			if (removedEffect)
			{
				// Send visual effect
				SendCasterSpellEffectAndCastMessage(player, 7011, true);
				player.Out.SendMessage("You feel the effects of resurrection sickness fade away!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				DisableSkill(living);
			}
			else
			{
				player.Out.SendMessage("You are not suffering from resurrection sickness.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		public override int GetReUseDelay(int level)
		{
			return 600; // 10 minutes
		}

		public override int CostForUpgrade(int level)
		{
			return 5; // 5 points cost
		}

		public override void AddEffectsInfo(IList<string> list)
		{
			list.Add("Target: Self");
			list.Add("Removes all resurrection sickness effects");
			list.Add("Casting time: instant");
		}
	}
}