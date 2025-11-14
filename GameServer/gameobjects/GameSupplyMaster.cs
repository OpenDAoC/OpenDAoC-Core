using DOL.GS.PacketHandler;
using DOL.GS.Keeps;

namespace DOL.GS
{
	public class GameSupplyMaster : GameNPC
	{
		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			if (player.Realm != Realm)
			{
				player.Out.SendMessage("The Supply Master ignores you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			AbstractGameKeep keep = GameServer.KeepManager.GetKeepCloseToSpot(CurrentRegionID, player, 5000);
			if (keep == null || keep.Realm != player.Realm)
			{
				player.Out.SendMessage("This Supply Master is not associated with a friendly keep.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			ShowSupplyStatus(player, keep);
			return true;
		}

		private void ShowSupplyStatus(GamePlayer player, AbstractGameKeep keep)
		{
			int keepSupplies = KeepSupplyStorage.GetSupplies(keep);
			int keepCapacity = KeepSupplyStorage.GetCapacity(keep);
			int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);
			int playerCapacity = SupplyCurrency.GetPlayerCapacity(player);

			player.Out.SendMessage($"=== {keep.Name} Supply Storage ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Keep Supplies: {keepSupplies}/{keepCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Your Supplies: {playerSupplies}/{playerCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("Use '/keepsupply deposit <amount>' to deposit supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("Use '/keepsupply withdraw <amount>' to withdraw supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}
	}
}
