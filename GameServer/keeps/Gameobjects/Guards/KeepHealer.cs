using System;
using System.Collections;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS.Keeps
{
	/// <summary>
	/// A keep hookpoint healer: has full GuardHealer appearance/stats but can also
	/// clear resurrection sickness and restore lost Constitution, like a town Healer NPC.
	/// </summary>
	public class KeepHealer : GuardHealer
	{
		private const string COST_BY_PTS = "cost";

		protected override void SetName()
		{
			Name = "Healer Guard";
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			if (!GameServer.ServerRules.IsSameRealm(player, this, true))
				return false;

			TurnTo(player, 5000);

			var triggers = GameServer.Instance.NpcManager.AmbientBehaviour[base.Name];
			if (triggers == null || triggers.Length == 0)
				ChatUtil.SendSayMessage(player, "GameNPC.Dialogue.Greetings.Healer", GetName(0, true), player.CharacterClass.Name);

			// Clear PvE resurrection sickness
			ECSGameEffect effect = EffectListService.GetEffectOnTarget(player, eEffect.ResurrectionIllness);
			if (effect != null)
			{
				effect.End();
				ChatUtil.SendSystemMessage(player, "GameNPC.Interact.CuresRS.Healer",
					GetName(0, true, player.Client.Account.Language, this));
			}

			// Clear RvR resurrection sickness
			ECSGameEffect rvrEffect = EffectListService.GetEffectOnTarget(player, eEffect.RvrResurrectionIllness);
			if (rvrEffect != null)
			{
				rvrEffect.End();
				ChatUtil.SendSystemMessage(player, "GameNPC.Interact.CuresRS.Healer",
					GetName(0, true, player.Client.Account.Language, this));
			}

			// Offer Con restoration if the player has lost any
			if (player.TotalConstitutionLostAtDeath > 0)
			{
				int oneConCost = GamePlayer.prcRestore[player.Level < GamePlayer.prcRestore.Length
					? player.Level
					: GamePlayer.prcRestore.Length - 1];
				player.TempProperties.SetProperty(COST_BY_PTS, (long)oneConCost);

				player.Out.SendCustomDialog(
					LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.Dialog.AcceptDecline.Healer",
						Money.GetString(player.TotalConstitutionLostAtDeath * (long)oneConCost)),
					new CustomDialogResponse(HealerDialogResponse));
			}
			else
			{
				ChatUtil.SendSystemMessage(player, "GameNPC.Interact.AlreadyRestored.Healer", null);
			}

			return true;
		}

		public override IList GetExamineMessages(GamePlayer player)
		{
			IList list = base.GetExamineMessages(player);
			string healerMessage = LanguageMgr.GetTranslation(player.Client.Account.Language,
				"GameNPC.Examine.YouExamine.Healer",
				GetName(0, false, player.Client.Account.Language, this),
				GetPronoun(0, true, player.Client.Account.Language),
				GetAggroLevelString(player, false));

			if (list.Count > 1)
				list[1] = healerMessage;
			else
				list.Add(healerMessage);

			list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language,
				"GameNPC.Examine.GiveDonation.Healer"));
			return list;
		}

		protected void HealerDialogResponse(GamePlayer player, byte response)
		{
			if (!IsWithinRadius(player, WorldMgr.INTERACT_DISTANCE))
			{
				ChatUtil.SendSystemMessage(player, "GameNPC.Interact.TooFarAway",
					GetName(0, false, player.Client.Account.Language, this));
				return;
			}

			if (response != 0x01)
			{
				ChatUtil.SendSystemMessage(player, "GameNPC.Interact.Decline.Healer", null);
				return;
			}

			long cost = player.TempProperties.GetProperty<long>(COST_BY_PTS);
			player.TempProperties.RemoveProperty(COST_BY_PTS);
			if (cost <= 0) cost = 1;

			int restorePoints = (int)Math.Min(player.TotalConstitutionLostAtDeath, player.GetCurrentMoney() / cost);
			if (restorePoints < 1)
				restorePoints = 1;

			long totalCost = restorePoints * cost;

			if (player.RemoveMoney(EMoneySink.Healer, totalCost))
			{
				InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, totalCost);

				if (restorePoints == 1)
					ChatUtil.SendErrorMessage(player, "GameNPC.Interact.RestoresOneCon.Healer", Name, restorePoints);
				else
					ChatUtil.SendErrorMessage(player, "GameNPC.Interact.RestoresMoreCon.Healer", Name, restorePoints);

				ChatUtil.SendSystemMessage(player, "GameNPC.Interact.YouGiveDonation.Healer",
					GetPronoun(2, false, player.Client.Account.Language), Money.GetString(totalCost));

				player.TotalConstitutionLostAtDeath -= restorePoints;
				player.StartHealthRegeneration();
				player.Out.SendCharStatsUpdate();
			}
			else
			{
				ChatUtil.SendSayMessage(player, "GameNPC.Interact.NeedMoney.Healer",
					GetName(0, true, player.Client.Account.Language, this), Money.GetString(totalCost), restorePoints);
			}
		}
	}
}
